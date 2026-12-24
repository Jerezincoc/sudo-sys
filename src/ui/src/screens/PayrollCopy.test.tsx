import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it } from 'vitest';
import type { PreviousEntries } from '../api/types';
import { CopyPreview } from './PayrollCopy';

const entry = { description: 'Hora extra', type: 'earning' as const, amount: 100, inss: true, irrf: true, fgts: false };
const data: PreviousEntries = {
  previousCompetence: '12/2025',
  previousRunId: 'r1',
  items: [
    { employment: { id: 'e1', name: 'Pessoa Livre', cpf: '12345678909' }, entries: [entry], sourceVersion: '1', skip: null },
    { employment: { id: 'e2', name: 'Pessoa Pulada', cpf: '52998224725' }, entries: [entry], sourceVersion: '2', skip: 'has_movement' },
  ],
};
const render = (preview: PreviousEntries) =>
  renderToStaticMarkup(<CopyPreview data={preview} selected={new Set<string>()} onSelect={() => {}} />);

describe('prévia da cópia de lançamentos', () => {
  it('mostra o que viria, sem nada marcado, e diz quem é pulado e por quê', () => {
    const html = render(data);
    for (const expected of ['Pessoa Livre', 'Hora extra', '100,00', 'INSS: Sim', 'FGTS: Não', 'Pessoa Pulada', 'Já tem movimento nesta folha']) {
      expect(html).toContain(expected);
    }
    expect(html).not.toContain('checked=""');
    expect(html.match(/disabled=""/g)).toHaveLength(1);
  });

  it('diz quando não há folha anterior ou lançamento', () => {
    expect(render({ ...data, previousRunId: null, items: [] })).toContain('Não há folha de 12/2025');
    expect(render({ ...data, items: [] })).toContain('Ninguém tem lançamento em 12/2025');
  });
});
