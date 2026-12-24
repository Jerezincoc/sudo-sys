import { describe, expect, it } from 'vitest';
import type { RunPayslipItem, RunPayslips, RunPayslip } from '../api/types';
import { isPrintable, runPayslipView, unprinted } from './holerite';

const stored: RunPayslip = {
  calculationId: 'c1',
  calculatedAt: '2026-12-24T10:00:00Z',
  paymentMonth: '01/2027',
  salary: 3000,
  monthSalaryInformed: true,
  dependents: 1,
  admissionDate: '2025-03-10',
  totals: { earnings: 3500, deductions: 400, inss: 300, irrf: 0, net: 3100, fgts: 280 },
  bases: { inss: 3500, irrf: 3200, fgts: 3500 },
  fgtsRate: 0.08,
  lines: [
    { kind: 'salary', description: null, amount: 3000, inss: true, irrf: true, fgts: true },
    { kind: 'earning', description: 'Hora extra', amount: 500, inss: true, irrf: true, fgts: true },
    { kind: 'deduction', description: 'Vale', amount: 100, inss: false, irrf: false, fgts: false },
    { kind: 'inss', description: null, amount: 300, inss: null, irrf: null, fgts: null },
    { kind: 'irrf', description: null, amount: 0, inss: null, irrf: null, fgts: null },
  ],
  memory: [],
  tables: [{ tax: 'inss', effectiveFrom: '01/2026', source: 'Teste', officiallyVerified: false }],
};

const item = (changes: Partial<RunPayslipItem> = {}): RunPayslipItem => ({
  employment: { id: 'e1', name: 'Pessoa de Teste', cpf: '12345678909', jobTitle: 'Auxiliar', admissionDate: '2025-03-10' },
  situation: 'current',
  offPayroll: false,
  checked: true,
  warnings: [],
  impediments: [],
  payslip: stored,
  ...changes,
});

const run: RunPayslips = {
  runId: 'r1',
  competence: '12/2026',
  paymentMonth: '01/2027',
  warnings: [],
  company: { legalName: 'Empresa Fictícia', cnpj: '12ABC34501DE35' },
  totals: stored.totals,
  items: [],
};

describe('holerite da folha', () => {
  it('usa só o que está gravado: salário, lançamentos avulsos e base do FGTS', () => {
    const view = runPayslipView(run, item(), stored);

    expect(view.lines).toEqual([
      { label: 'Salário (informado no movimento)', type: 'earning', amount: 3000 },
      { label: 'Hora extra', type: 'earning', amount: 500 },
      { label: 'Vale', type: 'deduction', amount: 100 },
      { label: 'INSS', type: 'deduction', amount: 300 },
      { label: 'IRRF', type: 'deduction', amount: 0 },
    ]);
    expect(view.fgts).toEqual({ base: 3500, rate: 0.08, amount: 280 });
    expect(view.totals).toEqual({ earnings: 3500, deductions: 400, net: 3100 });
    expect(view.paymentMonth).toBe('01/2027');
    expect(view.blocked).toBeUndefined();
  });

  it('diz que não está conferido e repete os alertas da linha e da folha', () => {
    const view = runPayslipView(
      { ...run, warnings: [{ code: 'payroll.payment_before_competence' }] },
      item({ checked: false, warnings: [{ code: 'payroll.duplicate_cpf' }] }),
      stored,
    );

    expect(view.warnings.join(' ')).toContain('não conferido');
    expect(view.warnings.join(' ')).toContain('arredondamento');
    expect(view.warnings.join(' ')).toContain('CPF');
    expect(view.warnings.join(' ')).toContain('adiantamento');
  });

  it('não deixa imprimir o desatualizado', () => {
    const view = runPayslipView(run, item({ situation: 'outdated' }), stored);

    expect(view.blocked).toContain('Desatualizado');
    expect(isPrintable(item({ situation: 'outdated' }))).toBe(false);
    expect(isPrintable(item())).toBe(true);
  });

  it('lista o que fica fora da impressão, com o motivo', () => {
    const list = unprinted([
      item(),
      item({ situation: 'outdated' }),
      item({ situation: 'blocked', payslip: null, impediments: [{ code: 'payroll.movement.month_salary_required' }] }),
      item({ situation: 'not_calculated', payslip: null, offPayroll: true }),
    ]);

    expect(list.map((entry) => entry.expected)).toEqual([false, false, true]);
    expect(list[0]!.reason).toContain('Desatualizado');
    expect(list[1]!.reason).toContain('salário do mês');
    expect(list[2]!.reason).toContain('Fora da folha');
  });
});
