import { describe, expect, it } from 'vitest';
import { formatCnpj, formatCpf, formatDate, formatMoney, parseMoney } from './format';

describe('salário digitado', () => {
  it.each([
    ['1.234,56', 1234.56],
    ['1234,5', 1234.5],
    ['R$ 2.000', 2000],
    ['1.234', 1234],
    ['0,01', 0.01],
    ['999.999.999,99', 999999999.99],
  ])('lê %s', (input, expected) => {
    expect(parseMoney(input)).toBe(expected);
  });

  it.each(['', '1234.56', '1,234.56', '12,345', '-10', '0', '1.23,00', 'abc', '1.000.000.000,00', '1e3'])(
    'recusa %j',
    (input) => {
      expect(parseMoney(input)).toBeNull();
    },
  );

  it('não perde centavos no JSON enviado', () => {
    for (const text of ['0,07', '1.234,57', '98.765.432,10', '999.999.999,99']) {
      const sent = JSON.stringify(parseMoney(text));
      expect(Number(sent).toFixed(2)).toBe(text.replace(/\./g, '').replace(',', '.'));
    }
  });

  it('volta para a tela no formato brasileiro', () => {
    expect(formatMoney(1234.5)).toBe('1.234,50');
  });
});

describe('datas e documentos', () => {
  it('mostra a data civil sem deslocar o dia', () => {
    expect(formatDate('2026-01-01')).toBe('01/01/2026');
  });

  it('pontua CPF e CNPJ, inclusive alfanumérico', () => {
    expect(formatCpf('52998224725')).toBe('529.982.247-25');
    expect(formatCnpj('12ABC34501DE35')).toBe('12.ABC.345/01DE-35');
  });
});
