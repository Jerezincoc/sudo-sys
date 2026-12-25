# PROP-009 — Trilha de alterações do cadastro e consulta das trilhas

**Status:** implementado no backend, sem tela. Aplica [PD-019](../PRODUCT_DECISIONS.md) e OD-015. As escolhas abaixo são técnicas e revisáveis; nada aqui fecha item [ABERTO].

## 1. O que é gravado

- Criação e edição de empresa (`legalName`, `cnpj`), pessoa (`name`, `cpf`) e vínculo (`personId`, `admissionDate`): uma linha por campo alterado em `registry.record_changes`, com antes, depois, autor (id do usuário) e instante UTC, na mesma transação da mudança. Regravar o mesmo conteúdo não gera linha.
- O banco recusa `UPDATE`, `DELETE` e `TRUNCATE` na tabela.
- Salário, cargo e desligamento continuam nas trilhas que já tinham ([PROP-006](PROP-006-historico-salarial.md), [PROP-005 §7](PROP-005-backend-fase2.md)); movimento da folha, na da [PROP-007](PROP-007-folha-mensal.md). Nada é copiado: a visão `registry.history_entries` junta cadastro, correções salariais e desligamento, um campo por linha.
- A migration `RecordHistory` não inventa trilha para o que já existia, porque não há autor conhecido. A volta apaga a trilha do cadastro (OD-006: fazer backup antes).

## 2. API

Listas paginadas (`page`, `pageSize` até 200), da mais recente à mais antiga. Fora do alcance por empresa, 404.

| Rota | Permissões |
|---|---|
| `GET /companies/{id}/history` | `registry.history.view`, `registry.companies.view`, `registry.employees.view` |
| `GET /employees/{id}/history` | `registry.history.view`, `registry.employees.view` |
| `GET /companies/{id}/movement-history` | `payroll.history.view`, `payroll.runs.view` |
| `GET /employees/{id}/movement-history` | `payroll.history.view`, `payroll.runs.view` |

- Cadastro: `{ changedAt, changedBy, source, recordType, recordId, companyId, employmentId, operation, field, before, after }`. `source` é `record`, `salary_correction` ou `termination`; `recordType`, `company`, `person`, `employment`, `salary` ou `termination`.
- Movimento: `{ id, runId, companyId, competence, employmentId, changedBy, changedAt, before, after }`, com o movimento inteiro em cada lado; `before` é nulo na primeira gravação.
- A trilha da empresa inclui os vínculos nela e os dados pessoais de quem tem vínculo nela; a do empregado, só o próprio vínculo e a pessoa. `companyId` de linha de pessoa é nulo.
- As duas permissões de trilha são novas. O MASTER as recebe; não há outro perfil com elas.

## 3. Fora e pendências

1. Trilha de **consultas** (quem leu dados pessoais), OD-015.
2. Tela.
3. **[ABERTO]** Retenção, anonimização e exportação (PD-019).
4. Quem pode ver a trilha está **[ABERTO]** (PD-019, PD-018): as permissões acima são a escolha provisória.
5. Alterações de dados pessoais anteriores ao vínculo numa empresa aparecem para quem alcança essa empresa, porque a pessoa é compartilhada no Escritório (OD-016).
6. Vigências salariais novas não entram na trilha unificada; estão em `GET /employees/{id}/salary-history`, com autor e instante.
7. `changedBy` é só o id: não há nome sem gestão de usuários na API.
8. A consulta do movimento por empregado não tem índice próprio por vínculo; medir antes de criar (OD-026).
