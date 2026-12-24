import { describe, expect, it } from 'vitest';
import type { ComparisonLine } from '../api/types';
import { filterComparison, parsePercent, signedMoney, signedPercent, staleCounts } from './comparison';

const side = { state: 'current' as const, salary: 1000, monthSalaryInformed: false, dependents: 0, net: 900 };

function line(id: string, changed: boolean | null, percent: number | null): ComparisonLine {
  return {
    employment: { id, name: id, cpf: '12345678909' },
    membership: 'stayed',
    changed,
    current: side,
    previous: side,
    salaryDifference: null,
    netDifference: percent === null ? null : { amount: percent * 9, percent },
    dependentsChanged: false,
    entries: [],
  };
}

const lines = [line('igual', false, 0), line('caiu', true, -12.5), line('subiu', true, 3), line('semValor', null, null)];
const ids = (filter: { changedOnly: boolean; minPercent: number | null }) =>
  filterComparison(lines, filter).shown.map((item) => item.employment.id);

describe('filtros da comparação', () => {
  it('sem filtro mostra todos', () => {
    expect(ids({ changedOnly: false, minPercent: null })).toEqual(['igual', 'caiu', 'subiu', 'semValor']);
  });

  it('"mudou" não esconde quem não dá para comparar', () => {
    expect(ids({ changedOnly: true, minPercent: null })).toEqual(['caiu', 'subiu', 'semValor']);
  });

  it('percentual vale para cima e para baixo e conta quem não tem percentual', () => {
    const result = filterComparison(lines, { changedOnly: false, minPercent: 3 });
    expect(result.shown.map((item) => item.employment.id)).toEqual(['caiu', 'subiu']);
    expect(result.withoutPercent).toBe(1);
  });

  it('lê o percentual digitado; vazio é sem limite', () => {
    expect(parsePercent('')).toBeNull();
    expect(parsePercent(' 5 ')).toBe(5);
    expect(parsePercent('7,5%')).toBe(7.5);
    for (const invalid of ['-1', '5.5', 'dez', '1,234']) {
      expect(parsePercent(invalid)).toBeUndefined();
    }
  });

  it('diferenças levam o sinal', () => {
    expect([signedMoney(1234.5), signedMoney(-3), signedMoney(0)]).toEqual(['+1.234,50', '-3,00', '0,00']);
    expect([signedPercent(10), signedPercent(-0.5), signedPercent(0)]).toEqual(['+10,00%', '-0,50%', '0,00%']);
  });

  it('conta os resultados desatualizados e não calculados de cada lado', () => {
    const stale = [{ ...line('a', null, null), previous: { ...side, state: 'outdated' as const } }, line('b', false, 0)];
    expect(staleCounts(stale)).toEqual({
      current: { outdated: 0, notCalculated: 0, blocked: 0 },
      previous: { outdated: 1, notCalculated: 0, blocked: 0 },
    });
  });
});
