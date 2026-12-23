# PROP-004 — Primeiro cálculo de holerite (domínio)

**Status:** domínio implementado e exposto como **simulação** (seção "Holerite na tela"); **valores legais e regras abaixo aguardam conferência de Jeremias**. Não usar para pagar ninguém antes disso. Nenhum item [ABERTO] foi decidido.

## O que foi feito

- Projeto `src/core/Payroll/SudoSys.Payroll.Domain` (referencia só o `SharedKernel`). Folha continua sendo domínio *candidato* (AD-004, [ABERTO]); o nome e o recorte do módulo podem mudar.
- Tabelas com vigência (OD-022) recebidas como dados (`PayrollTables`). Não há valor legal no código de cálculo; os valores ficam no banco (ver abaixo) e os testes usam `OfficialTables.cs`. Como publicar e atualizar as tabelas segue [ABERTO] (PD-004).
- A tabela vigente é a de início mais recente até o mês de referência: a competência para INSS e FGTS, o **mês de pagamento** para o IRRF (IN RFB nº 1.500/2014, art. 58). O holerite recebe os dois. Sem tabela, ou com duas no mesmo início, o cálculo falha.
- INSS progressivo com teto; IRRF mensal com dependentes, desconto simplificado quando maior que as deduções legais e redução da Lei 15.270/2025; dispensa de retenção até o limite informado na tabela (R$ 10,00), com passo próprio na memória; FGTS como encargo; holerite de um salário mensal.
- Memória de cálculo (OD-020): cada passo com tipo, base, alíquota e valor, mais a norma e a vigência da tabela usada.
- Arredondamento: `RoundingPolicy` recebida por parâmetro (nos testes, a **provisória**: 2 casas, metade para longe do zero), aplicada **só no total de cada tributo**. Os passos intermediários ficam sem arredondar. O IRRF deduz o INSS já arredondado, que é o valor descontado.

## Holerite na tela (simulação)

- `Payroll.Application` e `Payroll.Infrastructure`; schema `payroll`, com histórico de migrations próprio, aplicado pelo `migrate`.
- As tabelas são dados nacionais, **sem `office_id`** (exceção à regra das tabelas de negócio). A vigência é a chave; a carga inicial está na migration `SeedLegalTables`, igual a `OfficialTables.cs` (um teste compara), com `officially_verified = false`. Vigência nova ou correção entra em outra migration.
- `POST /payslips/preview` `{employeeId, competence, paymentMonth, dependents}`: permissão `payroll.payslips.view`, alcance por empresa. Devolve linhas, totais, FGTS, memória e as tabelas usadas. **Não grava nada**: sem competência, movimento, rubricas ou estado de folha (OD-021 fica para quando houver processo de folha).
- A API compõe Cadastro e Folha; os módulos não se referenciam.
- Recusas: competência anterior ao mês de admissão; admissão depois do dia 1 no próprio mês (**proporcional ainda não implementado**); dependentes fora de 0 a 99; tabela sem vigência.
- **Avisos, sem bloquear** (conformidade assistiva), na tela em destaque e no papel: tabela de INSS de ano anterior ao da competência, ou de IRRF de ano anterior ao do pagamento (as tabelas não têm fim de vigência); mês de pagamento anterior à competência (pode ser adiantamento). O FGTS não entra no aviso de ano.
- Salvar o empregado ou a empresa descarta o resultado aberto (inclusive o pedido em voo) e atualiza a aba. Alterações feitas em outra sessão não são percebidas até calcular de novo.
- Na impressão, toda página repete "Simulação", empresa, empregado, CPF e competência.
- Usa o **salário atual** do cadastro, mesmo para competência passada (o Cadastro não guarda vigência salarial, PROP-005 §5).
- A consulta não fica em trilha de acesso a dados pessoais (OD-015, mesma pendência do Cadastro).
- Tela: aba "Holerite — nome", aberta pela ação na linha do empregado (tecla H), com aviso fixo e CSS de impressão.

## Lançamentos avulsos e bases por tributo (domínio)

Só o domínio: a simulação, a API e a tela continuam calculando apenas o salário. **Não são rubricas** (PD-005): não há código, cadastro, vigência, fórmula nem proporcional.

- `PayslipEntry`: descrição, tipo (provento ou desconto), valor positivo em `Money` e três incidências obrigatórias, sem padrão: INSS, IRRF e FGTS.
- Base de cada tributo = salário + proventos que incidem nele − descontos que incidem nele. O salário incide nos três, como antes. A composição de cada base fica em `Payslip.Bases` (OD-020), com o desconto em negativo; lançamento sem incidência não aparece na base, só em `Payslip.Entries`.
- O IRRF (desconto simplificado, base de cálculo e redução da Lei 15.270) usa o rendimento tributável de IRRF, isto é, a base de IRRF.
- Líquido = proventos − descontos − INSS − IRRF. Pode ser negativo: `Payslip.HasNegativeNet` sinaliza, e quem apresentar deve alertar.
- Recusas: `payroll.inss_base_negative`, `payroll.irrf_base_negative`, `payroll.fgts_base_negative` (base zero é aceita); `payroll.entry_description_required`, `payroll.entry_type_invalid`, `payroll.entry_amount_not_positive`, `payroll.entry_precision`.
- Sem lançamentos, o resultado é o de antes (golden tests inalterados).

Exemplo (testado), 01/2026: salário 6.000,00 e provento de 1.000,00 que incide só em INSS. Bases: INSS 7.000,00; IRRF e FGTS 6.000,00. INSS 781,51; IRRF 346,60; FGTS 480,00; líquido 5.871,89.

### [ABERTO], a confirmar por Jeremias

1. **INSS maior que o rendimento de IRRF** (há provento ou desconto que muda só uma das bases): o cálculo segue, deduz o INSS inteiro e a base de cálculo do IRRF zera.
2. **INSS sobre verba sem IRRF:** o INSS descontado é deduzido por inteiro no IRRF, mesmo a parte gerada por provento que não incide em IRRF. Confirmar se é dedutível ou se deve ser separado.
3. **Líquido negativo:** hoje só sinaliza; como tratar (saldo para o mês seguinte, por exemplo) não foi definido.
4. **Desconto que reduz base:** quais descontos podem reduzir cada base fica a critério de quem lança; não há sugestão nem validação (PD-005, catálogo e homologação).
5. **Antes de levar à API e à tela:** a resposta atual mostra `Gross` como linha de salário e como base do FGTS e não soma `Discounts`; com lançamentos, precisa usar `Salary`, `Bases.Fgts` e listar `Entries`.

## Fontes

Os valores foram conferidos **por resumo de página**, não no texto oficial.

| Dado | Fonte |
|---|---|
| INSS 2025: 1.518,00 (7,5%), 2.793,88 (9%), 4.190,83 (12%), 8.157,41 (14%) | Portaria Interministerial MPS/MF nº 6, de 10/1/2025 |
| INSS 2026: 1.621,00 (7,5%), 2.902,84 (9%), 4.354,27 (12%), 8.475,55 (14%) | Portaria Interministerial MPS/MF nº 13, de 9/1/2026 |
| IRRF desde maio/2025: isento até 2.428,80; 2.826,65 (7,5%, deduz 182,16); 3.751,05 (15%, 394,16); 4.664,68 (22,5%, 675,49); acima (27,5%, 908,73). Dependente 189,59; desconto simplificado 607,20 | Lei nº 15.191/2025; [tabelas 2026 da Receita](https://www.gov.br/receitafederal/pt-br/assuntos/meu-imposto-de-renda/tabelas/2026) |
| Redução desde 2026: até 5.000,00, até 312,89; de 5.000,01 a 7.350,00, 978,62 − 0,133145 × rendimentos tributáveis; limitada ao imposto | Lei nº 15.270/2025 |
| Dispensa de retenção de IRRF até 10,00 | Lei nº 9.430/1996, art. 67; IN RFB nº 1.500/2014, art. 61 |
| IRRF pelo mês do pagamento | IN RFB nº 1.500/2014, art. 58 |
| FGTS 8% | Lei nº 8.036/1990, art. 15 |

Os casos de bruto 2.800, 4.500, 6.000 e 8.500 vieram do legado (`v1.0-legacy`, `CalculoFolha.test.ts`) e foram recalculados.

## Exemplos para conferir (competência e pagamento em 01/2026)

### 1. Salário 6.000,00, sem dependentes

**INSS**

| Faixa | Base | Alíquota | Valor |
|---|---|---|---|
| até 1.621,00 | 1.621,00 | 7,5% | 121,575 |
| até 2.902,84 | 1.281,84 | 9% | 115,3656 |
| até 4.354,27 | 1.451,43 | 12% | 174,1716 |
| até 6.000,00 | 1.645,73 | 14% | 230,4022 |

Total 641,5144 → **641,51**.

**IRRF**

1. Deduções legais 641,51, maiores que 607,20: usa as legais.
2. Base: 6.000,00 − 641,51 = 5.358,49.
3. Tabela: 5.358,49 × 27,5% = 1.473,58475; − 908,73 = 564,85475.
4. Redução: 978,62 − 0,133145 × **6.000,00** = 179,75.
5. 564,85475 − 179,75 = 385,10475 → **385,10**.

**FGTS:** 6.000,00 × 8% = **480,00** (não desconta).
**Líquido:** 6.000,00 − 641,51 − 385,10 = **4.973,39**.

### 2. Salário 8.500,00, 2 dependentes

**INSS:** 121,575 + 115,3656 + 174,1716 + (8.475,55 − 4.354,27 = 4.121,28) × 14% = 576,9792 → 988,0914 → **988,09** (teto).

**IRRF**

1. Dependentes: 2 × 189,59 = 379,18. Deduções legais: 988,09 + 379,18 = 1.367,27.
2. Base: 8.500,00 − 1.367,27 = 7.132,73.
3. 7.132,73 × 27,5% = 1.961,50075; − 908,73 = 1.052,77075.
4. Acima de 7.350,00: sem redução → **1.052,77**.

**FGTS:** **680,00**. **Líquido:** 8.500,00 − 988,09 − 1.052,77 = **6.459,14**.

### 3. Salário 4.500,00, sem dependentes

**INSS:** 121,575 + 115,3656 + 174,1716 + (4.500,00 − 4.354,27 = 145,73) × 14% = 20,4022 → 431,5144 → **431,51**.

**IRRF**

1. Deduções legais 431,51, menores que 607,20: usa o desconto simplificado.
2. Base: 4.500,00 − 607,20 = 3.892,80.
3. 3.892,80 × 22,5% = 875,88; − 675,49 = 200,39.
4. Redução: até 312,89, limitada ao imposto = 200,39 → **0,00**.

**FGTS:** **360,00**. **Líquido:** 4.500,00 − 431,51 = **4.068,49**.

## Pontos para Jeremias conferir

1. **Texto oficial:** todos os valores da tabela de fontes.
2. **Base da redução do IRRF:** usamos o rendimento bruto tributável (como o exemplo da Receita), não a base após deduções.
3. **Arredondamento:** modo e momento. Ex.: bruto 1.621,00 dá INSS 121,575 → 121,58. Arredondar ou truncar por faixa pode mudar centavos.
4. **Mês do IRRF: implementado conforme a IN RFB 1.500/2014, art. 58; confirmar.** Ex.: salário de 6.000,00 de 12/2025 tem INSS 649,60; pago em 12/2025, IRRF 562,63; pago em 01/2026, IRRF 382,88 (com a redução). Os artigos citados (58 e 61) não foram conferidos no texto oficial.
5. **Tabela sem fim de vigência:** uma competência de 2027 usaria as tabelas de 2026 sem avisar, se as de 2027 não forem cadastradas. A simulação avisa quando a tabela é de ano anterior; um fim de vigência nas tabelas continua a decidir.
6. **Dispensa até R$ 10,00: implementada conforme a IN RFB 1.500/2014, art. 61, e a Lei 9.430/1996, art. 67; confirmar.** Ex.: bruto 5.020,00 apura 7,16 e não retém. O cálculo olha um pagamento só: **com vários pagamentos no mês, o limite (e a própria apuração) deve valer para a soma**, o que ainda não existe.
7. **IRRF de janeiro a abril/2025:** sem tabela confirmada; o cálculo falha. O legado usa a da Lei 14.848/2024, a conferir.

## Fora de escopo

Rubricas (cadastro, vigência e catálogo de incidências), fórmulas, movimento, pensão alimentícia e outras deduções, proporcionalidade (admissão, faltas), aprendiz e outras alíquotas de FGTS, férias, 13º, rescisão, múltiplos vínculos, encargos patronais de INSS e gravação do resultado. Salário com fração de centavo é recusado.
