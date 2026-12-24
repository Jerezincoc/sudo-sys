import { useCallback, useEffect, useState } from 'react';
import type { Session } from '../api/client';
import type { Company, Page } from '../api/types';
import { DataTable, Pager, type Action } from '../components/DataTable';
import { ErrorText, Field } from '../components/Field';
import { ListView } from '../components/ListView';
import { usePage } from '../components/usePage';
import { useSubmit } from '../components/useSubmit';
import { Window } from '../components/Window';
import { t } from '../i18n/pt-BR';
import { u } from '../i18n/pt-BR.users';
import { errorMessage } from '../lib/errors';
import { allPages } from '../lib/pages';

interface User {
  id: string;
  userName: string;
  displayName: string;
  roleId: string;
  roleName: string;
  status: keyof typeof u.statuses;
  mustChangePassword: boolean;
  companyScopeAll: boolean;
  companyIds: string[];
  version: string;
  /** Falso para si mesmo, para o MASTER da instalação e para quem tem mais acesso. */
  manageable: boolean;
}

interface Role {
  id: string;
  name: string;
  permissions: string[];
  master: boolean;
  assignable: boolean;
  editable: boolean;
  version: string;
}

type Props = { session: Session; permissions: ReadonlySet<string>; active: boolean };

export function Users(props: Props) {
  const [view, setView] = useState<'users' | 'roles'>('users');
  const canSeeRoles = props.permissions.has('identity.roles.view');

  return (
    <>
      {canSeeRoles && (
        <div className="filters" role="group" aria-label={u.view}>
          {(['users', 'roles'] as const).map((name) => (
            <button key={name} type="button" aria-pressed={view === name} onClick={() => setView(name)}>
              {u[name]}
            </button>
          ))}
        </div>
      )}
      {view === 'users' ? <UserList {...props} /> : <RoleList {...props} />}
    </>
  );
}

/** Carrega uma lista inteira; `reload` busca de novo. `load` precisa ser estável. */
function useList<T>(load: (() => Promise<T[]>) | null) {
  const [items, setItems] = useState<T[] | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [version, setVersion] = useState(0);
  const reload = useCallback(() => setVersion((current) => current + 1), []);

  useEffect(() => {
    if (!load) {
      return;
    }

    let current = true;
    load().then(
      (result) => {
        if (current) {
          setItems(result);
          setError(null);
        }
      },
      (failure) => current && setError(errorMessage(failure)),
    );
    return () => {
      current = false;
    };
  }, [load, version]);

  return { items, error, reload };
}

function UserList({ session, permissions, active }: Props) {
  const list = usePage<User>(session, '/users');
  const canSeeRoles = permissions.has('identity.roles.view');
  const canSeeCompanies = permissions.has('registry.companies.view');
  const loadRoles = useCallback(() => session.request<Role[]>('GET', '/roles'), [session]);
  const loadCompanies = useCallback(
    () => allPages((page) => session.request<Page<Company>>('GET', `/companies?page=${page}&pageSize=100`)),
    [session],
  );
  const roles = useList(canSeeRoles ? loadRoles : null);
  const companies = useList(canSeeCompanies ? loadCompanies : null);
  const [editing, setEditing] = useState<User | 'new' | null>(null);
  const [resetting, setResetting] = useState<User | null>(null);
  const [error, setError] = useState<string | null>(null);
  const canCreate = permissions.has('identity.users.create') && permissions.has('identity.roles.view');
  const canEdit = permissions.has('identity.users.edit');
  const create = useCallback(() => setEditing('new'), []);
  const edit = (user: User) => {
    if (user.manageable && user.status !== 'deactivated' && roles.items) {
      setEditing(user);
    }
  };

  async function toggle(user: User) {
    const deactivated = user.status === 'deactivated';
    if (!deactivated && !window.confirm(u.confirmDeactivate(user.displayName))) {
      return;
    }

    setError(null);
    try {
      await session.request('POST', `/users/${user.id}/${deactivated ? 'reactivate' : 'deactivate'}`);
      list.reload();
    } catch (failure) {
      setError(errorMessage(failure));
    }
  }

  const actions: Action<User>[] = [];
  if (canEdit) {
    if (permissions.has('identity.roles.view')) {
      actions.push({
        label: u.editUser,
        icon: 'edit',
        keyHint: 'F2',
        disabled: (user) => !user.manageable || user.status === 'deactivated',
        run: edit,
      });
    }

    actions.push({
      label: u.resetPassword,
      icon: 'password',
      disabled: (user) => !user.manageable || user.status === 'deactivated',
      run: setResetting,
    });
  }

  if (permissions.has('identity.users.deactivate')) {
    actions.push({
      label: (user) => (user.status === 'deactivated' ? u.reactivate : u.deactivate),
      icon: 'blocked',
      disabled: (user) => !user.manageable,
      run: (user) => void toggle(user),
    });
  }

  return (
    <ListView
      title={u.users}
      summary={list.data ? u.usersTotal(list.data.total) : t.app.loading}
      createLabel={u.createUser}
      onCreate={canCreate && roles.items ? create : undefined}
      error={error ?? list.error ?? roles.error ?? companies.error}
      onRetry={() => {
        setError(null);
        list.reload();
        roles.reload();
        companies.reload();
      }}
      active={active}
    >
      {!!list.data?.items.length && (
        <DataTable
          caption={u.users}
          rows={list.data.items}
          columns={[
            { header: u.userName, cell: (user) => user.userName, className: 'code' },
            { header: u.displayName, cell: (user) => user.displayName },
            { header: u.role, cell: (user) => user.roleName },
            {
              header: u.companies,
              cell: (user) => (user.companyScopeAll ? u.allCompanies : u.someCompanies(user.companyIds.length)),
            },
            {
              header: u.status,
              cell: (user) =>
                user.mustChangePassword && user.status !== 'deactivated'
                  ? `${u.statuses[user.status]} (${u.mustChange})`
                  : u.statuses[user.status],
            },
          ]}
          actions={actions}
          actionsHeader={u.actions}
          onEdit={canEdit ? edit : undefined}
        />
      )}
      <Pager page={list.page} pages={list.pages} onChange={list.setPage} />
      {editing && roles.items && (
        <UserForm
          session={session}
          user={editing === 'new' ? null : editing}
          roles={roles.items}
          companies={companies.items ?? []}
          onClose={() => setEditing(null)}
          onStale={list.reload}
          onSaved={() => {
            setEditing(null);
            list.reload();
          }}
        />
      )}
      {resetting && (
        <ResetForm
          session={session}
          user={resetting}
          onClose={() => setResetting(null)}
          onSaved={() => {
            setResetting(null);
            list.reload();
          }}
        />
      )}
    </ListView>
  );
}

function UserForm({
  session,
  user,
  roles,
  companies,
  onClose,
  onStale,
  onSaved,
}: {
  session: Session;
  user: User | null;
  roles: Role[];
  companies: Company[];
  onClose: () => void;
  onStale: () => void;
  onSaved: () => void;
}) {
  const [userName, setUserName] = useState('');
  const [displayName, setDisplayName] = useState('');
  const [password, setPassword] = useState('');
  const [roleId, setRoleId] = useState(user?.roleId ?? '');
  const [all, setAll] = useState(user?.companyScopeAll ?? false);
  const [companyIds, setCompanyIds] = useState<string[]>(user?.companyIds ?? []);
  const [touched, setTouched] = useState(false);

  const { busy, error, submit } = useSubmit(
    async () => {
      const companyScope = all ? { all: true } : { all: false, companyIds };
      if (user) {
        await session.request('PUT', `/users/${user.id}`, { roleId, companyScope, version: user.version });
      } else {
        await session.request('POST', '/users', { userName, displayName, password, roleId, companyScope });
      }

      onSaved();
    },
    (failure) => {
      if ((failure as { code?: string }).code === 'user.version_conflict') {
        onStale();
      }

      return false;
    },
  );

  return (
    <Window title={user ? `${u.editUser} — ${user.displayName}` : u.createUser} dirty={touched} onClose={onClose}>
      {(requestClose) => (
        <form onSubmit={submit} onChange={() => setTouched(true)}>
          {!user && (
            <>
              <Field label={u.userName} hint={u.userNameHint} value={userName} onChange={setUserName} required maxLength={64} autoComplete="off" />
              <Field label={u.displayName} value={displayName} onChange={setDisplayName} required maxLength={120} />
              <Field label={u.temporaryPassword} hint={u.temporaryHint} type="password" value={password} onChange={setPassword} required autoComplete="new-password" />
            </>
          )}
          <label className="field">
            {u.role}
            <select value={roleId} onChange={(event) => setRoleId(event.target.value)} required>
              <option value="">{u.choose}</option>
              {roles
                .filter((role) => role.assignable || role.id === user?.roleId)
                .map((role) => (
                  <option key={role.id} value={role.id}>
                    {role.name}
                  </option>
                ))}
            </select>
          </label>
          <fieldset>
            <legend>{u.companies}</legend>
            <label className="check">
              <input type="checkbox" checked={all} onChange={(event) => setAll(event.target.checked)} />
              {u.allCompanies}
            </label>
            {!all && companies.length === 0 && <p className="hint">{u.noCompanies}</p>}
            {!all &&
              companies.map((company) => (
                <label key={company.id} className="check">
                  <input
                    type="checkbox"
                    checked={companyIds.includes(company.id)}
                    onChange={(event) =>
                      setCompanyIds((ids) =>
                        event.target.checked ? [...ids, company.id] : ids.filter((id) => id !== company.id),
                      )
                    }
                  />
                  {company.legalName}
                </label>
              ))}
          </fieldset>
          <ErrorText message={error} />
          <Buttons busy={busy} onCancel={requestClose} />
        </form>
      )}
    </Window>
  );
}

function ResetForm({
  session,
  user,
  onClose,
  onSaved,
}: {
  session: Session;
  user: User;
  onClose: () => void;
  onSaved: () => void;
}) {
  const [password, setPassword] = useState('');
  const { busy, error, submit } = useSubmit(async () => {
    await session.request('POST', `/users/${user.id}/reset-password`, { password });
    onSaved();
  });

  return (
    <Window title={u.resetTitle(user.displayName)} dirty={password !== ''} onClose={onClose}>
      {(requestClose) => (
        <form onSubmit={submit}>
          <p className="notice">{u.resetWarning}</p>
          <Field label={u.temporaryPassword} hint={u.temporaryHint} type="password" value={password} onChange={setPassword} required autoComplete="new-password" />
          <ErrorText message={error} />
          <Buttons busy={busy} onCancel={requestClose} />
        </form>
      )}
    </Window>
  );
}

function RoleList({ session, permissions, active }: Props) {
  const loadRoles = useCallback(() => session.request<Role[]>('GET', '/roles'), [session]);
  const loadCatalog = useCallback(() => session.request<string[]>('GET', '/permissions'), [session]);
  const roles = useList(loadRoles);
  const catalog = useList(loadCatalog);
  const [editing, setEditing] = useState<Role | 'new' | null>(null);
  const canManage = permissions.has('identity.roles.manage');
  const create = useCallback(() => setEditing('new'), []);
  const edit = (role: Role) => {
    if (role.editable && catalog.items) {
      setEditing(role);
    }
  };

  return (
    <ListView
      title={u.roles}
      summary={roles.items ? u.rolesTotal(roles.items.length) : t.app.loading}
      createLabel={u.createRole}
      onCreate={canManage && catalog.items ? create : undefined}
      error={roles.error ?? catalog.error}
      onRetry={() => {
        roles.reload();
        catalog.reload();
      }}
      active={active}
    >
      {!!roles.items?.length && (
        <DataTable
          caption={u.roles}
          rows={roles.items}
          columns={[
            { header: u.name, cell: (role) => role.name },
            { header: u.permissions, cell: (role) => u.permissionCount(role.permissions.length) },
          ]}
          actions={canManage ? [{ label: u.editRole, icon: 'edit', keyHint: 'F2', disabled: (role) => !role.editable, run: edit }] : []}
          actionsHeader={u.actions}
          onEdit={canManage ? edit : undefined}
        />
      )}
      {editing && catalog.items && (
        <RoleForm
          session={session}
          role={editing === 'new' ? null : editing}
          // Só se oferece o que quem está editando tem.
          catalog={catalog.items.filter((permission) => permissions.has(permission))}
          onClose={() => setEditing(null)}
          onStale={roles.reload}
          onSaved={() => {
            setEditing(null);
            roles.reload();
          }}
        />
      )}
    </ListView>
  );
}

function RoleForm({
  session,
  role,
  catalog,
  onClose,
  onStale,
  onSaved,
}: {
  session: Session;
  role: Role | null;
  catalog: string[];
  onClose: () => void;
  onStale: () => void;
  onSaved: () => void;
}) {
  const [name, setName] = useState(role?.name ?? '');
  const [selected, setSelected] = useState<string[]>(role?.permissions ?? []);
  const [touched, setTouched] = useState(false);

  const { busy, error, submit } = useSubmit(
    async () => {
      if (role) {
        await session.request('PUT', `/roles/${role.id}`, { name, permissions: selected, version: role.version });
      } else {
        await session.request('POST', '/roles', { name, permissions: selected });
      }

      onSaved();
    },
    (failure) => {
      if ((failure as { code?: string }).code === 'role.version_conflict') {
        onStale();
      }

      return false;
    },
  );

  return (
    <Window title={role ? u.editRole : u.createRole} dirty={touched} onClose={onClose}>
      {(requestClose) => (
        <form onSubmit={submit} onChange={() => setTouched(true)}>
          <Field label={u.name} value={name} onChange={setName} required maxLength={80} />
          <fieldset>
            <legend>{u.permissions}</legend>
            {catalog.map((permission) => (
              <label key={permission} className="check">
                <input
                  type="checkbox"
                  checked={selected.includes(permission)}
                  onChange={(event) =>
                    setSelected((list) =>
                      event.target.checked ? [...list, permission] : list.filter((item) => item !== permission),
                    )
                  }
                />
                {u.labels[permission] ?? permission}
              </label>
            ))}
          </fieldset>
          <ErrorText message={error} />
          <Buttons busy={busy} onCancel={requestClose} />
        </form>
      )}
    </Window>
  );
}

function Buttons({ busy, onCancel }: { busy: boolean; onCancel: () => void }) {
  return (
    <div className="buttons">
      <button type="button" onClick={onCancel}>
        {t.common.cancel}
      </button>
      <button type="submit" className="primary" disabled={busy}>
        {busy ? t.common.saving : t.common.save}
      </button>
    </div>
  );
}
