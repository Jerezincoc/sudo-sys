import type { ReactNode } from 'react';
import { t } from '../i18n/pt-BR';

export function AuthFrame({ title, children }: { title: string; children: ReactNode }) {
  return (
    <main className="auth">
      <div className="window">
        <header className="window-title">
          <h1>{title}</h1>
          <span className="brand">{t.app.name}</span>
        </header>
        {children}
      </div>
    </main>
  );
}
