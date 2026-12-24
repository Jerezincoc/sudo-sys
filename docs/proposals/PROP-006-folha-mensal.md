# PROP-006 — Folha mensal: movimento

**Status:** backend do movimento implementado. Ainda não há cálculo da folha, fechamento nem tela. Os itens **[ABERTO]** abaixo aguardam Jeremias; o que o código faz neles é provisório.

## 1. O que existe

- **Folha** (`payroll.runs`): empresa, competência, tipo (só Mensal), mês de pagamento e estado. Uma por empresa, competência e tipo (o escopo exclusivo da OD-002). O estado é explícito (OD-021) e hoje só existe **Aberta**; Calculando e Calculada entram com o cálculo, e só a folha aberta aceita movimento.
- **Movimento** (`payroll.movements`): um por folha e vínculo, separado do cálculo (PD-010). Dependentes, salário do mês informado com justificativa, fora da folha com motivo, e lançamentos (`movement_entries`).
- **Lançamento:** descrição, provento ou desconto, valor positivo e incidências de INSS, IRRF e FGTS informadas uma a uma (PD-005). Ainda não há cadastro de rubricas.
- **Trilha** (`movement_changes` e `movement_change_entries`): antes e depois em colunas, autor e hora UTC (PD-019). Só recebe inserção: o banco recusa `UPDATE`, `DELETE` e `TRUNCATE`. Gravar o mesmo conteúdo não gera linha.
- Tudo com `office_id` (filtro, guarda de escrita), `xmin` contra gravação sobre leitura velha e sem FK para o Cadastro: a API compõe os dois módulos (OD-013).

## 2. API

Permissões `payroll.runs.view` e `payroll.runs.edit`, com alcance por empresa. Fora do alcance, empresa e folha respondem como inexistentes. A folha mostra nome, CPF e o salário e cargo vigentes na competência; como no holerite, não se exige também a permissão do Cadastro.

| Rota | Uso |
|---|---|
| `POST /payroll/runs` `{companyId, competence, paymentMonth}` | Abre a folha (`edit`); repetida: 409 `payroll.run.already_exists` |
| `GET /payroll/runs?companyId=&page=&pageSize=` | Folhas da empresa, competência mais recente primeiro (`view`) |
| `GET /payroll/runs/{id}?page=&pageSize=` | Folha e uma linha por vínculo admitido até o fim da competência, por nome (`view`) |
| `PUT /payroll/runs/{id}/movements/{employmentId}` | Grava o movimento inteiro (`edit`); `version` nula na primeira vez, depois a lida; divergente: 409 `payroll.movement.version_conflict` |

Avisos (não bloqueiam, sempre `[{code}]`): `payroll.movement.dependents_not_informed` e `payroll.payment_before_competence`. Impedimento (o cálculo não poderá rodar para a linha): `payroll.movement.month_salary_required`.

## 3. Escolhas revisáveis

- O movimento só é gravado quando alguém o salva; antes disso a linha é montada na leitura, com `version` nula.
- Os dependentes vêm do movimento **gravado** mais recente de competência anterior (o do mês anterior, quando existe). Assim um mês sem gravação não zera o número. Só os dependentes são copiados.
- A justificativa é obrigatória quando há salário do mês informado, e o motivo quando a pessoa está fora da folha.
- Marcar fora da folha não apaga lançamentos; o cálculo deverá ignorá-los.
- Se a admissão for corrigida no Cadastro para depois da competência, a linha some da folha; o movimento e a trilha continuam gravados.

## 4. Pendências

1. **[ABERTO] Proporcional.** Não há cálculo proporcional (admissão, faltas, afastamento): quem entrou depois do dia 1 precisa do salário do mês informado à mão. Falta decidir a regra (30 dias, dias corridos ou úteis) e se o sistema passa a sugerir o valor.
2. **[ABERTO] Mês de pagamento.** É informado ao abrir a folha e não muda (não há edição). Falta decidir o padrão (mês seguinte?), se pode ser alterado e como tratar adiantamento ou vários pagamentos no mês, que afetam o IRRF (PROP-004).
3. **[ABERTO] Dependentes.** Hoje são um número no movimento. Falta decidir se vão para o Cadastro (com nome, parentesco e vigência) e se IRRF e salário-família usam contagens diferentes.
4. **[ABERTO] Desligados.** O Cadastro não tem desligamento: quem saiu aparece e deve ser marcado **fora da folha** com o motivo, todo mês. Falta o desligamento no Cadastro e a rescisão.
5. **[ABERTO] Mesmo CPF em dois vínculos.** São duas linhas independentes, cada uma com os seus dependentes. Falta decidir a apuração conjunta de INSS e IRRF e como evitar contar o dependente duas vezes.
6. A linha mostra o salário e o cargo com vigência na competência, lidos na hora: uma correção no histórico muda o que folhas passadas mostram. O cálculo da folha precisará guardar o salário usado.
7. Não há consulta da trilha pela API, exclusão de folha ou de movimento, fechamento nem reabertura (PD-010 segue [ABERTO]).
