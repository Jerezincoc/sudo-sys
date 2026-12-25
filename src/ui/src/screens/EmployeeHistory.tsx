import { useCallback, useEffect, useState } from 'react';
import { ApiError, type Session } from '../api/client';
import type { Employee, Leave, LeaveList, SalaryHistory } from '../api/types';
import { ErrorText, Field } from '../components/Field';
import { IconButton } from '../components/IconButton';
import { useSubmit } from '../components/useSubmit';
import { Window } from '../components/Window';
import { t } from '../i18n/pt-BR';
import { errorMessage } from '../lib/errors';
import { formatDate, formatMoney } from '../lib/format';
import { suggestAcquisition, timeline, type TimelineEvent } from '../lib/timeline';

const VACATION = '15';

type Editing = { kind: 'vacation' | 'leave'; leave: Leave | null };

/** Tudo o que aconteceu com o vínculo, e o lançamento de férias e afastamentos. */
export function EmployeeHistoryWindow({
  session,
  employee,
  canEdit,
  onChanged,
  onClose,
}: {
  session: Session;
  employee: Employee;
  canEdit: boolean;
  /** A versão do vínculo mudou: a lista precisa ser relida. */
  onChanged: () => void;
  onClose: () => void;
}) {
  const [data, setData] = useState<{ salaries: SalaryHistory; leaves: LeaveList } | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [editing, setEditing] = useState<Editing | null>(null);
  const [reload, setReload] = useState(0);

  useEffect(() => {
    let current = true;
    Promise.all([
      session.request<SalaryHistory>('GET', `/employees/${employee.id}/salary-history`),
      session.request<LeaveList>('GET', `/employees/${employee.id}/leaves`),
    ]).then(
      ([salaries, leaves]) => current && setData({ salaries, leaves }),
      (failure) => current && setError(errorMessage(failure)),
    );
    return () => {
      current = false;
    };
  }, [session, employee.id, reload]);

  const refresh = useCallback(() => {
    setReload((value) => value + 1);
    onChanged();
  }, [onChanged]);

  return (
    <>
      <Window title={t.employees.historyOf(employee.name)} wide dirty={false} onClose={onClose}>
        {() => (
          <div className="window-body">
            {canEdit && data && (
              <div className="buttons start">
                <button type="button" onClick={() => setEditing({ kind: 'vacation', leave: null })}>
                  {t.leaves.addVacation}
                </button>
                <button type="button" onClick={() => setEditing({ kind: 'leave', leave: null })}>
                  {t.leaves.addLeave}
                </button>
              </div>
            )}
            <ErrorText message={error} />
            {!data && !error && <p role="status">{t.app.loading}</p>}
            {data && (
              <Timeline
                events={timeline(employee, data.salaries, data.leaves.items)}
                onEdit={
                  canEdit
                    ? (leave) => setEditing({ kind: leave.reason === VACATION ? 'vacation' : 'leave', leave })
                    : undefined
                }
              />
            )}
          </div>
        )}
      </Window>
      {editing && data && (
        <LeaveForm
          session={session}
          employee={employee}
          editing={editing}
          list={data.leaves}
          onClose={() => setEditing(null)}
          onStale={refresh}
          onSaved={() => {
            setEditing(null);
            refresh();
          }}
        />
      )}
    </>
  );
}

export function Timeline({ events, onEdit }: { events: TimelineEvent[]; onEdit?: (leave: Leave) => void }) {
  return (
    <table>
      <caption className="sr-only">{t.employees.history}</caption>
      <thead>
        <tr>
          <th scope="col">{t.timeline.when}</th>
          <th scope="col">{t.timeline.what}</th>
          <th scope="col">{t.timeline.details}</th>
          {onEdit && <th scope="col">{t.timeline.actions}</th>}
        </tr>
      </thead>
      <tbody>
        {events.map((event) => {
          const { when, what, details } = describe(event);
          const leave = event.kind === 'leave' ? event.leave : null;
          return (
            <tr key={leave ? leave.id : `${event.kind}-${event.date}`}>
              <td className="code">{when}</td>
              <td>{what}</td>
              <td>{details.filter(Boolean).join(' · ')}</td>
              {onEdit && (
                <td>
                  {leave && !leave.cancellationReason && (
                    <IconButton label={`${t.leaves.edit}: ${what}, ${when}`} icon="edit" onClick={() => onEdit(leave)} />
                  )}
                </td>
              )}
            </tr>
          );
        })}
      </tbody>
    </table>
  );
}

function describe(event: TimelineEvent): { when: string; what: string; details: (string | null)[] } {
  switch (event.kind) {
    case 'admission':
      return { when: formatDate(event.date), what: t.timeline.admission, details: [event.jobTitle, formatMoney(event.salary)] };
    case 'salary':
      return { when: event.month, what: t.timeline.salary, details: [event.jobTitle, formatMoney(event.salary), event.reason] };
    case 'termination':
      return { when: formatDate(event.date), what: t.timeline.termination, details: [event.reason] };
    case 'leave': {
      const { leave } = event;
      const name = t.leaves.reasons[leave.reason] ?? leave.reason;
      return {
        when: t.timeline.period(formatDate(leave.startDate), leave.endDate && formatDate(leave.endDate)),
        what: leave.cancellationReason ? `${name} (${t.timeline.cancelled})` : name,
        details: [
          leave.days === null ? null : t.timeline.days(leave.days),
          leave.soldDays ? t.timeline.sold(leave.soldDays) : null,
          leave.acquisitionStart && leave.acquisitionEnd
            ? t.timeline.acquisition(formatDate(leave.acquisitionStart), formatDate(leave.acquisitionEnd))
            : null,
          leave.note,
          leave.cancellationReason,
        ],
      };
    }
  }
}

export function LeaveForm({
  session,
  employee,
  editing: { kind, leave },
  list,
  onClose,
  onStale,
  onSaved,
}: {
  session: Session;
  employee: Employee;
  editing: Editing;
  list: LeaveList;
  onClose: () => void;
  onStale: () => void;
  onSaved: () => void;
}) {
  const vacation = kind === 'vacation';
  const [initial] = useState(() => {
    const suggested = vacation && !leave ? suggestAcquisition(employee.admissionDate, list.items) : null;
    return {
      reason: leave?.reason ?? (vacation ? VACATION : ''),
      startDate: leave?.startDate ?? '',
      endDate: leave?.endDate ?? '',
      acquisitionStart: leave?.acquisitionStart ?? suggested?.start ?? '',
      acquisitionEnd: leave?.acquisitionEnd ?? suggested?.end ?? '',
      soldDays: String(leave?.soldDays ?? 0),
      note: leave?.note ?? '',
      cancellationReason: '',
    };
  });
  const [form, setForm] = useState(initial);
  const set = (key: keyof typeof initial) => (value: string) => setForm((current) => ({ ...current, [key]: value }));
  const [cancelling, setCancelling] = useState(false);
  const dirty = (Object.keys(initial) as (keyof typeof initial)[]).some((key) => form[key] !== initial[key]);
  const path = `/employees/${employee.id}/leaves`;

  const { busy, error, setError, submit } = useSubmit(
    async () => {
      if (cancelling) {
        await session.request('POST', `${path}/${leave!.id}/cancel`, {
          reason: form.cancellationReason,
          version: list.version,
        });
        onSaved();
        return;
      }

      const soldDays = Number(form.soldDays.trim() || '0');
      if (vacation && (!Number.isInteger(soldDays) || soldDays < 0 || soldDays > 10)) {
        setError(t.leaves.soldDaysInvalid);
        return;
      }

      const data = {
        reason: form.reason,
        startDate: form.startDate,
        endDate: form.endDate || null,
        acquisitionStart: vacation ? form.acquisitionStart : null,
        acquisitionEnd: vacation ? form.acquisitionEnd : null,
        soldDays: vacation ? soldDays : 0,
        note: form.note,
        version: list.version,
      };
      await session.request(leave ? 'PUT' : 'POST', leave ? `${path}/${leave.id}` : path, data);
      onSaved();
    },
    (failure) => {
      if (failure instanceof ApiError && failure.code === 'registry.version_conflict') {
        onStale();
      }

      return false;
    },
  );

  const title = vacation ? t.leaves.newVacation(employee.name) : t.leaves.newLeave(employee.name);
  return (
    <Window title={title} dirty={dirty} onClose={onClose}>
      {(requestClose) => (
        <form onSubmit={submit}>
          {!vacation && (
            <div className="field">
              <label htmlFor="leave-reason">{t.leaves.reason}</label>
              <select id="leave-reason" value={form.reason} onChange={(event) => set('reason')(event.target.value)} required>
                <option value="" />
                {Object.entries(t.leaves.reasons)
                  .filter(([code]) => code !== VACATION)
                  .sort(([a], [b]) => a.localeCompare(b))
                  .map(([code, name]) => (
                    <option key={code} value={code}>
                      {name}
                    </option>
                  ))}
              </select>
            </div>
          )}
          <div className="row">
            <Field label={t.leaves.start} type="date" value={form.startDate} onChange={set('startDate')} required min={employee.admissionDate} max={employee.terminationDate ?? '9999-12-31'} />
            <Field label={t.leaves.end} hint={vacation ? undefined : t.leaves.endHint} type="date" value={form.endDate} onChange={set('endDate')} required={vacation} min={form.startDate || employee.admissionDate} max={employee.terminationDate ?? '9999-12-31'} />
          </div>
          {vacation && (
            <>
              <div className="row">
                <Field label={t.leaves.acquisitionStart} type="date" value={form.acquisitionStart} onChange={set('acquisitionStart')} required min={employee.admissionDate} max="9999-12-31" />
                <Field label={t.leaves.acquisitionEnd} type="date" value={form.acquisitionEnd} onChange={set('acquisitionEnd')} required min={employee.admissionDate} max="9999-12-31" />
              </div>
              <Field label={t.leaves.soldDays} value={form.soldDays} onChange={set('soldDays')} inputMode="numeric" maxLength={2} />
            </>
          )}
          <Field label={t.leaves.note} hint={t.leaves.noteHint} value={form.note} onChange={set('note')} maxLength={500} />
          {cancelling && (
            <Field label={t.leaves.cancellationReason} value={form.cancellationReason} onChange={set('cancellationReason')} required maxLength={500} autoFocus />
          )}
          <ErrorText message={error} />
          <div className="buttons">
            {leave && (
              // Dois cliques: o primeiro pede o motivo.
              <button
                type={cancelling ? 'submit' : 'button'}
                disabled={busy}
                onClick={(event) => {
                  if (!cancelling) {
                    event.preventDefault();
                    setCancelling(true);
                  }
                }}
              >
                {cancelling ? t.leaves.cancelConfirm : t.leaves.cancel}
              </button>
            )}
            <button type="button" onClick={requestClose}>
              {t.common.cancel}
            </button>
            {!cancelling && (
              <button type="submit" className="primary" disabled={busy}>
                {busy ? t.common.saving : t.common.save}
              </button>
            )}
          </div>
        </form>
      )}
    </Window>
  );
}
