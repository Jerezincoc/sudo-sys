/** Filtros e formatação da comparação com a folha anterior. Os valores vêm todos da API. */
import type { ComparisonLine, ComparisonState } from '../api/types';
import { formatMoney } from './format';

export interface ComparisonFilter {
  /** Quem mudou, mais quem não dá para saber (nunca escondido como se estivesse igual). */
  changedOnly: boolean;
  /** Diferença mínima no líquido, para cima ou para baixo; nulo é sem limite. */
  minPercent: number | null;
}

/** Vazio é nulo (sem limite); texto que não é um percentual, `undefined`. */
export function parsePercent(input: string): number | null | undefined {
  const text = input.trim().replace(/\s*%$/, '');
  if (!text) {
    return null;
  }

  return /^\d{1,6}(,\d{1,2})?$/.test(text) ? Number(text.replace(',', '.')) : undefined;
}

export function filterComparison(items: ComparisonLine[], { changedOnly, minPercent }: ComparisonFilter) {
  const changed = changedOnly ? items.filter((item) => item.changed !== false) : items;
  if (minPercent === null) {
    return { shown: changed, withoutPercent: 0 };
  }

  const percent = (item: ComparisonLine) => item.netDifference?.percent ?? null;
  return {
    shown: changed.filter((item) => {
      const value = percent(item);
      return value !== null && Math.abs(value) >= minPercent;
    }),
    withoutPercent: changed.filter((item) => percent(item) === null).length,
  };
}

export const signedMoney = (value: number): string => `${value > 0 ? '+' : ''}${formatMoney(value)}`;

export const signedPercent = (value: number): string => `${signedMoney(value)}%`;

export function staleCounts(items: ComparisonLine[]) {
  const count = (side: 'current' | 'previous', state: ComparisonState) =>
    items.filter((item) => item[side].state === state).length;
  return {
    current: { outdated: count('current', 'outdated'), notCalculated: count('current', 'not_calculated'), blocked: count('current', 'blocked') },
    previous: { outdated: count('previous', 'outdated'), notCalculated: count('previous', 'not_calculated'), blocked: count('previous', 'blocked') },
  };
}
