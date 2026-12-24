import { useLayoutEffect, useRef, useState, type HTMLAttributes, type KeyboardEvent, type ReactNode } from 'react';
import { t } from '../i18n/pt-BR';
import type { IconName } from './Icon';
import { IconButton } from './IconButton';

export interface Column<T> {
  header: string;
  cell: (row: T) => ReactNode;
  className?: string;
}

export interface Action<T> {
  label: string | ((row: T) => string);
  icon: IconName;
  disabled?: (row: T) => boolean;
  /** Tecla mostrada na dica quando quem a trata é a tabela (F2). */
  keyHint?: string;
  run: (row: T) => void;
  /** Tecla (minúscula) que executa a ação na linha em foco. */
  shortcut?: string;
}

/** Tabela com uma linha ativa: setas movem, Enter executa a primeira ação, F2 edita, atalhos as demais. */
export function DataTable<T extends { id: string }>({
  caption,
  columns,
  rows,
  actions,
  actionsHeader,
  onEdit,
  aside,
  footer,
  rowProps,
  onActive,
}: {
  caption: string;
  columns: Column<T>[];
  rows: T[];
  actions: Action<T>[];
  actionsHeader: string;
  onEdit?: (row: T) => void;
  /** Ficha ao lado, com a linha ativa. */
  aside?: (row: T) => ReactNode;
  footer?: ReactNode;
  rowProps?: (row: T) => HTMLAttributes<HTMLTableRowElement> & Record<`data-${string}`, string | boolean | undefined>;
  onActive?: (row: T) => void;
}) {
  // Pela linha, não pela posição: a lista pode perder ou ganhar linhas (filtros).
  const [selected, setSelected] = useState<{ id: string; index: number }>({ id: '', index: 0 });
  const found = rows.findIndex((row) => row.id === selected.id);
  const active = found >= 0 ? found : Math.min(selected.index, rows.length - 1);
  const body = useRef<HTMLTableSectionElement>(null);
  const focused = useRef(false);

  // A linha em foco saiu da lista: o foco segue na que ocupou o lugar, sem cair no corpo da página.
  useLayoutEffect(() => {
    if (focused.current && document.activeElement === document.body) {
      (body.current?.children[active] as HTMLElement | undefined)?.focus();
    }
  });

  function focusRow(index: number) {
    const target = Math.max(0, Math.min(rows.length - 1, index));
    setSelected({ id: rows[target]!.id, index: target });
    (body.current?.children[target] as HTMLElement | undefined)?.focus();
  }

  function onKeyDown(event: KeyboardEvent<HTMLTableRowElement>, index: number) {
    const row = rows[index]!;
    if (event.key === 'F2' && onEdit) {
      event.preventDefault();
      onEdit(row);
      return;
    }

    const shortcut = actions.find((action) => action.shortcut === event.key.toLowerCase());
    if (shortcut && !event.ctrlKey && !event.metaKey && !event.altKey) {
      event.preventDefault();
      if (!shortcut.disabled?.(row)) {
        shortcut.run(row);
      }

      return;
    }

    // Enter num botão da linha é do botão.
    if (event.target !== event.currentTarget) {
      return;
    }

    if (event.key === 'Enter' && actions[0]) {
      event.preventDefault();
      actions[0].run(row);
      return;
    }

    const next = { ArrowDown: index + 1, ArrowUp: index - 1, Home: 0, End: rows.length - 1 }[event.key];
    if (next !== undefined) {
      event.preventDefault();
      focusRow(next);
    }
  }

  const table = (
    <table>
      <caption className="sr-only">{caption}</caption>
      <thead>
        <tr>
          {columns.map((column) => (
            <th key={column.header} scope="col" className={column.className}>
              {column.header}
            </th>
          ))}
          <th scope="col" className="actions">
            {actionsHeader}
          </th>
        </tr>
      </thead>
      <tbody
        ref={body}
        onBlur={(event) => {
          if (event.relatedTarget && !event.currentTarget.contains(event.relatedTarget)) {
            focused.current = false;
          }
        }}
      >
        {rows.map((row, index) => (
          <tr
            key={row.id}
            {...rowProps?.(row)}
            data-active={index === active || undefined}
            tabIndex={index === active ? 0 : -1}
            onFocus={() => {
              focused.current = true;
              setSelected({ id: row.id, index });
              onActive?.(row);
            }}
            onKeyDown={(event) => onKeyDown(event, index)}
            onDoubleClick={() => actions[0]?.run(row)}
          >
            {columns.map((column) => (
              <td key={column.header} className={column.className}>
                {column.cell(row)}
              </td>
            ))}
            <td className="actions">
              {actions.map((action) => (
                <IconButton
                  key={action.icon}
                  label={labelOf(action, row)}
                  icon={action.icon}
                  shortcut={hintOf(action)}
                  aria-keyshortcuts={action.shortcut}
                  disabled={action.disabled?.(row)}
                  tabIndex={index === active ? 0 : -1}
                  onClick={() => action.run(row)}
                />
              ))}
            </td>
          </tr>
        ))}
      </tbody>
      {footer && <tfoot>{footer}</tfoot>}
    </table>
  );

  const current = rows[active];
  return aside && current ? (
    <div className="split">
      <div className="split-main">{table}</div>
      {aside(current)}
    </div>
  ) : (
    table
  );
}

export function labelOf<T>(action: Action<T>, row: T): string {
  return typeof action.label === 'function' ? action.label(row) : action.label;
}

export function hintOf<T>(action: Action<T>): string | undefined {
  return action.keyHint ?? action.shortcut?.toUpperCase();
}

export function Pager({ page, pages, onChange }: { page: number; pages: number; onChange: (page: number) => void }) {
  return pages <= 1 ? null : (
    <nav className="pager">
      <button type="button" disabled={page <= 1} onClick={() => onChange(page - 1)}>
        {t.common.previous}
      </button>
      <span>{t.common.pageOf(page, pages)}</span>
      <button type="button" disabled={page >= pages} onClick={() => onChange(page + 1)}>
        {t.common.next}
      </button>
    </nav>
  );
}
