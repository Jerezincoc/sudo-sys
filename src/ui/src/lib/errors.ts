import { ApiError } from '../api/client';
import { t } from '../i18n/pt-BR';

export function errorMessage(error: unknown): string {
  const code = error instanceof ApiError ? error.code : 'unexpected';
  return t.errors.codes[code] ?? t.errors.unknown(code);
}
