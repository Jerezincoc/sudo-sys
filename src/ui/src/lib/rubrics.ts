import { ApiError } from '../api/client';
import { r } from '../i18n/pt-BR.rubrics';
import { errorMessage } from './errors';

export interface RubricVersion {
  revision: number;
  effectiveFrom: string;
  name: string;
  type: keyof typeof r.types;
  input: keyof typeof r.inputs;
  class: keyof typeof r.classes;
  nature: string | null;
  factor: number;
  formula: string;
  inss: boolean;
  irrf: boolean;
  fgts: boolean;
  vacationAverage: keyof typeof r.averages;
}

export interface Rubric {
  id: string;
  code: number;
  lastRevision: number;
  current: RubricVersion;
}

export interface Simulation {
  salary: number;
  lines: {
    code: number;
    name: string;
    type: keyof typeof r.types;
    amount: number;
    formula: string;
    inputs: { name: string; value: number }[];
  }[];
  earnings: number;
  deductions: number;
  inss: number;
  irrf: number;
  fgts: number;
  net: number;
}

/** "1,5" ou "1500" → número; nulo para o que for ambíguo (ponto) ou negativo. Vazio vale zero. */
export function parseDecimal(input: string): number | null {
  const text = input.trim();
  if (text === '') {
    return 0;
  }

  return /^\d{1,9}(,\d{1,6})?$/.test(text) ? Number(text.replace(',', '.')) : null;
}

export const formatDecimal = (value: number): string =>
  value.toLocaleString('pt-BR', { maximumFractionDigits: 6 });

/** A mensagem traduzida e, da fórmula, onde está o problema. */
export function rubricError(failure: unknown): string {
  const message = errorMessage(failure);
  const detail = failure instanceof ApiError ? (failure.detail ?? '') : '';
  const position = /\(position (\d+)\)/.exec(detail)?.[1];
  if (position) {
    return `${message} ${r.position(position)}`;
  }

  const path = /Circular formula: ([^.]+)\./.exec(detail)?.[1];
  return path ? `${message} ${r.path(path.replaceAll('->', '→'))}` : message;
}
