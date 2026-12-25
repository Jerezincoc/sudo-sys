import { useCallback, useEffect, useRef, useState, type KeyboardEvent } from 'react';
import type { Session } from '../api/client';
import type { CopyOutcome, PreviousEntries } from '../api/types';
import { ErrorText } from '../components/Field';
import { IconButton } from '../components/IconButton';
import { t } from '../i18n/pt-BR';
import { errorMessage } from '../lib/errors';
import { formatCpf, formatMoney } from '../lib/format';
import { latestOnly } from '../lib/latest';

const c = t.copyEntries;
const p = t.payroll;

export function PayrollCopy({
  session,
  runId,
  onCopied,
  onBack,
}: {
  session: Session;
  runId: string;
  onCopied: () => void;
  onBack: () => void;
}) {
  const [data, setData] = useState<PreviousEntries | null>(null);
  const [selected, setSelected] = useState<ReadonlySet<string>>(new Set());
  const [error, setError] = useState<string | null>(null);
  const [notice, setNotice] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const [latest] = useState(latestOnly);
  const heading = useRef<HTMLHeadingElement>(null);
  const path = `/payroll/runs/${runId}/previous-entries`;

  const load = useCallback(async () => {
    latest.invalidate();
    try {
      const result = await latest.run(() => session.request<PreviousEntries>('GET', path));
      if (result) {
        setData(result.value);
        setSelected(new Set());
      }
    } catch (failure) {
      setError(errorMessage(failure));
    }
  }, [session, path, latest]);

  useEffect(() => {
    heading.current?.focus();
    void load();
  }, [load]);

  const chosen = data?.items.filter((item) => !item.skip && selected.has(item.employment.id)) ?? [];

  async function copy() {
    setBusy(true);
    setError(null);
    setNotice(null);
    try {
      const outcome = await session.request<CopyOutcome>('POST', path, {
        items: chosen.map((item) => ({ employmentId: item.employment.id, sourceVersion: item.sourceVersion })),
      });
      const name = (id: string) => data?.items.find((item) => item.employment.id === id)?.employment.name ?? id;
      setNotice(
        [
          c.done(outcome.copied.length),
          ...outcome.skipped.map((item) => `${name(item.employmentId)}: ${c.skips[item.reason]}.`),
        ].join(' '),
      );
    } catch (failure) {
      setError(errorMessage(failure));
    } finally {
      // Mesmo sem resposta, algo pode ter sido gravado.
      onCopied();
      setBusy(false);
      await load();
      heading.current?.focus();
    }
  }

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
          {data && <span className="subtitle">{c.from(data.previousCompetence)}</span>}
        </h1>
        <IconButton label={p.otherBack} icon="back" shortcut="Esc" onClick={onBack} />
        <IconButton
          label={p.reload}
          icon="reload"
          onClick={() => {
            setError(null);
            void load();
          }}
        />
      </div>
      <p className="warning">{c.warning}</p>
      <ErrorText message={error} />
      <div role="status">{notice && <p className="notice">{notice}</p>}</div>
      {!data && !error && <p role="status">{t.app.loading}</p>}
      {data && <CopyPreview data={data} selected={selected} onSelect={setSelected} />}
      {data?.items.some((item) => !item.skip) && (
        <button type="button" className="primary" disabled={busy || chosen.length === 0} onClick={() => void copy()}>
          {c.apply(chosen.length)}
        </button>
      )}
    </div>
  );
}

export function CopyPreview({
  data,
  selected,
  onSelect,
}: {
  data: PreviousEntries;
  selected: ReadonlySet<string>;
  onSelect: (selected: ReadonlySet<string>) => void;
}) {
  if (!data.previousRunId) {
    return <p className="empty">{t.comparison.missing(data.previousCompetence)}</p>;
  }

  if (!data.items.length) {
    return <p className="empty">{c.nothing(data.previousCompetence)}</p>;
  }

  const eligible = data.items.filter((item) => !item.skip).map((item) => item.employment.id);
  const answer = (value: boolean) => (value ? p.yes : p.no);
  function toggle(id: string, on: boolean) {
    const next = new Set(selected);
    if (on) {
      next.add(id);
    } else {
      next.delete(id);
    }

    onSelect(next);
  }

  return (
    <>
      {eligible.length > 0 && (
        <label className="check">
          <input
            type="checkbox"
            checked={eligible.every((id) => selected.has(id))}
            onChange={(event) => onSelect(new Set(event.target.checked ? eligible : []))}
          />
          {c.all(eligible.length)}
        </label>
      )}
      <div className="comparison-table">
        <table>
          <caption className="sr-only">{c.from(data.previousCompetence)}</caption>
          <thead>
            <tr>
              <th scope="col">{c.choose}</th>
              <th scope="col">{p.employee}</th>
              <th scope="col">{p.entries}</th>
              <th scope="col">{p.situation}</th>
            </tr>
          </thead>
          <tbody>
            {data.items.map((item) => (
              <tr key={item.employment.id}>
                <td>
                  <input
                    type="checkbox"
                    aria-label={c.pick(item.employment.name)}
                    disabled={!!item.skip}
                    checked={!item.skip && selected.has(item.employment.id)}
                    onChange={(event) => toggle(item.employment.id, event.target.checked)}
                  />
                </td>
                <th scope="row">
                  <span className="name">{item.employment.name}</span>
                  <small className="code">{formatCpf(item.employment.cpf)}</small>
                </th>
                <td>
                  <ul>
                    {item.entries.map((entry, index) => (
                      <li key={index}>
                        <strong>{entry.description}</strong> ({p.types[entry.type]}): {formatMoney(entry.amount)}
                        <small className="block">
                          {`INSS: ${answer(entry.inss)} · IRRF: ${answer(entry.irrf)} · FGTS: ${answer(entry.fgts)}`}
                        </small>
                      </li>
                    ))}
                  </ul>
                </td>
                <td>{item.skip ? c.skips[item.skip] : c.ready}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
    </>
  );
}
