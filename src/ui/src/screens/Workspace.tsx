import { useState, type KeyboardEvent } from 'react';
import type { Session } from '../api/client';
import type { Me } from '../api/types';
import { ErrorText } from '../components/Field';
import { IconButton } from '../components/IconButton';
import { t } from '../i18n/pt-BR';
import { errorMessage } from '../lib/errors';
import { afterCompanySaved, afterEmployeeSaved, type OpenTab } from '../lib/tabs';
import { Companies } from './Companies';
import { Employees } from './Employees';
import { PayrollTab } from './PayrollTab';
import { PayslipTab } from './PayslipTab';
import { Rubrics } from './Rubrics';
import { r } from '../i18n/pt-BR.rubrics';
import { Users } from './Users';
import { u } from '../i18n/pt-BR.users';

const HOME = 'companies';
const USERS = 'users';
const RUBRICS = 'rubrics';

/** Abas de trabalho: cada uma continua montada e guarda o próprio estado ao trocar. */
export function Workspace({
  session,
  me,
  onLoggedOut,
  onChangePassword,
}: {
  session: Session;
  me: Me;
  onLoggedOut: () => void;
  onChangePassword: () => void;
}) {
  const [open, setOpen] = useState<OpenTab[]>([]);
  const [current, setCurrent] = useState(HOME);
  const [usersOpen, setUsersOpen] = useState(false);
  const [rubricsOpen, setRubricsOpen] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [savedAt, setSavedAt] = useState<string | null>(null);
  const permissions = new Set(me.permissions);
  const tabs = [
    { id: HOME, label: t.companies.tab },
    ...(usersOpen ? [{ id: USERS, label: u.tab }] : []),
    ...(rubricsOpen ? [{ id: RUBRICS, label: r.tab }] : []),
    ...open.map(({ id, company, employee, payroll }) => ({
      id,
      label: employee
        ? t.payslip.tab(employee.name)
        : payroll
          ? t.payroll.tab(company.legalName, payroll.competence)
          : t.employees.tab(company.legalName),
    })),
  ];

  function openTab(tab: Omit<OpenTab, 'stamp'>) {
    const already = open.some((item) => item.id === tab.id);
    if (!already) {
      setOpen((list) => [...list, { ...tab, stamp: 0 }]);
    }

    setCurrent(tab.id);
    // O holerite novo foca o próprio primeiro campo.
    if (already || !tab.employee) {
      focusSoon(`panel-${tab.id}`);
    }
  }

  function close(id: string) {
    const previous = tabs[tabs.findIndex((tab) => tab.id === id) - 1]!.id;
    setOpen((list) => list.filter((tab) => tab.id !== id));
    if (id === USERS) {
      setUsersOpen(false);
    }

    if (id === RUBRICS) {
      setRubricsOpen(false);
    }

    if (current === id) {
      setCurrent(previous);
    }

    focusSoon(`tab-${previous}`);
  }

  function onTabKey(event: KeyboardEvent, index: number) {
    const id = tabs[index]!.id;
    if (event.key === 'Delete' && id !== HOME) {
      event.preventDefault();
      close(id);
      return;
    }

    const next = { ArrowRight: index + 1, ArrowLeft: index - 1, Home: 0, End: tabs.length - 1 }[event.key];
    if (next !== undefined) {
      event.preventDefault();
      const target = tabs[(next + tabs.length) % tabs.length]!.id;
      setCurrent(target);
      focusSoon(`tab-${target}`);
    }
  }

  function markSaved() {
    setSavedAt(new Date().toLocaleTimeString('pt-BR', { hour: '2-digit', minute: '2-digit' }));
  }

  async function logout() {
    try {
      await session.logout();
      onLoggedOut();
    } catch (failure) {
      // Sem confirmação do servidor a sessão continua válida: avisa em vez de fingir que saiu.
      setError(errorMessage(failure));
    }
  }

  return (
    <div className="shell">
      <a className="skip" href="#content">
        {t.app.skipToContent}
      </a>
      <nav className="rail" aria-label={t.shell.modules}>
        <IconButton
          label={t.companies.tab}
          icon="companies"
          side="right"
          aria-current={current === HOME ? 'page' : undefined}
          onClick={() => {
            setCurrent(HOME);
            focusSoon(`panel-${HOME}`);
          }}
        />
        {permissions.has('identity.users.view') && (
          <IconButton
            label={u.tab}
            icon="users"
            side="right"
            aria-current={current === USERS ? 'page' : undefined}
            onClick={() => {
              setUsersOpen(true);
              setCurrent(USERS);
              focusSoon(`panel-${USERS}`);
            }}
          />
        )}
        {permissions.has('payroll.rubrics.view') && (
          <IconButton
            label={r.tab}
            icon="rubrics"
            side="right"
            aria-current={current === RUBRICS ? 'page' : undefined}
            onClick={() => {
              setRubricsOpen(true);
              setCurrent(RUBRICS);
              focusSoon(`panel-${RUBRICS}`);
            }}
          />
        )}
        <div className="rail-end">
          <IconButton label={t.shell.changePassword} icon="password" side="right" onClick={onChangePassword} />
          <IconButton label={t.shell.logout} icon="logout" side="right" onClick={logout} />
        </div>
      </nav>
      <div className="tabs" role="tablist" aria-label={t.shell.tabs}>
        {tabs.map((tab, index) => (
          <div key={tab.id} className="tab" data-selected={tab.id === current || undefined}>
            <button
              type="button"
              role="tab"
              id={`tab-${tab.id}`}
              aria-selected={tab.id === current}
              aria-controls={`panel-${tab.id}`}
              tabIndex={tab.id === current ? 0 : -1}
              onClick={() => setCurrent(tab.id)}
              onKeyDown={(event) => onTabKey(event, index)}
            >
              {tab.label}
            </button>
            {tab.id !== HOME && (
              <IconButton label={t.shell.closeTab(tab.label)} icon="close" className="quiet" onClick={() => close(tab.id)} />
            )}
          </div>
        ))}
      </div>
      <main id="content" tabIndex={-1}>
        <ErrorText message={error} />
        <section role="tabpanel" id={`panel-${HOME}`} aria-labelledby={`tab-${HOME}`} tabIndex={-1} hidden={current !== HOME}>
          <Companies
            session={session}
            permissions={permissions}
            active={current === HOME}
            onOpenEmployees={(company) => openTab({ id: company.id, company })}
            onOpenPayroll={(company) => openTab({ id: `payroll-${company.id}`, company, payroll: {} })}
            onSaved={(saved) => {
              markSaved();
              setOpen((list) => afterCompanySaved(list, saved));
            }}
          />
        </section>
        {usersOpen && (
          <section role="tabpanel" id={`panel-${USERS}`} aria-labelledby={`tab-${USERS}`} tabIndex={-1} hidden={current !== USERS}>
            <Users session={session} permissions={permissions} active={current === USERS} />
          </section>
        )}
        {rubricsOpen && (
          <section role="tabpanel" id={`panel-${RUBRICS}`} aria-labelledby={`tab-${RUBRICS}`} tabIndex={-1} hidden={current !== RUBRICS}>
            <Rubrics session={session} permissions={permissions} active={current === RUBRICS} />
          </section>
        )}
        {open.map(({ id, company, employee, payroll, stamp }) => (
          <section
            key={id}
            role="tabpanel"
            id={`panel-${id}`}
            aria-labelledby={`tab-${id}`}
            tabIndex={-1}
            hidden={current !== id}
          >
            {employee ? (
              <PayslipTab session={session} employee={employee} stamp={stamp} />
            ) : payroll ? (
              <PayrollTab
                session={session}
                permissions={permissions}
                company={company}
                active={current === id}
                onCompetence={(competence) =>
                  setOpen((list) => list.map((tab) => (tab.id === id ? { ...tab, payroll: { competence } } : tab)))
                }
              />
            ) : (
              <Employees
                session={session}
                permissions={permissions}
                active={current === id}
                company={company}
                onSaved={(saved) => {
                  markSaved();
                  setOpen((list) => afterEmployeeSaved(list, saved));
                }}
                onOpenPayslip={(selected) => openTab({ id: `payslip-${selected.id}`, company, employee: selected })}
              />
            )}
          </section>
        ))}
      </main>
      <footer className="statusbar">
        <span role="status">{savedAt && t.shell.savedAt(savedAt)}</span>
        <span>{open.some((tab) => tab.id === current && tab.payroll) ? t.shell.payrollKeys : t.shell.keys}</span>
        <span className="who">
          {t.app.name} · {me.displayName}
        </span>
      </footer>
    </div>
  );
}

/** Foca depois que o React desenhar. */
function focusSoon(id: string) {
  setTimeout(() => document.getElementById(id)?.focus());
}
