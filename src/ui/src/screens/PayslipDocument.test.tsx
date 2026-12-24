import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it } from 'vitest';
import type { PayslipPreview } from '../api/types';
import { previewView } from '../lib/holerite';
import { PayslipDocument } from './PayslipDocument';

const payslip: PayslipPreview = {
  competence: '01/2026',
  paymentMonth: '02/2026',
  dependents: 2,
  company: { legalName: 'Empresa Fictícia', cnpj: '12ABC34501DE35' },
  employee: { name: 'Pessoa de Teste', cpf: '12345678909', jobTitle: 'Auxiliar', admissionDate: '2025-03-01' },
  lines: [
    { code: 'salary', type: 'earning', amount: 6000 },
    { code: 'inss', type: 'deduction', amount: 641.51 },
    { code: 'irrf', type: 'deduction', amount: 385.1 },
  ],
  totals: { earnings: 6000, deductions: 1026.61, net: 4973.39 },
  fgts: { base: 6000, rate: 0.08, amount: 480 },
  warnings: [],
  memory: [
    { tax: 'inss', steps: [{ kind: 'InssBand', base: 1621, rate: 0.075, value: 121.575, quantity: null }] },
    { tax: 'irrf', steps: [{ kind: 'IrrfDependents', base: 189.59, rate: null, value: 379.18, quantity: 2 }] },
    { tax: 'fgts', steps: [{ kind: 'FgtsTotal', base: 6000, rate: 0.08, value: 480, quantity: null }] },
  ],
  tables: [{ tax: 'inss', effectiveFrom: '01/2026', source: 'Portaria de teste', officiallyVerified: false }],
};

describe('demonstrativo', () => {
  const text = renderToStaticMarkup(<PayslipDocument payslip={previewView(payslip)} />).replace(/<[^>]+>/g, '|');

  it('identifica empresa, empregado e meses', () => {
    for (const expected of ['Empresa Fictícia', '12.ABC.345/01DE-35', 'Pessoa de Teste', '123.456.789-09', '01/03/2025', '01/2026', '02/2026']) {
      expect(text).toContain(expected);
    }
  });

  it('mostra proventos, descontos, líquido e FGTS', () => {
    for (const expected of ['Salário', '6.000,00', 'INSS', '641,51', 'IRRF', '385,10', '1.026,61', '4.973,39', '480,00', '8%']) {
      expect(text).toContain(expected);
    }
  });

  it('mostra a memória sem arredondar os passos e as fontes das tabelas', () => {
    for (const expected of ['121,575', '7,5%', 'Dependentes (2 × 189,59)', '379,18', 'Portaria de teste', 'Tabela não conferida no texto oficial.']) {
      expect(text).toContain(expected);
    }
  });

  it('destaca os avisos da simulação', () => {
    const html = renderToStaticMarkup(
      <PayslipDocument
        payslip={previewView({
          ...payslip,
          warnings: [
            { code: 'payroll.table_from_previous_year', tax: 'inss', tableEffectiveFrom: '01/2026' },
            { code: 'payroll.payment_before_competence', tax: null, tableEffectiveFrom: null },
          ],
        })}
      />,
    );

    expect(html).toContain('Tabela de INSS de ano anterior (vigência desde 01/2026)');
    expect(html).toContain('pode ser adiantamento');
    expect(html).toContain('class="payslip-warnings"');
  });

  it('repete a identificação no cabeçalho de cada página impressa', () => {
    const header = /<thead class="page-header">(.*?)<\/thead>/.exec(renderToStaticMarkup(<PayslipDocument payslip={previewView(payslip)} />))?.[1];

    for (const expected of ['Simulação', 'Empresa Fictícia', 'Pessoa de Teste', '123.456.789-09', '01/2026']) {
      expect(header).toContain(expected);
    }
  });
});
