import { describe, expect, it } from 'vitest';
import { ApiError } from '../api/client';
import { errorMessage } from './errors';

describe('mensagens de erro', () => {
  it('traduz o code', () => {
    expect(errorMessage(new ApiError(409, 'company.cnpj_in_use'))).toBe('Já existe uma empresa com este CNPJ.');
  });

  it('mostra o code desconhecido', () => {
    expect(errorMessage(new ApiError(418, 'x.y'))).toContain('(x.y)');
  });
});
