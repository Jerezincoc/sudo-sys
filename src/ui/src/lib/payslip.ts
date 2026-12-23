/** Leitura e formatação do holerite. A API valida de novo. */

export const isMonth = (text: string): boolean => /^(0[1-9]|1[0-2])\/(?!0000)\d{4}$/.test(text);

/** Inteiro de 0 a 99; nulo para o resto. */
export function parseDependents(input: string): number | null {
  const text = input.trim();
  return /^\d{1,2}$/.test(text) ? Number(text) : null;
}

// Os passos da memória não são arredondados: mostrar só centavos esconderia a conta.
const exact = new Intl.NumberFormat('pt-BR', { minimumFractionDigits: 2, maximumFractionDigits: 8 });
const percent = new Intl.NumberFormat('pt-BR', { style: 'percent', maximumFractionDigits: 4 });

export const formatExact = (value: number): string => exact.format(value);

export const formatRate = (rate: number): string => percent.format(rate);
