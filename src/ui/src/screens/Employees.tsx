import { useCallback, useEffect, useRef, useState } from 'react';
import { ApiError, type Session } from '../api/client';
import type { Company, Employee, SalaryHistory } from '../api/types';
import { DataTable, hintOf, labelOf, Pager, type Action } from '../components/DataTable';
import { ErrorText, Field } from '../components/Field';
import { IconButton } from '../components/IconButton';
import { ListView } from '../components/ListView';
import { usePage } from '../components/usePage';
import { useSubmit } from '../components/useSubmit';
import { Window } from '../components/Window';
import { t } from '../i18n/pt-BR';
import { errorMessage } from '../lib/errors';
import { formatCpf, formatDate, formatMoney, parseMoney } from '../lib/format';
import { isMonth } from '../lib/payslip';
import { EmployeeImportWindow } from './EmployeeImport';

export function Employees({
  session,
  permissions,
  active,
  company,
  onOpenPayslip,
  onSaved,
}: {
  session: Session;
  permissions: ReadonlySet<string>;
  active: boolean;
  company: Company;
  onOpenPayslip: (employee: Employee) => void;
  onSaved: (employee: Employee) => void;
}) {
  const list = usePage<Employee>(session, `/employees?companyId=${company.id}`);
  const [editing, setEditing] = useState<Employee | 'new' | null>(null);
  const canCreate = permissions.has('registry.employees.create');
  const canEdit = permissions.has('registry.employees.edit');
  const [history, setHistory] = useState<Employee | null>(null);
  const [leaving, setLeaving] = useState<Employee | null>(null);
  const create = useCallback(() => setEditing('new'), []);
  const [importing, setImporting] = useState(false);
  const actions: Action<Employee>[] = canEdit ? [{ label: t.common.edit, icon: 'edit', keyHint: 'F2', run: setEditing }] : [];
  if (canEdit) {
    const label = (employee: Employee) => (employee.terminationDate ? t.employees.terminationEdit : t.employees.terminate);
    actions.push({ label, icon: 'logout', run: setLeaving, shortcut: 'd' });
  }

  actions.push({ label: t.employees.history, icon: 'history', run: setHistory, shortcut: 's' });
  if (permissions.has('payroll.payslips.view')) {
    actions.push({ label: t.payslip.action, icon: 'payslip', run: onOpenPayslip, shortcut: 'h' });
  }

  return (
    <ListView
      title={t.employees.title}
      subtitle={company.legalName}
      summary={list.data ? t.employees.total(list.data.total) : t.app.loading}
      createLabel={t.employees.create}
      onCreate={canCreate ? create : undefined}
      tools={
        canCreate && <IconButton label={t.employeeImport.title} icon="upload" onClick={() => setImporting(true)} />
      }
      error={list.error}
      onRetry={list.reload}
      active={active}
    >
      {list.data?.total === 0 && <p className="empty">{t.employees.empty}</p>}
      {!!list.data?.items.length && (
        <DataTable
          caption={t.employees.tab(company.legalName)}
          rows={list.data.items}
          columns={[
            {
              header: t.employees.name,
              cell: (employee) => (
                <>
                  {employee.name}
                  {employee.terminationDate && <div className="hint">{terminationNote(employee)}</div>}
                </>
              ),
            },
            { header: t.employees.cpf, cell: (employee) => formatCpf(employee.cpf), className: 'code' },
            { header: t.employees.admissionDate, cell: (employee) => formatDate(employee.admissionDate), className: 'code' },
            { header: t.employees.jobTitle, cell: (employee) => employee.jobTitle },
            { header: t.employees.baseSalary, cell: (employee) => formatMoney(employee.baseSalary), className: 'number money' },
          ]}
          actions={actions}
          actionsHeader={t.employees.actions}
          onEdit={canEdit ? setEditing : undefined}
          aside={(employee) => <EmployeeCard employee={employee} actions={actions} />}
        />
      )}
      <Pager page={list.page} pages={list.pages} onChange={list.setPage} />
      {leaving && (
        <TerminationWindow
          session={session}
          employee={leaving}
          onClose={() => setLeaving(null)}
          onStale={list.reload}
          onSaved={(saved) => {
            setLeaving(null);
            list.reload();
            onSaved(saved);
          }}
        />
      )}
      {importing && (
        <EmployeeImportWindow
          session={session}
          companyId={company.id}
          onClose={() => setImporting(false)}
          onImported={list.reload}
        />
      )}
      {history && <SalaryHistoryWindow session={session} employee={history} onClose={() => setHistory(null)} />}
      {editing && (
        <EmployeeForm
          session={session}
          companyId={company.id}
          employee={editing === 'new' ? null : editing}
          onClose={() => setEditing(null)}
          onStale={list.reload}
          onSaved={(saved) => {
            setEditing(null);
            list.reload();
            onSaved(saved);
          }}
        />
      )}
    </ListView>
  );
}

/** Consulta rápida da linha ativa, sem abrir o cadastro. */
function EmployeeCard({ employee, actions }: { employee: Employee; actions: Action<Employee>[] }) {
  const facts: [string, string][] = [
    [t.employees.cpf, formatCpf(employee.cpf)],
    [t.employees.jobTitle, employee.jobTitle],
    [t.employees.admissionDate, formatDate(employee.admissionDate)],
    [t.employees.baseSalary, formatMoney(employee.baseSalary)],
  ];
  if (employee.terminationDate) {
    facts.push([t.employees.termination, formatDate(employee.terminationDate)]);
    facts.push([t.employees.terminationReason, employee.terminationReason ?? '']);
  }

  return (
    <aside className="card" aria-label={t.employees.card}>
      <h2>{employee.name}</h2>
      <dl>
        {facts.map(([term, value]) => (
          <div key={term}>
            <dt>{term}</dt>
            <dd>{value}</dd>
          </div>
        ))}
      </dl>
      <div className="buttons start">
        {actions.map((action) => (
          <IconButton
            key={action.icon}
            label={labelOf(action, employee)}
            icon={action.icon}
            shortcut={hintOf(action)}
            onClick={() => action.run(employee)}
          />
        ))}
      </div>
    </aside>
  );
}

function EmployeeForm({
  session,
  companyId,
  employee,
  onClose,
  onStale,
  onSaved,
}: {
  session: Session;
  companyId: string;
  employee: Employee | null;
  onClose: () => void;
  onStale: () => void;
  onSaved: (employee: Employee) => void;
}) {
  const initial = {
    name: employee?.name ?? '',
    cpf: employee ? formatCpf(employee.cpf) : '',
    admissionDate: employee?.admissionDate ?? '',
    jobTitle: employee?.jobTitle ?? '',
    salary: employee ? formatMoney(employee.baseSalary) : '',
    effectiveFrom: '',
  };
  const [form, setForm] = useState(initial);
  const set = (key: keyof typeof initial) => (value: string) => setForm((current) => ({ ...current, [key]: value }));
  // Salário ou cargo diferentes pedem o mês a partir do qual valem: nada de presumir.
  const salary = parseMoney(form.salary);
  const changed = !!employee && (form.jobTitle !== initial.jobTitle || (salary !== null && salary !== employee.baseSalary));
  const dirty = (Object.keys(initial) as (keyof typeof initial)[]).some((key) => form[key] !== initial[key]);

  const { busy, error, setError, submit } = useSubmit(
    async () => {
      const baseSalary = parseMoney(form.salary);
      if (baseSalary === null) {
        setError(t.employees.salaryInvalid);
        return;
      }

      const effectiveFrom = form.effectiveFrom.trim();
      if (changed && !isMonth(effectiveFrom)) {
        setError(t.payslip.monthInvalid);
        return;
      }

      // A data do campo já é "AAAA-MM-DD": vai como veio, sem conversão de fuso.
      const data = { name: form.name, cpf: form.cpf, admissionDate: form.admissionDate, jobTitle: form.jobTitle, baseSalary };
      const saved = employee
        ? await session.request<Employee>('PUT', `/employees/${employee.id}`, {
            ...data,
            version: employee.version,
            ...(changed && { effectiveFrom }),
          })
        : await session.request<Employee>('POST', '/employees', { companyId, ...data });
      onSaved(saved);
    },
    (failure) => {
      if (failure instanceof ApiError && failure.code === 'registry.version_conflict') {
        onStale();
      }

      return false;
    },
  );

  return (
    <Window title={employee ? t.employees.editTitle : t.employees.createTitle} dirty={dirty} onClose={onClose}>
      {(requestClose) => (
        <form onSubmit={submit}>
          <Field label={t.employees.name} value={form.name} onChange={set('name')} required maxLength={150} />
          <div className="row">
            <Field label={t.employees.cpf} value={form.cpf} onChange={set('cpf')} required maxLength={14} inputMode="numeric" className="code" />
            <Field label={t.employees.admissionDate} type="date" value={form.admissionDate} onChange={set('admissionDate')} required min="1900-01-01" max="9999-12-31" />
          </div>
          <Field label={t.employees.jobTitle} value={form.jobTitle} onChange={set('jobTitle')} required maxLength={100} />
          <Field label={t.employees.baseSalary} hint={t.employees.salaryHint} value={form.salary} onChange={set('salary')} required inputMode="decimal" />
          {changed && (
            <Field label={t.employees.effectiveFrom} hint={t.employees.effectiveFromHint} value={form.effectiveFrom} onChange={set('effectiveFrom')} required maxLength={7} inputMode="numeric" className="code" />
          )}
          <ErrorText message={error} />
          <div className="buttons">
            <button type="button" onClick={requestClose}>
              {t.common.cancel}
            </button>
            <button type="submit" className="primary" disabled={busy}>
              {busy ? t.common.saving : t.common.save}
            </button>
          </div>
        </form>
      )}
    </Window>
  );
}

export const terminationNote = (employee: Employee): string | null =>
  employee.terminationDate ? t.employees.terminated(formatDate(employee.terminationDate)) : null;

export function TerminationWindow({
  session,
  employee,
  onClose,
  onStale,
  onSaved,
}: {
  session: Session;
  employee: Employee;
  onClose: () => void;
  onStale: () => void;
  onSaved: (employee: Employee) => void;
}) {
  const [date, setDate] = useState(employee.terminationDate ?? '');
  const [reason, setReason] = useState(employee.terminationReason ?? '');
  // Remover pede um segundo clique e não passa pela validação do formulário.
  const [confirming, setConfirming] = useState(false);
  const removal = useRef(false);
  const dirty = date !== (employee.terminationDate ?? '') || reason !== (employee.terminationReason ?? '');

  const { busy, error, submit } = useSubmit(
    async () => {
      const data = removal.current ? { terminationDate: null, reason: null } : { terminationDate: date, reason };
      onSaved(
        await session.request<Employee>('PUT', `/employees/${employee.id}/termination`, {
          ...data,
          version: employee.version,
        }),
      );
    },
    (failure) => {
      if (failure instanceof ApiError && failure.code === 'registry.version_conflict') {
        onStale();
      }

      return false;
    },
  );

  return (
    <Window title={t.employees.terminationOf(employee.name)} dirty={dirty} onClose={onClose}>
      {(requestClose) => (
        <form
          onSubmit={(event) => {
            removal.current = false;
            void submit(event);
          }}
        >
          <Field label={t.employees.terminationDate} hint={t.employees.terminationDateHint} type="date" value={date} onChange={setDate} required min={employee.admissionDate} max="9999-12-31" />
          <Field label={t.employees.terminationReason} value={reason} onChange={setReason} required maxLength={500} />
          <ErrorText message={error} />
          <div className="buttons">
            {employee.terminationDate && (
              <button
                type="button"
                disabled={busy}
                onClick={(event) => {
                  if (!confirming) {
                    setConfirming(true);
                    return;
                  }

                  removal.current = true;
                  void submit(event);
                }}
              >
                {confirming ? t.employees.terminationRemoveConfirm : t.employees.terminationRemove}
              </button>
            )}
            <button type="button" onClick={requestClose}>
              {t.common.cancel}
            </button>
            <button type="submit" className="primary" disabled={busy}>
              {busy ? t.common.saving : t.common.save}
            </button>
          </div>
        </form>
      )}
    </Window>
  );
}

function SalaryHistoryWindow({ session, employee, onClose }: { session: Session; employee: Employee; onClose: () => void }) {
  const [history, setHistory] = useState<SalaryHistory | null>(null);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    let current = true;
    session.request<SalaryHistory>('GET', `/employees/${employee.id}/salary-history`).then(
      (result) => current && setHistory(result),
      (failure) => current && setError(errorMessage(failure)),
    );
    return () => {
      current = false;
    };
  }, [session, employee.id]);

  return (
    <Window title={t.employees.historyOf(employee.name)} wide dirty={false} onClose={onClose}>
      {() => (
        <div className="window-body">
          <ErrorText message={error} />
          {!history && !error && <p role="status">{t.app.loading}</p>}
          {history?.items.length === 0 && <p className="empty">{t.employees.historyEmpty}</p>}
          {!!history?.items.length && (
            <table>
              <caption className="sr-only">{t.employees.history}</caption>
              <thead>
                <tr>
                  <th scope="col">{t.employees.effectiveFrom}</th>
                  <th scope="col" className="number">{t.employees.baseSalary}</th>
                  <th scope="col">{t.employees.jobTitle}</th>
                  <th scope="col">{t.employees.reason}</th>
                </tr>
              </thead>
              <tbody>
                {history.items.map((record) => (
                  <tr key={record.id}>
                    <td className="code">{record.effectiveFrom}</td>
                    <td className="number">{formatMoney(record.baseSalary)}</td>
                    <td>{record.jobTitle}</td>
                    <td>{record.reason}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          )}
        </div>
      )}
    </Window>
  );
}
