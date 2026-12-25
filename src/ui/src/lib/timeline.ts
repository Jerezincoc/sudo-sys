import type { Employee, Leave, SalaryHistory } from '../api/types';

export type TimelineEvent =
  | { kind: 'admission'; date: string; salary: number; jobTitle: string }
  | { kind: 'salary'; date: string; month: string; salary: number; jobTitle: string; reason: string | null }
  | { kind: 'leave'; date: string; leave: Leave }
  | { kind: 'termination'; date: string; reason: string };

/** "MM/AAAA" → "AAAA-MM-01", para ordenar junto das datas. */
const firstDay = (month: string): string => `${month.slice(3)}-${month.slice(0, 2)}-01`;

/** A história do vínculo, do mais recente ao mais antigo. */
export function timeline(employee: Employee, history: SalaryHistory, leaves: Leave[]): TimelineEvent[] {
  // O registro mais antigo é o da contratação.
  const records = [...history.items].sort((a, b) => firstDay(a.effectiveFrom).localeCompare(firstDay(b.effectiveFrom)));
  const [first, ...changes] = records;
  const events: TimelineEvent[] = [
    ...(first
      ? [{ kind: 'admission' as const, date: employee.admissionDate, salary: first.baseSalary, jobTitle: first.jobTitle }]
      : []),
    ...changes.map((record) => ({
      kind: 'salary' as const,
      date: firstDay(record.effectiveFrom),
      month: record.effectiveFrom,
      salary: record.baseSalary,
      jobTitle: record.jobTitle,
      reason: record.reason,
    })),
    ...leaves.map((leave) => ({ kind: 'leave' as const, date: leave.startDate, leave })),
  ];
  if (employee.terminationDate) {
    events.push({ kind: 'termination', date: employee.terminationDate, reason: employee.terminationReason ?? '' });
  }

  return events.sort((a, b) => b.date.localeCompare(a.date));
}

const iso = (date: Date): string => date.toISOString().slice(0, 10);

/**
 * O primeiro período aquisitivo, contado em anos da admissão, que ainda não tem 30 dias lançados. É só uma
 * sugestão para o formulário: afastamentos longos podem mudar o período, e quem lança pode corrigir.
 */
export function suggestAcquisition(admissionDate: string, leaves: Leave[]): { start: string; end: string } {
  const [year, month, day] = admissionDate.split('-').map(Number) as [number, number, number];
  for (let index = 0; ; index++) {
    const start = iso(new Date(Date.UTC(year + index, month - 1, day)));
    const end = iso(new Date(Date.UTC(year + index + 1, month - 1, day - 1)));
    const used = leaves
      .filter((leave) => !leave.cancellationReason && leave.acquisitionStart === start)
      .reduce((total, leave) => total + (leave.days ?? 0) + leave.soldDays, 0);
    if (used < 30) {
      return { start, end };
    }
  }
}
