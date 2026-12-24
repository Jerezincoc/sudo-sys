import { useEffect, type ReactNode } from 'react';
import { t } from '../i18n/pt-BR';
import { ErrorText } from './Field';
import { IconButton } from './IconButton';

/** Moldura de uma aba de cadastro: barra de ferramentas, erro, conteúdo e atalho N. */
export function ListView({
  title,
  subtitle,
  summary,
  createLabel,
  onCreate,
  tools,
  error,
  onRetry,
  active,
  children,
}: {
  title: string;
  subtitle?: string;
  summary: string;
  createLabel: string;
  onCreate?: () => void;
  /** Ações da lista além de criar. */
  tools?: ReactNode;
  error: string | null;
  onRetry: () => void;
  active: boolean;
  children: ReactNode;
}) {
  useEffect(() => {
    if (!active || !onCreate) {
      return;
    }

    function onKey(event: KeyboardEvent) {
      const target = event.target as HTMLElement;
      if (
        event.key.toLowerCase() === 'n' &&
        !event.ctrlKey && !event.metaKey && !event.altKey &&
        !target.closest('input, select, textarea, dialog') &&
        !target.closest('[hidden]')
      ) {
        event.preventDefault();
        onCreate!();
      }
    }

    window.addEventListener('keydown', onKey);
    return () => window.removeEventListener('keydown', onKey);
  }, [active, onCreate]);

  return (
    <>
      <div className="toolbar">
        <h1>
          {title}
          {subtitle && <span className="subtitle">{subtitle}</span>}
        </h1>
        <span className="count" aria-live="polite">
          {summary}
        </span>
        {tools}
        {onCreate && (
          <IconButton label={createLabel} icon="add" shortcut="N" className="primary" aria-keyshortcuts="n" onClick={onCreate} />
        )}
      </div>
      <ErrorText message={error} />
      {error && (
        <button type="button" onClick={onRetry}>
          {t.app.retry}
        </button>
      )}
      {children}
    </>
  );
}
