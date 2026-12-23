import { useState } from 'react';
import type { Session } from '../api/client';
import { ErrorText, Field } from '../components/Field';
import { useSubmit } from '../components/useSubmit';
import { t } from '../i18n/pt-BR';
import { AuthFrame } from './AuthFrame';

export function ChangePassword({
  session,
  initialUserName,
  required,
  onChanged,
  onBack,
}: {
  session: Session;
  initialUserName: string;
  required: boolean;
  onChanged: (userName: string) => void;
  onBack: () => void;
}) {
  const [userName, setUserName] = useState(initialUserName);
  const [current, setCurrent] = useState('');
  const [next, setNext] = useState('');
  const [confirmation, setConfirmation] = useState('');

  const { busy, error, setError, submit } = useSubmit(async () => {
    if (next !== confirmation) {
      setError(t.password.mismatch);
      return;
    }

    await session.changePassword(userName, current, next);
    onChanged(userName);
  });

  return (
    <AuthFrame title={t.password.title}>
      <form onSubmit={submit}>
        {required && <p className="warning">{t.password.required}</p>}
        <p>{t.password.endsSessions}</p>
        <Field label={t.password.userName} value={userName} onChange={setUserName} required autoFocus={!initialUserName} autoComplete="username" />
        <Field label={t.password.current} type="password" value={current} onChange={setCurrent} required autoFocus={!!initialUserName} autoComplete="current-password" />
        <Field label={t.password.next} hint={t.password.hint} type="password" value={next} onChange={setNext} required autoComplete="new-password" />
        <Field label={t.password.confirm} type="password" value={confirmation} onChange={setConfirmation} required autoComplete="new-password" />
        <ErrorText message={error} />
        <div className="buttons">
          <button type="button" onClick={onBack}>
            {t.password.back}
          </button>
          <button type="submit" className="primary" disabled={busy}>
            {busy ? t.password.submitting : t.password.submit}
          </button>
        </div>
      </form>
    </AuthFrame>
  );
}
