import { useCallback, useState } from 'react';
import { ApiError, type Session } from '../api/client';
import type { Company } from '../api/types';
import { DataTable, Pager, type Action } from '../components/DataTable';
import { ErrorText, Field } from '../components/Field';
import { ListView } from '../components/ListView';
import { usePage } from '../components/usePage';
import { useSubmit } from '../components/useSubmit';
import { Window } from '../components/Window';
import { t } from '../i18n/pt-BR';
import { formatCnpj } from '../lib/format';

export function Companies({
  session,
  permissions,
  active,
  onOpenEmployees,
  onOpenPayroll,
  onSaved,
}: {
  session: Session;
  permissions: ReadonlySet<string>;
  active: boolean;
  onOpenEmployees: (company: Company) => void;
  onOpenPayroll: (company: Company) => void;
  onSaved: (company: Company) => void;
}) {
  const list = usePage<Company>(session, '/companies');
  const [editing, setEditing] = useState<Company | 'new' | null>(null);
  const canCreate = permissions.has('registry.companies.create');
  const canEdit = permissions.has('registry.companies.edit');
  const create = useCallback(() => setEditing('new'), []);

  const actions: Action<Company>[] = [];
  if (permissions.has('registry.employees.view')) {
    actions.push({ label: t.companies.employees, icon: 'employees', run: onOpenEmployees });
  }

  if (permissions.has('payroll.runs.view')) {
    actions.push({ label: t.payroll.action, icon: 'payroll', run: onOpenPayroll, shortcut: 'f' });
  }

  if (canEdit) {
    actions.push({ label: t.common.edit, icon: 'edit', keyHint: 'F2', run: setEditing });
  }

  return (
    <ListView
      title={t.companies.title}
      summary={list.data ? t.companies.total(list.data.total) : t.app.loading}
      createLabel={t.companies.create}
      onCreate={canCreate ? create : undefined}
      error={list.error}
      onRetry={list.reload}
      active={active}
    >
      {list.data?.total === 0 && <p className="empty">{t.companies.empty}</p>}
      {!!list.data?.items.length && (
        <DataTable
          caption={t.companies.title}
          rows={list.data.items}
          columns={[
            { header: t.companies.legalName, cell: (company) => company.legalName },
            { header: t.companies.cnpj, cell: (company) => formatCnpj(company.cnpj), className: 'code' },
          ]}
          actions={actions}
          actionsHeader={t.companies.actions}
          onEdit={canEdit ? setEditing : undefined}
        />
      )}
      <Pager page={list.page} pages={list.pages} onChange={list.setPage} />
      {editing && (
        <CompanyForm
          session={session}
          company={editing === 'new' ? null : editing}
          onClose={() => setEditing(null)}
          onStale={list.reload}
          onSaved={(company) => {
            setEditing(null);
            list.reload();
            onSaved(company);
          }}
        />
      )}
    </ListView>
  );
}

function CompanyForm({
  session,
  company,
  onClose,
  onStale,
  onSaved,
}: {
  session: Session;
  company: Company | null;
  onClose: () => void;
  onStale: () => void;
  onSaved: (company: Company) => void;
}) {
  const initialCnpj = company ? formatCnpj(company.cnpj) : '';
  const [legalName, setLegalName] = useState(company?.legalName ?? '');
  const [cnpj, setCnpj] = useState(initialCnpj);
  const dirty = legalName !== (company?.legalName ?? '') || cnpj !== initialCnpj;

  const { busy, error, submit } = useSubmit(
    async () => {
      const saved = company
        ? await session.request<Company>('PUT', `/companies/${company.id}`, { legalName, cnpj, version: company.version })
        : await session.request<Company>('POST', '/companies', { legalName, cnpj });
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
    <Window title={company ? t.companies.editTitle : t.companies.createTitle} dirty={dirty} onClose={onClose}>
      {(requestClose) => (
        <form onSubmit={submit}>
          <Field label={t.companies.legalName} value={legalName} onChange={setLegalName} required maxLength={150} />
          <Field label={t.companies.cnpj} value={cnpj} onChange={setCnpj} required maxLength={18} className="code" />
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
