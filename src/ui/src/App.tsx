import { useCallback, useEffect, useState } from 'react';
import { Session } from './api/client';
import type { Me } from './api/types';
import { t } from './i18n/pt-BR';
import { errorMessage } from './lib/errors';
import { ChangePassword } from './screens/ChangePassword';
import { Login } from './screens/Login';
import { Setup } from './screens/Setup';
import { Workspace } from './screens/Workspace';

type View =
  | { name: 'loading' }
  | { name: 'failed'; message: string }
  | { name: 'setup' }
  | { name: 'login'; userName?: string; notice?: string }
  | { name: 'password'; userName: string; required: boolean; from?: Me }
  | { name: 'workspace'; me: Me };

const session = new Session();

export function App() {
  const [view, setView] = useState<View>({ name: 'loading' });

  const enter = useCallback(async () => {
    setView({ name: 'workspace', me: await session.request<Me>('GET', '/me') });
  }, []);

  const start = useCallback(async () => {
    setView({ name: 'loading' });
    try {
      const { setupRequired } = await session.anonymous<{ setupRequired: boolean }>('GET', '/setup/status');
      if (setupRequired) {
        setView({ name: 'setup' });
      } else if (await session.restore()) {
        await enter();
      } else {
        setView({ name: 'login' });
      }
    } catch (failure) {
      setView({ name: 'failed', message: errorMessage(failure) });
    }
  }, [enter]);

  useEffect(() => {
    session.onEnded = () => setView({ name: 'login', notice: t.notices.sessionEnded });
    void start();
  }, [start]);

  switch (view.name) {
    case 'loading':
      return <p className="center" role="status">{t.app.loading}</p>;
    case 'failed':
      return (
        <div className="center">
          <p role="alert">
            {t.app.startFailed} {view.message}
          </p>
          <button type="button" onClick={() => void start()}>
            {t.app.retry}
          </button>
        </div>
      );
    case 'setup':
      return <Setup session={session} onDone={(userName) => setView({ name: 'login', userName })} />;
    case 'login':
      return (
        <Login
          session={session}
          initialUserName={view.userName ?? ''}
          notice={view.notice ?? null}
          onSignedIn={enter}
          onChangePassword={(userName, required) => setView({ name: 'password', userName, required })}
        />
      );
    case 'password':
    case 'workspace': {
      // A troca de senha fica por cima: voltar não perde as abas abertas.
      const me = view.name === 'workspace' ? view.me : view.from;
      return (
        <>
          {me && (
            <div hidden={view.name === 'password'}>
              <Workspace
                session={session}
                me={me}
                onLoggedOut={() => setView({ name: 'login' })}
                onChangePassword={() => setView({ name: 'password', userName: me.userName, required: false, from: me })}
              />
            </div>
          )}
          {view.name === 'password' && (
            <ChangePassword
              session={session}
              initialUserName={view.userName}
              required={view.required}
              onChanged={(userName) => setView({ name: 'login', userName, notice: t.notices.passwordChanged })}
              onBack={() => setView(view.from ? { name: 'workspace', me: view.from } : { name: 'login', userName: view.userName })}
            />
          )}
        </>
      );
    }
  }
}
