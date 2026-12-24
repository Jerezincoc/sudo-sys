import { describe, expect, it, vi } from 'vitest';
import { ApiError, Session, queueLock, type Lock } from './client';

const jwt = (sub: string, n: number) => `x.${btoa(JSON.stringify({ sub, n }))}.y`;

const json = (status: number, body?: unknown) =>
  new Response(body === undefined ? null : JSON.stringify(body), { status });

/** API falsa que, como a real, derruba tudo se o mesmo refresh token for usado duas vezes. */
function fakeApi() {
  const state = { cookie: 0, access: '', user: 'ana', reuse: false, refreshes: 0, calls: [] as RequestInit[] };
  const issue = () => {
    state.cookie += 1;
    state.access = jwt(state.user, state.cookie);
    return json(200, { accessToken: state.access });
  };
  const fetch = async (input: RequestInfo | URL, init: RequestInit = {}) => {
    const path = String(input);
    state.calls.push(init);
    if (path === '/auth/login') return issue();
    if (path === '/auth/refresh') {
      const sent = state.cookie; // o cookie vai junto na saída do pedido
      await new Promise((resolve) => setTimeout(resolve, 5));
      state.refreshes += 1;
      if (sent !== state.cookie) state.reuse = true;
      return state.reuse || state.cookie === 0
        ? json(401, { code: 'auth.invalid_refresh_token' })
        : issue();
    }
    const headers = init.headers as Record<string, string>;
    return headers['Authorization'] === `Bearer ${state.access}` ? json(200, { ok: true }) : json(401);
  };
  return { state, fetch: fetch as typeof globalThis.fetch };
}

const sessionOf = (api: ReturnType<typeof fakeApi>, lock: Lock = queueLock()) =>
  new Session({ fetch: api.fetch, lock });

describe('sessão', () => {
  it('manda CSRF só no que muda e o token só em rota protegida', async () => {
    const api = fakeApi();
    const session = sessionOf(api);
    await session.login('ana', 'senha');
    await session.request('GET', '/me');

    const [login, me] = api.state.calls.map((call) => call.headers as Record<string, string>);
    expect(login!['X-SudoSys-Csrf']).toBe('1');
    expect(login!['Authorization']).toBeUndefined();
    expect(me!['X-SudoSys-Csrf']).toBeUndefined();
    expect(me!['Authorization']).toBe(`Bearer ${api.state.access}`);
  });

  it('manda um arquivo como está, com o tipo dele', async () => {
    const api = fakeApi();
    const session = sessionOf(api);
    await session.login('ana', 'senha');
    const file = new Blob(['nome;cpf'], { type: 'text/csv' });

    await session.request('POST', '/companies/1/employee-imports', file);

    const sent = api.state.calls.at(-1)!;
    expect(sent.body).toBe(file);
    expect((sent.headers as Record<string, string>)['Content-Type']).toBe('text/csv');
  });

  it('renova uma única vez para várias requisições recusadas juntas', async () => {
    const api = fakeApi();
    const session = sessionOf(api);
    await session.login('ana', 'senha');
    api.state.access = 'vencido';

    await Promise.all([1, 2, 3].map(() => session.request('GET', '/companies')));

    expect(api.state.refreshes).toBe(1);
    expect(api.state.reuse).toBe(false);
  });

  it('duas abas com o mesmo lock não reusam o refresh token', async () => {
    const api = fakeApi();
    const shared = queueLock();
    const first = sessionOf(api, shared);
    const second = sessionOf(api, shared);
    await first.login('ana', 'senha');

    expect(await Promise.all([first.restore(), second.restore()])).toEqual([true, true]);
    expect(api.state.reuse).toBe(false);
  });

  it('sem o lock compartilhado o reuso acontece (é o que o lock evita)', async () => {
    const api = fakeApi();
    const first = sessionOf(api);
    const second = sessionOf(api);
    await first.login('ana', 'senha');

    await Promise.all([first.restore(), second.restore()]);

    expect(api.state.reuse).toBe(true);
  });

  it('avisa o fim da sessão quando o refresh é recusado', async () => {
    const api = fakeApi();
    const session = sessionOf(api);
    const ended = vi.fn();
    session.onEnded = ended;
    await session.login('ana', 'senha');
    api.state.access = 'revogado';
    api.state.cookie = 0;

    await expect(session.request('GET', '/me')).rejects.toMatchObject({ status: 401 });
    expect(ended).toHaveBeenCalledOnce();
    expect(session.signedIn).toBe(false);
  });

  it('não continua como outro usuário que entrou em outra aba', async () => {
    const api = fakeApi();
    const session = sessionOf(api);
    await session.login('ana', 'senha');
    api.state.user = 'bia';
    api.state.access = 'revogado';

    await expect(session.request('POST', '/companies', {})).rejects.toBeInstanceOf(ApiError);
    expect(session.signedIn).toBe(false);
  });

  it('traduz problem+json e falha de rede em código', async () => {
    const refused = new Session({ fetch: async () => json(409, { code: 'company.cnpj_in_use' }), lock: queueLock() });
    await expect(refused.anonymous('POST', '/x')).rejects.toMatchObject({ code: 'company.cnpj_in_use' });

    const offline = new Session({
      fetch: async () => {
        throw new TypeError('offline');
      },
      lock: queueLock(),
    });
    await expect(offline.anonymous('GET', '/x')).rejects.toMatchObject({ code: 'network' });
  });
});
