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
  name: string;
  cpf: string;
  admissionDate: string;
  baseSalary: number;
  jobTitle: string;
  version: string;
}
