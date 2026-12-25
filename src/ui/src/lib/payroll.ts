/** Regras da tela da folha. A API valida tudo de novo e é quem calcula. */
import type { Movement, MovementEntry, SheetLine, SheetPage } from '../api/types';
import { formatMoney, parseMoney } from './format';
import { parseDependents } from './payslip';

export const MAX_PAGE_SIZE = 200;

/** '' é "ainda não escolhido": nada é presumido (PD-005). */
export type Answer = 'yes' | 'no' | '';

export interface EntryForm {
  description: string;
  type: MovementEntry['type'] | '';
  amount: string;
  inss: Answer;
  irrf: Answer;
  fgts: Answer;
}

export interface MovementForm {
  dependents: string;
  monthSalary: string;
  monthSalaryReason: string;
  offPayroll: boolean;
  offPayrollReason: string;
  entries: EntryForm[];
}

export type MovementError =
  | { code: 'dependents' | 'monthSalary' | 'monthSalaryReason' | 'offPayrollReason' }
  | { code: 'entryDescription' | 'entryType' | 'entryAmount' | 'entryIncidences'; entry: number };

export const emptyEntry = (): EntryForm => ({ description: '', type: '', amount: '', inss: '', irrf: '', fgts: '' });

const answer = (value: boolean): Answer => (value ? 'yes' : 'no');

/** Sem dependentes informados o campo abre vazio: gravar o 0 presumido apagaria o alerta. */
export function movementForm(movement: Movement, warnings: readonly { code: string }[] = []): MovementForm {
  const unknown = warnings.some(({ code }) => code === 'payroll.movement.dependents_not_informed');
  return {
    dependents: unknown ? '' : String(movement.dependents),
    monthSalary: movement.monthSalary === null ? '' : formatMoney(movement.monthSalary),
    monthSalaryReason: movement.monthSalaryReason ?? '',
    offPayroll: movement.offPayroll,
    offPayrollReason: movement.offPayrollReason ?? '',
    entries: movement.entries.map((entry) => ({
      description: entry.description,
      type: entry.type,
      amount: formatMoney(entry.amount),
      inss: answer(entry.inss),
      irrf: answer(entry.irrf),
      fgts: answer(entry.fgts),
    })),
  };
}

/** O corpo do PUT, ou o primeiro problema (com o número do lançamento, a partir de 1). */
export function movementBody(form: MovementForm, version: string | null): { body: Movement } | { error: MovementError } {
  const dependents = parseDependents(form.dependents);
  if (dependents === null) {
    return { error: { code: 'dependents' } };
  }

  const informed = form.monthSalary.trim() !== '';
  const monthSalary = informed ? parseMoney(form.monthSalary) : null;
  if (informed && monthSalary === null) {
    return { error: { code: 'monthSalary' } };
  }

  if (informed && !form.monthSalaryReason.trim()) {
    return { error: { code: 'monthSalaryReason' } };
  }

  if (form.offPayroll && !form.offPayrollReason.trim()) {
    return { error: { code: 'offPayrollReason' } };
  }

  const entries: MovementEntry[] = [];
  for (const [index, entry] of form.entries.entries()) {
    const fail = (code: 'entryDescription' | 'entryType' | 'entryAmount' | 'entryIncidences') => ({
      error: { code, entry: index + 1 },
    });
    const description = entry.description.trim();
    const amount = parseMoney(entry.amount);
    if (!description) return fail('entryDescription');
    if (entry.type === '') return fail('entryType');
    if (amount === null) return fail('entryAmount');
    if (!entry.inss || !entry.irrf || !entry.fgts) return fail('entryIncidences');
    entries.push({
      description,
      type: entry.type,
      amount,
      inss: entry.inss === 'yes',
      irrf: entry.irrf === 'yes',
      fgts: entry.fgts === 'yes',
    });
  }

  return {
    body: {
      version,
      dependents,
      monthSalary,
      monthSalaryReason: informed ? form.monthSalaryReason.trim() : null,
      offPayroll: form.offPayroll,
      offPayrollReason: form.offPayroll ? form.offPayrollReason.trim() : null,
      entries,
    },
  };
}

export const canCheck = (line: SheetLine): boolean => line.situation === 'current' && line.calculationId !== null;

export type Filter = 'all' | 'toCheck' | 'blocked' | 'outdated' | 'warnings';

export function matchesFilter(line: SheetLine, filter: Filter): boolean {
  switch (filter) {
    case 'all':
      return true;
    case 'toCheck':
      return !line.checked && !line.movement.offPayroll && line.situation !== 'termination';
    case 'blocked':
      return line.situation === 'blocked';
    case 'outdated':
      return line.situation === 'outdated';
    case 'warnings':
      return line.warnings.length > 0;
  }
}

/** Mostra a marca antes de a API responder; a leitura seguinte confirma ou desfaz. */
export function markChecked(page: SheetPage, employmentId: string, checked: boolean): SheetPage {
  const line = page.items.find((item) => item.employment.id === employmentId);
  if (!line || line.checked === checked) {
    return page;
  }

  return {
    ...page,
    items: page.items.map((item) => (item === line ? { ...item, checked } : item)),
    counts: { ...page.counts, checked: page.counts.checked + (checked ? 1 : -1) },
  };
}

/** Os filtros não existem na API: para não esconder ninguém, filtram a folha inteira. */
export async function loadAllLines(load: (page: number) => Promise<SheetPage>): Promise<SheetPage> {
  let last = await load(1);
  const items = [...last.items];
  for (let page = 2; (page - 1) * MAX_PAGE_SIZE < last.total; page++) {
    last = await load(page);
    items.push(...last.items);
  }

  return { ...last, items, page: 1 };
}

/**
 * Uma chave por intenção de calcular: repetir o mesmo pedido sem resposta usa a mesma, e o servidor
 * não calcula duas vezes. `done` encerra a intenção (respondido, recusado ou movimento alterado).
 */
export function calculationKeys(create: () => string = () => crypto.randomUUID()) {
  let pending: { selection: string; key: string } | null = null;
  return {
    for(employmentIds: string[] | null): string {
      const selection = JSON.stringify(employmentIds);
      if (pending?.selection !== selection) {
        pending = { selection, key: create() };
      }

      return pending.key;
    },
    done() {
      pending = null;
    },
  };
}
