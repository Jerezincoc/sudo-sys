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
  /** Último dia do vínculo ("AAAA-MM-DD"); nulo enquanto não há desligamento. */
  terminationDate?: string | null;
  terminationReason?: string | null;
}

export interface Leave {
  id: string;
  /** Código da Tabela 18 do eSocial; "15" são férias. */
  reason: string;
  startDate: string;
  endDate: string | null;
  days: number | null;
  acquisitionStart: string | null;
  acquisitionEnd: string | null;
  soldDays: number;
  note: string | null;
  cancellationReason: string | null;
}

export interface LeaveList {
  version: string;
  items: Leave[];
}

export interface ImportError {
  column: string | null;
  code: string;
}

export interface ImportRow {
  line: number;
  name: string;
  cpf: string;
  /** Com os zeros à esquerda que a planilha tirou; nulo quando nada foi completado. */
  completedCpf: string | null;
  admission: string;
  salary: string;
  jobTitle: string;
  errors: ImportError[];
}

export interface EmployeeImport {
  rows: ImportRow[];
  invalid: number;
  imported: number;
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

export interface PayrollRun {
  id: string;
  companyId: string;
  competence: string;
  kind: 'monthly';
  paymentMonth: string;
  state: 'open' | 'calculating' | 'calculated';
  warnings: Coded[];
}

export interface Coded {
  code: string;
}

export interface MovementEntry {
  description: string;
  type: 'earning' | 'deduction';
  amount: number;
  inss: boolean;
  irrf: boolean;
  fgts: boolean;
}

export interface Movement {
  /** Nula enquanto nada foi gravado. */
  version: string | null;
  dependents: number;
  monthSalary: number | null;
  monthSalaryReason: string | null;
  offPayroll: boolean;
  offPayrollReason: string | null;
  entries: MovementEntry[];
}

export interface Totals {
  earnings: number;
  deductions: number;
  inss: number;
  irrf: number;
  net: number;
  fgts: number;
}

export type Situation = 'not_calculated' | 'blocked' | 'current' | 'outdated';

export interface SheetLine {
  employment: { id: string; name: string; cpf: string; jobTitle: string; admissionDate: string; baseSalary: number };
  movement: Movement;
  warnings: Coded[];
  impediments: Coded[];
  situation: Situation;
  calculationId: string | null;
  checked: boolean;
  totals: Totals | null;
}

export interface SheetCounts {
  lines: number;
  current: number;
  outdated: number;
  blocked: number;
  notCalculated: number;
  offPayroll: number;
  checked: number;
}

export interface SheetPage extends PayrollRun, Page<SheetLine> {
  company: { legalName: string; cnpj: string };
  totals: Totals;
  counts: SheetCounts;
}

export interface CalculationSummary {
  calculated: number;
  unchanged: number;
  blocked: number;
  offPayroll: number;
  /** A chave já tinha concluído este pedido: nada foi calculado agora. */
  replayed: boolean;
}

export interface Calculation {
  id: string;
  status: 'current' | 'outdated' | 'superseded';
  checked: boolean;
  competence: string;
  paymentMonth: string;
  inputs: { salary: number; monthSalaryInformed: boolean; dependents: number; admissionDate: string };
  engineVersion: string;
  rounding: { decimals: number; mode: string };
  totals: Totals;
  bases: { inss: number; irrf: number; fgts: number };
  lines: {
    kind: 'salary' | 'earning' | 'deduction' | 'inss' | 'irrf';
    description: string | null;
    amount: number;
    inss: boolean | null;
    irrf: boolean | null;
    fgts: boolean | null;
  }[];
  memory: { tax: Tax; steps: CalculationStep[] }[];
  tables: { tax: Tax; effectiveFrom: string; source: string }[];
}

export interface RunPayslip {
  calculationId: string;
  calculatedAt: string;
  paymentMonth: string;
  salary: number;
  monthSalaryInformed: boolean;
  dependents: number;
  admissionDate: string;
  totals: Totals;
  bases: Calculation['bases'];
  fgtsRate: number;
  lines: Calculation['lines'];
  memory: Calculation['memory'];
  tables: (Calculation['tables'][number] & { officiallyVerified: boolean })[];
}

export interface RunPayslipItem {
  employment: { id: string; name: string; cpf: string; jobTitle: string; admissionDate: string };
  situation: Situation;
  offPayroll: boolean;
  checked: boolean;
  warnings: Coded[];
  impediments: Coded[];
  /** O resultado gravado; nulo para impedido, não calculado ou fora da folha. */
  payslip: RunPayslip | null;
}

export interface RunPayslips {
  runId: string;
  competence: string;
  paymentMonth: string;
  warnings: Coded[];
  company: { legalName: string; cnpj: string };
  /** Só das linhas atuais, que são as que podem ser impressas. */
  totals: Totals;
  items: RunPayslipItem[];
}

export type ComparisonState = 'current' | 'outdated' | 'not_calculated' | 'blocked' | 'off_payroll' | 'terminated' | 'absent';

/** Os valores são nulos quando não há resultado gravado. */
export interface ComparisonSide {
  state: ComparisonState;
  salary: number | null;
  monthSalaryInformed: boolean;
  dependents: number | null;
  net: number | null;
}

export interface ComparisonDifference {
  amount: number;
  /** Nulo quando o anterior é zero. */
  percent: number | null;
}

export interface ComparisonLine {
  employment: { id: string; name: string; cpf: string };
  membership: 'stayed' | 'entered' | 'left';
  /** Nulo quando não dá para afirmar. */
  changed: boolean | null;
  current: ComparisonSide;
  previous: ComparisonSide;
  salaryDifference: ComparisonDifference | null;
  netDifference: ComparisonDifference | null;
  dependentsChanged: boolean | null;
  entries: {
    type: MovementEntry['type'];
    description: string;
    before: number | null;
    after: number | null;
    incidencesChanged: boolean;
  }[];
}

export interface RunComparison {
  runId: string;
  competence: string;
  /** Desligados que ainda constam numa das folhas e não têm linha aqui. */
  leftOut: number;
  previous: { competence: string; runId: string | null; status: 'missing' | 'not_calculated' | 'available' };
  items: ComparisonLine[];
}

export type CopySkip = 'has_movement' | 'previous_off_payroll' | 'source_changed' | 'nothing_to_copy';

export interface PreviousEntries {
  previousCompetence: string;
  previousRunId: string | null;
  items: {
    employment: { id: string; name: string; cpf: string };
    entries: MovementEntry[];
    sourceVersion: string;
    skip: CopySkip | null;
  }[];
}

export interface CopyOutcome {
  copied: string[];
  skipped: { employmentId: string; reason: CopySkip }[];
}

export interface SalaryHistory {
  version: string;
  items: {
    id: string;
    effectiveFrom: string;
    baseSalary: number;
    jobTitle: string;
    reason: string | null;
    createdAt: string;
  }[];
}
