import { useCallback, useEffect, useRef, useState, type KeyboardEvent } from 'react';
import { ApiError, type Session } from '../api/client';
import type { CalculationSummary, SheetLine, SheetPage } from '../api/types';
import { DataTable, Pager, type Action, type Column } from '../components/DataTable';
import { ErrorText } from '../components/Field';
import type { IconName } from '../components/Icon';
import { IconButton, Signal } from '../components/IconButton';
import { t } from '../i18n/pt-BR';
import { errorMessage } from '../lib/errors';
import { formatCnpj, formatCpf, formatMoney } from '../lib/format';
import { latestOnly } from '../lib/latest';
import { calculationKeys, canCheck, loadAllLines, markChecked, matchesFilter, MAX_PAGE_SIZE, type Filter } from '../lib/payroll';
import { calculationNotice, lineTotals } from '../lib/sheet';
import { MemoryPanel } from './MemoryPanel';
import { MovementWindow } from './MovementWindow';
import { PayrollComparison } from './PayrollComparison';
import { PayrollCopy } from './PayrollCopy';
import { PayrollPrint, type PrintTarget } from './PayrollPrint';

const p = t.payroll;

const FILTERS: [Filter, IconName][] = [
  ['all', 'list'],
  ['toCheck', 'check'],
  ['blocked', 'blocked'],
  ['outdated', 'outdated'],
  ['warnings', 'warning'],
];

type Row = SheetLine & { id: string };

export function PayrollSheet({
  session,
  permissions,
  runId,
  active,
  onBack,
}: {
  session: Session;
  permissions: ReadonlySet<string>;
  runId: string;
  active: boolean;
  onBack: () => void;
}) {
  const canEdit = permissions.has('payroll.runs.edit');
  const canCalculate = permissions.has('payroll.runs.calculate');
  const canConfirm = permissions.has('payroll.runs.check');
  const canPrint = permissions.has('payroll.payslips.view');
  const [printing, setPrinting] = useState<PrintTarget | null>(null);
  const returnTo = useRef<string | null>(null);
  const [view, setView] = useState<'comparison' | 'copy' | null>(null);
  const beforeView = useRef<HTMLElement | null>(null);
  const [page, setPage] = useState(1);
  const [filter, setFilter] = useState<Filter>('all');
  const [sheet, setSheet] = useState<SheetPage | null>(null);
  const [version, setVersion] = useState(0);
  const [error, setError] = useState<string | null>(null);
  const [notice, setNotice] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const [editing, setEditing] = useState<Row | null>(null);
  const [memoryOpen, setMemoryOpen] = useState(false);
  const [current, setCurrent] = useState<string | null>(null);
  const [latest] = useState(latestOnly);
  const [keys] = useState(() => calculationKeys());
  const busyRef = useRef(false);
  const filtered = filter !== 'all';

  const load = useCallback(async () => {
    latest.invalidate();
    const read = (number: number, size?: number) =>
      session.request<SheetPage>('GET', `/payroll/runs/${runId}?page=${number}${size ? `&pageSize=${size}` : ''}`);
    try {
      const result = await latest.run(() => (filtered ? loadAllLines((number) => read(number, MAX_PAGE_SIZE)) : read(page)));
      if (result) {
        setSheet(result.value);
        setVersion((value) => value + 1);
      }
    } catch (failure) {
      setError(errorMessage(failure));
    }
  }, [session, runId, page, filtered, latest]);

  // Ao voltar para a aba (ou da impressão), o cadastro pode ter mudado: a situação é recalculada na leitura.
  const shownSheet = active && !printing && !view;
  useEffect(() => {
    if (shownSheet) {
      void load();
    }
  }, [shownSheet, load]);

  useEffect(() => {
    if (!printing && returnTo.current) {
      document.querySelector<HTMLElement>(`tr[data-line="${returnTo.current}"]`)?.focus();
      returnTo.current = null;
    }
  }, [printing]);

  function open(next: 'comparison' | 'copy') {
    beforeView.current = document.activeElement as HTMLElement | null;
    setView(next);
  }

  useEffect(() => {
    if (!view && beforeView.current) {
      beforeView.current.focus();
      beforeView.current = null;
    }
  }, [view]);

  const calculate = useCallback(
    async (employmentIds: string[] | null) => {
      try {
        const summary = await session.request<CalculationSummary>('POST', `/payroll/runs/${runId}/calculate`, {
          idempotencyKey: keys.for(employmentIds),
          ...(employmentIds && { employmentIds }),
        });
        keys.done();
        return summary;
      } catch (failure) {
        // Sem resposta, a mesma chave serve para repetir; recusado ou falho, o próximo pedido é novo.
        if (!(failure instanceof ApiError) || failure.status !== 0) {
          keys.done();
        }

        throw failure;
      }
    },
    [session, runId, keys],
  );

  const report = (summary: CalculationSummary) => setNotice(calculationNotice(summary));

  async function run(employmentIds: string[] | null) {
    if (busyRef.current) {
      return;
    }

    busyRef.current = true;
    setBusy(true);
    setError(null);
    setNotice(null);
    try {
      report(await calculate(employmentIds));
    } catch (failure) {
      setError(errorMessage(failure));
    } finally {
      busyRef.current = false;
      setBusy(false);
      await load();
    }
  }

  function setCheck(line: Row, checked: boolean) {
    setError(null);
    setNotice(null);
    // Respostas pedidas antes desta marca não podem apagá-la da tela.
    latest.invalidate();
    setSheet((value) => value && markChecked(value, line.id, checked));
    session.request(checked ? 'PUT' : 'DELETE', `/payroll/calculations/${line.calculationId}/check`).then(
      () => load(),
      (failure) => {
        setError(errorMessage(failure));
        void load();
      },
    );
  }

  if (!sheet) {
    return (
      <>
        <ErrorText message={error} />
        {error ? <button type="button" onClick={() => void load()}>{t.app.retry}</button> : <p role="status">{t.app.loading}</p>}
      </>
    );
  }

  const rows: Row[] = sheet.items.map((line) => ({ ...line, id: line.employment.id }));
  const shown = rows.filter((line) => matchesFilter(line, filter));
  const focusedLine = shown.find((line) => line.id === current) ?? shown[0];
  const { counts, totals } = sheet;

  // A linha do mês da saída é só informativa: sem movimento, cálculo, conferência nem holerite.
  const edit = (line: Row) => {
    if (line.situation === 'termination') {
      setNotice(p.terminationValues);
    } else {
      setEditing(line);
    }
  };

  const actions: Action<Row>[] = [];
  if (canEdit) {
    actions.push({ label: p.movement, icon: 'edit', keyHint: 'Enter', disabled: isTermination, run: edit });
  }

  if (canConfirm) {
    actions.push({
      label: (line) => (line.checked ? p.uncheck : p.check),
      icon: 'check',
      keyHint: t.common.spaceKey,
      disabled: (line) => !line.checked && !canCheck(line),
      run: (line) => setCheck(line, !line.checked),
    });
  }

  if (canPrint) {
    actions.push({
      label: t.holerite.action,
      icon: 'payslip',
      shortcut: 'h',
      // Impedida, não calculada ou fora da folha: não há holerite.
      disabled: (line) => line.situation !== 'current' && line.situation !== 'outdated',
      run: (line) => {
        returnTo.current = line.id;
        setPrinting({ kind: 'payslips', employmentId: line.id });
      },
    });
  }

  actions.push({ label: p.memory, icon: 'memory', shortcut: 'm', run: () => setMemoryOpen((open) => !open) });
  if (canCalculate) {
    actions.push({ label: p.calculateLine, icon: 'calculate', shortcut: 'c', disabled: isTermination, run: (line) => void run([line.id]) });
  }

  // Espaço só confere (desfazer é no botão): repetir a tecla não desmarca nada.
  function onKeyDown(event: KeyboardEvent) {
    const target = event.target as HTMLElement;
    if (event.key === 'Escape' && memoryOpen && !event.defaultPrevented && !target.closest('dialog')) {
      setMemoryOpen(false);
      return;
    }

    const key = event.key.toLowerCase();
    const next = key === 'a' ? 'comparison' : key === 'l' && canEdit ? 'copy' : null;
    if (next && !event.ctrlKey && !event.metaKey && !event.altKey && !target.closest('input, select, textarea, dialog')) {
      event.preventDefault();
      open(next);
      return;
    }

    if (event.key !== ' ' || !canConfirm || target.closest('button, input, select, dialog')) {
      return;
    }

    const row = target.closest<HTMLTableRowElement>('tr[data-line]');
    const line = shown.find((item) => item.id === row?.dataset.line);
    if (!row || !line) {
      return;
    }

    event.preventDefault();
    if (event.repeat) {
      return;
    }

    if (!line.checked && !canCheck(line)) {
      setNotice(isTermination(line) ? p.terminationValues : p.cannotCheck(line.employment.name));
      return;
    }

    // Primeiro desce, depois marca: num filtro, a linha conferida sai da lista.
    (row.nextElementSibling as HTMLElement | null)?.focus();
    if (!line.checked) {
      setCheck(line, true);
    }
  }

  const amount = (header: string, value: (line: Row) => number | undefined, money?: boolean): Column<Row> => ({
    header,
    className: money ? 'number money' : 'number',
    cell: (line) => {
      const number = value(line);
      return number === undefined ? '—' : formatMoney(number);
    },
  });
  const tabIndex = (line: Row) => (line.id === focusedLine?.id ? 0 : -1);

  const columns: Column<Row>[] = [
    {
      header: p.situation,
      className: 'situation',
      cell: (line) => {
        const [icon, name] = situationOf(line);
        return <Signal icon={icon} label={p.situations[name]} className={name} tabIndex={tabIndex(line)} />;
      },
    },
    {
      header: p.employee,
      cell: (line) => (
        <>
          <span className="name">{line.employment.name}</span>
          <small className="code">{formatCpf(line.employment.cpf)}</small>
          {isTermination(line) && <small className="hint">{p.terminationNote}</small>}
        </>
      ),
    },
    amount(p.salary, (line) =>
      isTermination(line) ? undefined : (line.movement.monthSalary ?? line.employment.baseSalary)),
    amount(p.earnings, (line) => lineTotals(line)?.earnings),
    amount(p.deductions, (line) => lineTotals(line)?.deductions),
    amount(p.inss, (line) => lineTotals(line)?.inss),
    amount(p.irrf, (line) => lineTotals(line)?.irrf),
    amount(p.net, (line) => lineTotals(line)?.net, true),
    amount(p.fgts, (line) => lineTotals(line)?.fgts),
    {
      header: p.alerts,
      cell: (line) => {
        const notices = noticesOf(line);
        return notices.length ? (
          <Signal icon="warning" label={notices.join(' ')} className="alerts" tabIndex={tabIndex(line)} />
        ) : null;
      },
    },
  ];

  const badge: Partial<Record<Filter, number>> = {
    toCheck: counts.lines - counts.offPayroll - counts.termination - counts.checked,
    blocked: counts.blocked,
    outdated: counts.outdated,
  };

  return (
    <>
    {printing && (
      <PayrollPrint session={session} runId={runId} target={printing} active={active} onBack={() => setPrinting(null)} />
    )}
    {view === 'comparison' && <PayrollComparison session={session} runId={runId} active={active} onBack={() => setView(null)} />}
    {view === 'copy' && <PayrollCopy session={session} runId={runId} onCopied={() => {
      keys.done();
      void load();
    }} onBack={() => setView(null)} />}
    <div className="payroll" hidden={!!printing || !!view} onKeyDown={onKeyDown}>
      <div className="toolbar">
        <h1>
          {p.title}
          <span className="subtitle" title={formatCnpj(sheet.company.cnpj)}>
            {p.subtitle(sheet.competence, sheet.paymentMonth, sheet.company.legalName)}
          </span>
        </h1>
        <span className="count" role="status">{p.progress(counts.checked, counts.lines - counts.offPayroll - counts.termination)}</span>
        <div className="filters" role="group" aria-label={p.filters}>
          {FILTERS.map(([name, icon]) => (
            <span key={name} className="filter">
              <IconButton
                label={badge[name] === undefined ? p.filter[name] : p.filterCount(p.filter[name], badge[name])}
                icon={icon}
                aria-pressed={filter === name}
                onClick={() => {
                  setFilter(name);
                  setPage(1);
                }}
              />
              {!!badge[name] && <span aria-hidden="true">{badge[name]}</span>}
            </span>
          ))}
        </div>
        {canPrint && (
          <>
            <IconButton label={t.holerite.all} icon="payslip" onClick={() => setPrinting({ kind: 'payslips' })} />
            <IconButton label={t.holerite.summary} icon="summary" onClick={() => setPrinting({ kind: 'summary' })} />
          </>
        )}
        <IconButton label={t.comparison.action} icon="compare" shortcut="A" aria-keyshortcuts="a" onClick={() => open('comparison')} />
        {canEdit && (
          <IconButton label={t.copyEntries.action} icon="copy" shortcut="L" aria-keyshortcuts="l" onClick={() => open('copy')} />
        )}
        <IconButton label={p.otherRun} icon="back" onClick={onBack} />
        <IconButton label={p.reload} icon="reload" onClick={() => void load()} />
        {canCalculate && (
          <IconButton label={p.calculateAll} icon="calculate" className="primary" disabled={busy} onClick={() => void run(null)} />
        )}
      </div>
      <p className="warning">{p.warning}</p>
      {sheet.warnings.map(({ code }) => (
        <p key={code} className="warning">{p.notices[code] ?? code}</p>
      ))}
      {sheet.state === 'calculating' && !busy && <p className="warning">{p.calculating}</p>}
      <ErrorText message={error} />
      <div role="status">{notice && <p className="notice">{notice}</p>}</div>
      {sheet.total === 0 && <p className="empty">{p.empty}</p>}
      {sheet.total > 0 && shown.length === 0 && <p className="empty">{p.noMatch}</p>}
      {shown.length > 0 && (
        <DataTable
          caption={p.tab(sheet.company.legalName, sheet.competence)}
          rows={shown}
          columns={columns}
          actions={actions}
          actionsHeader={p.actions}
          onEdit={canEdit ? edit : undefined}
          onActive={(line) => setCurrent(line.id)}
          rowProps={(line) => ({
            'data-line': line.id,
            'data-checked': line.checked || undefined,
            'data-situation': situationOf(line)[1],
          })}
          aside={(line) =>
            memoryOpen ? (
              <MemoryPanel session={session} line={line} version={version} onClose={() => setMemoryOpen(false)} />
            ) : null
          }
          footer={
            <tr>
              <th scope="row" colSpan={3}>{p.totals(counts.current, counts.outdated)}</th>
              {(['earnings', 'deductions', 'inss', 'irrf', 'net', 'fgts'] as const).map((key) => (
                <td key={key} className={key === 'net' ? 'number money' : 'number'}>{formatMoney(totals[key])}</td>
              ))}
              <td colSpan={2} />
            </tr>
          }
        />
      )}
      {!filtered && (
        <Pager page={page} pages={Math.max(1, Math.ceil(sheet.total / sheet.pageSize))} onChange={setPage} />
      )}
      {focusedLine && (
        <p className="line-detail" aria-live="polite">
          <span className="sr-only">{p.lineDetail}: </span>
          <strong>{focusedLine.employment.name}</strong> · {p.situations[situationOf(focusedLine)[1]]}
          {noticesOf(focusedLine).map((text) => ` · ${text}`)}
        </p>
      )}
      {editing && (
        <MovementWindow
          session={session}
          runId={runId}
          competence={sheet.competence}
          line={editing}
          calculate={canCalculate ? (id) => calculate([id]) : null}
          onSaved={() => {
            keys.done();
            void load();
          }}
          onStale={() => void load()}
          onDone={(summary) => {
            setEditing(null);
            setError(null);
            if (summary) report(summary);
            void load();
          }}
          onClose={() => setEditing(null)}
        />
      )}
    </div>
    </>
  );
}

const isTermination = (line: SheetLine) => line.situation === 'termination';

function situationOf(line: SheetLine): [IconName, keyof typeof p.situations] {
  if (line.situation === 'termination') return ['summary', 'termination'];
  if (line.movement.offPayroll) return ['offPayroll', 'offPayroll'];
  if (line.checked) return ['check', 'checked'];
  const icons = { current: 'calculated', outdated: 'outdated', blocked: 'blocked', not_calculated: 'pending' } as const;
  return [icons[line.situation], line.situation];
}

function noticesOf(line: SheetLine): string[] {
  const codes = new Set([...line.impediments, ...line.warnings].map(({ code }) => code));
  return [...codes].map((code) => p.notices[code] ?? t.errors.codes[code] ?? code);
}
