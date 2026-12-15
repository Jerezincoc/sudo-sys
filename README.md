# SUDO SYS 2.0

ERP contábil, trabalhista e administrativo para escritórios de contabilidade e empresas que executam o próprio Departamento Pessoal. Cobre a rotina CLT (admissão, folha, rescisão) e também pagamentos e controles de profissionais fora da CLT (recibos, registros operacionais e jornada).

> **Status:** em desenvolvimento ativo. O 2.0 é um reinício do zero; o sistema anterior (Electron/TypeScript/SQLite) está preservado nas branches `backup/*`.

> **Sobre a autoria:** projeto de aprendizado. O código é gerado em grande parte com agentes de IA; o autor define as regras de negócio a partir da experiência em Departamento Pessoal (CLT, eSocial) e está aprendendo C#/.NET estudando e revisando esse código.

## Por que existe

Nasceu de uma lacuna dos ERPs contábeis: administrar e documentar pagamentos de profissionais que não são empregados CLT, mas ainda precisam de recibos e controles. A visão evoluiu para um produto completo de DP, sem abandonar essa flexibilidade.

## Princípios de produto

- **Conformidade assistiva:** divergências normativas geram alertas e trilha de auditoria, não bloqueios arbitrários. A decisão fica com o profissional.
- **Flexibilidade por natureza da relação:** uma operação simples não precisa simular vínculo CLT; um vínculo CLT pode usar escrituração completa.
- **Histórico reproduzível:** dados legais, cadastrais e de cálculo respeitam vigências e preservam o passado.
- **Um produto, várias topologias:** local, servidor próprio ou nuvem hospedam o mesmo produto.

## Stack

- **Core e API:** C# / .NET, ASP.NET Core (REST + SignalR), monólito modular com fronteiras fortes entre módulos.
- **Dados:** PostgreSQL com Entity Framework Core.
- **Interface:** React + TypeScript, com Tauri como shell desktop.
- **Testes:** xUnit.

## Estado atual

- **Pronto:** módulo de Identidade, com domínio (usuários, papéis, permissões, escritório) e persistência em PostgreSQL com isolamento dos dados por escritório. A API tem o endpoint `/health`.
- **Testes:** projetos de domínio (`SudoSys.Identity.Domain.Tests`), integração (`SudoSys.Identity.IntegrationTests`) e arquitetura (`SudoSys.ArchitectureTests`).
- **Planejado:** interface React + TypeScript, shell Tauri e os demais módulos (DP, folha, rotinas trabalhistas). As decisões em aberto estão em [`docs/OPEN_DECISIONS.md`](docs/OPEN_DECISIONS.md).

## Estrutura

| Pasta | Conteúdo |
|---|---|
| `src/core` | Solução .NET, um projeto por módulo |
| `src/api` | Host ASP.NET Core (REST + SignalR) |
| `src/ui` | React + TypeScript |
| `src/desktop` | Shell Tauri |
| `tests` | Unitários, arquitetura, integração, contrato, E2E e golden |
| `tools` | Scripts de ambiente e CI |
| `docs` | Fonte de verdade do 2.0 |

O código legado vive nas branches `backup/*` e não faz parte desta árvore.

## Como rodar

Pré-requisitos: .NET SDK na versão de `global.json`, Node na versão de `.node-version`, pnpm e PostgreSQL. Detalhes de ambiente em [`docs/ENVIRONMENT.md`](docs/ENVIRONMENT.md).

```bash
dotnet build SudoSys.slnx
dotnet test SudoSys.slnx
```

Os testes de integração dependem de um PostgreSQL acessível.

## Documentação e método de trabalho

As decisões do projeto são registradas em [`docs/`](docs/README.md), cada uma com status explícito (`[FECHADO]`, `[PARCIALMENTE FECHADO]`, `[ABERTO]`), para que nada seja presumido em silêncio. O desenvolvimento conta com agentes de IA, que seguem o protocolo de [`docs/AGENT_PROTOCOL.md`](docs/AGENT_PROTOCOL.md): trabalham em branch própria, registram o que fazem em `docs/AGENT_TIMELINE.md` e não alteram decisões fechadas sem aprovação.

Comece por [`docs/HANDOFF_SUDO_SYS_2.md`](docs/HANDOFF_SUDO_SYS_2.md).
