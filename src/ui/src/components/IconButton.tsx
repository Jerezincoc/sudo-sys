import { useCallback, useEffect, useRef, useState, type ButtonHTMLAttributes, type CSSProperties, type FocusEvent, type Ref } from 'react';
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

/** Dica com o nome de um símbolo, ao passar o mouse ou focar pelo teclado (WCAG 1.4.13). */
function useTip(label: string, side: 'below' | 'right', shortcut?: string) {
  const ref = useRef<HTMLElement>(null);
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

  return {
    ref,
    close,
    anchor: { onMouseEnter: () => open(OPEN_DELAY), onMouseLeave: leave },
    target: {
      onFocus: (event: FocusEvent<HTMLElement>) => {
        if (event.currentTarget.matches(':focus-visible')) {
          open(0);
        }
      },
      onBlur: close,
    },
    tip: position && (
      <span className="tip" style={position} aria-hidden="true">
        {label}
        {shortcut && <kbd>{shortcut}</kbd>}
      </span>
    ),
  };
}

/** Botão só com símbolo; o nome é a dica. */
export function IconButton({ label, icon, shortcut, side = 'below', className, onClick, ...button }: Props) {
  const { ref, close, anchor, target, tip } = useTip(label, side, shortcut);

  return (
    <span className="tip-anchor" {...anchor}>
      <button
        type="button"
        {...button}
        {...target}
        ref={ref as Ref<HTMLButtonElement>}
        className={className ? `icon-button ${className}` : 'icon-button'}
        aria-label={label}
        onClick={(event) => {
          close();
          onClick?.(event);
        }}
      >
        <Icon name={icon} />
      </button>
      {tip}
    </span>
  );
}

/** Símbolo de estado ou alerta, sem ação, com o mesmo tratamento de nome. */
export function Signal({ label, icon, className, tabIndex }: { label: string; icon: IconName; className?: string; tabIndex?: number }) {
  const { ref, anchor, target, tip } = useTip(label, 'below');

  return (
    <span className="tip-anchor" {...anchor}>
      <span {...target} ref={ref} className={className ? `signal ${className}` : 'signal'} role="img" aria-label={label} tabIndex={tabIndex}>
        <Icon name={icon} />
      </span>
      {tip}
    </span>
  );
}
