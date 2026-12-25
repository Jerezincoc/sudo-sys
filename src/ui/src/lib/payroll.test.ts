import { describe, expect, it, vi } from 'vitest';
import type { SheetLine, SheetPage } from '../api/types';
import { calculationKeys, canCheck, emptyEntry, loadAllLines, markChecked, matchesFilter, movementBody, movementForm } from './payroll';

const movement = {
  version: '7', dependents: 1, monthSalary: null, monthSalaryReason: null, offPayroll: false, offPayrollReason: null,
  entries: [{ description: 'Hora extra', type: 'earning' as const, amount: 1234.5, inss: true, irrf: true, fgts: false }],
};

function line(over: Partial<SheetLine> = {}): SheetLine {
  return {
    employment: { id: 'e1', name: 'Ana', cpf: '1', jobTitle: 'x', admissionDate: '2025-01-01', baseSalary: 1 },
    movement, warnings: [], impediments: [], situation: 'current', calculationId: 'c1', checked: false,
    totals: null, ...over,
  };
}

describe('movimento', () => {
  it('vai e volta sem perder centavos nem incidências', () => {
    const result = movementBody(movementForm(movement), movement.version);
    expect(result).toEqual({ body: movement });
  });

  it('não presume dependentes que ninguém informou', () => {
    const form = movementForm(movement, [{ code: 'payroll.movement.dependents_not_informed' }]);
    expect(form.dependents).toBe('');
    expect(movementBody(form, null)).toEqual({ error: { code: 'dependents' } });
  });

  it('não presume tipo nem incidências de um lançamento novo', () => {
    const entry = { ...emptyEntry(), description: 'Bônus', amount: '10' };
    expect(entry).toMatchObject({ type: '', inss: '', irrf: '', fgts: '' });
    const form = { ...movementForm(movement), entries: [entry] };
    expect(movementBody(form, '7')).toEqual({ error: { code: 'entryType', entry: 1 } });
    const typed = { ...form, entries: [{ ...entry, type: 'earning' as const, inss: 'yes' as const, irrf: 'no' as const }] };
    expect(movementBody(typed, '7')).toEqual({ error: { code: 'entryIncidences', entry: 1 } });
  });

  it('recusa valor ambíguo, dependentes fora da faixa e justificativas ausentes', () => {
    const form = movementForm(movement);
    const error = (over: object) => movementBody({ ...form, ...over }, null);
    expect(error({ dependents: '100' })).toEqual({ error: { code: 'dependents' } });
    expect(error({ monthSalary: '10.5' })).toEqual({ error: { code: 'monthSalary' } });
    expect(error({ monthSalary: '10,50' })).toEqual({ error: { code: 'monthSalaryReason' } });
    expect(error({ offPayroll: true })).toEqual({ error: { code: 'offPayrollReason' } });
    expect(error({ entries: [{ ...form.entries[0]!, amount: '0' }] })).toEqual({ error: { code: 'entryAmount', entry: 1 } });
    expect(error({ entries: [{ ...form.entries[0]!, description: '  ' }] })).toEqual({ error: { code: 'entryDescription', entry: 1 } });
  });

  it('só manda justificativa e motivo quando valem', () => {
    const form = { ...movementForm(movement), monthSalaryReason: 'sobrou', offPayrollReason: 'sobrou' };
    expect(movementBody(form, null)).toMatchObject({ body: { monthSalaryReason: null, offPayrollReason: null, version: null } });
  });
});

describe('linhas', () => {
  it('só confere o resultado atual', () => {
    expect(canCheck(line())).toBe(true);
    expect(canCheck(line({ situation: 'outdated' }))).toBe(false);
    expect(canCheck(line({ situation: 'blocked' }))).toBe(false);
    expect(canCheck(line({ situation: 'not_calculated', calculationId: null }))).toBe(false);
  });

  it('filtra', () => {
    expect(matchesFilter(line(), 'toCheck')).toBe(true);
    expect(matchesFilter(line({ checked: true }), 'toCheck')).toBe(false);
    expect(matchesFilter(line({ movement: { ...movement, offPayroll: true } }), 'toCheck')).toBe(false);
    expect(matchesFilter(line({ situation: 'blocked' }), 'blocked')).toBe(true);
    expect(matchesFilter(line({ situation: 'outdated' }), 'outdated')).toBe(true);
    expect(matchesFilter(line(), 'warnings')).toBe(false);
    expect(matchesFilter(line({ warnings: [{ code: 'x' }] }), 'warnings')).toBe(true);
  });

  it('marca a conferência na própria tela, com o contador', () => {
    const page = { items: [line()], counts: { checked: 0 } } as unknown as SheetPage;
    const marked = markChecked(page, 'e1', true);
    expect(marked.items[0]!.checked).toBe(true);
    expect(marked.counts.checked).toBe(1);
    expect(markChecked(marked, 'e1', true).counts.checked).toBe(1);
    expect(markChecked(marked, 'e1', false).counts.checked).toBe(0);
  });

  it('para filtrar, junta todas as páginas da API', async () => {
    const load = vi.fn(async (page: number) => ({ items: [line()], total: 401, page }) as unknown as SheetPage);
    const all = await loadAllLines(load);
    expect(load.mock.calls.map(([page]) => page)).toEqual([1, 2, 3]);
    expect(all.items).toHaveLength(3);
  });
});

describe('chave de idempotência', () => {
  it('repete a chave do mesmo pedido até ele ser concluído', () => {
    let next = 0;
    const keys = calculationKeys(() => `k${++next}`);
    expect(keys.for(['a'])).toBe('k1');
    expect(keys.for(['a'])).toBe('k1');
    expect(keys.for(null)).toBe('k2');
    keys.done();
    expect(keys.for(null)).toBe('k3');
  });
});
