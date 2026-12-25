import { useState } from 'react';
import { ApiError, type Session } from '../api/client';
import type { CalculationSummary, SheetLine } from '../api/types';
import { ErrorText, Field } from '../components/Field';
import { IconButton } from '../components/IconButton';
import { useSubmit } from '../components/useSubmit';
import { Window } from '../components/Window';
import { t } from '../i18n/pt-BR';
import { errorMessage } from '../lib/errors';
import { formatMoney } from '../lib/format';
import { emptyEntry, movementBody, movementForm, type EntryForm, type MovementForm } from '../lib/payroll';

const p = t.payroll;

export function MovementWindow({
  session,
  runId,
  competence,
  line,
  calculate,
  onSaved,
  onDone,
  onStale,
  onClose,
}: {
  session: Session;
  runId: string;
  competence: string;
  line: SheetLine;
  /** Nulo sem a permissão de calcular. */
  calculate: ((employmentId: string) => Promise<CalculationSummary>) | null;
  /** O movimento foi gravado. */
  onSaved: () => void;
  /** Gravado e, se for o caso, calculado: a janela pode fechar. */
  onDone: (summary: CalculationSummary | null) => void;
  onStale: () => void;
  onClose: () => void;
}) {
  const [saved, setSaved] = useState(() => ({ form: movementForm(line.movement, line.warnings), version: line.movement.version }));
  const [form, setForm] = useState<MovementForm>(saved.form);
  // O desligado só continua na folha pelo que já tinha gravado; o servidor recusa qualquer gravação.
  const terminated = [...line.impediments, ...line.warnings].some(({ code }) => code === 'payroll.employment_terminated');
  const dirty = JSON.stringify(form) !== JSON.stringify(saved.form);
  const set = (change: Partial<MovementForm>) => setForm((current) => ({ ...current, ...change }));
  const setEntry = (index: number, change: Partial<EntryForm>) =>
    setForm((current) => ({
      ...current,
      entries: current.entries.map((entry, at) => (at === index ? { ...entry, ...change } : entry)),
    }));

  const { busy, error, setError, submit } = useSubmit(
    async () => {
      const result = movementBody(form, saved.version);
      if ('error' in result) {
        const problem = result.error;
        setError('entry' in problem ? p.formErrors[problem.code](problem.entry) : p.formErrors[problem.code]);
        return;
      }

      const written = await session.request<SheetLine>('PUT', `/payroll/runs/${runId}/movements/${line.employment.id}`, result.body);
      setSaved({ form, version: written.movement.version });
      onSaved();
      if (!calculate) {
        onDone(null);
        return;
      }

      try {
        onDone(await calculate(line.employment.id));
      } catch (failure) {
        setError(p.savedButNotCalculated(errorMessage(failure)));
      }
    },
    (failure) => {
      if (failure instanceof ApiError && failure.code === 'payroll.movement.version_conflict') {
        onStale();
      }

      return false;
    },
  );

  const yesNo = (index: number, tax: 'inss' | 'irrf' | 'fgts') => (
    <td>
      <select
        aria-label={p.entryField(p.incidence[tax], index + 1)}
        value={form.entries[index]![tax]}
        onChange={(event) => setEntry(index, { [tax]: event.target.value })}
      >
        <option value="">{p.choose}</option>
        <option value="yes">{p.yes}</option>
        <option value="no">{p.no}</option>
      </select>
    </td>
  );

  return (
    <Window title={p.movementTitle(line.employment.name, competence)} wide dirty={dirty} onClose={onClose}>
      {(requestClose) => (
        <form onSubmit={submit} noValidate>
          <p className="hint">{p.registeredSalary(formatMoney(line.employment.baseSalary))}</p>
          {[...new Set([...line.impediments, ...line.warnings].map(({ code }) => code))].map((code) => (
            <p key={code} className="warning">{p.notices[code] ?? t.errors.codes[code] ?? code}</p>
          ))}
          <div className="row">
            <Field label={p.dependents} value={form.dependents} onChange={(dependents) => set({ dependents })} maxLength={2} inputMode="numeric" />
            <Field label={p.monthSalary} hint={p.monthSalaryHint} value={form.monthSalary} onChange={(monthSalary) => set({ monthSalary })} inputMode="decimal" />
          </div>
          {form.monthSalary.trim() !== '' && (
            <Field label={p.monthSalaryReason} value={form.monthSalaryReason} onChange={(monthSalaryReason) => set({ monthSalaryReason })} maxLength={200} />
          )}

          <fieldset>
            <legend>{p.entries}</legend>
            {form.entries.length === 0 && <p className="hint">{p.noEntries}</p>}
            {form.entries.length > 0 && (
              <table className="entries">
                <thead>
                  <tr>
                    <th scope="col">{p.description}</th>
                    <th scope="col">{p.type}</th>
                    <th scope="col">{p.amount}</th>
                    <th scope="col">{p.incidence.inss}</th>
                    <th scope="col">{p.incidence.irrf}</th>
                    <th scope="col">{p.incidence.fgts}</th>
                    <td />
                  </tr>
                </thead>
                <tbody>
                  {form.entries.map((entry, index) => (
                    <tr key={index}>
                      <td>
                        <input aria-label={p.entryField(p.description, index + 1)} value={entry.description} maxLength={100}
                          onChange={(event) => setEntry(index, { description: event.target.value })} />
                      </td>
                      <td>
                        <select aria-label={p.entryField(p.type, index + 1)} value={entry.type}
                          onChange={(event) => setEntry(index, { type: event.target.value as EntryForm['type'] })}>
                          <option value="">{p.choose}</option>
                          <option value="earning">{p.types.earning}</option>
                          <option value="deduction">{p.types.deduction}</option>
                        </select>
                      </td>
                      <td>
                        <input aria-label={p.entryField(p.amount, index + 1)} value={entry.amount} inputMode="decimal" className="amount"
                          onChange={(event) => setEntry(index, { amount: event.target.value })} />
                      </td>
                      {yesNo(index, 'inss')}
                      {yesNo(index, 'irrf')}
                      {yesNo(index, 'fgts')}
                      <td>
                        <IconButton label={p.removeEntry(index + 1)} icon="remove"
                          onClick={() => set({ entries: form.entries.filter((_, at) => at !== index) })} />
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            )}
            {form.entries.some((entry) => entry.type === 'deduction') && <p className="hint">{p.discountIncidence}</p>}
            <IconButton label={p.addEntry} icon="add" onClick={() => set({ entries: [...form.entries, emptyEntry()] })} />
          </fieldset>

          <label className="check">
            <input type="checkbox" checked={form.offPayroll} onChange={(event) => set({ offPayroll: event.target.checked })} />
            {p.offPayroll}
          </label>
          {form.offPayroll && (
            <Field label={p.offPayrollReason} value={form.offPayrollReason} onChange={(offPayrollReason) => set({ offPayrollReason })} maxLength={200} />
          )}

          <ErrorText message={error} />
          <div className="buttons">
            <button type="button" onClick={requestClose}>{t.common.cancel}</button>
            <button type="submit" className="primary" disabled={busy || terminated}>
              {busy ? t.common.saving : calculate ? p.saveAndCalculate : t.common.save}
            </button>
          </div>
        </form>
      )}
    </Window>
  );
}
