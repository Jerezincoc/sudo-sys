import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it } from 'vitest';
import type { RunComparison } from '../api/types';
import { ComparisonReport } from './PayrollComparison';

const value = { state: 'current' as const, salary: 3000, monthSalaryInformed: false, dependents: 0, net: 2700 };
const none = { state: 'not_calculated' as const, salary: null, monthSalaryInformed: false, dependents: null, net: null };
const base = {
  membership: 'stayed' as const,
  salaryDifference: null,
  netDifference: null,
  dependentsChanged: null,
  entries: [],
};
const data: RunComparison = {
  runId: 'r2',
  competence: '01/2026',
  leftOut: 0,
  previous: { competence: '12/2025', runId: 'r1', status: 'available' },
  items: [
    {
      ...base,
      employment: { id: 'e1', name: 'Pessoa Mudou', cpf: '12345678909' },
      changed: true,
      current: { ...value, net: 2970 },
      previous: value,
      salaryDifference: { amount: 0, percent: 0 },
      netDifference: { amount: 270, percent: 10 },
      dependentsChanged: false,
      entries: [{ type: 'earning', description: 'Hora extra', before: null, after: 270, incidencesChanged: false }],
    },
    {
      ...base,
      employment: { id: 'e2', name: 'Pessoa Sem Valor', cpf: '52998224725' },
      changed: null,
      current: value,
      previous: none,
    },
  ],
};

const render = (run: RunComparison, minPercent: number | null = null) =>
  renderToStaticMarkup(<ComparisonReport data={run} changedOnly={false} minPercent={minPercent} />).replace(/<[^>]+>/g, '|');

describe('comparação com o mês anterior', () => {
  it('mostra diferença em reais e percentual e o lançamento que mudou', () => {
    const text = render(data);
    for (const expected of ['Pessoa Mudou', '+270,00', '+10,00%', 'Hora extra', 'não havia']) {
      expect(text).toContain(expected);
    }
  });

  it('diz que não foi calculado em vez de mostrar zero', () => {
    const text = render(data);
    expect(text).toContain('Não calculado');
    expect(text).toContain('12/2025: 1 linha sem cálculo.');
    expect(text).not.toContain('-2.700,00');
  });

  it('avisa quem ficou de fora do filtro por não ter percentual', () => {
    const text = render(data, 5);
    expect(text).not.toContain('Pessoa Sem Valor');
    expect(text).toContain('1 linha sem percentual não aparece neste filtro.');
  });

  it('conta as linhas impedidas e quem ficou de fora por desligamento', () => {
    const blocked = { ...none, state: 'blocked' as const };
    const text = render({ ...data, leftOut: 2, items: [{ ...data.items[1]!, previous: blocked }] });
    expect(text).toContain('Impedido');
    expect(text).toContain('12/2025: 1 linha impedida de calcular');
    expect(text).toContain('2 vínculos desligados ainda constam nas folhas e ficaram fora desta comparação.');
  });

  it('sem folha anterior diz isso e não mostra tabela', () => {
    const text = render({ ...data, previous: { competence: '12/2025', runId: null, status: 'missing' }, items: [] });
    expect(text).toContain('Não há folha de 12/2025 para esta empresa');
    expect(text).not.toContain('Líquido');
  });
});
