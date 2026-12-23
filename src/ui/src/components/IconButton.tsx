import { useCallback, useEffect, useRef, useState, type ButtonHTMLAttributes, type CSSProperties } from 'react';
import { Icon, type IconName } from './Icon';

/** Espera para abrir e permanência depois que o ponteiro sai. */
const OPEN_DELAY = 350;
const LINGER = 1200;

/** Só uma dica aberta por vez; com uma aberta, a do botão vizinho aparece na hora. */
let closeOpenTip: (() => void) | null = null;

type Props = Omit<ButtonHTMLAttributes<HTMLButtonElement>, 'aria-label'> & {
  label: string;
  icon: IconName;
  /** Tecla mostrada na dica. */
  shortcut?: string;
  /** Onde a dica aparece: abaixo, alinhada pela direita, ou ao lado. */
  side?: 'below' | 'right';
};

/** Botão só com símbolo. O nome aparece ao passar o mouse ou focar pelo teclado (WCAG 1.4.13). */
export function IconButton({ label, icon, shortcut, side = 'below', className, onClick, ...button }: Props) {
  const ref = useRef<HTMLButtonElement>(null);
  const timer = useRef<number | undefined>(undefined);
  const [position, setPosition] = useState<CSSProperties | null>(null);

  const close = useCallback(() => {
    window.clearTimeout(timer.current);
    setPosition(null);
    if (closeOpenTip === close) {
      closeOpenTip = null;
    }
  }, []);

  function open(delay: number) {
    window.clearTimeout(timer.current);
    timer.current = window.setTimeout(() => {
      const box = ref.current?.getBoundingClientRect();
      if (!box) {
        return;
      }

      if (closeOpenTip !== close) {
        closeOpenTip?.();
        closeOpenTip = close;
      }

      setPosition(
        side === 'right'
          ? { left: box.right + 8, top: box.top + box.height / 2, transform: 'translateY(-50%)' }
          : { right: Math.max(4, document.documentElement.clientWidth - box.right), top: box.bottom + 6 },
      );
    }, closeOpenTip ? 0 : delay);
  }

  function leave() {
    window.clearTimeout(timer.current);
    timer.current = window.setTimeout(close, LINGER);
  }

  useEffect(() => close, [close]);

  useEffect(() => {
    if (!position) {
      return;
    }

    const onKey = (event: KeyboardEvent) => event.key === 'Escape' && close();
    window.addEventListener('keydown', onKey, true);
    window.addEventListener('scroll', close, true);
    return () => {
      window.removeEventListener('keydown', onKey, true);
      window.removeEventListener('scroll', close, true);
    };
  }, [position, close]);

  return (
    <span className="tip-anchor" onMouseEnter={() => open(OPEN_DELAY)} onMouseLeave={leave}>
      <button
        type="button"
        {...button}
        ref={ref}
        className={className ? `icon-button ${className}` : 'icon-button'}
        aria-label={label}
        onFocus={(event) => {
          if (event.currentTarget.matches(':focus-visible')) {
            open(0);
          }
        }}
        onBlur={close}
        onClick={(event) => {
          close();
          onClick?.(event);
        }}
      >
        <Icon name={icon} />
      </button>
      {position && (
        <span className="tip" style={position} aria-hidden="true">
          {label}
          {shortcut && <kbd>{shortcut}</kbd>}
        </span>
      )}
    </span>
  );
}
