import { useState } from 'react';
import type { Session } from '../api/client';
import type { Company, PayrollRun } from '../api/types';
import { DataTable, Pager } from '../components/DataTable';
import { ErrorText, Field } from '../components/Field';
import { usePage } from '../components/usePage';
import { useSubmit } from '../components/useSubmit';
import { t } from '../i18n/pt-BR';
import { isMonth } from '../lib/payslip';
import { PayrollSheet } from './PayrollSheet';

const p = t.payroll;

/** Aba da folha de uma empresa: escolher ou abrir a competência e trabalhar nela. */
export function PayrollTab({
  session,
  permissions,
  company,
  active,
  onCompetence,
}: {
  session: Session;
  permissions: ReadonlySet<string>;
  company: Company;
  active: boolean;
  /** Para o nome da aba. */
  onCompetence: (competence: string | undefined) => void;
}) {
  const [runId, setRunId] = useState<string | null>(null);

  function choose(run: PayrollRun) {
    setRunId(run.id);
    onCompetence(run.competence);
  }

  return runId ? (
    <PayrollSheet
      key={runId}
      session={session}
      permissions={permissions}
      runId={runId}
      active={active}
      onBack={() => {
        setRunId(null);
        onCompetence(undefined);
      }}
    />
  ) : (
    <RunChooser session={session} permissions={permissions} company={company} onChoose={choose} />
  );
}

function RunChooser({
  session,
  permissions,
  company,
  onChoose,
}: {
  session: Session;
  permissions: ReadonlySet<string>;
  company: Company;
  onChoose: (run: PayrollRun) => void;
}) {
  const list = usePage<PayrollRun>(session, `/payroll/runs?companyId=${company.id}`);
  const [form, setForm] = useState({ competence: '', paymentMonth: '' });
  const set = (key: keyof typeof form) => (value: string) => setForm((current) => ({ ...current, [key]: value }));
  const { busy, error, setError, submit } = useSubmit(async () => {
    const competence = form.competence.trim();
    const paymentMonth = form.paymentMonth.trim();
    if (!isMonth(competence) || !isMonth(paymentMonth)) {
      setError(t.payslip.monthInvalid);
      return;
    }

    onChoose(await session.request<PayrollRun>('POST', '/payroll/runs', { companyId: company.id, competence, paymentMonth }));
  });

  return (
    <div>
      <div className="toolbar">
        <h1>
          {p.title}
          <span className="subtitle">{company.legalName}</span>
        </h1>
        <span className="count" aria-live="polite">{list.data ? p.total(list.data.total) : t.app.loading}</span>
      </div>
      <p className="warning">{p.warning}</p>
      {permissions.has('payroll.runs.edit') && (
        <form className="payslip-form" onSubmit={submit} noValidate>
          <Field label={p.competence} hint={p.monthHint} value={form.competence} onChange={set('competence')} maxLength={7} inputMode="numeric" className="code" />
          <Field label={p.paymentMonth} hint={p.monthHint} value={form.paymentMonth} onChange={set('paymentMonth')} maxLength={7} inputMode="numeric" className="code" />
          <button type="submit" className="primary" disabled={busy}>{busy ? p.openingRun : p.newRun}</button>
        </form>
      )}
      <ErrorText message={error ?? list.error} />
      {list.error && <button type="button" onClick={list.reload}>{t.app.retry}</button>}
      {list.data?.total === 0 && <p className="empty">{p.noRuns}</p>}
      {!!list.data?.items.length && (
        <DataTable
          caption={p.runs(company.legalName)}
          rows={list.data.items}
          columns={[
            { header: p.competence, cell: (run) => run.competence, className: 'code' },
            { header: p.paymentMonth, cell: (run) => run.paymentMonth, className: 'code' },
            { header: p.state, cell: (run) => p.states[run.state] },
          ]}
          actions={[{ label: p.open, icon: 'payroll', run: onChoose }]}
          actionsHeader={p.actions}
        />
      )}
      <Pager page={list.page} pages={list.pages} onChange={list.setPage} />
    </div>
  );
}
