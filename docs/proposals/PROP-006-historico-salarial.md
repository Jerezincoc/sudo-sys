# PROP-006 — Histórico salarial do vínculo

**Status:** implementado no backend; a tela ainda não mudou. Aplica [PD-004, PD-019](../PRODUCT_DECISIONS.md) e OD-022. As escolhas abaixo são técnicas e revisáveis; nada aqui fecha item [ABERTO].

## 1. Regra

- Salário base e cargo têm vigência por competência (`registry.salary_records`): vínculo, vigente desde, salário, cargo, autor (id do usuário), instante UTC e motivo opcional (até 500 caracteres, uma linha). As colunas `base_salary` e `job_title` saíram de `registry.employments`.
- Numa competência vale o registro mais recente com início `<=` competência. Antes da admissão futura, a leitura mostra o primeiro registro.
- A admissão cria o primeiro registro. Vigência anterior à competência da admissão é recusada.
- Vigência nova cria registro. Vigência já registrada é **corrigida**, e o antes/depois (com autor e instante) vai para `registry.salary_corrections`, que um gatilho do banco só deixa receber inserção. Regravar os mesmos valores não faz nada.
- Corrigir a data de admissão move o primeiro registro para a nova competência, também auditado. A admissão não pode alcançar nem passar do registro seguinte.
- O mês corrente é o de `America/Sao_Paulo`.

## 2. API

| Rota | Permissão | Contrato |
|---|---|---|
| `GET /employees/{id}/salary-history` | `registry.employees.view` | `{ version, items: [{ id, effectiveFrom, baseSalary, jobTitle, reason, createdBy, createdAt }] }`, do mais recente ao mais antigo |
| `POST /employees/{id}/salary-changes` | `registry.employees.edit` | `{ effectiveFrom: "MM/AAAA", baseSalary, jobTitle, reason?, version }`; responde 200 como o GET |
| `PUT /employees/{id}` | `registry.employees.edit` | contrato anterior, mais `effectiveFrom?` |
| `GET /employees`, `POST /payslips/preview` | como antes | a listagem mostra o valor de hoje; o holerite usa o da competência pedida |

- No PUT com `effectiveFrom`, há mudança se salário ou cargo diferirem dos vigentes **nessa vigência** (assim se cancela um aumento agendado). Sem ele, há mudança se diferirem do valor de hoje, e a vigência é o mês corrente (a admissão, se for futura).
- `version` continua opaca. Ela muda a cada alteração do histórico e quando o mês vira para outro registro.
- Códigos novos: `salary.effective_before_admission` (400), `salary.reason.invalid` (400), `salary.admission_conflicts_with_history` (409). Fora do escopo por empresa, `employee.not_found`.

## 3. Migração

`SalaryHistory` cria um registro por vínculo existente, na competência da admissão, com o valor que estava no cadastro, `createdBy` nulo e motivo que diz a origem. Valores anteriores a uma edição já feita não são recuperáveis. A migration remove colunas: fazer backup antes (OD-006). A volta (`Down`) devolve o valor de hoje e perde o histórico.

## 4. Pendências

1. **Tela:** na edição, oferecer "vale a partir de (MM/AAAA)" e motivo quando salário ou cargo mudarem; mostrar o histórico do empregado; traduzir os três códigos novos.
2. A trilha de correções é gravada, mas não tem consulta na API.
3. `createdBy` é só o id: não há nome sem gestão de usuários na API.
4. Não há como excluir um registro lançado na vigência errada; só corrigir os valores dele.
5. Erro de digitação corrigido pelo PUT em mês posterior vira mudança no mês corrente; para consertar o passado, usar `salary-changes` com a vigência do registro errado.
