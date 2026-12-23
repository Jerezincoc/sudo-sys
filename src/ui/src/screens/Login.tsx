import { useState } from 'react';
import { ApiError, type Session } from '../api/client';
import { ErrorText, Field } from '../components/Field';
import { useSubmit } from '../components/useSubmit';
import { t } from '../i18n/pt-BR';
import { AuthFrame } from './AuthFrame';

export function Login({
  session,
  initialUserName,
  notice,
  onSignedIn,
  onChangePassword,
}: {
  session: Session;
  initialUserName: string;
  notice: string | null;
  onSignedIn: () => Promise<void>;
  onChangePassword: (userName: string, required: boolean) => void;
}) {
  const [userName, setUserName] = useState(initialUserName);
  const [password, setPassword] = useState('');

  const { busy, error, submit } = useSubmit(
    async () => {
      await session.login(userName, password);
      await onSignedIn();
    },
    (failure) => {
      if (failure instanceof ApiError && failure.code === 'auth.password_change_required') {
        onChangePassword(userName, true);
        return true;
      }

      return false;
    },
  );

  return (
    <AuthFrame title={t.login.title}>
      <form onSubmit={submit}>
        {notice && (
          <p role="status" className="notice">
            {notice}
          </p>
        )}
        <Field label={t.login.userName} value={userName} onChange={setUserName} required autoFocus={!initialUserName} autoComplete="username" />
        <Field label={t.login.password} type="password" value={password} onChange={setPassword} required autoFocus={!!initialUserName} autoComplete="current-password" />
        <ErrorText message={error} />
        <div className="buttons spread">
          <button type="button" className="link" onClick={() => onChangePassword(userName, false)}>
            {t.login.changePassword}
          </button>
          <button type="submit" className="primary" disabled={busy}>
            {busy ? t.login.submitting : t.login.submit}
          </button>
        </div>
      </form>
    </AuthFrame>
  );
}
