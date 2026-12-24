import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it } from 'vitest';
import type { RunPayslips } from '../api/types';
import { PayrollSummary } from './PayrollPrint';

const totals = { earnings: 3000, deductions: 300, inss: 300, irrf: 0, net: 2700, fgts: 240 };
const employment = (id: string, name: string) => ({
  id,
  name,
  cpf: '12345678909',
  jobTitle: 'Auxiliar',
  admissionDate: '2025-03-10',
});
const stored = {
  calculationId: 'c1',
  calculatedAt: '2026-12-24T10:00:00Z',
  paymentMonth: '12/2026',
  salary: 3000,
  monthSalaryInformed: false,
  dependents: 0,
  admissionDate: '2025-03-10',
  totals,
  bases: { inss: 3000, irrf: 2700, fgts: 3000 },
  fgtsRate: 0.08,
  lines: [],
  memory: [],
  tables: [],
};
const run: RunPayslips = {
  runId: 'r1',
  competence: '12/2026',
  paymentMonth: '12/2026',
  warnings: [],
  company: { legalName: 'Empresa Fictícia', cnpj: '12ABC34501DE35' },
  totals,
  items: [
    { employment: employment('e1', 'Pessoa Atual'), situation: 'current', offPayroll: false, checked: false, warnings: [], impediments: [], payslip: stored },
    {
      employment: employment('e2', 'Pessoa Velha'),
      situation: 'outdated',
      offPayroll: false,
      checked: false,
      warnings: [],
      impediments: [],
      payslip: { ...stored, salary: 9999, totals: { ...totals, net: 8888 } },
    },
  ],
};

describe('resumo da folha', () => {
  const text = renderToStaticMarkup(<PayrollSummary run={run} />).replace(/<[^>]+>/g, '|');

  it('mostra cada empregado e os totais mandados pela API', () => {
    for (const expected of ['Empresa Fictícia', '12/2026', 'Pessoa Atual', '3.000,00', '2.700,00', 'Totais (1 empregado)', 'Não conferido']) {
      expect(text).toContain(expected);
    }
  });

  it('não mostra valores de linha desatualizada e avisa que o resumo é parcial', () => {
    expect(text).toContain('Pessoa Velha');
    expect(text).not.toContain('8.888,00');
    expect(text).not.toContain('9.999,00');
    expect(text).toContain('Resumo parcial: 1 linha está sem valores.');
    expect(text).toContain('arredondamento');
  });
});
