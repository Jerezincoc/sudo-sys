import type { PayslipPreview } from '../api/types';
import { t } from '../i18n/pt-BR';
import { formatCnpj, formatCpf, formatDate, formatMoney } from '../lib/format';
import { formatRate } from '../lib/payslip';
import { MemorySteps } from './MemorySteps';

const p = t.payslip;

/** Demonstrativo e memória de cálculo (OD-020). Só apresenta o que a API calculou. */
export function PayslipDocument({ payslip }: { payslip: PayslipPreview }) {
  const identification: [string, string][] = [
    [p.company, payslip.company.legalName],
    [p.cnpj, formatCnpj(payslip.company.cnpj)],
    [p.employee, payslip.employee.name],
    [t.employees.cpf, formatCpf(payslip.employee.cpf)],
    [t.employees.jobTitle, payslip.employee.jobTitle],
    [t.employees.admissionDate, formatDate(payslip.employee.admissionDate)],
    [p.competence, payslip.competence],
    [p.paymentMonth, payslip.paymentMonth],
    [p.dependents, String(payslip.dependents)],
  ];

  return (
    <article className="payslip">
      {/* Tabela só de moldura: o navegador repete o thead em cada página impressa. */}
      <table className="page-frame" role="presentation">
        <thead className="page-header">
          <tr>
            <td>
              {[
                p.simulation,
                payslip.company.legalName,
                payslip.employee.name,
                `${t.employees.cpf} ${formatCpf(payslip.employee.cpf)}`,
                `${p.competence} ${payslip.competence}`,
              ].join(' · ')}
            </td>
          </tr>
        </thead>
        <tbody>
          <tr>
            <td>
              <h2>{p.document}</h2>
              {payslip.warnings.length > 0 && (
                <ul className="payslip-warnings">
                  {payslip.warnings.map((warning) => (
                    <li key={`${warning.code}-${warning.tax}`}>
                      {p.warnings[warning.code]?.(warning.tax ? p.taxes[warning.tax] : '', warning.tableEffectiveFrom ?? '') ??
                        warning.code}
                    </li>
                  ))}
                </ul>
              )}
              <dl className="identification">
                {identification.map(([term, value]) => (
                  <div key={term}>
                    <dt>{term}</dt>
                    <dd>{value}</dd>
                  </div>
                ))}
              </dl>
              <table>
                <thead>
                  <tr>
                    <th scope="col">{p.description}</th>
                    <th scope="col" className="number">
                      {p.earnings}
                    </th>
                    <th scope="col" className="number">
                      {p.deductions}
                    </th>
                  </tr>
                </thead>
                <tbody>
                  {payslip.lines.map((line) => (
                    <tr key={line.code}>
                      <td>{p.lines[line.code]}</td>
                      <td className="number">{line.type === 'earning' && formatMoney(line.amount)}</td>
                      <td className="number">{line.type === 'deduction' && formatMoney(line.amount)}</td>
                    </tr>
                  ))}
                </tbody>
                <tfoot>
                  <tr>
                    <th scope="row">{p.totals}</th>
                    <td className="number">{formatMoney(payslip.totals.earnings)}</td>
                    <td className="number">{formatMoney(payslip.totals.deductions)}</td>
                  </tr>
                  <tr className="net">
                    <th scope="row">{p.net}</th>
                    <td className="number" colSpan={2}>
                      R$ {formatMoney(payslip.totals.net)}
                    </td>
                  </tr>
                  <tr>
                    <th scope="row">{p.fgts(formatMoney(payslip.fgts.base), formatRate(payslip.fgts.rate))}</th>
                    <td className="number" colSpan={2}>
                      R$ {formatMoney(payslip.fgts.amount)}
                    </td>
                  </tr>
                </tfoot>
              </table>

              <h3>{p.memory}</h3>
              <MemorySteps memory={payslip.memory} />

              <h3>{p.tables}</h3>
              <ul>
                {payslip.tables.map((table) => (
                  <li key={table.tax}>
                    {p.table(p.taxes[table.tax], table.effectiveFrom, table.source)}
                    {!table.officiallyVerified && <strong> {p.unverified}</strong>}
                  </li>
                ))}
              </ul>
            </td>
          </tr>
        </tbody>
      </table>
    </article>
  );
}
