# PROP-007 — Folha mensal: movimento, cálculo e conferência

**Status:** movimento, cálculo e conferência implementados, na API e na tela. Ainda não há fechamento. Os itens **[ABERTO]** abaixo aguardam Jeremias; o que o código faz neles é provisório.

## 1. O que existe

- **Folha** (`payroll.runs`): empresa, competência, tipo (só Mensal), mês de pagamento e estado. Uma por empresa, competência e tipo (o escopo exclusivo da OD-002). O estado é explícito (OD-021): **Aberta → Calculando → Calculada → Calculando**. Não há Fechada nem Conferida. O movimento é aceito em qualquer desses estados (seção 4).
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
| `GET /payroll/runs/{id}?page=&pageSize=` | Folha e uma linha por vínculo admitido até o fim da competência, por nome (`view`); desligados, na seção 3 |
| `PUT /payroll/runs/{id}/movements/{employmentId}` | Grava o movimento inteiro (`edit`); `version` nula na primeira vez, depois a lida; divergente: 409 `payroll.movement.version_conflict` |
| `POST /payroll/runs/{id}/calculate` `{idempotencyKey, employmentIds?}` | Calcula todos os vínculos ou os listados (`payroll.runs.calculate`) |
| `GET /payroll/runs/{id}/payslips?employmentId=` | Holerites e resumo a partir do resultado gravado, da folha ou de um vínculo (`view` e `payroll.payslips.view`) |
| `GET /payroll/runs/{id}/comparison` | Compara a folha com a da competência anterior da mesma empresa (`view`) |
| `GET` e `POST /payroll/runs/{id}/previous-entries` | Prévia (`view`) e cópia (`edit`) dos lançamentos da competência anterior, `{items:[{employmentId, sourceVersion}]}` |
| `GET /payroll/calculations/{id}` | Memória de um resultado, vigente ou substituído (`view`) |
| `PUT` e `DELETE /payroll/calculations/{id}/check` | Marca e desmarca a conferência (`payroll.runs.check`) |

Avisos (não bloqueiam, sempre `[{code}]`): `payroll.movement.dependents_not_informed` e `payroll.payment_before_competence`. Impedimentos (o cálculo não roda para a linha): `payroll.movement.month_salary_required` e `payroll.employment_terminated`.

## 3. Cálculo e conferência

### Job (OD-002)

- O cálculo roda na própria requisição. SignalR fica de fora: não há progresso, só a resposta.
- `pg_try_advisory_xact_lock` por escritório, empresa, competência e tipo. Ocupado: 409 `payroll.calculation.in_progress`. Não há takeover.
- Vínculos e salários são lidos (e a seleção validada) já com o lock, numa consulta só: um pedido atrasado não grava salário velho por cima do novo.
- O job `Running` é gravado em `payroll.jobs` por outra conexão, junto com o estado Calculando. Resultados, job `Succeeded` e estado Calculada saem numa única transação.
- Falha: nada de resultado parcial, job `Failed`, folha volta ao estado anterior. Processo morto no meio: o job fica `Running` até o próximo cálculo obter o lock, que o marca `Interrupted`. Até lá a folha aparece como Calculando.
- `idempotencyKey` (até 100 caracteres) é única no escritório. Repetir um pedido concluído devolve as contagens dele com `replayed: true`; repetir um que falhou ou foi interrompido calcula de novo no mesmo job; usar a chave em outra folha ou outra seleção dá 409 `payroll.calculation.idempotency_key_reused`.
- A desconexão do cliente não cancela o cálculo.

### O que é calculado

- Salário do mês informado ou, sem ele, o vigente na competência (PROP-006); dependentes e lançamentos do movimento (os mesmos que a folha mostra); tabelas vigentes e arredondamento provisório (PROP-004).
- Fora da folha não calcula. Linha impedida (admissão depois do dia 1 sem salário do mês, base negativa, tabela ausente) não derruba as demais. Nada de proporcional.
- Líquido negativo é calculado e alertado.
- `calculations` guarda totais, impressão digital, salário, dependentes, mês de pagamento, admissão, vigência e fonte das tabelas, arredondamento e versão do motor; `calculation_lines` e `calculation_steps`, o holerite e a memória (OD-020). Um vigente por vínculo; o anterior recebe `replaced_at_utc` e é preservado. O banco recusa `DELETE` e qualquer outro `UPDATE`.

### Situação e conferência

- Cada leitura recalcula em memória e compara a impressão digital: `not_calculated`, `blocked`, `current` ou `outdated`. Entram nela: versão do motor, arredondamento, competência, mês de pagamento, admissão, salário usado, dependentes, lançamentos e os **valores** das tabelas usadas. Justificativa do salário do mês, motivo, nome e cargo não entram.
- A conferência vale se a última marca do resultado vigente estiver ativa e a situação for `current`. Mudança de entrada a derruba na leitura, sem gravar nada; se a entrada voltar ao valor anterior, ela volta a valer.
- Recalcular com a mesma impressão digital não cria resultado e mantém a marca.
- Marcar resultado substituído ou desatualizado: 409 `payroll.calculation.superseded` ou `payroll.calculation.outdated`. Desmarcar é sempre aceito. `checks` só recebe inserção, com autor e hora UTC.
- Conferir não bloqueia a edição.
- A versão do motor (`PayslipCalculator.EngineVersion`) **precisa subir** quando uma mudança de código puder alterar um resultado.

### Desligados

O desligamento é do Cadastro ([PROP-005 §7](PROP-005-backend-fase2.md)). Regra decidida pelo dono do produto: desligado não tem folha mensal calculada nem recebe lançamento ou cópia do mês anterior; no mês da saída aparece como espelho da rescisão.

- **Mês da saída** (data de desligamento dentro da competência, mesmo no último dia): a linha aparece com situação `termination` ("Rescisão"), informativa: "Valores virão do cálculo da rescisão, que ainda não existe". Sem valores, fora dos totais, contada só em `counts.termination` (não entra em "a conferir" nem em impedidas), sem impedimento, cálculo, conferência nem holerite. Vale também para quem já tinha movimento ou cálculo gravado: nada disso é mostrado nem somado (continua gravado).
- **Meses seguintes:** o vínculo não entra na folha. Se já havia movimento ou cálculo numa dessas folhas, a linha continua visível, impedida por `payroll.employment_terminated` (ou só com esse alerta, se fora da folha); o resultado anterior fica na memória como desatualizado e não entra nos totais.
- **Competências anteriores** ao mês da saída seguem normais.
- **Gravação:** do mês da saída em diante, gravar movimento responde 409 `payroll.employment_terminated` (ou `payroll.employment_not_in_run` para quem nem está na folha), e a cópia do mês anterior não o inclui.
- **Impressão digital:** a data não entra. Um desligamento posterior à competência não muda a folha, e resultados de quem não foi desligado continuam iguais aos gravados antes.
- **Holerite:** a linha de rescisão não vai para o papel nem torna o resumo parcial. O simulado recusa o mês da saída com `payroll.termination_month_not_included` e as competências seguintes com `payroll.competence_after_termination`.

#### Desenho futuro do espelho (não implementado)

A rescisão seguirá o manual do eSocial. Calculada, suas verbas aparecem na folha do mês da saída como espelho, com uma rubrica de "pagamento de rescisão" que desconta o valor já pago e deixa o líquido a pagar zerado. Até lá não há valores nem essa rubrica.

### O GET da folha

Cada linha traz `situation`, `calculationId`, `checked` e `totals` (`earnings`, `deductions`, `inss`, `irrf`, `net`, `fgts`); `deductions` inclui INSS e IRRF, então proventos − descontos = líquido. Os totais da linha são os do resultado vigente, mesmo desatualizado ou impedido. A folha traz `totals` (soma das linhas `current` e `outdated`) e `counts` (`lines`, `current`, `outdated`, `blocked`, `notCalculated`, `offPayroll`, `checked`), sempre da folha inteira, não da página. Alertas novos em `warnings`: `payroll.net_negative`, `payroll.duplicate_cpf`, `payroll.table_from_previous_year`.

### Holerites e resumo impressos

- A tela usa só o resultado gravado; nada é recalculado nela. Linha `current` e `outdated` vêm com o holerite; impedida, não calculada ou fora da folha, sem.
- Só `current` vai para o papel. A desatualizada aparece marcada "NÃO IMPRIMIR"; antes de imprimir, a folha é relida (se mudou, não imprime) e quem fica de fora é listado e confirmado. Vale para o botão e para Ctrl+P; imprimir pelo menu do navegador sai sem valores, com a orientação de usar o botão.
- Vínculos e alertas são os mesmos da folha (quem saiu antes e não tem nada gravado não entra).
- Os totais do resumo vêm da API e somam só as linhas `current`; havendo linha sem valores, o resumo se diz parcial.
- Um holerite por página, sem a memória (opcional na tela). Sem conferência ou não, imprime: o papel diz "não conferido" e que tabelas e arredondamento não estão validados.
- O resultado não guarda razão social, CNPJ, nome, CPF nem cargo: o holerite mostra os do Cadastro no momento da leitura.

### Comparação com o mês anterior

- Só leitura, pelos resultados gravados; nada é recalculado nem alterado. A tela mostra fatos: quem entrou ou saiu, salário usado, dependentes, lançamentos, líquido e a diferença em R$ e %.
- **Entrou/saiu:** estar na folha é ter sido admitido até o fim da competência, não ter sido desligado até o fim dela e não estar fora dela. Quem saiu no mês aparece como "Desligado/Rescisão". Os vínculos são os mesmos que cada folha mostra. Quem não está em nenhuma das duas não aparece.
- Sem folha no mês anterior (`missing`), não há linhas. Sem nenhum resultado nela (`not_calculated`), ou numa linha sem cálculo, os valores são nulos, nunca zero. Resultado desatualizado aparece marcado; linha impedida aparece como impedida, sem valores, como na folha. Desligados que ainda constam numa das folhas ficam fora e são contados. 01/0001 não tem anterior (400).
- "Sem mudança" só é afirmado com os dois resultados atuais; do contrário, se nada difere, a linha fica "sem como comparar" e continua no filtro "mudou".
- Lançamentos são comparados por tipo e descrição; repetidos são somados por combinação de incidências. O percentual é sobre o líquido anterior (nulo se for zero). O filtro de percentual é digitado, sem limite padrão.

### Cópia dos lançamentos do mês anterior

- Parte do movimento gravado na folha anterior, com prévia e escolha por empregado; nada vem marcado.
- Grava pelo mesmo caminho da digitação (trilha e versão). Copia só os lançamentos e as incidências; salário do mês e "fora da folha" nunca vêm. Os dependentes são os que a linha já mostrava.
- Pula e informa quem já tem movimento na folha (mesmo sem lançamento), quem estava fora da folha no mês anterior e quem teve a origem alterada depois da prévia.
- Quem foi desligado até o fim da competência não recebe cópia, mesmo que ainda conste na folha pelo que já tinha gravado.
- Cada empregado é gravado à parte: uma falha no meio deixa os já copiados.

## 4. Escolhas revisáveis

- O movimento só é gravado quando alguém o salva; antes disso a linha é montada na leitura, com `version` nula.
- Os dependentes vêm do movimento **gravado** mais recente de competência anterior (o do mês anterior, quando existe). Assim um mês sem gravação não zera o número. Só os dependentes são copiados.
- Depois do desligamento não se grava movimento, nem para marcar "fora da folha": o acerto da saída depende da rescisão, que não existe.
- A justificativa é obrigatória quando há salário do mês informado, e o motivo quando a pessoa está fora da folha.
- Marcar fora da folha não apaga lançamentos; o cálculo os ignora. O resultado anterior fica guardado, mas não aparece na folha.
- O movimento continua aceito com a folha Calculando: um processo morto não trava a edição, e o que mudar durante o cálculo aparece como desatualizado.
- Uma linha que passou a ser impedida mantém o resultado vigente anterior, visível na memória como desatualizado.
- Se a admissão for corrigida no Cadastro para depois da competência, a linha some da folha; o movimento e a trilha continuam gravados.

## 5. Pendências

1. **[ABERTO] Proporcional.** Não há cálculo proporcional (admissão, faltas, afastamento): quem entrou depois do dia 1 precisa do salário do mês informado à mão. Falta decidir a regra (30 dias, dias corridos ou úteis) e se o sistema passa a sugerir o valor.
2. **[ABERTO] Mês de pagamento.** É informado ao abrir a folha e não muda (não há edição). Falta decidir o padrão (mês seguinte?), se pode ser alterado e como tratar adiantamento ou vários pagamentos no mês, que afetam o IRRF (PROP-004).
3. **[ABERTO] Dependentes.** Hoje são um número no movimento. Falta decidir se vão para o Cadastro (com nome, parentesco e vigência) e se IRRF e salário-família usam contagens diferentes.
4. **[ABERTO] Rescisão.** Há desligamento no Cadastro (seção 3), mas não rescisão: nada de saldo de salário, aviso prévio, férias, 13º ou multa do FGTS. No mês da saída a linha é só o espelho sem valores (seção 3).
5. **[ABERTO] Mesmo CPF em dois vínculos.** São duas linhas independentes, cada uma com os seus dependentes. Falta decidir a apuração conjunta de INSS e IRRF e como evitar contar o dependente duas vezes.
6. A linha mostra o salário e o cargo com vigência na competência, lidos na hora: uma correção no histórico muda o que folhas passadas mostram. O resultado guarda o salário usado e passa a `outdated`; o cargo não é guardado no resultado.
7. A trilha do movimento é consultável ([PROP-009](PROP-009-trilha-de-alteracoes.md)). Não há exclusão de folha ou de movimento, fechamento nem reabertura (PD-010 segue [ABERTO]). Sem fechamento, uma folha antiga fica `outdated` se o histórico, as tabelas ou o motor mudarem.
8. O GET da folha e o cálculo leem a folha inteira de uma vez; para empresas grandes, medir (OD-026).
