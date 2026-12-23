export interface Me {
  userName: string;
  displayName: string;
  permissions: string[];
}

export interface Page<T> {
  items: T[];
  total: number;
  page: number;
  pageSize: number;
}

export interface Company {
  id: string;
  legalName: string;
  cnpj: string;
  version: string;
}

export interface Employee {
  id: string;
  companyId: string;
  personId: string;
  name: string;
  cpf: string;
  admissionDate: string;
  baseSalary: number;
  jobTitle: string;
  version: string;
}

export interface PayslipPreview {
  competence: string;
  paymentMonth: string;
  dependents: number;
  company: { legalName: string; cnpj: string };
  employee: { name: string; cpf: string; jobTitle: string; admissionDate: string };
  lines: { code: 'salary' | 'inss' | 'irrf'; type: 'earning' | 'deduction'; amount: number }[];
  totals: { earnings: number; deductions: number; net: number };
  fgts: { base: number; rate: number; amount: number };
  warnings: { code: string; tax: Tax | null; tableEffectiveFrom: string | null }[];
  memory: { tax: Tax; steps: CalculationStep[] }[];
  tables: { tax: Tax; effectiveFrom: string; source: string; officiallyVerified: boolean }[];
}

export type Tax = 'inss' | 'irrf' | 'fgts';

export interface CalculationStep {
  kind: string;
  base: number;
  rate: number | null;
  value: number;
  quantity: number | null;
}
