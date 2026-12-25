/**
 * Cliente HTTP e sessão. O access token fica só em memória; o refresh token é o cookie HttpOnly.
 *
 * Tudo que mexe no cookie passa por um lock compartilhado entre abas: dois refreshes simultâneos com
 * o mesmo cookie contam como reuso e derrubam a sessão.
 */

export class ApiError extends Error {
  constructor(
    readonly status: number,
    readonly code: string,
    /** Texto técnico da API, em inglês; só onde a tela precisa de um trecho dele. */
    readonly detail?: string,
  ) {
    super(code);
  }
}

export type Lock = <T>(work: () => Promise<T>) => Promise<T>;

const LOCK_NAME = 'sudosys-session';

/** Web Locks; sem ela (contexto não seguro), a fila vale só dentro da aba. */
export function browserLock(): Lock {
  const locks = globalThis.navigator?.locks;
  if (locks) {
    return <T>(work: () => Promise<T>) => locks.request(LOCK_NAME, work) as Promise<T>;
  }

  return queueLock();
}

export function queueLock(): Lock {
  let tail: Promise<unknown> = Promise.resolve();
  return <T>(work: () => Promise<T>) => {
    const result = tail.then(work, work);
    tail = result.catch(() => undefined);
    return result;
  };
}

interface Options {
  fetch?: typeof fetch;
  lock?: Lock;
}

interface TokenResponse {
  accessToken: string;
}

export class Session {
  /** Chamado quando a sessão acaba sem o usuário pedir. */
  onEnded: () => void = () => {};

  private token: string | null = null;
  private renewing: Promise<boolean> | null = null;
  private readonly fetch: typeof fetch;
  private readonly lock: Lock;

  constructor(options: Options = {}) {
    this.fetch = options.fetch ?? ((input, init) => fetch(input, init));
    this.lock = options.lock ?? browserLock();
  }

  get signedIn(): boolean {
    return this.token !== null;
  }

  /** Rota pública, sem token. */
  anonymous<T>(method: string, path: string, body?: unknown): Promise<T> {
    return this.send<T>(method, path, body, null);
  }

  /** Rota protegida: com o token vencido, renova uma vez e repete. */
  async request<T>(method: string, path: string, body?: unknown): Promise<T> {
    const used = this.token;
    try {
      return await this.send<T>(method, path, body, used);
    } catch (error) {
      if (!(error instanceof ApiError) || error.status !== 401) {
        throw error;
      }

      if (!(await this.renew(used))) {
        this.onEnded();
        throw error;
      }

      return this.send<T>(method, path, body, this.token);
    }
  }

  /** Retoma a sessão do cookie. Falso se não há sessão válida. */
  restore(): Promise<boolean> {
    return this.renew(this.token);
  }

  login(userName: string, password: string): Promise<void> {
    return this.lock(async () => {
      const response = await this.send<TokenResponse>('POST', '/auth/login', { userName, password }, null);
      this.token = response.accessToken;
    });
  }

  logout(): Promise<void> {
    return this.lock(async () => {
      await this.send('POST', '/auth/logout', undefined, null);
      this.token = null;
    });
  }

  /** A troca encerra todas as sessões, inclusive esta. */
  changePassword(userName: string, currentPassword: string, newPassword: string): Promise<void> {
    return this.lock(async () => {
      await this.send('POST', '/auth/password', { userName, currentPassword, newPassword }, null);
      this.token = null;
    });
  }

  /** Várias requisições recusadas juntas dividem a mesma renovação. */
  private renew(stale: string | null): Promise<boolean> {
    this.renewing ??= this.lock(async () => {
      // Outra requisição desta aba já renovou enquanto esta esperava.
      if (this.token !== stale) {
        return this.token !== null;
      }

      try {
        const response = await this.send<TokenResponse>('POST', '/auth/refresh', undefined, null);
        // Se o cookie passou a ser de outro usuário (entrada em outra aba), não seguimos como ele.
        const changedUser = stale !== null && subject(stale) !== subject(response.accessToken);
        this.token = changedUser ? null : response.accessToken;
        return !changedUser;
      } catch (error) {
        if (error instanceof ApiError && error.status === 401) {
          this.token = null;
          return false;
        }

        throw error;
      }
    }).finally(() => {
      this.renewing = null;
    });
    return this.renewing;
  }

  private async send<T>(method: string, path: string, body: unknown, token: string | null): Promise<T> {
    const headers: Record<string, string> = {};
    if (method !== 'GET') {
      headers['X-SudoSys-Csrf'] = '1';
    }

    // Arquivo vai como está; o resto, como JSON.
    const file = body instanceof Blob;
    if (body !== undefined) {
      headers['Content-Type'] = file ? body.type : 'application/json';
    }

    if (token !== null) {
      headers['Authorization'] = `Bearer ${token}`;
    }

    let response: Response;
    try {
      response = await this.fetch(path, {
        method,
        headers,
        body: body === undefined ? undefined : file ? body : JSON.stringify(body),
        credentials: 'same-origin',
      });
    } catch {
      throw new ApiError(0, 'network');
    }

    if (!response.ok) {
      const problem = (await response.json().catch(() => null)) as { code?: string; detail?: string } | null;
      throw new ApiError(response.status, problem?.code ?? `http.${response.status}`, problem?.detail);
    }

    const text = await response.text();
    return (text ? JSON.parse(text) : undefined) as T;
  }
}

/** `sub` do JWT, só para comparar usuários; quem valida o token é a API. */
function subject(token: string): string {
  try {
    const payload = token.split('.')[1] ?? '';
    const json = atob(payload.replace(/-/g, '+').replace(/_/g, '/'));
    return String((JSON.parse(json) as { sub?: unknown }).sub ?? token);
  } catch {
    return token;
  }
}
