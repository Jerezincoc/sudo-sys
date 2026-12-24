import type { CalculationStep, PayslipPreview } from '../api/types';
import { t } from '../i18n/pt-BR';
import { formatMoney } from '../lib/format';
import { formatExact, formatRate } from '../lib/payslip';

const p = t.payslip;

/** Passos do cálculo por tributo (OD-020), no holerite e na folha. */
export function MemorySteps({ memory }: { memory: PayslipPreview['memory'] }) {
  return memory.map(({ tax, steps }) => (
    <table key={tax} className="memory">
      <caption>{p.taxes[tax]}</caption>
      <thead>
        <tr>
          <th scope="col">{p.step}</th>
          <th scope="col" className="number">
            {p.base}
          </th>
          <th scope="col" className="number">
            {p.rate}
          </th>
          <th scope="col" className="number">
            {p.value}
          </th>
        </tr>
      </thead>
      <tbody>
        {steps.map((step, index) => (
          <tr key={index}>
            <td>{stepName(step)}</td>
            {/* Nos dependentes a "base" é o valor de cada um, já dito no nome do passo. */}
            <td className="number">{step.quantity === null && formatExact(step.base)}</td>
            <td className="number">{step.rate !== null && formatRate(step.rate)}</td>
            <td className="number">{formatExact(step.value)}</td>
          </tr>
        ))}
      </tbody>
    </table>
  ));
}

function stepName(step: CalculationStep): string {
  return step.quantity === null
    ? (p.steps[step.kind] ?? step.kind)
    : p.dependentsStep(step.quantity, formatMoney(step.base));
}
