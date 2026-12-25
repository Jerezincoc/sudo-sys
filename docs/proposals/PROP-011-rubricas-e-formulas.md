# PROP-011 — Rubricas e motor de fórmulas

**Status:** cadastro, motor, API, tela e simulação implementados. **As rubricas ainda não entram na folha.** Os itens **[ABERTO]** aguardam Jeremias; o que o código faz neles é provisório.

Base: PD-005, PD-006, PD-007, PD-008, OD-019, OD-022.

## 1. A rubrica

| Campo | Conteúdo |
|---|---|
| Código | Número único no Escritório (1 a 999999). Não muda. |
| Vale a partir de | Competência. Cada gravação é uma versão nova; nada é sobrescrito (o banco recusa `UPDATE` e `DELETE`). |
| Nome | Até 100 caracteres. |
| Tipo | Provento, desconto, informativa, informativa dedutora (o `tpRubr` do eSocial). |
| O que se digita | Nada (automática), horas, dias ou valor. |
| Classificação | Salário, hora extra, adicional, gratificação ou comissão, benefício, falta ou atraso, adiantamento, férias, 13º, rescisão, tributo, outros. **[ABERTO]** se a lista serve. |
| Natureza eSocial | Quatro dígitos da Tabela 03, opcional. Não é conferida contra a lista oficial. |
| Fator | Número usado pela sigla `FATOR` (1,5 na hora extra de 50%). |
| Fórmula | Texto curto; grava-se a forma canônica e a versão da gramática. |
| Incidências | INSS, IRRF e FGTS, cada uma explícita. Informativa não incide. |
| Média de férias | Não entra, pelo valor, ou pela quantidade (horas/dias, pagos pelo valor atual). Só provento. Guardar e usar as médias fica com o trabalho de férias. |

## 2. Fórmulas

Vírgula é o decimal; ponto é recusado (`1.000` é ambíguo); `;` separa argumentos. Operadores `+ - * /` e parênteses.

Funções: `MIN`, `MAX`, `ABS`, `ARRED(a;casas)`, `TRUNCAR(a;casas)`, `SE(a>b;então;senão)` (`= <> < <= > >=`), `V(código)` (valor de outra rubrica) e `R(código)` (horas ou dias de outra rubrica). Rubrica citada e não lançada vale zero; rubrica que não existe na competência é recusada ao salvar.

| Sigla | Significado |
|---|---|
| `SB` | Salário do mês (o informado no movimento ou o cadastrado) |
| `SC` | Salário contratual cadastrado |
| `SH` | Salário-hora: `SC ÷ HM`, sem arredondar |
| `SD` | Salário-dia: `SC ÷ 30`, sem arredondar |
| `SM` | Salário mínimo |
| `HM` | Horas mensais (divisor) |
| `DM`, `DU`, `DR` | Dias do mês, dias úteis, domingos e feriados |
| `DEP` | Dependentes |
| `REF`, `VALOR`, `FATOR` | O digitado (horas/dias ou valor) e o fator da rubrica |
| `TP`, `TD` | Total de proventos e de descontos (com INSS e IRRF) |
| `BINSS`, `INSS`, `BIRRF`, `IRRF`, `BFGTS`, `FGTS` | Bases e tributos (`BIRRF` é o rendimento tributável antes das deduções) |
| `LIQ` | Líquido (na prática, só informativa) |

Exemplos:

| Rubrica | Digita | Fórmula |
|---|---|---|
| Hora extra 50% (fator 1,5) | horas | `SH*FATOR*REF` |
| Falta (desconto, com incidências) | dias | `SD*REF` |
| Adiantamento (fator 0,4) | nada | `SB*FATOR` |
| Vale-transporte (desconto, sem incidências) | valor | `MIN(SB*0,06;VALOR)` |
| DSR sobre as horas extras 50 e 100 | nada | `SE(DU>0;(V(50)+V(100))/DU*DR;0)` |

**[ABERTO]** `SB` foi lido como o salário do mês; o total bruto é `TP`.

## 3. Ordem de cálculo

Não é pela ordem dos códigos: é pelo que cada fórmula cita. `TP` depende de todos os proventos; `BINSS`, das rubricas que incidem em INSS; `INSS`, de `BINSS`; `TD`, dos descontos, do INSS e do IRRF. Fórmula circular (provento que usa `TP`; rubrica com INSS que usa `INSS`; duas rubricas que se citam) é recusada ao salvar, **em cada vigência a partir da nova**, com o caminho do ciclo. Gravações do mesmo Escritório são serializadas.

O resultado de cada rubrica é arredondado pela política central (provisória). Provento ou desconto negativo, ou base negativa, impede o cálculo.

## 4. Segurança

Analisador próprio; não há `eval`, reflexão, banco ou relógio. Limites: 500 caracteres, 200 termos, 32 níveis. Divisão por zero, estouro e dado ausente viram recusa, não erro 500. Permissões `payroll.rubrics.view` e `payroll.rubrics.manage`; autor e hora ficam na versão.

## 5. API

| Rota | Uso |
|---|---|
| `GET /payroll/rubrics?competence=MM/AAAA` | Rubricas vigentes (sem competência, a última definição) |
| `GET /payroll/rubrics/{id}` | Todas as versões |
| `GET /payroll/rubrics/variables` | Siglas |
| `POST /payroll/rubrics` | Cria |
| `POST /payroll/rubrics/{id}/versions` `{revision, …}` | Nova versão; `revision` é a última lida |
| `POST /payroll/rubrics/simulate` | Calcula um empregado hipotético; não grava |

## 6. O que falta

1. Lançar rubricas no movimento da folha e calculá-las no `PayrollEvaluator`, com o resultado guardando código, referência, valor e fórmula (base das médias) e entrando na impressão digital. O lançamento avulso continua convivendo.
2. `HM` no vínculo, tabela de salário mínimo com vigência, `DU`/`DR` por competência.
3. Rubricas fixas por empregado (automáticas aplicadas sem lançar mês a mês).
4. Proporcional, pensão sobre o líquido (circular com o IRRF), médias, férias, 13º, rescisão, eSocial S-1010 e códigos de incidência, variação por empresa.

**[ABERTO]**
- Rubrica automática vale para todos os empregados ou só para quem for marcado?
- Horas digitadas em decimal (`10,5`) ou como `10:30`?
- `DU` e `DR` digitados por competência ou tirados de um calendário?
- Pagamento de rescisão que zera o líquido no mês da saída: `TP-TD` inclui a própria rubrica, então não é fórmula; será um passo final do processo de rescisão.
