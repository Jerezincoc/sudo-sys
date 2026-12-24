/** O que a folha mostra, sem calcular nada. */
import type { CalculationSummary, SheetLine, Totals } from '../api/types';
import { t } from '../i18n/pt-BR';

/** A linha impedida guarda o resultado antigo, que o rodapé não soma: mostrá-lo faria a conta não fechar. */
export const lineTotals = (line: SheetLine): Totals | null => (line.situation === 'blocked' ? null : line.totals);

/** Pedido repetido devolve as contagens do cálculo anterior: nada foi calculado agora. */
export const calculationNotice = (summary: CalculationSummary): string =>
  summary.replayed
    ? t.payroll.replayed
    : t.payroll.calculated(summary.calculated, summary.unchanged, summary.blocked, summary.offPayroll);
