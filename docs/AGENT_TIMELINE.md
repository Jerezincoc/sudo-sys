# Linha do tempo dos agentes — SUDO SYS 2.0

Registro **append-only** exclusivo do reinício 2.0. Não substituir, reordenar, resumir nem corrigir silenciosamente entradas antigas. Correções são novas entradas que referenciam a anterior.

## Formato obrigatório

```text
## AAAA-MM-DDTHH:mm:ss±HH:mm — agente — resumo curto

- Branch: nome
- Ação/tarefa: objetivo e resultado
- Arquivos afetados: lista ou "nenhum"
- Testes/validações: comandos/verificações e resultados
- Commit: hash, "HEAD desta entrada", "não houve" ou motivo
- Decisões/pendências: decisões registradas, dúvidas e bloqueios
- Próximo passo: ação segura recomendada
```

Regras:

- usar data/hora ISO 8601 com timezone real do ambiente;
- registrar início e encerramento de toda tarefa material;
- não incluir segredos, dados pessoais ou saídas extensas;
- nunca usar a timeline como substituta dos documentos de decisão;
- commits posteriores não reescrevem entradas anteriores.

## Entradas

## 2026-10-23T00:00:00-03:00 — Claude — assume coordenação e zera a timeline

- Branch: `chore/limpa-timeline`
- Ação/tarefa: por instrução de Jeremias, Claude assume a coordenação do projeto e Codex passa a atuar como agente executor delegado (commit/push só sob delegação de Claude); entradas anteriores da timeline removidas a pedido (permanecem no histórico git); branches remotas antigas já ausentes no `origin` (limpeza de refs com `fetch --prune`); cópias locais das branches antigas preservadas como `backup/*`
- Arquivos afetados: `AGENT_TIMELINE.md`
- Testes/validações: `git ls-remote` confirma `origin` só com `main` e tags
- Commit: HEAD desta entrada
- Decisões/pendências: pendente atualizar `ARCHITECTURE_DECISIONS.md` e `ENVIRONMENT.md` com OD-001 a OD-026
- Próximo passo: Claude propor e delegar a atualização dos documentos de arquitetura e ambiente
## 2026-10-23T00:00:00-03:00 — Claude — ARCHITECTURE_DECISIONS e ENVIRONMENT refletem OD-001 a OD-026

- Branch: `docs/atualiza-arquitetura-ambiente`
- Ação/tarefa: incorporou as decisões fechadas ao `ARCHITECTURE_DECISIONS.md` (AD-001 a AD-009 anotados, novo AD-010, "Não decisões" reduzida) e ao `ENVIRONMENT.md` (Tier 1/2, TLS, monorepo); sem criar decisão nova
- Arquivos afetados: `ARCHITECTURE_DECISIONS.md`, `ENVIRONMENT.md`, `AGENT_TIMELINE.md`
- Testes/validações: revisão do diff; sem validação automatizada de links
- Commit: HEAD desta entrada
- Decisões/pendências: versões exatas (.NET, PostgreSQL, Node, Rust), estrutura do monorepo e CI/CD continuam abertos
- Próximo passo: Jeremias priorizar WS-00/WS-01 (ADRs de detalhe e ambiente reproduzível)
## 2026-10-23T00:00:00-03:00 — Claude — WS-01: instala .NET 10 e PostgreSQL 18 na máquina de Jeremias

- Branch: `docs/ws01-baseline-ambiente`
- Ação/tarefa: instalou via winget .NET SDK 10.0.402 e PostgreSQL 18.6 (serviço local, porta 5432); registrou a proposta de baseline em `ENVIRONMENT.md` §5.1
- Arquivos afetados: `ENVIRONMENT.md`, `AGENT_TIMELINE.md`
- Testes/validações: `dotnet --list-sdks` = 10.0.402; `psql` conecta e retorna PostgreSQL 18.6; serviço Running
- Commit: HEAD desta entrada
- Decisões/pendências: confirmar baseline; Node 24 LTS e Docker não instalados; senha do superusuário de dev está em arquivo local fora do repositório
- Próximo passo: Jeremias confirmar versões; depois definir estrutura do monorepo (WS-01/WS-02)
## 2026-10-23T00:00:00-03:00 — Claude — baseline aprovado e Node 24 instalado

- Branch: `docs/confirma-baseline`
- Ação/tarefa: Jeremias aprovou .NET 10 LTS, PostgreSQL 18 e Node 24 LTS; instalou fnm + Node 24.22.1 sem alterar o Node 20 do legado; `ENVIRONMENT.md` atualizado
- Arquivos afetados: `ENVIRONMENT.md`, `AGENT_TIMELINE.md`
- Testes/validações: `fnm exec --using=24 node --version` = v24.22.1; `node --version` do sistema = v20.20.0
- Commit: HEAD desta entrada
- Decisões/pendências: estrutura do monorepo e CI/CD abertas; versão do pnpm 2.0 pendente
- Próximo passo: aprovar proposta de estrutura do monorepo
## 2026-10-23T00:00:00-03:00 — Claude — estrutura do monorepo e documentos movidos para docs/

- Branch: `chore/estrutura-monorepo`
- Ação/tarefa: Jeremias aprovou a estrutura do monorepo e a mudança dos `.md` para `docs/`; criado o esqueleto vazio (`src/{core,api,ui,desktop}`, `tests`, `tools`), `global.json` (.NET 10.0.402), `.node-version` (24.22.1), `pnpm-workspace.yaml`, `.gitignore` e README raiz
- Arquivos afetados: `docs/*.md` (movidos com `git mv`; só `AGENT_PROTOCOL.md` teve o caminho `docs/` corrigido), arquivos de manifesto na raiz
- Testes/validações: links relativos entre os `.md` mantidos por mudarem juntos; nenhum projeto .NET ou pacote criado ainda
- Commit: HEAD desta entrada
- Decisões/pendências: CI/CD, versão do pnpm do 2.0 e solução .NET inicial ainda abertas
- Próximo passo: definir solução .NET inicial e CI (WS-01/WS-02)
## 2026-10-23T00:00:00-03:00 — Claude — WS-02: solução .NET inicial

- Branch: `feat/ws02-solucao-dotnet-inicial`
- Ação/tarefa: criada `SudoSys.slnx` com `SudoSys.SharedKernel` (src/core), `SudoSys.Api` (src/api, host ASP.NET Core com `/health`) e `SudoSys.ArchitectureTests` (tests); `Directory.Build.props` com net10.0, nullable e warnings como erro; um teste de arquitetura garante que o SharedKernel não referencia ASP.NET Core, Npgsql, EF Core nem a Api
- Arquivos afetados: `SudoSys.slnx`, `Directory.Build.props`, `src/core/SudoSys.SharedKernel`, `src/api/SudoSys.Api`, `tests/SudoSys.ArchitectureTests`
- Testes/validações: `dotnet build` 0 avisos/0 erros; `dotnet test` 1/1 aprovado; `GET /health` retornou Healthy
- Commit: HEAD desta entrada
- Decisões/pendências: nenhum módulo de negócio criado, pois o mapa de módulos (AD-004) segue [ABERTO]; REST de negócio, SignalR, EF/acesso a dados e conteúdo do SharedKernel (dinheiro, competência — OD-014) ainda não implementados
- Próximo passo: fechar o mapa de módulos e o padrão de camadas por módulo (Domain/Application/Infrastructure + Contracts), depois criar o primeiro módulo
## 2026-10-23T00:00:00-03:00 — Claude — guia de convenções e code-review-graph

- Branch: `docs/guia-convencoes`
- Ação/tarefa: criado `docs/CONVENTIONS.md`; instalado `code-review-graph` 2.3.9 (pip) configurado para Claude Code, com grafo da solução construído (6 nós, 17 arestas, C#); `.gitignore` ignora `.code-review-graph/`
- Arquivos afetados: `docs/CONVENTIONS.md`, `docs/README.md`, `.gitignore`, `docs/AGENT_TIMELINE.md`
- Testes/validações: `code-review-graph build` e `status` executados com sucesso
- Commit: HEAD desta entrada
- Decisões/pendências: `.mcp.json`, `.claude/` e `skills-lock.json` ficam fora do repositório (excluídos localmente) por conterem caminhos da máquina; estrutura de 4 projetos por módulo é convenção proposta, a confirmar com o mapa de módulos
- Próximo passo: fechar o mapa de módulos
## 2026-10-23T00:00:00-03:00 — Claude — AD-011 (mapa inicial de módulos) e fluxos de agentes

- Branch: `docs/ad-011-modulos-e-fluxos`
- Ação/tarefa: Jeremias aprovou a ordem Identidade → Escritórios/Empresas → Pessoas/Vínculos; registrado AD-011; criado `docs/AGENT_WORKFLOWS.md` com ideias genéricas (contrato de tarefa, ondas paralelas, revisão, segurança, tamanho de arquivo) lidas do `vibe-coding-toolkit`, sem instalar nada dele
- Arquivos afetados: `docs/ARCHITECTURE_DECISIONS.md`, `docs/AGENT_WORKFLOWS.md`, `docs/README.md`, `docs/AGENT_TIMELINE.md`
- Testes/validações: revisão do diff
- Commit: HEAD desta entrada
- Decisões/pendências: dependências permitidas entre módulos serão definidas ao criar cada um
- Próximo passo: Codex cria o esqueleto do módulo Identidade (4 projetos, sem regra de negócio)
## 2026-10-23T00:00:00-03:00 — Claude (coordenador) / Codex (executor) — esqueleto do módulo Identidade

- Branch: `feat/identity-esqueleto`
- Ação/tarefa: Codex (CLI, sandbox workspace-write, sem commit) criou os 4 projetos `SudoSys.Identity.{Domain,Application,Infrastructure,Contracts}` e testes de arquitetura; Claude revisou e substituiu as checagens por reflexão (que passavam sem validar nada, pois o compilador omite referências não usadas) por leitura das `ProjectReference` dos `.csproj`; removido `PropertyGroup` vazio do Contracts
- Arquivos afetados: `src/core/Identity/*`, `SudoSys.slnx`, `tests/SudoSys.ArchitectureTests/*`
- Testes/validações: build 0 avisos/0 erros; 9 testes aprovados; adicionando temporariamente Domain→Infrastructure, 1 teste falhou como esperado (revertido)
- Commit: HEAD desta entrada
- Decisões/pendências: nenhuma regra de negócio criada; modelo de usuário/papéis, tokens, ORM e hash de senha seguem [ABERTO] a detalhar (OD-003)
- Próximo passo: detalhar OD-003 em proposta (usuário, papéis, sessão) antes de implementar Identidade
## 2026-10-23T00:00:00-03:00 — Claude — PROP-001: proposta do módulo Identidade

- Branch: `docs/prop-001-identidade`
- Ação/tarefa: escrita a proposta `docs/proposals/PROP-001-identidade.md` (escopo, modelo, decisões D1–D7, fatias, riscos); sem alterar item [FECHADO] nem decidir item [ABERTO]
- Arquivos afetados: `docs/proposals/PROP-001-identidade.md`, `docs/AGENT_TIMELINE.md`
- Testes/validações: revisão de consistência com OD-003, OD-007, OD-014, PD-001 e PD-018
- Commit: HEAD desta entrada
- Decisões/pendências: aguardam Jeremias D1–D7
- Próximo passo: após as decisões, delegar a fatia 1 ao Codex
## 2026-10-23T00:00:00-03:00 — Claude — PROP-001 aprovada (D1–D7)

- Branch: `docs/fecha-prop-001`
- Ação/tarefa: Jeremias aprovou todas as recomendações da PROP-001; registrado em `PROP-001`, `OPEN_DECISIONS` (OD-003), `PRODUCT_DECISIONS` (PD-018) e `ARCHITECTURE_DECISIONS`
- Arquivos afetados: `docs/proposals/PROP-001-identidade.md`, `docs/OPEN_DECISIONS.md`, `docs/PRODUCT_DECISIONS.md`, `docs/ARCHITECTURE_DECISIONS.md`, `docs/AGENT_TIMELINE.md`
- Testes/validações: revisão do diff
- Commit: HEAD desta entrada
- Decisões/pendências: matriz de permissões por módulo e segregação de funções seguem [ABERTO]; ORM dos demais módulos segue [ABERTO]
- Próximo passo: delegar a fatia 1 (Domain/Application da Identidade) ao Codex
## 2026-10-23T00:00:00-03:00 — Claude (coordenador) / Codex (executor) — Identidade, fatia 1: domínio

- Branch: `feat/identity-dominio`
- Ação/tarefa: Codex implementou em TDD o domínio puro da Identidade (Permission, PermissionCatalog com 6 permissões, Role, CompanyScope, LockoutPolicy, User) e `Result`/`Error`/`OfficeId`/`CompanyId` no SharedKernel, mais o projeto `SudoSys.Identity.Domain.Tests`; Claude revisou User, Role, Permission e Result e verificou build/testes por conta própria
- Arquivos afetados: `src/core/SudoSys.SharedKernel/*`, `src/core/Identity/SudoSys.Identity.Domain/*`, `tests/SudoSys.Identity.Domain.Tests/*`, `SudoSys.slnx`
- Testes/validações: build 0 avisos/0 erros; 43 testes de domínio e 9 de arquitetura aprovados; sem uso de `DateTime.Now/UtcNow` no domínio
- Commit: HEAD desta entrada
- Decisões/pendências: duas supressões locais de CA1716 (`Error`) e CA1711 (`Permission`) com justificativa; matriz de permissões por perfil, regra do último MASTER (Application), mensagens localizadas (OD-025) e `CompletePasswordChange` retornando `Result` sempre de sucesso seguem para revisão futura
- Próximo passo: fatia 2 (persistência EF Core + PostgreSQL), depende de WS-04 e das portas da Application
## 2026-10-24T00:00:00-03:00 — Claude — PROP-002: persistência da Identidade

- Branch: `docs/prop-002-persistencia`
- Ação/tarefa: registradas as decisões técnicas da persistência do módulo Identidade (schema por módulo, EF Core no Infrastructure, filtro por `office_id`, migrations, testes de integração com PostgreSQL real); sem alterar item [FECHADO]
- Arquivos afetados: `docs/proposals/PROP-002-persistencia-identidade.md`, `docs/AGENT_TIMELINE.md`
- Testes/validações: revisão de consistência com OD-006/008/012/013 e PROP-001
- Commit: HEAD desta entrada
- Decisões/pendências: acesso a dados dos demais módulos segue [ABERTO]
- Próximo passo: delegar a fatia 2 ao Codex
## 2026-10-24T00:00:00-03:00 — Claude (coordenador) / Codex (executor) — Identidade, fatia 2: persistência

- Branch: `feat/identity-persistencia`
- Ação/tarefa: Codex implementou portas (Application), `IdentityDbContext` (schema `identity`), mapeamentos, repositórios, migration inicial e 10 testes de integração com PostgreSQL real. Na revisão, Claude achou que `ChangeScope` e `Grant/Revoke` em agregados já carregados não eram persistidos nas tabelas auxiliares; o Codex corrigiu em TDD (sincronização no `SaveChangesAsync`). Claude também corrigiu o build limpo: o pacote de design do EF trazia `System.Security.Cryptography.Pkcs/Xml` 9.0.0 com vulnerabilidades (NU1902/NU1903, como erro); fixadas as versões 10.0.13. O Codex havia reportado 0 erros porque o NuGet dele falhou ao consultar o banco de vulnerabilidades (Schannel)
- Arquivos afetados: `src/core/Identity/*`, `tests/SudoSys.Identity.IntegrationTests`, `tests/SudoSys.ArchitectureTests`, `SudoSys.slnx`
- Testes/validações: build limpo 0 avisos/0 erros; 65 testes aprovados (43 domínio, 12 arquitetura, 10 integração PostgreSQL real)
- Commit: HEAD desta entrada
- Decisões/pendências: falha Schannel do NuGet no ambiente de Jeremias; perfis de sistema LOW/MEDIUM/HIGH/MASTER e regra do último MASTER seguem pendentes; `IdentityDbContextFactory` usa um Escritório fixo apenas em design-time
- Próximo passo: fatia 3 (autenticação: ASP.NET Core Identity, login, refresh, auditoria)
## 2026-12-23T00:19:52-03:00 — Claude — fase 0: início

- Branch: `claude/project-thread-77gk7j`
- Ação/tarefa: início da fase 0 (CI, pacotes, README e correção de documentos vencidos), sem alterar decisão [FECHADO]/[ABERTO]
- Arquivos esperados: `.github/workflows/ci.yml`, `.csproj` da Infrastructure da Identidade, `README.md`, `docs/HANDOFF_SUDO_SYS_2.md`, `docs/WORKSTREAMS.md`, `docs/PRODUCT_DECISIONS.md`, `docs/ENVIRONMENT.md`, `docs/AGENT_TIMELINE.md`
- Próximo passo: adicionar o CI
## 2026-12-23T00:21:21-03:00 — Claude — fase 0: CI, pacotes, README e documentos vencidos

- Branch: `claude/project-thread-77gk7j`
- Ação/tarefa: criado o CI no GitHub Actions; atualizados os patches de EF Core, Npgsql e criptografia (sem major), com `Microsoft.EntityFrameworkCore.Relational` explícito para resolver CS1705; README baseado no texto do autor (PR #1) e corrigido; notas de estado nos documentos desatualizados. Registro: em 2026-12-23 Jeremias autorizou executar a rota de correções. Nenhuma decisão [FECHADO]/[ABERTO] alterada
- Arquivos afetados: `.github/workflows/ci.yml`, `src/core/Identity/SudoSys.Identity.Infrastructure/SudoSys.Identity.Infrastructure.csproj`, `README.md`, `docs/HANDOFF_SUDO_SYS_2.md`, `docs/WORKSTREAMS.md`, `docs/PRODUCT_DECISIONS.md`, `docs/ENVIRONMENT.md`, `docs/AGENT_TIMELINE.md`
- Testes/validações: build Release 0 avisos/0 erros; 65 testes aprovados (43 domínio, 12 arquitetura, 10 integração); nenhum pacote vulnerável. Local com SDK 10.0.116 (`global.json` ajustado só temporariamente) e PostgreSQL 16; o CI, com SDK do `global.json` e PostgreSQL 18, ainda não foi executado
- Commit: HEAD desta entrada
- Decisões/pendências: conferir a primeira execução do CI; majors das ferramentas de teste não foram atualizados
- Próximo passo: push e PR
## 2026-12-23T00:25:47-03:00 — Claude — fase 1: início (correções da persistência da Identidade)

- Branch: `claude/project-thread-77gk7j-fase1`
- Ação/tarefa: início da fase 1, um commit por correção: (A) coleções nativas, (B) concorrência, (C) perfil de sistema, (D) perfil de outro escritório, (E) limites e pendências
- Arquivos esperados: `src/core/Identity/*`, `tests/SudoSys.Identity.*`, `docs/proposals/PROP-002-persistencia-identidade.md`, `docs/AGENT_TIMELINE.md`
- Próximo passo: coleções nativas, com teste vermelho antes de cada correção
## 2026-12-23T00:29:30-03:00 — Claude — fase 1: correções da persistência da Identidade concluídas

- Branch: `claude/project-thread-77gk7j-fase1`
- Ação/tarefa: coleções como arrays nativos; concorrência por `xmin`; perfil de sistema protegido; perfil de outro escritório recusado, com FK em `users.role_id`; limites e pendências registrados na PROP-002. Nenhuma decisão [FECHADO]/[ABERTO] alterada
- Arquivos afetados: `src/core/Identity/*` (4 migrations novas; `InitialIdentity` sem edição), `tests/SudoSys.Identity.*`, `docs/proposals/PROP-002-persistencia-identidade.md`, `docs/AGENT_TIMELINE.md`
- Testes/validações: build Release 0 avisos/0 erros; 86 testes aprovados (46 domínio, 12 arquitetura, 28 integração); sem mudança de modelo pendente. Local com SDK 10.0.116 (`global.json` ajustado só temporariamente) e PostgreSQL 16
- Commit: HEAD desta entrada
- Decisões/pendências: aguardam Jeremias: perfis globais ou copiados por escritório; login por e-mail único; permissões de LOW/MEDIUM/HIGH/MASTER e sua instalação. A migration das coleções é destrutiva e exige backup (OD-006)
- Próximo passo: revisão; a fatia 3 deve seguir as exigências de login registradas na PROP-002
## 2026-12-23T00:32:54-03:00 — Claude — fase 1: achados da revisão na migration das coleções

- Branch: `claude/project-thread-77gk7j-fase1`
- Ação/tarefa: a migration das coleções (ainda não mesclada) passa a bloquear as tabelas e a recusar, antes de copiar ou apagar, linha filha de outro escritório e `role_id` órfão ou de outro escritório; testes de migração comparam o conteúdo; limite de isolamento registrado na PROP-002
- Arquivos afetados: migration `NativeCollections`, `MigrationTests.cs`, `PROP-002-persistencia-identidade.md`, `AGENT_TIMELINE.md`
- Testes/validações: build Release 0 avisos/0 erros; 90 testes aprovados (46 domínio, 12 arquitetura, 32 integração)
- Commit: HEAD desta entrada
- Decisões/pendências: nenhuma nova
- Próximo passo: revisão
## 2026-12-23T00:34:55-03:00 — Claude — fase 2: início (limpezas e SharedKernel)

- Branch: `claude/project-thread-77gk7j-fundacao`
- Ação/tarefa: limpezas da Identidade e do SharedKernel; tipos de dinheiro, competência e arredondamento (OD-014)
- Arquivos esperados: `src/core/*`, `tests/SudoSys.Identity.*`, `tests/SudoSys.ArchitectureTests`, `docs/AGENT_TIMELINE.md`
- Próximo passo: IDs ordenáveis por tempo
## 2026-12-23T00:38:34-03:00 — Claude — fase 2: limpezas e base do SharedKernel concluídas

- Branch: `claude/project-thread-77gk7j-fundacao`
- Ação/tarefa: IDs em UUID v7; conversores de ID por convenção; marcadores de assembly sem uso removidos; código do erro na exceção de `Result.Value`; login recusa caracteres invisíveis; nome de exibição limitado a 120; `Money`, `Competencia` e `RoundingPolicy` no SharedKernel. Nenhuma decisão [FECHADO]/[ABERTO] alterada
- Arquivos afetados: `src/core/*` (migration `DisplayNameLimit`), `tests/*` (projeto novo `SudoSys.SharedKernel.Tests`), `SudoSys.slnx`, `README.md`, `docs/CONVENTIONS.md`, `PROP-002`, `docs/AGENT_TIMELINE.md`
- Testes/validações: build Release 0 avisos/0 erros; 141 testes aprovados (66 domínio, 30 SharedKernel, 12 arquitetura, 33 integração). Local com SDK 10.0.116 (`global.json` ajustado só temporariamente) e PostgreSQL 16
- Commit: HEAD desta entrada
- Decisões/pendências: aguardam Jeremias: modo e momento do arredondamento (padrão atual provisório); se nome de perfil deve ser único por escritório (PROP-001/002 não tratam; não implementado)
- Próximo passo: revisão
## 2026-12-23T01:05:16-03:00 — Claude — fase 3: primeiro cálculo de holerite (domínio)

- Branch: `claude/project-thread-77gk7j-calculo`
- Ação/tarefa: `SudoSys.Payroll.Domain` com tabelas versionadas passadas como dados, INSS progressivo, IRRF mensal (com redução da Lei 15.270/2025), FGTS e holerite com memória de cálculo. Só domínio. Nenhuma decisão [FECHADO]/[ABERTO] alterada
- Arquivos afetados: `src/core/Payroll/*`, `tests/SudoSys.Payroll.Domain.Tests`, `tests/SudoSys.ArchitectureTests`, `SudoSys.slnx`, `README.md`, `PROP-004`, `docs/AGENT_TIMELINE.md`
- Testes/validações: build Release 0 avisos/0 erros; 192 testes aprovados (49 folha, 66 Identidade, 30 SharedKernel, 14 arquitetura, 33 integração). Local com SDK 10.0.116 (`global.json` ajustado só temporariamente) e PostgreSQL 16
- Commit: HEAD desta entrada
- Decisões/pendências: aguardam Jeremias, na PROP-004: conferência oficial das tabelas, base da redução do IRRF, arredondamento, mês que escolhe a tabela do IRRF, fim de vigência, dispensa de IRRF até R$ 10,00
## 2026-12-23T00:50:28-03:00 — Claude — núcleo de autenticação da Identidade

- Branch: `claude/project-thread-77gk7j-auth`, empilhada sobre a fundação
- Ação/tarefa: senha, sessões, refresh token rotativo, trilha de acesso, login com bloqueio, logout e troca de senha (OD-003, PROP-001, PROP-002). Sem endpoints, JWT, bootstrap de MASTER ou perfis padrão
- Arquivos afetados: `src/core/Identity/*` (migrations `UserPasswordHash` e `Sessions`), `tests/*`, `docs/proposals/PROP-003-autenticacao.md`, `docs/AGENT_TIMELINE.md`
- Testes/validações: build Release 0 avisos/0 erros; 196 testes aprovados (75 domínio, 30 SharedKernel, 14 arquitetura, 77 integração). Local com SDK 10.0.116 (`global.json` ajustado só temporariamente) e PostgreSQL 16
- Commit: HEAD desta entrada
- Decisões/pendências: PROP-003 §3 aberta para Jeremias; regra de senha provisória
- Próximo passo: revisão de segurança (PROP-001 §5) antes de expor qualquer endpoint
## 2026-12-23T00:58:57-03:00 — Claude — autenticação: achados da revisão de segurança

- Branch: `claude/project-thread-77gk7j-auth`
- Ação/tarefa: revogação sem concorrência otimista; gravações de segurança imunes ao cancelamento do chamador; testes das corridas na troca de senha; reuso em sessão já revogada não gera novo evento; aviso sobre o `Down` da migration `Sessions`
- Arquivos afetados: `src/core/Identity/*` (Application e Infrastructure, sem migration), `tests/SudoSys.Identity.IntegrationTests`, `PROP-003`, `AGENT_TIMELINE.md`
- Testes/validações: build Release 0 avisos/0 erros; 208 testes aprovados (75 domínio, 30 SharedKernel, 14 arquitetura, 89 integração)
- Commit: HEAD desta entrada
- Decisões/pendências: nenhuma nova; PROP-003 §3 segue aberta
- Próximo passo: revisão
## 2026-12-23T01:00:40-03:00 — Claude — autenticação: rotação não impede a troca de senha

- Branch: `claude/project-thread-77gk7j-auth`
- Ação/tarefa: a troca de senha revoga as sessões por `UPDATE` direto, depois de gravar o usuário, na mesma transação
- Arquivos afetados: `src/core/Identity/*` (Application e Infrastructure), testes de integração, `PROP-003`, `AGENT_TIMELINE.md`
- Testes/validações: build Release 0 avisos/0 erros; 211 testes aprovados (75 domínio, 30 SharedKernel, 14 arquitetura, 92 integração)
- Commit: HEAD desta entrada
- Decisões/pendências: nenhuma nova
- Próximo passo: revisão
## 2026-12-23T01:09:45-03:00 — Claude — fase 3: correções da revisão do cálculo

- Branch: `claude/project-thread-77gk7j-calculo`
- Ação/tarefa: IRRF escolhe a tabela pelo mês de pagamento; dispensa de retenção até o limite da tabela; validação da tabela de IRRF; testes de bordas, salário zero e redução parcial. Nenhuma decisão [FECHADO]/[ABERTO] alterada
- Arquivos afetados: `src/core/Payroll/*`, `tests/SudoSys.Payroll.Domain.Tests`, `PROP-004`, `docs/AGENT_TIMELINE.md`
- Testes/validações: build Release 0 avisos/0 erros; 294 testes aprovados (81 folha, 30 SharedKernel, 75 Identidade, 16 arquitetura, 92 integração). Local com SDK 10.0.116 (`global.json` ajustado só temporariamente) e PostgreSQL 16
- Commit: HEAD desta entrada
- Decisões/pendências: confirmar na PROP-004 os artigos da IN RFB 1.500/2014; limite com vários pagamentos no mês não implementado; fim de vigência segue em aberto
- Próximo passo: revisão
## 2026-12-23T05:46:02-03:00 — Claude — fase 2 (backend): início

- Branch: `claude/project-thread-77gk7j-api`
- Ação/tarefa: Office e primeiro acesso, API de autenticação, `migrate`, cadastro mínimo de empresas e empregados
- Arquivos esperados: `src/api`, `src/core/Identity`, `src/core/Registry` (novo), `tests`, `docs`, `README.md`, `SudoSys.slnx`
- Próximo passo: domínio do cadastro
## 2026-12-23T05:58:19-03:00 — Claude — fase 2 (backend): API, primeiro acesso e cadastro mínimo

- Branch: `claude/project-thread-77gk7j-api`
- Ação/tarefa: `Office` único, primeiro acesso e recuperação do MASTER; API de autenticação e cadastro; comandos `migrate` e `recover-password`; módulo Cadastro (schema `registry`). Decisão de Jeremias registrada (v1: um escritório, usuário e senha); nenhum item [ABERTO] fechado
- Arquivos afetados: `src/api`, `src/core/Identity` (migration `SingleOffice`), `src/core/Registry` (migration `InitialRegistry`), `src/core/SudoSys.SharedKernel` (`ITenantContext`), `tests`, `SudoSys.slnx`, `README.md`, PROP-003, PROP-005
- Testes/validações: build Release 0 avisos/0 erros; 390 testes aprovados (76 Identidade domínio, 104 Identidade integração, 42 Cadastro domínio, 29 API e Cadastro integração, 81 folha, 30 SharedKernel, 28 arquitetura); `migrate`, subida, `/setup`, login e `recover-password` conferidos com a API rodando. Local com SDK 10.0.116 (`global.json` ajustado só temporariamente) e PostgreSQL 16
- Commit: HEAD desta entrada
- Decisões/pendências: PROP-005 §5 (vigência salarial, trilha de dados pessoais, catálogo de permissões por módulo, limites provisórios)
- Próximo passo: interface; revisão de segurança independente (PROP-001 §5)
## 2026-12-23T06:03:50-03:00 — Claude — fase 2 (backend): achados da revisão de segurança

- Branch: `claude/project-thread-77gk7j-api`
- Ação/tarefa: `/setup` exige código de primeiro acesso impresso no console; README sem senha em linha de comando; erro genérico para registros fora do escopo; pasta de chave personalizada recusada fora do perfil no Windows. Nenhuma decisão [FECHADO]/[ABERTO] alterada
- Arquivos afetados: `src/api`, `src/core/Registry`, `tests/SudoSys.Api.IntegrationTests`, `README.md`, PROP-005
- Testes/validações: `dotnet test` completo antes de cada commit; a regra do Windows foi testada só como função, em Linux
- Commit: HEAD desta entrada
- Decisões/pendências: nenhuma nova
- Próximo passo: integração com a tela
## 2026-12-23T09:08:51+00:00 — Claude — fase 2: tela

- Branch: `claude/project-thread-77gk7j-tela`
- Ação/tarefa: tela em React (primeiro acesso, sessão, empresas, empregados), servida pela API com CSP; scripts `tools/subir.sh` e `tools/subir.ps1`; job de UI no CI. Nenhum item [ABERTO] fechado
- Arquivos afetados: `src/ui`, `src/api` (`WebUi.cs`, `Program.cs`, `.csproj`), `tests/SudoSys.Api.IntegrationTests`, `tools`, `.github/workflows/ci.yml`, `README.md`, PROP-005
- Testes/validações: typecheck, 29 testes da tela, build, testes de integração da API e ponta a ponta em Chromium. `subir.sh` executado; `subir.ps1` **não** foi executado (sem PowerShell no ambiente). Local com Node 22 (o projeto pede 24), SDK 10.0.116 e PostgreSQL 16
- Commit: HEAD desta entrada
- Decisões/pendências: PROP-005 §6
- Próximo passo: revisão
## 2026-12-23 — Claude — fase 3: holerite na tela (simulação)

- Branch: `claude/project-thread-77gk7j-holerite`
- Ação/tarefa: tabelas de INSS, IRRF e FGTS no banco com vigência; `POST /payslips/preview`; permissão `payroll.payslips.view`; aba de holerite com memória de cálculo e impressão. Nada é gravado. Nenhum item [ABERTO] fechado
- Arquivos afetados: `src/core/Payroll` (`Application` e `Infrastructure` novos), `src/core/Identity` (catálogo), `src/core/Registry` (consulta de um vínculo), `src/api`, `src/ui`, `tests`, `SudoSys.slnx`, `README.md`, PROP-004
- Testes/validações: testes .NET com PostgreSQL 16, vitest, typecheck, build e ponta a ponta em Chromium, com capturas e PDF olhados. Local com Node 22 e SDK 10.0.116 (`global.json` ajustado só temporariamente)
- Commit: HEAD desta entrada
- Decisões/pendências: conferir as tabelas no texto oficial; proporcional; histórico salarial; trilha de consulta (OD-015)
- Próximo passo: revisão

## 2026-12-23T23:56:13+00:00 — Claude — histórico salarial (backend)

- Branch: `claude/project-thread-77gk7j-historico`
- Ação/tarefa: salário e cargo do vínculo com vigência por competência, trilha de correções só de inserção, `salary-history`, `salary-changes`, PUT compatível e holerite pela competência. Nenhum item [ABERTO] fechado; `src/ui` não foi tocado
- Arquivos afetados: `src/core/Registry` (migration `SalaryHistory`), `src/api`, `tests`, PROP-004, PROP-005, PROP-006
- Testes/validações: `dotnet test` completo com PostgreSQL 16, incluindo a subida desde `InitialRegistry` com dados e a volta. Local com SDK 10.0.116 (`global.json` ajustado só temporariamente)
- Commit: HEAD desta entrada
- Decisões/pendências: PROP-006 §4
- Próximo passo: tela

## 2026-12-23T23:58:10+00:00 — Claude — folha mensal: movimento (backend)

- Branch: `claude/project-thread-77gk7j-movimento`
- Ação/tarefa: folha por empresa, competência e tipo; movimento por vínculo com lançamentos e trilha só de inserção; `/payroll/runs`; permissões `payroll.runs.view` e `payroll.runs.edit`. Sem tela e sem cálculo. Nenhum item [ABERTO] fechado
- Arquivos afetados: `src/core/Payroll` (migration `PayrollRuns`), `src/core/Registry` (admitidos até uma data, consulta de empresa), `src/core/Identity` (catálogo), `src/api`, `tests`, PROP-005, PROP-007
- Testes/validações: `dotnet test` com PostgreSQL 16 (479 testes; numa execução conjunta um teste de concorrência da Identidade falhou por limite de conexões do PostgreSQL local e passou ao repetir o projeto) e build Release sem avisos. Local com SDK 10.0.116 (`global.json` ajustado só temporariamente)
- Commit: HEAD desta entrada
- Decisões/pendências: PROP-007 §4 (proporcional, mês de pagamento, dependentes, desligados, mesmo CPF em dois vínculos)
- Próximo passo: revisão; tela do movimento; cálculo da folha

## 2026-12-24T00:03:00+00:00 — Claude — integração do histórico salarial à folha mensal

- Branch: `claude/project-thread-77gk7j-movimento`
- Ação/tarefa: merge de `claude/project-thread-77gk7j-historico`; a folha mostra salário e cargo vigentes na competência; `warnings` como `[{code}]` ao abrir e listar folhas
- Arquivos afetados: `src/core/Registry/SudoSys.Registry.Application`, `src/api`, `tests`, PROP-007 (folha mensal)
- Testes/validações: `dotnet test` (506) e build Release sem avisos; `migrate` do zero e a partir da main com esquema idêntico; vitest e typecheck de `src/ui`. Local com SDK 10.0.116 (`global.json` ajustado só temporariamente)
- Commit: HEAD desta entrada
- Decisões/pendências: a proposta da folha mensal passou a ser a PROP-007
- Próximo passo: revisão
## 2026-12-23 — Claude — lançamentos avulsos e bases por tributo

- Branch: `claude/project-thread-77gk7j-bases`
- Ação/tarefa: `PayslipCalculator` aceita lançamentos avulsos com incidências explícitas de INSS, IRRF e FGTS; base e composição por tributo; base negativa é recusada e líquido negativo é sinalizado. Só domínio. Nenhum item [ABERTO] fechado
- Arquivos afetados: `src/core/Payroll/SudoSys.Payroll.Domain`, `tests/SudoSys.Payroll.Domain.Tests`, PROP-004
- Testes/validações: `dotnet build` sem avisos e `dotnet test` completo com PostgreSQL 16. SDK 10.0.116 (`global.json` ajustado só temporariamente)
- Commit: HEAD desta entrada
- Decisões/pendências: PROP-004, "Lançamentos avulsos": INSS acima do rendimento de IRRF, dedutibilidade do INSS de verba sem IRRF, tratamento do líquido negativo
- Próximo passo: revisão; levar os lançamentos à API e à tela

## 2026-12-24T00:28:37+00:00 — Claude — folha mensal: cálculo e conferência (backend)

- Branch: `claude/project-thread-77gk7j-folha`
- Ação/tarefa: estados Calculando e Calculada; job persistido na requisição com lock do escopo, recuperação de órfão e idempotência; resultados, linhas, memória e conferências só de inclusão (migration `PayrollCalculation`); `calculate`, memória e `check`; situação, totais e alertas no GET da folha; permissões `payroll.runs.calculate` e `payroll.runs.check`. Sem tela. Nenhum item [ABERTO] fechado
- Arquivos afetados: `src/core/Payroll`, `src/core/Identity` (catálogo), `src/api`, `tests`, PROP-007
- Testes/validações: `dotnet test` completo com PostgreSQL 16 (552 testes). A primeira execução com os testes novos esgotou as conexões do PostgreSQL local; os testes da API passaram a liberar o pool de cada banco. Local com SDK 10.0.116 (`global.json` ajustado só temporariamente)
- Commit: HEAD desta entrada
- Decisões/pendências: PROP-007 §4 e §5
- Próximo passo: revisão; tela do cálculo e da conferência

## 2026-12-24T02:29:11+00:00 — Claude — backup e restauração (início)

- Branch: `claude/project-thread-77gk7j-backup`
- Ação/tarefa: comandos `backup` e `restore` no host da API (OD-005/OD-006), com manifesto versionado, criptografia e verificação
- Arquivos esperados: `src/api`, `tests/SudoSys.Api.IntegrationTests`, CI, README, PROP nova

## 2026-12-24T02:35:02+00:00 — Claude — backup e restauração do banco

- Branch: `claude/project-thread-77gk7j-backup`
- Ação/tarefa: comandos `backup` e `restore` no host da API, com `pg_dump`/`pg_restore`, arquivo cifrado (AES-256-GCM, PBKDF2), manifesto versionado, verificação antes de restaurar e restauração só em banco novo ou vazio. CI passa a instalar o cliente do PostgreSQL 18. Nenhum item [ABERTO] fechado
- Arquivos afetados: `src/api`, `tests/SudoSys.Api.IntegrationTests`, `.github/workflows/ci.yml`, `.gitignore`, README, PROP-008
- Testes/validações: `dotnet test -c Release` com PostgreSQL 16 (579 testes), ida e volta real incluída. O passo novo do CI ainda não rodou. Local com SDK 10.0.116 (`global.json` ajustado só temporariamente)
- Commit: HEAD desta entrada
- Decisões/pendências: PROP-008 §4 (agendamento e retenção, restauração periódica dos backups reais, gestão da senha, storage, `jwt.key`, backup exigido antes de migration destrutiva)
- Próximo passo: revisão

## 2026-12-24T02:39:38+00:00 — Claude — correções da revisão do backup

- Branch: `claude/project-thread-77gk7j-backup` (PR 16)
- Ação/tarefa: falha ao ler o backup não trava mais o `restore`; `SSL Mode=VerifyFull` sem certificado raiz funciona e `VerifyCA` explica o que falta; ferramentas em `LC_ALL=C`; conexão sem `Database` é recusada no início
- Testes/validações: `dotnet test -c Release` com PostgreSQL 16 (585 testes). Sem servidor com TLS local: o caso TLS é testado só no ambiente passado ao processo filho
- Commit: HEAD desta entrada

## 2026-12-24T02:59:54+00:00 — Claude — backup de banco incompleto e interrupção

- Branch: `claude/project-thread-77gk7j-backup` (PR 16)
- Ação/tarefa: o backup funciona em banco vazio ou sem o esquema de um módulo (antes do `migrate`); SIGTERM, SIGINT e SIGHUP apagam o `.partial`; `.partial` órfão é explicado em pt-BR
- Testes/validações: `dotnet test -c Release` com PostgreSQL 16 (589 testes), SIGTERM testado em processo real
- Commit: HEAD desta entrada

## 2026-12-24 — Claude — holerites e resumo a partir da folha calculada

- Branch: `claude/project-thread-77gk7j-recibos`
- Ação/tarefa: leitura em lote `GET /payroll/runs/{id}/payslips` (só resultados gravados); na tela, holerite de uma linha e de todas (uma por página) e resumo imprimível; desatualizada e impedida não vão para o papel. Nenhum item [ABERTO] fechado
- Arquivos afetados: `src/api`, `src/core/Payroll`, `src/ui`, `tests`, `README.md`, PROP-007
- Testes/validações: `dotnet test` completo com PostgreSQL 16, vitest, typecheck, build e os e2e da fase 2 e da folha. SDK 10.0.116 (`global.json` ajustado só temporariamente)
- Commit: HEAD desta entrada
- Decisões/pendências: imprimir holerite não conferido (hoje permitido, com aviso); guardar no resultado os dados de identificação (empresa, empregado, cargo)
- Próximo passo: revisão

## 2026-12-24T02:45:00+00:00 — Claude — desligamento no vínculo

- Branch: `claude/project-thread-77gk7j-desligamento`
- Ação/tarefa: data e motivo do desligamento com trilha só de inserção (migration `Termination`); `PUT /employees/{id}/termination`; efeitos na folha, na impressão digital e no holerite; tela no cadastro de empregado. Nenhum item [ABERTO] fechado
- Arquivos afetados: `src/core/Registry`, `src/core/Payroll`, `src/api`, `src/ui` (cadastro de empregado, `types.ts`, `pt-BR.ts`), `tests`, PROP-005, PROP-007
- Testes/validações: `dotnet test` completo com PostgreSQL 16, build Release sem avisos, vitest, typecheck, `pnpm e2e` e roteiro de navegador do desligamento. Local com SDK 10.0.116 (`global.json` ajustado só temporariamente)
- Commit: HEAD desta entrada
- Decisões/pendências: PROP-007 §4 e §5 (rescisão)
- Próximo passo: revisão


## 2026-12-24T03:05:00+00:00 — Claude — importação de empregados por CSV

- Branch: `claude/project-thread-77gk7j-importar`
- Ação/tarefa: modelo, prévia por linha e gravação tudo-ou-nada, só criação, pelas regras e trilha do cadastro. Nenhum item [ABERTO] fechado
- Arquivos afetados: `src/core/Registry`, `src/api`, `src/ui`, `tests`, PROP-010
- Testes/validações: `dotnet test` completo com PostgreSQL 16, build, vitest, typecheck, `e2e/importacao.mjs`. SDK 10.0.116 (`global.json` ajustado só temporariamente)
- Commit: HEAD desta entrada
- Decisões/pendências: PROP-010 §3
- Próximo passo: revisão

## 2026-12-24T05:00:00+00:00 — Claude — correções da revisão do PR 22

- Branch: `claude/project-thread-77gk7j-importar`
- Ação/tarefa: oito pontos da revisão da importação (simultaneidade, codificação, impasse, arquivo grande, sondagem de CPF, nome em NFD, CPF completado, troca de arquivo)
- Arquivos afetados: `src/core/Registry`, `src/api`, `src/ui`, `tests`, PROP-010
- Testes/validações: `dotnet test` completo com PostgreSQL 16, build, vitest, typecheck, `e2e/importacao.mjs`. SDK 10.0.116 (`global.json` ajustado só temporariamente)
- Commit: HEAD desta entrada
- Decisões/pendências: PROP-010 §3
- Próximo passo: revisão

## 2026-12-24T05:02:48+00:00 — Claude — integração das branches abertas

- Branch: `claude/project-thread-77gk7j-tudo`
- Ação/tarefa: junta backup, desligamento, holerites, comparação, trilha, usuários, importação e o PR 19. Correções da combinação: a importação confere o acesso de novo depois de o arquivo chegar; as permissões de trilha têm nome na tela de perfis; a barra de atalhos da folha mostra H
- Testes/validações: build Release, `dotnet test` com PostgreSQL 16 (716 testes), vitest (103), typecheck, build da tela, os quatro e2e, migrate do zero e a partir da main com dados fictícios. Local com SDK 10.0.116 (`global.json` ajustado só temporariamente)
- Commit: HEAD desta entrada
- Próximo passo: revisão

## 2026-12-25T01:02:01+00:00 — Claude — desligado fora da folha do mês da saída

- Branch: `claude/project-thread-77gk7j-desligado-folha`
- Ação/tarefa: regra do dono: desligamento até o fim da competência tira o vínculo da folha (sem cálculo, lançamento ou cópia); com registro já gravado, a linha fica impedida e não aceita gravação; holerite simulado recusa o mês da saída. Sem migration
- Arquivos afetados: `src/core/Payroll`, `src/api`, `src/ui`, `tests`, PROP-007
- Testes/validações: build, `dotnet test` com PostgreSQL 16, vitest, typecheck e os quatro e2e. SDK 10.0.116 (`global.json` ajustado só temporariamente)
- Commit: HEAD desta entrada
- Decisões/pendências: acerto do mês da saída depende da rescisão, ainda não feita
- Próximo passo: revisão

## 2026-12-25T13:49:23+00:00 — Claude — mês da saída como espelho da rescisão

- Branch: `claude/project-thread-77gk7j-desligado-folha`
- Ação/tarefa: ajuste do dono à entrada anterior: no mês da saída a linha aparece como "Rescisão", sem valores e fora dos totais; meses seguintes seguem fora. Desenho futuro (não implementado): rescisão pelo manual do eSocial, espelhada na folha com rubrica "pagamento de rescisão" e líquido a pagar zerado
- Arquivos afetados: `src/core/Payroll`, `src/api`, `src/ui`, `tests`, PROP-007
- Testes/validações: build, `dotnet test` com PostgreSQL 16, vitest, typecheck e os quatro e2e. SDK 10.0.116 (`global.json` ajustado só temporariamente)
- Commit: HEAD desta entrada
- Decisões/pendências: cálculo da rescisão e a rubrica
- Próximo passo: revisão
