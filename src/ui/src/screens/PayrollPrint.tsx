import { useCallback, useEffect, useRef, useState } from 'react';
import type { Session } from '../api/client';
import type { RunPayslips } from '../api/types';
import { ErrorText } from '../components/Field';
import { IconButton } from '../components/IconButton';
import { t } from '../i18n/pt-BR';
import { errorMessage } from '../lib/errors';
import { formatCnpj, formatCpf, formatMoney } from '../lib/format';
import { isPrintable, runPayslipView, unprinted } from '../lib/holerite';
import { latestOnly } from '../lib/latest';
import { PayslipDocument } from './PayslipDocument';

const h = t.holerite;
const p = t.payroll;

/** Os holerites de uma linha ou de todas, ou o resumo. */
export type PrintTarget = { kind: 'payslips'; employmentId?: string } | { kind: 'summary' };

export function PayrollPrint({
  session,
  runId,
  target,
  active,
  onBack,
}: {
  session: Session;
  runId: string;
  target: PrintTarget;
  active: boolean;
  onBack: () => void;
}) {
  const [run, setRun] = useState<RunPayslips | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [notice, setNotice] = useState<string | null>(null);
  const [memory, setMemory] = useState(false);
  const [latest] = useState(latestOnly);
  // No papel, os valores só aparecem depois de `print` reler a folha; o menu do navegador não passa por lá.
  const root = useRef<HTMLDivElement>(null);
  const unverify = useCallback(() => root.current?.removeAttribute('data-verified'), []);
  const one = target.kind === 'payslips' ? target.employmentId : undefined;

  const load = useCallback(async () => {
    latest.invalidate();
    unverify();
    setError(null);
    try {
      const result = await latest.run(() =>
        session.request<RunPayslips>('GET', `/payroll/runs/${runId}/payslips${one ? `?employmentId=${one}` : ''}`),
      );
      if (result) {
        setRun(result.value);
        return result.value;
      }
    } catch (failure) {
      setError(errorMessage(failure));
    }

    return null;
  }, [session, runId, one, latest, unverify]);

  // Ao voltar para a aba, o cadastro ou o movimento podem ter mudado.
  useEffect(() => {
    if (active) {
      void load();
    }
  }, [active, load]);

  const printable = run?.items.filter(isPrintable) ?? [];
  const left = run ? unprinted(run.items) : [];

  // Só vai para o papel o que ainda vale no momento de imprimir.
  async function print() {
    setNotice(null);
    const shown = JSON.stringify(run);
    const fresh = await load();
    if (!fresh) {
      return;
    }

    if (JSON.stringify(fresh) !== shown) {
      setNotice(h.changed);
      return;
    }

    const missing = unprinted(fresh.items).filter((entry) => !entry.expected);
    if (missing.length && !window.confirm(h.confirm(missing.map((entry) => `${entry.name}: ${entry.reason}`).join('\n')))) {
      return;
    }

    root.current?.setAttribute('data-verified', '');
    window.print();
  }

  useEffect(() => {
    window.addEventListener('afterprint', unverify);
    return () => window.removeEventListener('afterprint', unverify);
  }, [unverify]);

  // Ctrl+P faz o mesmo que o botão: relê antes de imprimir.
  useEffect(() => {
    if (!active) {
      return;
    }

    const onKey = (event: KeyboardEvent) => {
      if ((event.ctrlKey || event.metaKey) && !event.altKey && event.key.toLowerCase() === 'p') {
        event.preventDefault();
        if (!event.repeat && printable.length) {
          void print();
        }
      }
    };
    window.addEventListener('keydown', onKey);
    return () => window.removeEventListener('keydown', onKey);
  });

  return (
    <div className="payroll-print" ref={root}>
      <p className="print-only unverified-notice">{h.useButton}</p>
      <div className="toolbar">
        <h1>
          {target.kind === 'summary' ? h.summary : one ? h.action : h.all}
          {run && <span className="subtitle">{p.subtitle(run.competence, run.paymentMonth, run.company.legalName)}</span>}
        </h1>
        {target.kind === 'payslips' && run && <span className="count" role="status">{h.printCount(printable.length)}</span>}
        <IconButton label={h.back} icon="back" onClick={onBack} />
        <IconButton label={p.reload} icon="reload" onClick={() => void load()} />
        <IconButton label={h.print} icon="print" className="primary" disabled={!printable.length} onClick={() => void print()} />
      </div>
      {target.kind === 'payslips' && (
        <label className="check screen-only">
          <input type="checkbox" checked={memory} onChange={(event) => setMemory(event.target.checked)} />
          {h.memory}
        </label>
      )}
      <ErrorText message={error} />
      <div role="status">{notice && <p className="warning screen-only">{notice}</p>}</div>
      {!run && !error && <p role="status">{t.app.loading}</p>}
      {run && left.length > 0 && (
        <div className="warning screen-only">
          <p>{h.left(left.length)}</p>
          <ul>
            {left.map((entry) => (
              <li key={entry.id}>
                {entry.name}: {entry.reason}
              </li>
            ))}
          </ul>
        </div>
      )}
      {run && !printable.length && <p className="empty">{h.nothing}</p>}
      {run && target.kind === 'summary' && printable.length > 0 && <PayrollSummary run={run} />}
      {run &&
        target.kind === 'payslips' &&
        run.items.map((item) => {
          if (!item.payslip) {
            return null;
          }

          const view = runPayslipView(run, item, item.payslip);
          return <PayslipDocument key={item.employment.id} payslip={{ ...view, memory: memory ? view.memory : null }} />;
        })}
    </div>
  );
}

const amounts = ['earnings', 'deductions', 'inss', 'irrf', 'net', 'fgts'] as const;

/** Resumo por empregado. Os totais vêm da API; linha que não vale não mostra valores. */
export function PayrollSummary({ run }: { run: RunPayslips }) {
  const printable = run.items.filter(isPrintable);
  const missing = unprinted(run.items).filter((entry) => !entry.expected).length;

  return (
    <article className="payroll-summary">
      <h2>{h.summary}</h2>
      <p>
        <strong>{run.company.legalName}</strong> · {formatCnpj(run.company.cnpj)} · {p.competence} {run.competence} ·{' '}
        {p.paymentMonth} {run.paymentMonth}
      </p>
      <p className="warning">{h.notValidated}</p>
      {run.warnings.map(({ code }) => (
        <p key={code} className="warning">{p.notices[code] ?? code}</p>
      ))}
      {missing > 0 && <p className="warning">{h.partial(missing)}</p>}
      <table>
        <thead>
          <tr>
            <th scope="col">{p.employee}</th>
            <th scope="col">{h.situationName}</th>
            <th scope="col" className="number">{p.salary}</th>
            {amounts.map((key) => (
              <th key={key} scope="col" className="number">{p[key]}</th>
            ))}
          </tr>
        </thead>
        <tbody>
          {run.items.map((item) => {
            const stored = isPrintable(item) ? item.payslip : null;
            return (
              <tr key={item.employment.id}>
                <th scope="row">
                  {item.employment.name}
                  <small className="code"> {formatCpf(item.employment.cpf)}</small>
                </th>
                <td>
                  {stored
                    ? item.checked ? h.checked : h.unchecked
                    : unprinted([item])[0]!.reason}
                </td>
                <td className="number">{stored ? formatMoney(stored.salary) : '—'}</td>
                {amounts.map((key) => (
                  <td key={key} className="number">{stored ? formatMoney(stored.totals[key]) : '—'}</td>
                ))}
              </tr>
            );
          })}
        </tbody>
        <tfoot>
          <tr>
            <th scope="row" colSpan={3}>{h.totals(printable.length)}</th>
            {amounts.map((key) => (
              <td key={key} className="number">{formatMoney(run.totals[key])}</td>
            ))}
          </tr>
        </tfoot>
      </table>
    </article>
  );
}
