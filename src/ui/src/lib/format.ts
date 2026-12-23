/** Formatação e leitura no formato brasileiro. Sem `Date` e sem aritmética em ponto flutuante. */

export const MAX_SALARY = 999_999_999.99;

const money = new Intl.NumberFormat('pt-BR', { minimumFractionDigits: 2, maximumFractionDigits: 2 });

export const formatMoney = (value: number): string => money.format(value);

/**
 * Lê um valor digitado como "1.234,56", "1234,5" ou "R$ 1.234". Devolve nulo para o que for ambíguo
 * (como "1234.56"), negativo, zero, com mais de duas casas ou acima do teto.
 */
export function parseMoney(input: string): number | null {
  const text = input.replace(/^\s*R\$/, '').trim();
  if (!/^(\d{1,3}(\.\d{3})+|\d+)(,\d{1,2})?$/.test(text)) {
    return null;
  }

  // O número só nasce do texto decimal pronto: com até 15 algarismos, vai e volta sem perder centavo.
  const value = Number(text.replace(/\./g, '').replace(',', '.'));
  return value > 0 && value <= MAX_SALARY ? value : null;
}

/** Data civil "AAAA-MM-DD" como "DD/MM/AAAA", sem passar por fuso horário. */
export function formatDate(iso: string): string {
  const match = /^(\d{4})-(\d{2})-(\d{2})$/.exec(iso);
  return match ? `${match[3]}/${match[2]}/${match[1]}` : iso;
}

export function formatCpf(value: string): string {
  return value.replace(/^(\d{3})(\d{3})(\d{3})(\d{2})$/, '$1.$2.$3-$4');
}

export function formatCnpj(value: string): string {
  return value.replace(/^([0-9A-Z]{2})([0-9A-Z]{3})([0-9A-Z]{3})([0-9A-Z]{4})(\d{2})$/, '$1.$2.$3/$4-$5');
}
