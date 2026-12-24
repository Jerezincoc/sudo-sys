import { useEffect, useId, useRef, type ReactNode } from 'react';
import { t } from '../i18n/pt-BR';
import { IconButton } from './IconButton';

/**
 * Janela contextual sobre a aba atual. O `dialog` nativo prende o foco; ao fechar, o foco volta a
 * quem abriu.
 */
export function Window({
  title,
  dirty,
  onClose,
  wide,
  children,
}: {
  title: string;
  wide?: boolean;
  dirty: boolean;
  onClose: () => void;
  children: (requestClose: () => void) => ReactNode;
}) {
  const ref = useRef<HTMLDialogElement>(null);
  const titleId = useId();

  useEffect(() => {
    const dialog = ref.current!;
    const opener = document.activeElement as HTMLElement | null;
    dialog.showModal();
    dialog.querySelector<HTMLElement>('input, select')?.focus();
    return () => {
      dialog.close();
      opener?.focus();
    };
  }, []);

  function requestClose() {
    if (!dirty || window.confirm(t.common.discardChanges)) {
      onClose();
    }
  }

  return (
    <dialog
      ref={ref}
      className={wide ? 'window wide' : 'window'}
      aria-labelledby={titleId}
      onKeyDown={(event) => {
        // Tratado no keydown: no evento `cancel` o navegador fecha no segundo Esc mesmo se impedido.
        if (event.key === 'Escape') {
          event.preventDefault();
          requestClose();
        }
      }}
      onCancel={(event) => {
        event.preventDefault();
        requestClose();
      }}
    >
      <header className="window-title">
        <h2 id={titleId}>{title}</h2>
        <IconButton label={t.common.close} icon="close" shortcut="Esc" className="quiet" onClick={requestClose} />
      </header>
      {children(requestClose)}
    </dialog>
  );
}
