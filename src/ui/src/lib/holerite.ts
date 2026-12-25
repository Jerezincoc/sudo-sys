/** O que o holerite mostra. Só arruma o que a API mandou: nada é calculado aqui. */
import type { PayslipPreview, RunPayslip, RunPayslipItem, RunPayslips, Tax } from '../api/types';
import { t } from '../i18n/pt-BR';
import { formatMoney } from './format';

const p = t.payslip;
const h = t.holerite;

export interface PayslipView {
  /** Primeira palavra do cabeçalho repetido em cada página. */
  mark: string;
  title: string;
  company: { legalName: string; cnpj: string };
  employee: { name: string; cpf: string; jobTitle: string; admissionDate: string };
  competence: string;
  paymentMonth: string;
  dependents: number;
  details: [string, string][];
  lines: { label: string; type: 'earning' | 'deduction'; amount: number }[];
  totals: { earnings: number; deductions: number; net: number };
  fgts: { base: number; rate: number; amount: number };
  warnings: string[];
  memory: PayslipPreview['memory'] | null;
  tables: { tax: Tax; effectiveFrom: string; source: string; officiallyVerified: boolean }[];
  /** Por que este holerite não pode ser impresso. */
  blocked?: string;
}

export function previewView(payslip: PayslipPreview): PayslipView {
  return {
    ...payslip,
    mark: p.simulation,
    title: p.document,
    details: [],
    lines: payslip.lines.map((line) => ({ label: p.lines[line.code], type: line.type, amount: line.amount })),
    warnings: payslip.warnings.map(
      (warning) =>
        p.warnings[warning.code]?.(warning.tax ? p.taxes[warning.tax] : '', warning.tableEffectiveFrom ?? '') ??
        warning.code,
    ),
  };
}

const notice = ({ code }: { code: string }) => t.payroll.notices[code] ?? t.errors.codes[code] ?? code;

export function runPayslipView(run: RunPayslips, item: RunPayslipItem, stored: RunPayslip): PayslipView {
  const { totals } = stored;
  return {
    mark: item.checked ? h.mark : h.markUnchecked,
    title: h.document,
    company: run.company,
    employee: { ...item.employment, admissionDate: stored.admissionDate },
    competence: run.competence,
    paymentMonth: stored.paymentMonth,
    dependents: stored.dependents,
    details: [
      [h.salaryUsed, `R$ ${formatMoney(stored.salary)}`],
      [h.inssBase, `R$ ${formatMoney(stored.bases.inss)}`],
      [h.irrfBase, `R$ ${formatMoney(stored.bases.irrf)}`],
      [h.check, item.checked ? h.checked : h.unchecked],
      [h.calculatedAt, new Date(stored.calculatedAt).toLocaleDateString('pt-BR')],
    ],
    lines: stored.lines.map((line) => ({
      label:
        line.kind === 'salary'
          ? stored.monthSalaryInformed
            ? h.monthSalary
            : p.lines.salary
          : (line.description ?? p.lines[line.kind as 'inss' | 'irrf']),
      type: line.kind === 'salary' || line.kind === 'earning' ? 'earning' : 'deduction',
      amount: line.amount,
    })),
    totals: { earnings: totals.earnings, deductions: totals.deductions, net: totals.net },
    fgts: { base: stored.bases.fgts, rate: stored.fgtsRate, amount: totals.fgts },
    warnings: [...(item.checked ? [] : [h.notChecked]), h.notValidated, ...[...run.warnings, ...item.warnings].map(notice)],
    memory: stored.memory,
    tables: stored.tables,
    ...(!isPrintable(item) && { blocked: h.reasons.outdated }),
  };
}

export const isPrintable = (item: RunPayslipItem): boolean => item.situation === 'current' && item.payslip !== null;

/** Quem não sai na impressão; `expected` é quem não tem holerite de propósito (fora da folha ou rescisão). */
export function unprinted(items: RunPayslipItem[]) {
  return items
    .filter((item) => !isPrintable(item))
    .map((item) => ({
      id: item.employment.id,
      name: item.employment.name,
      expected: item.offPayroll || item.situation === 'termination',
      reason: item.situation === 'termination'
        ? h.reasons.termination
        : item.offPayroll
        ? h.reasons.offPayroll
        : item.situation === 'outdated'
          ? h.reasons.outdated
          : item.situation === 'blocked'
            ? [h.reasons.blocked, ...item.impediments.map(notice)].join(' ')
            : h.reasons.notCalculated,
    }));
}
