import { describe, expect, it } from 'vitest';
import type { Company, Employee } from '../api/types';
import { afterCompanySaved, afterEmployeeSaved, type OpenTab } from './tabs';

const company: Company = { id: 'c1', legalName: 'Empresa', cnpj: '12ABC34501DE35', version: '1' };
const other: Company = { ...company, id: 'c2' };
const employee: Employee = {
  id: 'e1', companyId: 'c1', personId: 'p1', name: 'Pessoa', cpf: '12345678909',
  admissionDate: '2025-01-01', jobTitle: 'Auxiliar', baseSalary: 2000, version: '1',
};
const secondJob: Employee = { ...employee, id: 'e2', companyId: 'c2', baseSalary: 3000 };
const tabs: OpenTab[] = [
  { id: 'c1', company, stamp: 0 },
  { id: 'payslip-e1', company, employee, stamp: 0 },
  { id: 'payslip-e2', company: other, employee: secondJob, stamp: 0 },
];

describe('abas depois de salvar', () => {
  it('atualiza o empregado e marca o holerite como velho', () => {
    const after = afterEmployeeSaved(tabs, { ...employee, baseSalary: 2500, version: '2' });

    expect(after[1]).toMatchObject({ stamp: 1, employee: { baseSalary: 2500, version: '2' } });
    expect(after[0]).toBe(tabs[0]);
  });

  it('leva nome e CPF aos outros vínculos da mesma pessoa, sem trocar o salário deles', () => {
    const after = afterEmployeeSaved(tabs, { ...employee, name: 'Outro Nome' });

    expect(after[2]).toMatchObject({ stamp: 1, employee: { id: 'e2', name: 'Outro Nome', baseSalary: 3000 } });
  });

  it('atualiza a empresa nas abas dela', () => {
    const after = afterCompanySaved(tabs, { ...company, legalName: 'Nova Razão' });

    expect(after.map((tab) => [tab.company.legalName, tab.stamp])).toEqual([
      ['Nova Razão', 1], ['Nova Razão', 1], ['Empresa', 0],
    ]);
  });
});
