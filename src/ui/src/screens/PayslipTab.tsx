import { useEffect, useState } from 'react';
import type { Session } from '../api/client';
import type { Employee, PayslipPreview } from '../api/types';
import { ErrorText, Field } from '../components/Field';
import { IconButton } from '../components/IconButton';
import { useSubmit } from '../components/useSubmit';
import { t } from '../i18n/pt-BR';
import { previewView } from '../lib/holerite';
import { latestOnly } from '../lib/latest';
import { isMonth, parseDependents } from '../lib/payslip';
import { PayslipDocument } from './PayslipDocument';

/** Aba de simulação do holerite de um empregado. Nada é gravado. */
export function PayslipTab({ session, employee, stamp }: { session: Session; employee: Employee; stamp: number }) {
  const [form, setForm] = useState({ competence: '', paymentMonth: '', dependents: '0' });
  const [payslip, setPayslip] = useState<PayslipPreview | null>(null);
  const [latest] = useState(latestOnly);

  // O que está na tela (e no papel) é sempre o resultado do que está no formulário.
  const discard = () => {
    latest.invalidate();
    setPayslip(null);
    setError(null);
  };
  const set = (key: keyof typeof form) => (value: string) => {
    setForm((current) => ({ ...current, [key]: value }));
    discard();
  };

  const { busy, error, setError, submit } = useSubmit(async () => {
    const competence = form.competence.trim();
    const paymentMonth = form.paymentMonth.trim();
    const dependents = parseDependents(form.dependents);
    setPayslip(null);
    if (!isMonth(competence) || !isMonth(paymentMonth)) {
      setError(t.payslip.monthInvalid);
      return;
    }

    if (dependents === null) {
      setError(t.payslip.dependentsInvalid);
      return;
    }

    const result = await latest.run(() =>
      session.request<PayslipPreview>('POST', '/payslips/preview', {
        employeeId: employee.id,
        competence,
        paymentMonth,
        dependents,
      }),
    );
    if (result) {
      setPayslip(result.value);
    }
  });

  // Empregado ou empresa salvos: o resultado anterior, na tela ou em voo, usava o cadastro antigo.
  useEffect(discard, [stamp]);

  return (
    <div className="payslip-tab">
      <div className="toolbar">
        <h1>
          {t.payslip.title}
          <span className="subtitle">{employee.name}</span>
        </h1>
        {payslip && (
          <IconButton label={t.payslip.print} icon="print" className="print-button" onClick={() => window.print()} />
        )}
      </div>
      <p className="warning">{t.payslip.warning}</p>
      <form className="payslip-form" onSubmit={submit} noValidate>
        <Field label={t.payslip.competence} hint={t.payslip.monthHint} value={form.competence} onChange={set('competence')} maxLength={7} inputMode="numeric" className="code" autoFocus />
        <Field label={t.payslip.paymentMonth} hint={t.payslip.monthHint} value={form.paymentMonth} onChange={set('paymentMonth')} maxLength={7} inputMode="numeric" className="code" />
        <Field label={t.payslip.dependents} value={form.dependents} onChange={set('dependents')} maxLength={2} inputMode="numeric" className="code" />
        <button type="submit" className="primary" disabled={busy}>
          {busy ? t.payslip.submitting : t.payslip.submit}
        </button>
      </form>
      <ErrorText message={error} />
      {payslip && <PayslipDocument payslip={previewView(payslip)} />}
    </div>
  );
}
