import { describe, expect, it } from 'vitest';
import { latestOnly } from './latest';

function deferred() {
  let resolve!: (value: string) => void;
  let reject!: (error: Error) => void;
  const promise = new Promise<string>((ok, fail) => {
    resolve = ok;
    reject = fail;
  });
  return { promise, resolve, reject };
}

describe('só a resposta atual vale', () => {
  it('entrega o resultado e a falha do pedido atual', async () => {
    const latest = latestOnly();
    await expect(latest.run(async () => 'ok')).resolves.toEqual({ value: 'ok' });
    await expect(latest.run(async () => Promise.reject(new Error('falhou')))).rejects.toThrow('falhou');
  });

  it('descarta o resultado que ficou velho em voo', async () => {
    const latest = latestOnly();
    const request = deferred();
    const running = latest.run(() => request.promise);
    latest.invalidate();
    request.resolve('velho');
    await expect(running).resolves.toBeNull();
  });

  it('ignora também a falha que ficou velha', async () => {
    const latest = latestOnly();
    const request = deferred();
    const running = latest.run(() => request.promise);
    latest.invalidate();
    request.reject(new Error('velha'));
    await expect(running).resolves.toBeNull();
  });
});
