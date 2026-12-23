import { useState, type FormEvent } from 'react';
import { errorMessage } from '../lib/errors';

/** Envio de formulário: impede o duplo envio e transforma a falha em mensagem. */
export function useSubmit(action: () => Promise<void>, onError?: (error: unknown) => boolean) {
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  async function submit(event: FormEvent) {
    event.preventDefault();
    if (busy) {
      return;
    }

    setBusy(true);
    setError(null);
    try {
      await action();
    } catch (failure) {
      if (!onError?.(failure)) {
        setError(errorMessage(failure));
      }
    } finally {
      setBusy(false);
    }
  }

  return { busy, error, setError, submit };
}
