import type { Company, Employee } from '../api/types';

/** Uma aba aberta: os empregados ou a folha de uma empresa, ou o holerite de um empregado. */
export interface OpenTab {
  id: string;
  company: Company;
  employee?: Employee;
  /** Presente na aba da folha; a competência entra no nome depois de escolhida. */
  payroll?: { competence?: string };
  /** Sobe quando um dado da aba é salvo: o que foi calculado antes não vale mais. */
  stamp: number;
}

export function afterCompanySaved(tabs: OpenTab[], saved: Company): OpenTab[] {
  return tabs.map((tab) => (tab.company.id === saved.id ? { ...tab, company: saved, stamp: tab.stamp + 1 } : tab));
}

export function afterEmployeeSaved(tabs: OpenTab[], saved: Employee): OpenTab[] {
  return tabs.map((tab) => {
    const { employee } = tab;
    if (employee?.id === saved.id) {
      return { ...tab, employee: saved, stamp: tab.stamp + 1 };
    }

    // Nome e CPF são da pessoa, comuns a todos os vínculos dela.
    return employee?.personId === saved.personId
      ? { ...tab, employee: { ...employee, name: saved.name, cpf: saved.cpf }, stamp: tab.stamp + 1 }
      : tab;
  });
}
