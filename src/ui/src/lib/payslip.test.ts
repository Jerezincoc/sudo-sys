import { describe, expect, it } from 'vitest';
import { formatExact, formatRate, isMonth, parseDependents } from './payslip';

describe('entrada do holerite', () => {
  it.each(['01/2026', '12/2025'])('aceita o mês %s', (month) => {
    expect(isMonth(month)).toBe(true);
  });

  it.each(['', '1/2026', '13/2026', '00/2026', '2026-01', '01/26', '01/0000'])('recusa o mês %j', (month) => {
    expect(isMonth(month)).toBe(false);
  });

  it.each([
    ['0', 0],
    [' 2 ', 2],
    ['99', 99],
  ])('lê %j dependentes', (text, expected) => {
    expect(parseDependents(text)).toBe(expected);
  });

  it.each(['', '-1', '100', '1,5', 'dois', '1e1'])('recusa %j dependentes', (text) => {
    expect(parseDependents(text)).toBeNull();
  });
});

describe('memória de cálculo', () => {
  it('mostra as casas que o passo tem, sem arredondar para centavos', () => {
    expect(formatExact(121.575)).toBe('121,575');
    expect(formatExact(385.10475)).toBe('385,10475');
    expect(formatExact(1621)).toBe('1.621,00');
  });

  it('mostra a alíquota em percentual', () => {
    expect(formatRate(0.075)).toBe('7,5%');
    expect(formatRate(0.14)).toBe('14%');
    expect(formatRate(0)).toBe('0%');
  });
});
