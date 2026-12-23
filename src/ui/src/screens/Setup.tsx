import { useEffect, useState } from 'react';
import { ApiError, type Session } from '../api/client';
import { ErrorText, Field } from '../components/Field';
import { useSubmit } from '../components/useSubmit';
import { t } from '../i18n/pt-BR';
import { AuthFrame } from './AuthFrame';

export function Setup({ session, onDone }: { session: Session; onDone: (userName: string) => void }) {
  const [setupCode, setSetupCode] = useState('');
  const [displayName, setDisplayName] = useState('');
  const [userName, setUserName] = useState('');
  const [password, setPassword] = useState('');
  const [confirmation, setConfirmation] = useState('');
  // O código só existe aqui, na memória desta tela.
  const [created, setCreated] = useState<{ userName: string; recoveryCode: string } | null>(null);

  const { busy, error, setError, submit } = useSubmit(
    async () => {
      if (password !== confirmation) {
        setError(t.password.mismatch);
        return;
      }

      setCreated(
        await session.anonymous('POST', '/setup', { setupCode: setupCode.trim(), userName, displayName, password }),
      );
      setSetupCode('');
      setPassword('');
      setConfirmation('');
    },
    (failure) => {
      // Outro navegador já fez o primeiro acesso: segue para a entrada.
      if (failure instanceof ApiError && failure.code === 'setup.already_done') {
        onDone('');
        return true;
      }

      return false;
    },
  );

  if (created) {
    return <RecoveryCode code={created.recoveryCode} onDone={() => onDone(created.userName)} />;
  }

  return (
    <AuthFrame title={t.setup.title}>
      <form onSubmit={submit}>
        <p>{t.setup.intro}</p>
        <Field label={t.setup.setupCode} hint={t.setup.setupCodeHint} value={setupCode} onChange={setSetupCode} required autoFocus autoComplete="off" spellCheck={false} />
        <Field label={t.setup.displayName} value={displayName} onChange={setDisplayName} required autoComplete="name" />
        <Field label={t.setup.userName} hint={t.setup.userNameHint} value={userName} onChange={setUserName} required minLength={3} maxLength={64} autoComplete="username" />
        <Field label={t.setup.password} hint={t.setup.passwordHint} type="password" value={password} onChange={setPassword} required autoComplete="new-password" />
        <Field label={t.setup.confirmPassword} type="password" value={confirmation} onChange={setConfirmation} required autoComplete="new-password" />
        <ErrorText message={error} />
        <div className="buttons">
          <button type="submit" className="primary" disabled={busy}>
            {busy ? t.setup.submitting : t.setup.submit}
          </button>
        </div>
      </form>
    </AuthFrame>
  );
}

function RecoveryCode({ code, onDone }: { code: string; onDone: () => void }) {
  const [saved, setSaved] = useState(false);
  const [copied, setCopied] = useState(false);

  // Fechar ou recarregar antes de confirmar perderia o código.
  useEffect(() => {
    const warn = (event: BeforeUnloadEvent) => event.preventDefault();
    window.addEventListener('beforeunload', warn);
    return () => window.removeEventListener('beforeunload', warn);
  }, []);

  return (
    <AuthFrame title={t.recovery.title}>
      <form
        onSubmit={(event) => {
          event.preventDefault();
          if (saved) {
            onDone();
          }
        }}
      >
        <p className="warning">
          <strong>{t.recovery.warning}</strong>
        </p>
        <p>{t.recovery.howTo}</p>
        <output className="recovery-code" aria-label={t.recovery.codeLabel}>
          {code}
        </output>
        <div className="buttons start">
          <button type="button" autoFocus onClick={() => navigator.clipboard?.writeText(code).then(() => setCopied(true))}>
            {t.recovery.copy}
          </button>
          <span role="status">{copied ? t.recovery.copied : ''}</span>
        </div>
        <label className="check">
          <input type="checkbox" checked={saved} onChange={(event) => setSaved(event.target.checked)} />
          {t.recovery.confirm}
        </label>
        <div className="buttons">
          <button type="submit" className="primary" disabled={!saved}>
            {t.recovery.continue}
          </button>
        </div>
      </form>
    </AuthFrame>
  );
}
