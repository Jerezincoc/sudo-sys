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

O projeto está no começo: **ainda não é utilizável no dia a dia** e não tem interface.

- **Pronto:** primeiro acesso (um escritório e o usuário MASTER), login com usuário e senha, sessão com refresh, troca e recuperação de senha, cadastro mínimo de empresas e empregados, tudo pela API, com PostgreSQL ([PROP-005](docs/proposals/PROP-005-backend-fase2.md)).
- **Só no domínio:** cálculo de um salário mensal, ainda não conferido ([PROP-004](docs/proposals/PROP-004-calculo-mensal.md)).
- **Ainda não existe:** interface, shell desktop, folha utilizável, gestão de usuários, férias, 13º, rescisão e as demais rotinas.
- **Testes:** domínio, integração com PostgreSQL, API e arquitetura, executados no GitHub Actions.

As decisões em aberto estão em [`docs/OPEN_DECISIONS.md`](docs/OPEN_DECISIONS.md).

## Estrutura

| Pasta | Conteúdo |
|---|---|
| `src/core` | Módulos .NET (cada um em `Domain`, `Application`, `Infrastructure` e `Contracts`) e `SharedKernel` |
| `src/api` | Host ASP.NET Core (REST; SignalR planejado) |
| `src/ui` | React + TypeScript (planejado) |
| `src/desktop` | Shell Tauri (planejado) |
| `tests` | Unitários, arquitetura e integração (contrato, E2E e golden planejados) |
| `tools` | Scripts de ambiente e CI (ainda sem scripts) |
| `docs` | Fonte de verdade do 2.0 |

O código legado não faz parte desta árvore; está preservado na tag `v1.0-legacy`.

## Como rodar

Pré-requisitos: .NET SDK na versão de `global.json` e PostgreSQL (baseline 18) com um usuário que possa criar bancos. Node e pnpm só serão necessários quando existir a interface. Detalhes em [`docs/ENVIRONMENT.md`](docs/ENVIRONMENT.md).

A conexão vem da variável `ConnectionStrings__SudoSys` (nunca de arquivo versionado). Crie o banco vazio, aplique as migrations e suba a API:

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

**Primeiro acesso** (só da própria máquina, uma única vez). Enquanto não há escritório, a API imprime no console um **código de primeiro acesso**, que muda a cada reinício. Use a tela, ou o `curl` abaixo, que lê o corpo da entrada padrão para a senha não ficar no histórico nem na lista de processos:

```bash
curl -X POST http://localhost:5140/setup -H "X-SudoSys-Csrf: 1" -H "Content-Type: application/json" --data @-
```

Depois do Enter, digite o JSON abaixo com os seus dados e finalize com Ctrl+D (a digitação aparece na tela):

```json
{"setupCode":"<código do console>","userName":"master","displayName":"Seu Nome","password":"<mínimo 12 caracteres>"}
```

O código de recuperação devolvido **não é mostrado de novo**. Publicar a API atrás de proxy reverso **não é suportado**.

**Senha esquecida:** `dotnet run --project src/api/SudoSys.Api -- recover-password` pede o código de recuperação e a nova senha, encerra as sessões e mostra um código novo.

A chave do access token vem de `SUDOSYS_JWT_KEY` (32 bytes ou mais); sem ela, é gerada em `SudoSys/jwt.key` no diretório de dados do usuário.

### Testes

Os testes de integração leem a conexão da variável `SUDOSYS_TEST_PG`, com `Host`, `Port`, `Username` e `Password` e **sem** `Database`: cada execução cria um banco temporário e o remove ao final. Sem a variável, esses testes falham.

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

## Documentação e método de trabalho

As decisões do projeto são registradas em [`docs/`](docs/README.md), cada uma com status explícito (`[FECHADO]`, `[PARCIALMENTE FECHADO]`, `[ABERTO]`), para que nada seja presumido em silêncio. O desenvolvimento conta com agentes de IA, que seguem o protocolo de [`docs/AGENT_PROTOCOL.md`](docs/AGENT_PROTOCOL.md): trabalham em branch própria, registram o que fazem em `docs/AGENT_TIMELINE.md` e não alteram decisões fechadas sem aprovação.

Comece por [`docs/HANDOFF_SUDO_SYS_2.md`](docs/HANDOFF_SUDO_SYS_2.md).
