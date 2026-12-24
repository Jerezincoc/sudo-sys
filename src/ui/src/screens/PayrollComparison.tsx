import { useCallback, useEffect, useRef, useState, type KeyboardEvent } from 'react';
import type { Session } from '../api/client';
import type { ComparisonLine, ComparisonSide, RunComparison } from '../api/types';
import { ErrorText, Field } from '../components/Field';
import { IconButton } from '../components/IconButton';
import { t } from '../i18n/pt-BR';
import { filterComparison, parsePercent, signedMoney, signedPercent, staleCounts, type ComparisonFilter } from '../lib/comparison';
import { errorMessage } from '../lib/errors';
import { formatCpf, formatMoney } from '../lib/format';
import { latestOnly } from '../lib/latest';

const c = t.comparison;

export function PayrollComparison({
  session,
  runId,
  active,
  onBack,
}: {
  session: Session;
  runId: string;
  active: boolean;
  onBack: () => void;
}) {
  const [data, setData] = useState<RunComparison | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [changedOnly, setChangedOnly] = useState(false);
  const [percent, setPercent] = useState('');
  const [latest] = useState(latestOnly);
  const heading = useRef<HTMLHeadingElement>(null);
  const minPercent = parsePercent(percent);

  const load = useCallback(async () => {
    latest.invalidate();
    setError(null);
    try {
      const result = await latest.run(() => session.request<RunComparison>('GET', `/payroll/runs/${runId}/comparison`));
      if (result) {
        setData(result.value);
      }
    } catch (failure) {
      setError(errorMessage(failure));
    }
  }, [session, runId, latest]);

  // Ao voltar para a aba, o cadastro ou o movimento podem ter mudado.
  useEffect(() => {
    if (active) {
      void load();
    }
  }, [active, load]);

  useEffect(() => heading.current?.focus(), []);

  function onKeyDown(event: KeyboardEvent) {
    if (event.key === 'Escape' && !event.defaultPrevented) {
      event.preventDefault();
      onBack();
    }
  }

  return (
    <div className="payroll comparison" onKeyDown={onKeyDown}>
      <div className="toolbar">
        <h1 ref={heading} tabIndex={-1}>
          {c.title}
          {data && <span className="subtitle">{c.subtitle(data.competence, data.previous.competence)}</span>}
        </h1>
        <IconButton label={c.changedOnly} icon="changed" aria-pressed={changedOnly} onClick={() => setChangedOnly((value) => !value)} />
        <Field label={c.minPercent} value={percent} onChange={setPercent} inputMode="decimal" maxLength={10} className="percent" />
        <IconButton label={c.back} icon="back" shortcut="Esc" onClick={onBack} />
        <IconButton label={t.payroll.reload} icon="reload" onClick={() => void load()} />
      </div>
      <p className="warning">{t.payroll.warning}</p>
      <ErrorText message={error ?? (minPercent === undefined ? c.percentInvalid : null)} />
      {!data && !error && <p role="status">{t.app.loading}</p>}
      {data && <ComparisonReport data={data} changedOnly={changedOnly} minPercent={minPercent ?? null} />}
    </div>
  );
}

export function ComparisonReport({ data, changedOnly, minPercent }: { data: RunComparison } & ComparisonFilter) {
  const { competence, previous } = data;
  if (previous.status === 'missing') {
    return <p className="empty">{c.missing(previous.competence)}</p>;
  }

  const { shown, withoutPercent } = filterComparison(data.items, { changedOnly, minPercent });
  const stale = staleCounts(data.items);
  const sides = [
    [competence, stale.current],
    [previous.competence, stale.previous],
  ] as const;

  return (
    <>
      {previous.status === 'not_calculated' && <p className="warning">{c.notCalculated(previous.competence)}</p>}
      {sides.map(([month, counts]) => (
        <div key={month}>
          {counts.outdated > 0 && <p className="warning">{c.outdatedLines(month, counts.outdated)}</p>}
          {counts.blocked > 0 && <p className="warning">{c.blockedLines(month, counts.blocked)}</p>}
          {counts.notCalculated > 0 && <p className="warning">{c.notCalculatedLines(month, counts.notCalculated)}</p>}
        </div>
      ))}
      {data.leftOut > 0 && <p className="warning">{c.leftOut(data.leftOut)}</p>}
      <p role="status" className="count">{c.showing(shown.length, data.items.length)}</p>
      {withoutPercent > 0 && <p className="notice">{c.withoutPercent(withoutPercent)}</p>}
      {shown.length === 0 ? (
        <p className="empty">{t.payroll.noMatch}</p>
      ) : (
        <div className="comparison-table" tabIndex={0} role="region" aria-label={c.title}>
          <table>
            <caption className="sr-only">{c.subtitle(competence, previous.competence)}</caption>
            <thead>
              <tr>
                <th scope="col">{t.payroll.employee}</th>
                <th scope="col">{t.payroll.situation}</th>
                <th scope="col" className="number">{c.of(t.payroll.salary, previous.competence)}</th>
                <th scope="col" className="number">{c.of(t.payroll.salary, competence)}</th>
                <th scope="col" className="number">{c.of(t.payroll.net, previous.competence)}</th>
                <th scope="col" className="number money">{c.of(t.payroll.net, competence)}</th>
                <th scope="col" className="number">{c.difference}</th>
                <th scope="col" className="number">{c.percent}</th>
                <th scope="col">{t.payroll.dependents}</th>
                <th scope="col">{t.payroll.entries}</th>
              </tr>
            </thead>
            <tbody>
              {shown.map((line) => (
                <Row key={line.employment.id} line={line} />
              ))}
            </tbody>
          </table>
        </div>
      )}
    </>
  );
}

function Row({ line }: { line: ComparisonLine }) {
  const net = line.netDifference;
  return (
    <tr>
      <th scope="row">
        <span className="name">{line.employment.name}</span>
        <small className="code">{formatCpf(line.employment.cpf)}</small>
      </th>
      <td>
        {c.memberships[line.membership]}
        <small className="block">{line.changed === null ? c.unknown : line.changed ? c.changed : c.same}</small>
      </td>
      <Value side={line.previous} value={line.previous.salary} />
      <Value side={line.current} value={line.current.salary} />
      <Value side={line.previous} value={line.previous.net} />
      <Value side={line.current} value={line.current.net} money />
      <td className="number">{net ? signedMoney(net.amount) : c.noDifference}</td>
      <td className="number">{net?.percent == null ? c.noDifference : signedPercent(net.percent)}</td>
      <td>
        {line.previous.dependents ?? '—'} → {line.current.dependents ?? '—'}
      </td>
      <td>
        {line.dependentsChanged === null ? (
          c.noDifference
        ) : line.entries.length === 0 ? (
          c.sameEntries
        ) : (
          <ul>
            {line.entries.map((entry) => (
              <li key={`${entry.type} ${entry.description}`}>
                <strong>{entry.description}</strong> ({t.payroll.types[entry.type]}):{' '}
                {entry.before === null ? c.none : formatMoney(entry.before)} →{' '}
                {entry.after === null ? c.none : formatMoney(entry.after)}
                {entry.incidencesChanged && ` · ${c.incidencesChanged}`}
              </li>
            ))}
          </ul>
        )}
      </td>
    </tr>
  );
}

/** Sem resultado, diz por quê; nunca um zero. */
function Value({ side, value, money }: { side: ComparisonSide; value: number | null; money?: boolean }) {
  return (
    <td className={money ? 'number money' : 'number'}>
      {value === null ? c.states[side.state] : formatMoney(value)}
      {side.state === 'outdated' && <small className="block stale-value">{c.states.outdated}</small>}
    </td>
  );
}
