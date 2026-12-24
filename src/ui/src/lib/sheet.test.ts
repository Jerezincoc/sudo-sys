import { describe, expect, it } from 'vitest';
import type { CalculationSummary, SheetLine } from '../api/types';
import { t } from '../i18n/pt-BR';
import { calculationNotice, lineTotals } from './sheet';

const totals = { earnings: 3000, deductions: 300, inss: 300, irrf: 0, net: 2700, fgts: 240 };
const line = (situation: SheetLine['situation']) => ({ situation, totals }) as SheetLine;

describe('folha na tela', () => {
  it('não mostra na linha impedida os valores que o rodapé não soma', () => {
    expect(lineTotals(line('blocked'))).toBeNull();
    expect(lineTotals(line('current'))).toEqual(totals);
    expect(lineTotals(line('outdated'))).toEqual(totals);
  });

  it('o rodapé diz quantas das somadas estão desatualizadas', () => {
    expect(t.payroll.totals(1, 0)).toBe('Totais da folha (1 calculada)');
    expect(t.payroll.totals(9, 0)).toBe('Totais da folha (9 calculadas)');
    expect(t.payroll.totals(9, 1)).toBe('Totais da folha (9 calculadas, 1 desatualizada)');
    expect(t.payroll.totals(0, 2)).toBe('Totais da folha (0 calculadas, 2 desatualizadas)');
  });

  it('pedido repetido não anuncia cálculo que não houve', () => {
    const summary: CalculationSummary = { calculated: 3, unchanged: 0, blocked: 0, offPayroll: 0, replayed: false };

    expect(calculationNotice(summary)).toContain('3 calculadas');
    expect(calculationNotice({ ...summary, replayed: true })).toBe(t.payroll.replayed);
    expect(t.payroll.replayed).not.toMatch(/calculadas|concluído:/);
  });

  it('explica a incidência no desconto', () => {
    expect(t.payroll.discountIncidence).toContain('reduz a base');
  });
});
