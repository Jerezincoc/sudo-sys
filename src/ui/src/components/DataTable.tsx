import { useState, type KeyboardEvent, type ReactNode } from 'react';
import { t } from '../i18n/pt-BR';

export interface Column<T> {
  header: string;
  cell: (row: T) => ReactNode;
  className?: string;
}

export interface Action<T> {
  label: string;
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
}: {
  caption: string;
  columns: Column<T>[];
  rows: T[];
  actions: Action<T>[];
  actionsHeader: string;
  onEdit?: (row: T) => void;
}) {
  const [selected, setSelected] = useState(0);
  const active = Math.min(selected, rows.length - 1);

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
      shortcut.run(row);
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
      const target = Math.max(0, Math.min(rows.length - 1, next));
      setSelected(target);
      (event.currentTarget.parentElement?.children[target] as HTMLElement | undefined)?.focus();
    }
  }

  return (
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
      <tbody>
        {rows.map((row, index) => (
          <tr
            key={row.id}
            tabIndex={index === active ? 0 : -1}
            onFocus={() => setSelected(index)}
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
                <button
                  key={action.label}
                  type="button"
                  className="link"
                  aria-keyshortcuts={action.shortcut}
                  tabIndex={index === active ? 0 : -1}
                  onClick={() => action.run(row)}
                >
                  {action.label}
                </button>
              ))}
            </td>
          </tr>
        ))}
      </tbody>
    </table>
  );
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
