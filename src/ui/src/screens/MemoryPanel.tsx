import { useEffect, useState } from 'react';
import type { Session } from '../api/client';
import type { Calculation, SheetLine } from '../api/types';
import { ErrorText } from '../components/Field';
import { IconButton } from '../components/IconButton';
import { t } from '../i18n/pt-BR';
import { errorMessage } from '../lib/errors';
import { formatMoney } from '../lib/format';
import { MemorySteps } from './MemorySteps';

const p = t.payroll;
const m = p.memoryPanel;

/** Painel lateral, não modal, com a memória do resultado vigente da linha em foco. */
export function MemoryPanel({
  session,
  line,
  version,
  onClose,
}: {
  session: Session;
  line: SheetLine;
  /** Muda a cada leitura da folha: a situação do resultado pode ter mudado. */
  version: number;
  onClose: () => void;
}) {
  const [loaded, setLoaded] = useState<{ id: string; data: Calculation } | null>(null);
  const [error, setError] = useState<string | null>(null);
  const id = line.calculationId;

  useEffect(() => {
    let current = true;
    setError(null);
    if (id) {
      session.request<Calculation>('GET', `/payroll/calculations/${id}`).then(
        (data) => current && setLoaded({ id, data }),
        (failure) => current && setError(errorMessage(failure)),
      );
    }

    return () => {
      current = false;
    };
  }, [session, id, version]);

  // Nunca mostrar o resultado de outra linha enquanto o desta chega.
  const data = loaded && loaded.id === id ? loaded.data : null;

  return (
    <aside className="card memory-panel" aria-label={p.memory}>
      <header>
        <h2>{line.employment.name}</h2>
        <IconButton label={m.close} icon="close" shortcut="Esc" onClick={onClose} />
      </header>
      <ErrorText message={error} />
      {!id && <p>{m.none}</p>}
      {id && !data && !error && <p role="status">{t.app.loading}</p>}
      {data && (
        <>
          <p className={data.status === 'current' ? 'notice' : 'warning'}>{m.status[data.status]}</p>
          <dl>
            <div>
              <dt>{data.inputs.monthSalaryInformed ? m.monthSalary : m.salary}</dt>
              <dd>{formatMoney(data.inputs.salary)}</dd>
            </div>
            <div>
              <dt>{m.dependents}</dt>
              <dd>{data.inputs.dependents}</dd>
            </div>
          </dl>
          <table className="memory">
            <caption>{m.lines}</caption>
            <thead>
              <tr>
                <th scope="col">{p.description}</th>
                <th scope="col" className="number">{p.earnings}</th>
                <th scope="col" className="number">{p.deductions}</th>
              </tr>
            </thead>
            <tbody>
              {data.lines.map((row, index) => {
                const earning = row.kind === 'salary' || row.kind === 'earning';
                const incidences = (['inss', 'irrf', 'fgts'] as const).filter((tax) => row[tax]).map((tax) => t.payslip.taxes[tax]);
                return (
                  <tr key={index}>
                    <td>
                      {row.description ?? t.payslip.lines[row.kind as 'salary' | 'inss' | 'irrf']}
                      {row.description !== null && (
                        <small className="hint"> · {m.incidences}: {incidences.join(', ') || '—'}</small>
                      )}
                    </td>
                    <td className="number">{earning && formatMoney(row.amount)}</td>
                    <td className="number">{!earning && formatMoney(row.amount)}</td>
                  </tr>
                );
              })}
              <tr>
                <th scope="row">{p.net}</th>
                <td className="number" colSpan={2}>R$ {formatMoney(data.totals.net)}</td>
              </tr>
            </tbody>
          </table>
          <dl>
            {(['inss', 'irrf', 'fgts'] as const).map((tax) => (
              <div key={tax}>
                <dt>{`${m.bases} ${t.payslip.taxes[tax]}`}</dt>
                <dd>{formatMoney(data.bases[tax])}</dd>
              </div>
            ))}
          </dl>
          <MemorySteps memory={data.memory} />
          <p className="hint">{m.rounding(data.rounding.decimals)}</p>
          <ul>
            {data.tables.map((table) => (
              <li key={table.tax}>
                {t.payslip.table(t.payslip.taxes[table.tax], table.effectiveFrom, table.source)}
                <strong> {t.payslip.unverified}</strong>
              </li>
            ))}
          </ul>
        </>
      )}
    </aside>
  );
}
