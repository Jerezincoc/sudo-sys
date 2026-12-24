import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it } from 'vitest';
import type { Session } from '../api/client';
import type { Employee } from '../api/types';
import { t } from '../i18n/pt-BR';
import { terminationNote, TerminationWindow } from './Employees';

const active: Employee = {
  id: '1',
  companyId: '2',
  personId: '3',
  name: 'Pessoa de Teste',
  cpf: '12345678909',
  admissionDate: '2025-03-10',
  baseSalary: 3000,
  jobTitle: 'Auxiliar',
  version: 'v1',
  terminationDate: null,
  terminationReason: null,
};
const left: Employee = { ...active, terminationDate: '2026-08-14', terminationReason: 'Pedido de demissão' };

const render = (employee: Employee) =>
  renderToStaticMarkup(
    <TerminationWindow session={{} as Session} employee={employee} onClose={() => {}} onStale={() => {}} onSaved={() => {}} />,
  );

describe('desligamento no cadastro', () => {
  it('indica na lista só quem foi desligado', () => {
    expect(terminationNote(active)).toBeNull();
    expect(terminationNote(left)).toBe('Desligado em 14/08/2026');
  });

  it('pede data e motivo, sem data anterior à admissão', () => {
    const html = render(active);

    expect(html).toContain('min="2025-03-10"');
    expect(html).toContain(t.employees.terminationReason);
    expect(html).not.toContain(t.employees.terminationRemove);
  });

  it('corrige ou remove o desligamento existente', () => {
    const html = render(left);

    expect(html).toContain('value="2026-08-14"');
    expect(html).toContain('value="Pedido de demissão"');
    expect(html).toContain(t.employees.terminationRemove);
  });
});
