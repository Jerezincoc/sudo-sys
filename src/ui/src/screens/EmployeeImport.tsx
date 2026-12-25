import { useId, useState } from 'react';
import type { Session } from '../api/client';
import type { EmployeeImport, ImportError } from '../api/types';
import { ErrorText } from '../components/Field';
import { useSubmit } from '../components/useSubmit';
import { Window } from '../components/Window';
import { t } from '../i18n/pt-BR';
import { formatCpf } from '../lib/format';

/** O mesmo limite da API, para não ler um arquivo enorme à toa. */
const MAX_BYTES = 256 * 1024;

export const canImport = (result: EmployeeImport | null): boolean => !!result?.rows.length && result.invalid === 0;

const isXml = (file: File): boolean => /\.xml$/i.test(file.name);

/**
 * O que vai no corpo: um arquivo só segue como está; vários XML são reunidos sob um elemento raiz, sem as
 * declarações, que só valem no começo do documento.
 */
export async function importBody(files: readonly File[]): Promise<Blob | null> {
  const [first] = files;
  if (!first || (files.length > 1 && !files.every(isXml))) {
    return null;
  }

  const type = isXml(first) ? 'application/xml' : 'text/csv';
  if (files.length === 1) {
    return new Blob([await first.arrayBuffer()], { type });
  }

  // O eSocial é UTF-8; o decodificador tira o BOM.
  const decoder = new TextDecoder('utf-8', { fatal: true });
  const parts = await Promise.all(
    files.map(async (file) => decoder.decode(await file.arrayBuffer()).replace(/^\s*<\?xml[^>]*\?>/, '')),
  );
  return new Blob(['<lote>', ...parts, '</lote>'], { type });
}

/** Importação por CSV ou XML: escolher o arquivo mostra a prévia; gravar é um segundo passo, tudo ou nada. */
export function EmployeeImportWindow({
  session,
  companyId,
  onClose,
  onImported,
}: {
  session: Session;
  companyId: string;
  onClose: () => void;
  onImported: () => void;
}) {
  const [files, setFiles] = useState<File[]>([]);
  // Os bytes da prévia são os mesmos gravados, ainda que o arquivo mude no disco.
  const [content, setContent] = useState<Blob | null>(null);
  const [preview, setPreview] = useState<EmployeeImport | null>(null);
  const fileId = useId();
  const path = `/companies/${companyId}/employee-imports`;
  const done = preview?.imported ?? 0;

  const check = useSubmit(async () => {
    if (files.length === 0) {
      check.setError(t.employeeImport.noFile);
      return;
    }

    if (files.reduce((total, file) => total + file.size, 0) > MAX_BYTES) {
      check.setError(t.errors.codes['employee_import.file_too_large']!);
      return;
    }

    let bytes: Blob | null;
    try {
      bytes = await importBody(files);
    } catch {
      check.setError(t.employeeImport.notUtf8);
      return;
    }

    if (!bytes) {
      check.setError(t.employeeImport.onlyXmlTogether);
      return;
    }

    setPreview(await session.request<EmployeeImport>('POST', `${path}/preview`, bytes));
    setContent(bytes);
  });

  const commit = useSubmit(async () => {
    const result = await session.request<EmployeeImport>('POST', path, content);
    setPreview(result);
    if (result.imported > 0) {
      onImported();
    }
  });

  return (
    <Window title={t.employeeImport.title} wide dirty={false} onClose={onClose}>
      {(requestClose) => (
        <div className="window-body">
          {done > 0 ? (
            <p role="status">{t.employeeImport.done(done)}</p>
          ) : (
            <>
              <p>
                {t.employeeImport.intro}{' '}
                <a href="/employees/import-template" download>
                  {t.employeeImport.template}
                </a>
              </p>
              <p className="hint">{t.employeeImport.formats}</p>
              <div className="field">
                <label htmlFor={fileId}>{t.employeeImport.file}</label>
                <input
                  id={fileId}
                  type="file"
                  // Trocar durante o envio mostraria a prévia de um arquivo com o nome de outro.
                  disabled={check.busy || commit.busy}
                  accept=".csv,text/csv,.xml,application/xml,text/xml"
                  multiple
                  onChange={(event) => {
                    setFiles([...(event.target.files ?? [])]);
                    setPreview(null);
                    check.setError(null);
                    commit.setError(null);
                  }}
                />
              </div>
              <ErrorText message={check.error ?? commit.error} />
              <div className="buttons">
                <button type="button" disabled={check.busy} onClick={check.submit}>
                  {check.busy ? t.employeeImport.checking : t.employeeImport.check}
                </button>
              </div>
              {preview && <ImportPreview result={preview} />}
            </>
          )}
          <div className="buttons">
            <button type="button" onClick={requestClose}>
              {done > 0 ? t.common.close : t.common.cancel}
            </button>
            {done === 0 && (
              <button
                type="button"
                className="primary"
                disabled={commit.busy || !canImport(preview)}
                onClick={commit.submit}
              >
                {commit.busy ? t.common.saving : t.employeeImport.confirm}
              </button>
            )}
          </div>
        </div>
      )}
    </Window>
  );
}

const describeError = ({ column, code }: ImportError): string => {
  const message = t.errors.codes[code] ?? t.errors.unknown(code);
  const label = column && t.employeeImport.columns[column];
  return label ? `${label}: ${message}` : message;
};

export function ImportPreview({ result }: { result: EmployeeImport }) {
  const { columns } = t.employeeImport;
  return (
    <>
      <p role="status">{t.employeeImport.summary(result.rows.length, result.invalid)}</p>
      <table>
        <thead>
          <tr>
            <th scope="col">{t.employeeImport.line}</th>
            <th scope="col">{columns.nome}</th>
            <th scope="col">{columns.cpf}</th>
            <th scope="col">{columns.admissao}</th>
            <th scope="col">{columns.cargo}</th>
            <th scope="col" className="number">
              {columns.salario}
            </th>
            <th scope="col">{t.employeeImport.problems}</th>
          </tr>
        </thead>
        <tbody>
          {result.rows.map((row) => (
            <tr key={row.line}>
              <td className="code">{row.line}</td>
              <td>{row.name}</td>
              <td className="code">
                {row.cpf}
                {row.completedCpf && <div className="hint">{t.employeeImport.completedCpf(formatCpf(row.completedCpf))}</div>}
              </td>
              <td className="code">{row.admission}</td>
              <td>{row.jobTitle}</td>
              <td className="number">{row.salary}</td>
              <td>
                {row.errors.map((error) => (
                  <div key={error.code + error.column}>{describeError(error)}</div>
                ))}
              </td>
            </tr>
          ))}
        </tbody>
      </table>
    </>
  );
}
