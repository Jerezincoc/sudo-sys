import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it } from 'vitest';
import type { Session } from '../api/client';
import type { EmployeeImport, ImportRow } from '../api/types';
import { t } from '../i18n/pt-BR';
import { canImport, EmployeeImportWindow, importBody, ImportPreview } from './EmployeeImport';

// Pessoa e CPF fictícios.
const row: ImportRow = {
  line: 2,
  name: 'Ana Fictícia',
  cpf: '12345678909',
  completedCpf: null,
  admission: '05/03/2026',
  salary: '2.345,67',
  jobTitle: 'Auxiliar',
  errors: [],
};
const valid: EmployeeImport = { rows: [row], invalid: 0, imported: 0 };
const invalid: EmployeeImport = {
  rows: [row, { ...row, line: 3, errors: [{ column: 'cpf', code: 'employee_import.already_employed' }, { column: null, code: 'registry.refused' }] }],
  invalid: 1,
  imported: 0,
};

describe('importação de empregados', () => {
  it('oferece o modelo e aceita CSV ou vários XML', () => {
    const html = renderToStaticMarkup(
      <EmployeeImportWindow session={{} as Session} companyId="1" onClose={() => {}} onImported={() => {}} />,
    );

    expect(html).toContain('href="/employees/import-template"');
    expect(html).toContain('accept=".csv,text/csv,.xml,application/xml,text/xml"');
    expect(html).toContain('multiple=""');
  });

  it('mostra cada erro na sua linha, com a coluna', () => {
    const html = renderToStaticMarkup(<ImportPreview result={invalid} />);

    expect(html).toContain(t.employeeImport.summary(2, 1));
    expect(html).toContain(`CPF: ${t.errors.codes['employee_import.already_employed']}`);
    expect(html).toContain(t.errors.codes['registry.refused']!);
  });

  it('mostra o CPF que será gravado quando os zeros foram completados', () => {
    const html = renderToStaticMarkup(
      <ImportPreview result={{ ...valid, rows: [{ ...row, cpf: '1234567890', completedCpf: '01234567890' }] }} />,
    );

    expect(html).toContain('1234567890');
    expect(html).toContain(t.employeeImport.completedCpf('012.345.678-90'));
  });

  it('só libera a gravação com o arquivo inteiro sem erros', () => {
    expect(canImport(null)).toBe(false);
    expect(canImport(invalid)).toBe(false);
    expect(canImport({ rows: [], invalid: 0, imported: 0 })).toBe(false);
    expect(canImport(valid)).toBe(true);
  });

  it('reúne vários XML num documento só, sem declarações, e não mistura com CSV', async () => {
    const xml = (name: string) =>
      new File([`\uFEFF<?xml version="1.0" encoding="UTF-8"?><a>${name}</a>`], `${name}.xml`);

    const body = await importBody([xml('um'), xml('dois')]);

    expect(body?.type).toBe('application/xml');
    expect(await body!.text()).toBe('<lote><a>um</a><a>dois</a></lote>');
    expect(await importBody([xml('um'), new File(['x'], 'b.csv')])).toBeNull();
  });
});
