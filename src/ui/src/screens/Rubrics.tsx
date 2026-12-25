import { useCallback, useEffect, useId, useState } from 'react';
import type { Session } from '../api/client';
import { DataTable, type Action } from '../components/DataTable';
import { ErrorText, Field } from '../components/Field';
import { ListView } from '../components/ListView';
import { useSubmit } from '../components/useSubmit';
import { Window } from '../components/Window';
import { t } from '../i18n/pt-BR';
import { r } from '../i18n/pt-BR.rubrics';
import { errorMessage } from '../lib/errors';
import { formatMoney, parseMoney } from '../lib/format';
import { formatDecimal, parseDecimal, rubricError, type Rubric, type Simulation } from '../lib/rubrics';

export function Rubrics({
  session,
  permissions,
  active,
}: {
  session: Session;
  permissions: ReadonlySet<string>;
  active: boolean;
}) {
  const [rubrics, setRubrics] = useState<Rubric[] | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [version, setVersion] = useState(0);
  const [editing, setEditing] = useState<Rubric | 'new' | null>(null);
  const [simulating, setSimulating] = useState(false);
  const canManage = permissions.has('payroll.rubrics.manage');
  const reload = useCallback(() => setVersion((current) => current + 1), []);
  const create = useCallback(() => setEditing('new'), []);

  useEffect(() => {
    let current = true;
    session.request<{ items: Rubric[] }>('GET', '/payroll/rubrics').then(
      (result) => {
        if (current) {
          setRubrics(result.items);
          setError(null);
        }
      },
      (failure) => current && setError(errorMessage(failure)),
    );
    return () => {
      current = false;
    };
  }, [session, version]);

  const actions: Action<Rubric>[] = canManage
    ? [{ label: t.common.edit, icon: 'edit', keyHint: 'F2', run: setEditing }]
    : [];

  return (
    <ListView
      title={r.title}
      summary={rubrics ? r.total(rubrics.length) : t.app.loading}
      createLabel={r.create}
      onCreate={canManage ? create : undefined}
      tools={
        <button type="button" onClick={() => setSimulating(true)} disabled={!rubrics}>
          {r.simulate}
        </button>
      }
      error={error}
      onRetry={reload}
      active={active}
    >
      <p className="notice">{r.notYetInPayroll}</p>
      {rubrics?.length === 0 && <p className="empty">{r.empty}</p>}
      {!!rubrics?.length && (
        <DataTable
          caption={r.title}
          rows={rubrics}
          columns={[
            { header: r.code, cell: (row) => row.code, className: 'code' },
            { header: r.name, cell: (row) => row.current.name },
            { header: r.type, cell: (row) => r.types[row.current.type] },
            { header: r.input, cell: (row) => r.inputs[row.current.input] },
            { header: r.formula, cell: (row) => row.current.formula, className: 'code' },
            { header: r.effectiveFrom, cell: (row) => row.current.effectiveFrom },
          ]}
          actions={actions}
          actionsHeader={r.actions}
          onEdit={canManage ? setEditing : undefined}
        />
      )}
      {editing && (
        <RubricForm
          session={session}
          rubric={editing === 'new' ? null : editing}
          onClose={() => setEditing(null)}
          onSaved={() => {
            setEditing(null);
            reload();
          }}
        />
      )}
      {simulating && rubrics && <SimulationWindow session={session} latest={rubrics} onClose={() => setSimulating(false)} />}
    </ListView>
  );
}

function RubricForm({
  session,
  rubric,
  onClose,
  onSaved,
}: {
  session: Session;
  rubric: Rubric | null;
  onClose: () => void;
  onSaved: () => void;
}) {
  const current = rubric?.current;
  const [initial] = useState(() => ({
    code: rubric ? String(rubric.code) : '',
    effectiveFrom: current?.effectiveFrom ?? '',
    name: current?.name ?? '',
    type: (current?.type ?? '') as string,
    input: (current?.input ?? '') as string,
    class: (current?.class ?? '') as string,
    nature: current?.nature ?? '',
    factor: current ? String(current.factor).replace('.', ',') : '1',
    formula: current?.formula ?? '',
    inss: current?.inss ?? false,
    irrf: current?.irrf ?? false,
    fgts: current?.fgts ?? false,
    vacationAverage: (current?.vacationAverage ?? 'none') as string,
  }));
  const [form, setForm] = useState(initial);
  const [variables, setVariables] = useState<{ name: string; description: string }[]>([]);
  const set = <K extends keyof typeof form>(key: K) => (value: (typeof form)[K]) =>
    setForm((previous) => ({ ...previous, [key]: value }));
  const informative = form.type === 'informative' || form.type === 'informativeDeduction';
  const dirty = JSON.stringify(form) !== JSON.stringify(initial);

  useEffect(() => {
    // Só ajuda: sem ela o cadastro continua funcionando.
    session.request<{ items: { name: string; description: string }[] }>('GET', '/payroll/rubrics/variables').then(
      (result) => setVariables(result.items),
      () => undefined,
    );
  }, [session]);

  const [invalid, setInvalid] = useState<string | null>(null);
  const { busy, error, submit } = useSubmit(
    async () => {
      // Vazio vai sem valor: quem decide se o fator é obrigatório é a API.
      const factor = form.factor.trim() === '' ? null : parseDecimal(form.factor);
      if (factor === null && form.factor.trim() !== '') {
        setInvalid(r.factorInvalid);
        return;
      }

      setInvalid(null);
      const body = {
        ...form,
        code: Number(form.code),
        factor,
        inss: !informative && form.inss,
        irrf: !informative && form.irrf,
        fgts: !informative && form.fgts,
        revision: rubric?.lastRevision ?? 0,
      };
      await session.request('POST', rubric ? `/payroll/rubrics/${rubric.id}/versions` : '/payroll/rubrics', body);
      onSaved();
    },
    (failure) => {
      setInvalid(rubricError(failure));
      return true;
    },
  );

  return (
    <Window title={rubric ? r.editTitle(rubric.code) : r.createTitle} dirty={dirty} onClose={onClose} wide>
      {(requestClose) => (
        <form onSubmit={submit} className="window-body">
          <div className="row">
            <Field label={r.code} value={form.code} onChange={set('code')} required inputMode="numeric" maxLength={6} pattern="\d+" disabled={!!rubric} />
            <Field label={r.name} value={form.name} onChange={set('name')} required maxLength={100} />
            <Field label={r.effectiveFrom} hint={r.effectiveHint} value={form.effectiveFrom} onChange={set('effectiveFrom')} required maxLength={7} placeholder="MM/AAAA" />
          </div>
          <div className="row">
            <Select label={r.type} value={form.type} onChange={set('type')} options={r.types} />
            <Select label={r.input} value={form.input} onChange={set('input')} options={r.inputs} />
            <Select label={r.class} value={form.class} onChange={set('class')} options={r.classes} />
          </div>
          <Field label={r.formula} hint={r.formulaHint} value={form.formula} onChange={set('formula')} required maxLength={500} className="code" spellCheck={false} autoComplete="off" />
          <details>
            <summary>{r.help}</summary>
            <ul>
              {variables.map((variable) => (
                <li key={variable.name}>
                  <strong>{variable.name}</strong>: {variable.description}
                </li>
              ))}
            </ul>
            <p>{r.functions}</p>
          </details>
          <div className="row">
            <Field label={r.factor} hint={r.factorHint} value={form.factor} onChange={set('factor')} inputMode="decimal" />
            <Field label={r.nature} hint={r.natureHint} value={form.nature} onChange={set('nature')} inputMode="numeric" maxLength={4} />
            <Select label={r.average} value={form.vacationAverage} onChange={set('vacationAverage')} options={r.averages} />
          </div>
          <fieldset disabled={informative}>
            <legend>{r.incidences}</legend>
            {(['inss', 'irrf', 'fgts'] as const).map((tax) => (
              <label key={tax} className="check">
                <input type="checkbox" checked={!informative && form[tax]} onChange={(event) => set(tax)(event.target.checked)} />
                {r[tax]}
              </label>
            ))}
          </fieldset>
          <ErrorText message={invalid ?? error} />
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

function Select({
  label,
  value,
  onChange,
  options,
}: {
  label: string;
  value: string;
  onChange: (value: string) => void;
  options: Record<string, string>;
}) {
  const id = useId();
  return (
    <div className="field">
      <label htmlFor={id}>{label}</label>
      <select id={id} value={value} onChange={(event) => onChange(event.target.value)} required>
        {value === '' && <option value="">{r.choose}</option>}
        {Object.entries(options).map(([key, text]) => (
          <option key={key} value={key}>
            {text}
          </option>
        ))}
      </select>
    </div>
  );
}

function SimulationWindow({ session, latest, onClose }: { session: Session; latest: Rubric[]; onClose: () => void }) {
  const [form, setForm] = useState({
    competence: '',
    paymentMonth: '',
    salary: '',
    dependents: '0',
    monthlyHours: '220',
    minimumWage: '',
    workingDays: '',
    restDays: '',
  });
  const [lines, setLines] = useState<{ code: number; typed: string }[]>([]);
  const [chosen, setChosen] = useState('');
  const [result, setResult] = useState<Simulation | null>(null);
  const [invalid, setInvalid] = useState<string | null>(null);
  const set = (key: keyof typeof form) => (value: string) => {
    setForm((previous) => ({ ...previous, [key]: value }));
    setResult(null);
  };
  // O que se digita é o da versão que vale na competência simulada, não o da última.
  const [inForce, setInForce] = useState<{ competence: string; items: Rubric[] } | null>(null);
  const competence = /^(0[1-9]|1[0-2])\/\d{4}$/.test(form.competence) ? form.competence : null;
  const rubrics = inForce && inForce.competence === competence ? inForce.items : latest;
  const find = (code: number) => rubrics.find((rubric) => rubric.code === code);

  useEffect(() => {
    if (!competence) {
      return;
    }

    let current = true;
    session.request<{ items: Rubric[] }>('GET', `/payroll/rubrics?competence=${encodeURIComponent(competence)}`).then(
      (result) => current && setInForce({ competence, items: result.items }),
      (failure) => current && setInvalid(rubricError(failure)),
    );
    return () => {
      current = false;
    };
  }, [session, competence]);

  const optional = (text: string) => (text.trim() === '' ? null : parseDecimal(text));

  function add() {
    if (chosen) {
      setLines((list) => [...list, { code: Number(chosen), typed: '' }]);
      setChosen('');
      setResult(null);
    }
  }

  const { busy, error, submit } = useSubmit(
    async () => {
      setInvalid(null);
      setResult(null);
      const salary = parseMoney(form.salary);
      const wage = form.minimumWage.trim() === '' ? null : parseMoney(form.minimumWage);
      const numbers = [form.dependents, form.monthlyHours, form.workingDays, form.restDays, ...lines.map((l) => l.typed)];
      if (salary === null || (wage === null && form.minimumWage.trim() !== '') || numbers.some((n) => parseDecimal(n) === null)) {
        setInvalid(r.invalidNumber);
        return;
      }

      setResult(
        await session.request<Simulation>('POST', '/payroll/rubrics/simulate', {
          competence: form.competence,
          paymentMonth: form.paymentMonth || form.competence,
          salary,
          dependents: parseDecimal(form.dependents),
          monthlyHours: optional(form.monthlyHours),
          minimumWage: wage,
          workingDays: optional(form.workingDays),
          restDays: optional(form.restDays),
          launches: lines.map((line) => {
            const typed = parseDecimal(line.typed);
            const input = find(line.code)?.current.input;
            return {
              code: line.code,
              reference: input === 'hours' || input === 'days' ? typed : 0,
              value: input === 'value' ? typed : 0,
            };
          }),
        }),
      );
    },
    (failure) => {
      setInvalid(rubricError(failure));
      return true;
    },
  );

  return (
    <Window title={r.simulateTitle} dirty={false} onClose={onClose} wide>
      {(requestClose) => (
        <form onSubmit={submit} className="window-body">
          <div className="row">
            <Field label={r.competence} value={form.competence} onChange={set('competence')} required maxLength={7} placeholder="MM/AAAA" />
            <Field label={r.paymentMonth} value={form.paymentMonth} onChange={set('paymentMonth')} maxLength={7} placeholder="MM/AAAA" />
            <Field label={r.salary} value={form.salary} onChange={set('salary')} required inputMode="decimal" />
            <Field label={r.dependents} value={form.dependents} onChange={set('dependents')} inputMode="numeric" />
          </div>
          <div className="row">
            <Field label={r.monthlyHours} value={form.monthlyHours} onChange={set('monthlyHours')} inputMode="decimal" />
            <Field label={r.minimumWage} value={form.minimumWage} onChange={set('minimumWage')} inputMode="decimal" />
            <Field label={r.workingDays} value={form.workingDays} onChange={set('workingDays')} inputMode="numeric" />
            <Field label={r.restDays} value={form.restDays} onChange={set('restDays')} inputMode="numeric" />
          </div>
          <div className="buttons start">
            <label>
              {r.addRubric}{' '}
              <select value={chosen} onChange={(event) => setChosen(event.target.value)}>
                <option value="">{r.choose}</option>
                {rubrics.map((rubric) => (
                  <option key={rubric.id} value={rubric.code}>
                    {rubric.code} · {rubric.current.name}
                  </option>
                ))}
              </select>
            </label>
            <button type="button" onClick={add} disabled={!chosen}>
              {r.addLine}
            </button>
          </div>
          {lines.map((line, index) => {
            // Rubrica que não vale na competência continua na lista; a API recusa dizendo qual.
            const current = (find(line.code) ?? latest.find((rubric) => rubric.code === line.code)!).current;
            return (
              <div key={index} className="buttons start">
                <span>
                  {line.code} · {current.name}
                </span>
                {current.input === 'automatic' ? (
                  <span className="hint">{r.inputs.automatic}</span>
                ) : (
                  <Field
                    label={r.quantity(current.input)}
                    value={line.typed}
                    inputMode="decimal"
                    onChange={(typed) => {
                      setLines((list) => list.map((item, at) => (at === index ? { ...item, typed } : item)));
                      setResult(null);
                    }}
                  />
                )}
                <button
                  type="button"
                  onClick={() => {
                    setLines((list) => list.filter((_, at) => at !== index));
                    setResult(null);
                  }}
                >
                  {r.removeLine(current.name)}
                </button>
              </div>
            );
          })}
          <ErrorText message={invalid ?? error} />
          <div className="buttons">
            <button type="button" onClick={requestClose}>
              {t.common.close}
            </button>
            <button type="submit" className="primary" disabled={busy}>
              {r.calculate}
            </button>
          </div>
          {result && <SimulationResult result={result} />}
        </form>
      )}
    </Window>
  );
}

function SimulationResult({ result }: { result: Simulation }) {
  const rows: [string, number][] = [
    [r.salary, result.salary],
    ...result.lines
      .filter((line) => line.amount !== 0)
      .map((line): [string, number] => [
        `${line.code} · ${line.name} (${r.types[line.type]})`,
        line.amount,
      ]),
    [r.inss, result.inss],
    [r.irrf, result.irrf],
    [r.earnings, result.earnings],
    [r.deductions, result.deductions],
    [r.net, result.net],
    [r.fgts, result.fgts],
  ];
  return (
    <section aria-live="polite">
      <table>
        <caption className="sr-only">{r.result}</caption>
        <thead>
          <tr>
            <th scope="col">{r.result}</th>
            <th scope="col" className="money">
              {r.amount}
            </th>
          </tr>
        </thead>
        <tbody>
          {rows.map(([label, amount], index) => (
            <tr key={index}>
              <th scope="row">{label}</th>
              <td className="money">{formatMoney(amount)}</td>
            </tr>
          ))}
        </tbody>
      </table>
      {result.lines.length > 0 && (
        <details>
          <summary>{r.memory}</summary>
          <ul>
            {result.lines.map((line, index) => (
              <li key={index}>
                <strong>{line.code}</strong>: <span className="code">{line.formula}</span> = {formatMoney(line.amount)}
                {line.inputs.length > 0 &&
                  ` · ${line.inputs.map((input) => `${input.name} = ${formatDecimal(input.value)}`).join('; ')}`}
              </li>
            ))}
          </ul>
        </details>
      )}
    </section>
  );
}
