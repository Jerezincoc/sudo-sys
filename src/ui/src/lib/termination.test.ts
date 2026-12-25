import { describe, expect, it } from 'vitest';
import type { RunPayslipItem, SheetLine } from '../api/types';
import { t } from '../i18n/pt-BR';
import { unprinted } from './holerite';
import { matchesFilter } from './payroll';

const mirror = { situation: 'termination', checked: false, movement: { offPayroll: false }, warnings: [], impediments: [] };

describe('linha do mês da saída (rescisão)', () => {
  it('não conta em a conferir nem em impedidas', () => {
    const line = mirror as unknown as SheetLine;

    expect([matchesFilter(line, 'all'), matchesFilter(line, 'toCheck'), matchesFilter(line, 'blocked')]).toEqual([true, false, false]);
  });

  it('fica fora do papel de propósito, sem tornar o resumo parcial', () => {
    const item = { ...mirror, employment: { id: 'e1', name: 'Pessoa' }, offPayroll: false, payslip: null } as unknown as RunPayslipItem;

    expect(unprinted([item])).toEqual([{ id: 'e1', name: 'Pessoa', expected: true, reason: t.holerite.reasons.termination }]);
  });
});
