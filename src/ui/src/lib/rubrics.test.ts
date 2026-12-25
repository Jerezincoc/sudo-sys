import { describe, expect, it } from 'vitest';
import { ApiError } from '../api/client';
import { parseDecimal, rubricError } from './rubrics';

describe('rubricas', () => {
  it.each([
    ['', 0],
    ['1,5', 1.5],
    ['220', 220],
  ])('lê %s', (input, expected) => {
    expect(parseDecimal(input)).toBe(expected);
  });

  it.each(['1.5', '1.000,00', '-1', 'abc', '1,1234567'])('recusa %s', (input) => {
    expect(parseDecimal(input)).toBeNull();
  });

  it('diz onde está o erro da fórmula', () => {
    const syntax = new ApiError(400, 'payroll.formula.unexpected', 'Unexpected character (position 4).');
    const cycle = new ApiError(400, 'payroll.rubric.cycle', 'From 03/2026: Circular formula: 1 -> 2 -> 1.');

    expect(rubricError(syntax)).toContain('Posição 4');
    expect(rubricError(cycle)).toContain('1 → 2 → 1');
  });
});
