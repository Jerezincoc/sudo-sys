import { describe, expect, it } from 'vitest';
import type { Employee, Leave, SalaryHistory } from '../api/types';
import { suggestAcquisition, timeline } from './timeline';

const employee: Employee = {
  id: '1',
  companyId: '2',
  personId: '3',
  name: 'Pessoa de Teste',
  cpf: '12345678909',
  admissionDate: '2024-03-10',
  baseSalary: 3200,
  jobTitle: 'Assistente',
  version: 'v1',
  terminationDate: '2026-08-14',
  terminationReason: 'Pedido de demissão',
};

const record = (effectiveFrom: string, baseSalary: number) => ({
  id: effectiveFrom,
  effectiveFrom,
  baseSalary,
  jobTitle: 'Auxiliar',
  reason: null,
  createdBy: null,
  createdAt: '2024-03-10T12:00:00Z',
});

const history: SalaryHistory = { version: 'v1', items: [record('01/2025', 3200), record('03/2024', 3000)] };

const vacation: Leave = {
  id: 'f',
  reason: '15',
  startDate: '2025-04-01',
  endDate: '2025-04-30',
  days: 30,
  acquisitionStart: '2024-03-10',
  acquisitionEnd: '2025-03-09',
  soldDays: 0,
  note: null,
  cancellationReason: null,
};

describe('histórico na empresa', () => {
  it('junta admissão, salário, férias e desligamento, do mais recente ao mais antigo', () => {
    const events = timeline(employee, history, [vacation]);

    expect(events.map((event) => [event.kind, event.date])).toEqual([
      ['termination', '2026-08-14'],
      ['leave', '2025-04-01'],
      ['salary', '2025-01-01'],
      ['admission', '2024-03-10'],
    ]);
  });

  it('sugere o primeiro período aquisitivo ainda com dias', () => {
    expect(suggestAcquisition('2024-03-10', [])).toEqual({ start: '2024-03-10', end: '2025-03-09' });
    expect(suggestAcquisition('2024-03-10', [vacation])).toEqual({ start: '2025-03-10', end: '2026-03-09' });
    expect(suggestAcquisition('2024-03-10', [{ ...vacation, cancellationReason: 'erro' }]).start).toBe('2024-03-10');
  });
});
