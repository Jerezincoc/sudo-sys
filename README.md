# SUDO SYS 2.0

ERP contábil, trabalhista e administrativo para escritórios de contabilidade e empresas que executam o próprio Departamento Pessoal. A proposta é cobrir a rotina CLT (admissão, folha, rescisão) e também pagamentos e controles de profissionais fora da CLT (recibos, registros operacionais e jornada).

> **Status:** em desenvolvimento ativo. O 2.0 é um reinício do zero; o sistema anterior (Electron/TypeScript/SQLite) está preservado na tag `v1.0-legacy`.

> **Sobre a autoria:** projeto de aprendizado. O código é gerado em grande parte com agentes de IA; o autor define as regras de negócio a partir da experiência em Departamento Pessoal (CLT, eSocial) e está aprendendo C#/.NET estudando e revisando esse código.

## Por que existe

Nasceu de uma lacuna dos ERPs contábeis: administrar e documentar pagamentos de profissionais que não são empregados CLT, mas ainda precisam de recibos e controles. A visão evoluiu para um produto completo de DP, sem abandonar essa flexibilidade.

## Princípios de produto

- **Conformidade assistiva:** divergências normativas geram alertas e trilha de auditoria, não bloqueios arbitrários. A decisão fica com o profissional.
- **Flexibilidade por natureza da relação:** uma operação simples não precisa simular vínculo CLT; um vínculo CLT pode usar escrituração completa.
- **Histórico reproduzível:** dados legais, cadastrais e de cálculo respeitam vigências e preservam o passado.
- **Um produto, várias topologias:** local, servidor próprio ou nuvem hospedam o mesmo produto.

## Stack

Alvo aprovado; o que já existe está em [Estado atual](#estado-atual).

- **Core e API:** C# / .NET, ASP.NET Core (REST + SignalR), monólito modular com fronteiras fortes entre módulos.
- **Dados:** PostgreSQL com Entity Framework Core.
- **Interface:** React + TypeScript, com Tauri como shell desktop.
- **Testes:** xUnit.

## Estado atual

O projeto está no começo: **ainda não é utilizável no dia a dia**.

- **Pronto:** primeiro acesso (um escritório e o usuário MASTER), login com usuário e senha, sessão com refresh, troca e recuperação de senha, gestão de usuários e perfis, cadastro mínimo de empresas e empregados (com desligamento e importação por CSV, [PROP-010](docs/proposals/PROP-010-importacao-empregados.md)), na tela e pela API, com PostgreSQL ([PROP-005](docs/proposals/PROP-005-backend-fase2.md)).
- **Simulação de holerite:** um salário mensal (INSS, IRRF e FGTS) a partir do cadastro, com memória de cálculo e impressão. Nada é gravado, e as tabelas ainda **não foram conferidas no texto oficial**: não serve para pagar ninguém ([PROP-004](docs/proposals/PROP-004-calculo-mensal.md)).
- **Folha mensal:** abrir a folha por empresa e competência, lançar o movimento, calcular, ver a memória, conferir linha a linha e imprimir holerites e resumo, na tela e pela API; ainda sem fechamento, com tabelas e arredondamento não validados ([PROP-007](docs/proposals/PROP-007-folha-mensal.md)).
- **Rubricas com fórmula:** cadastro por vigência, siglas (`SB`, `SH`, `TP`…), recusa de fórmulas circulares e simulação de holerite, na tela e pela API. **Ainda não entram na folha** ([PROP-011](docs/proposals/PROP-011-rubricas-e-formulas.md)).
- **Trilha de alterações:** quem mudou o quê (antes e depois, hora UTC) em empresa, pessoa, vínculo, salário, desligamento e movimento, só pela API ([PROP-009](docs/proposals/PROP-009-trilha-de-alteracoes.md)).
- **Ainda não existe:** shell desktop, folha utilizável, férias, 13º, rescisão e as demais rotinas.
- **Testes:** domínio, integração com PostgreSQL, API e arquitetura, executados no GitHub Actions.

As decisões em aberto estão em [`docs/OPEN_DECISIONS.md`](docs/OPEN_DECISIONS.md).

## Estrutura

| Pasta | Conteúdo |
|---|---|
| `src/core` | Módulos .NET (cada um em `Domain`, `Application`, `Infrastructure` e `Contracts`) e `SharedKernel` |
| `src/api` | Host ASP.NET Core (REST; SignalR planejado) |
| `src/ui` | Tela em React + TypeScript (Vite), servida pela própria API |
| `src/desktop` | Shell Tauri (planejado) |
| `tests` | Unitários, arquitetura e integração (contrato e golden planejados); os testes da tela ficam em `src/ui` |
| `tools` | `subir.sh` e `subir.ps1`: sobem tudo com um comando |
| `docs` | Fonte de verdade do 2.0 |

O código legado não faz parte desta árvore; está preservado na tag `v1.0-legacy`.

## Como rodar

Pré-requisitos: .NET SDK na versão de `global.json` e PostgreSQL (baseline 18) com um usuário que possa criar bancos, Node na versão de `.node-version` e pnpm (a versão é a de `src/ui/package.json`). Detalhes em [`docs/ENVIRONMENT.md`](docs/ENVIRONMENT.md).

A conexão vem da variável `ConnectionStrings__SudoSys` (nunca de arquivo versionado).

### Tudo com um comando

Compila a tela e a API em `.artifacts/app`, atualiza o banco (cria se não existir) e sobe em http://localhost:5140. **Deixe o terminal aberto:** é nele que aparece o código de primeiro acesso. Ctrl+C encerra.

```bash
# bash
export ConnectionStrings__SudoSys="Host=localhost;Port=5432;Database=sudosys;Username=postgres;Password=<sua-senha>"
./tools/subir.sh
```

```powershell
# PowerShell
$env:ConnectionStrings__SudoSys = "Host=localhost;Port=5432;Database=sudosys;Username=postgres;Password=<sua-senha>"
.\tools\subir.ps1
```

Se o Windows bloquear o script, rode `powershell -ExecutionPolicy Bypass -File tools\subir.ps1`.

### Desenvolvimento

Aplique as migrations e suba a API:

```bash
# bash
export ConnectionStrings__SudoSys="Host=localhost;Port=5432;Database=sudosys;Username=postgres;Password=<sua-senha>"
dotnet build SudoSys.slnx
dotnet run --project src/api/SudoSys.Api -- migrate
dotnet run --project src/api/SudoSys.Api          # http://localhost:5140
```

```powershell
# PowerShell
$env:ConnectionStrings__SudoSys = "Host=localhost;Port=5432;Database=sudosys;Username=postgres;Password=<sua-senha>"
dotnet run --project src/api/SudoSys.Api -- migrate
dotnet run --project src/api/SudoSys.Api
```

O `dotnet run` usa o perfil `Development` do `launchSettings.json`, que também aplica as migrations ao subir; fora dele, só o `migrate`.

Para mexer na tela, com a API no ar, rode em outro terminal `pnpm install` e `pnpm --filter @sudosys/ui dev` (http://localhost:5173, com proxy para a API).

**Primeiro acesso** (só da própria máquina, uma única vez). Enquanto não há escritório, a API imprime no console um **código de primeiro acesso**, que muda a cada reinício. Use a tela, ou o `curl` abaixo, que lê o corpo da entrada padrão para a senha não ficar no histórico nem na lista de processos:

```bash
curl -X POST http://localhost:5140/setup -H "X-SudoSys-Csrf: 1" -H "Content-Type: application/json" --data @-
```

Depois do Enter, digite o JSON abaixo com os seus dados e finalize com Ctrl+D (a digitação aparece na tela):

```json
{"setupCode":"<código do console>","userName":"master","displayName":"Seu Nome","password":"<mínimo 12 caracteres>"}
```

O código de recuperação devolvido **não é mostrado de novo**. Publicar a API atrás de proxy reverso **não é suportado**.

**Holerite (simulação):** na lista de empregados, use a ação "Holerite" (ou a tecla H na linha), informe competência, mês de pagamento (MM/AAAA) e dependentes. Pela API: `POST /payslips/preview`.

**Senha esquecida:** `dotnet run --project src/api/SudoSys.Api -- recover-password` pede o código de recuperação e a nova senha, encerra as sessões e mostra um código novo.

### Backup e restauração

Os comandos usam o `pg_dump` e o `pg_restore` do PostgreSQL, que não podem ser mais antigos que o servidor (o ideal é a mesma versão maior). Fora do `PATH`, informe a pasta em `SUDOSYS_PG_BIN` (no Windows, algo como `C:\Program Files\PostgreSQL\18\bin`). O arquivo é cifrado com a senha de `SUDOSYS_BACKUP_PASSWORD` (12 caracteres ou mais). **Sem essa senha o backup não abre**: guarde-a fora da máquina do banco.

```bash
# bash (com ConnectionStrings__SudoSys definida)
read -rsp "Senha do backup: " SUDOSYS_BACKUP_PASSWORD && export SUDOSYS_BACKUP_PASSWORD
dotnet run --project src/api/SudoSys.Api -- backup "$PWD/sudosys-2026-12-24.sudobkp"
```

```powershell
# PowerShell
$env:SUDOSYS_BACKUP_PASSWORD = [Net.NetworkCredential]::new("", (Read-Host "Senha do backup" -AsSecureString)).Password
dotnet run --project src/api/SudoSys.Api -- backup "$PWD\sudosys-2026-12-24.sudobkp"
```

O `dotnet run` executa na pasta do projeto, então passe o **caminho completo**. O backup não sobrescreve arquivo e é relido e verificado antes de terminar.

Para restaurar, aponte `ConnectionStrings__SudoSys` para um banco **que não existe (é criado) ou vazio** e rode `restore` com o arquivo. O arquivo inteiro é verificado antes de o banco ser tocado, e a gravação é uma transação só. Se a versão do sistema for mais nova que a do backup, rode `migrate` depois. Teste a restauração periodicamente em um banco descartável.

O backup cobre **só o banco**. A chave `jwt.key` não vai junto (sem ela, basta entrar de novo), e ainda não há storage de arquivos. Detalhes e formato em [PROP-008](docs/proposals/PROP-008-backup-restauracao.md).

A chave do access token vem de `SUDOSYS_JWT_KEY` (32 bytes ou mais); sem ela, é gerada em `SudoSys/jwt.key` no diretório de dados do usuário.

### Testes

Os testes de integração leem a conexão da variável `SUDOSYS_TEST_PG`, com `Host`, `Port`, `Username` e `Password` e **sem** `Database`: cada execução cria um banco temporário e o remove ao final. Sem a variável, esses testes falham. Os de backup também precisam do `pg_dump` e do `pg_restore` na versão do servidor (`SUDOSYS_PG_BIN`).

```bash
# bash
export SUDOSYS_TEST_PG="Host=localhost;Port=5432;Username=postgres;Password=<sua-senha>"
dotnet test SudoSys.slnx
```

```powershell
# PowerShell
$env:SUDOSYS_TEST_PG = "Host=localhost;Port=5432;Username=postgres;Password=<sua-senha>"
dotnet test SudoSys.slnx
```

Na tela: `pnpm --filter @sudosys/ui typecheck`, `test` e `build`. O ponta a ponta (`pnpm --filter @sudosys/ui e2e`) usa a API publicada e um banco temporário; pede `SUDOSYS_TEST_PG`, `psql` e o Playwright já instalado na máquina (não é dependência do projeto), e não roda no CI.

## Documentação e método de trabalho

As decisões do projeto são registradas em [`docs/`](docs/README.md), cada uma com status explícito (`[FECHADO]`, `[PARCIALMENTE FECHADO]`, `[ABERTO]`), para que nada seja presumido em silêncio. O desenvolvimento conta com agentes de IA, que seguem o protocolo de [`docs/AGENT_PROTOCOL.md`](docs/AGENT_PROTOCOL.md): trabalham em branch própria, registram o que fazem em `docs/AGENT_TIMELINE.md` e não alteram decisões fechadas sem aprovação.

Comece por [`docs/HANDOFF_SUDO_SYS_2.md`](docs/HANDOFF_SUDO_SYS_2.md).
