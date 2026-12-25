import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it } from 'vitest';
import type { Session } from '../api/client';
import type { SheetLine } from '../api/types';
import { t } from '../i18n/pt-BR';
import { MovementWindow } from './MovementWindow';

const line = (impediments: string[], warnings: string[] = []): SheetLine =>
  ({
    employment: { id: 'e1', name: 'Pessoa', cpf: '12345678909', baseSalary: 3000 },
    movement: { version: '1', dependents: 0, monthSalary: null, monthSalaryReason: null, offPayroll: false, offPayrollReason: null, entries: [] },
    impediments: impediments.map((code) => ({ code })),
    warnings: warnings.map((code) => ({ code })),
  }) as unknown as SheetLine;

const render = (sheetLine: SheetLine) =>
  renderToStaticMarkup(
    <MovementWindow session={{} as Session} runId="r" competence="01/2026" line={sheetLine} calculate={null}
      onSaved={() => {}} onDone={() => {}} onStale={() => {}} onClose={() => {}} />,
  );

describe('movimento de vínculo desligado', () => {
  it('mostra o motivo e não deixa gravar', () => {
    for (const html of [render(line(['payroll.employment_terminated'])), render(line([], ['payroll.employment_terminated']))]) {
      expect(html).toContain(t.payroll.notices['payroll.employment_terminated']);
      expect(html).toMatch(/type="submit"[^>]*disabled=""/);
    }
    expect(render(line([]))).not.toMatch(/type="submit"[^>]*disabled=""/);
  });
});
