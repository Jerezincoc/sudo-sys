import { useState, type KeyboardEvent } from 'react';
import type { Session } from '../api/client';
import type { Company, Employee, Me } from '../api/types';
import { ErrorText } from '../components/Field';
import { t } from '../i18n/pt-BR';
import { errorMessage } from '../lib/errors';
import { Companies } from './Companies';
import { Employees } from './Employees';
import { PayslipTab } from './PayslipTab';

const HOME = 'companies';

/** Uma aba aberta: os empregados de uma empresa ou o holerite de um empregado. */
interface OpenTab {
  id: string;
  company: Company;
  employee?: Employee;
}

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
  const [error, setError] = useState<string | null>(null);
  const permissions = new Set(me.permissions);
  const tabs = [
    { id: HOME, label: t.companies.tab },
    ...open.map(({ id, company, employee }) => ({
      id,
      label: employee ? t.payslip.tab(employee.name) : t.employees.tab(company.legalName),
    })),
  ];

  function openTab(tab: OpenTab) {
    const already = open.some((item) => item.id === tab.id);
    if (!already) {
      setOpen((list) => [...list, tab]);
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
      <header className="appbar">
        <span className="brand">{t.app.name}</span>
        <span className="user">{me.displayName}</span>
        <button type="button" onClick={onChangePassword}>
          {t.shell.changePassword}
        </button>
        <button type="button" onClick={logout}>
          {t.shell.logout}
        </button>
      </header>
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
              <button type="button" className="quiet" aria-label={t.shell.closeTab(tab.label)} onClick={() => close(tab.id)}>
                ×
              </button>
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
            onSaved={(saved) =>
              setOpen((list) => list.map((tab) => (tab.company.id === saved.id ? { ...tab, company: saved } : tab)))
            }
          />
        </section>
        {open.map(({ id, company, employee }) => (
          <section
            key={id}
            role="tabpanel"
            id={`panel-${id}`}
            aria-labelledby={`tab-${id}`}
            tabIndex={-1}
            hidden={current !== id}
          >
            {employee ? (
              <PayslipTab session={session} employee={employee} />
            ) : (
              <Employees
                session={session}
                permissions={permissions}
                active={current === id}
                company={company}
                onOpenPayslip={(selected) => openTab({ id: `payslip-${selected.id}`, company, employee: selected })}
              />
            )}
          </section>
        ))}
      </main>
      <footer className="statusbar">{t.shell.keys}</footer>
    </div>
  );
}

/** Foca depois que o React desenhar. */
function focusSoon(id: string) {
  setTimeout(() => document.getElementById(id)?.focus());
}
