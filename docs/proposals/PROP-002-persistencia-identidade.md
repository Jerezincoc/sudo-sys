# PROP-002 — Persistência do módulo Identidade

**Status:** decisão técnica do coordenador, dentro do que Jeremias já fechou (OD-012, OD-013, OD-006, OD-008, PROP-001 D1). Vale só para o módulo Identidade; o acesso a dados dos demais módulos segue **[ABERTO]**. Revisável por Jeremias a qualquer momento.

## Decisões

1. **Um DbContext e um schema PostgreSQL por módulo.** Identidade usa o schema `identity`. Nenhum módulo lê tabela de outro (OD-013). Um único banco por instalação (OD-012).
2. **Domain intacto.** O mapeamento EF vive em `SudoSys.Identity.Infrastructure` (`IEntityTypeConfiguration`), sem atributos nem pacotes de EF no Domain. Tipos de identificador (`UserId`, `RoleId`, `OfficeId`, `CompanyId`) usam `ValueConverter`.
3. **Portas na Application.** `IUserRepository`, `IRoleRepository` e `IUnitOfWork` são definidos em `SudoSys.Identity.Application`; a Infrastructure os implementa.
4. **Isolamento por Escritório.** Toda tabela de negócio tem `office_id`. Um `ITenantContext` (porta na Application) informa o Escritório corrente; o DbContext aplica filtro global por `office_id`. Perfis do sistema (`office_id` nulo) são visíveis a todos. Consulta sem contexto de Escritório falha, não devolve tudo.
5. **Migrations do EF Core**, versionadas no projeto Infrastructure, aplicadas explicitamente (nunca ao subir a Api sem comando). Nomes de tabela e coluna em `snake_case`.
6. **Testes de integração com PostgreSQL real** (OD-008), em projeto próprio `tests/SudoSys.Identity.IntegrationTests`. A conexão vem da variável de ambiente `SUDOSYS_TEST_PG` (sem senha em arquivo versionado). Cada execução cria um banco temporário com nome único e o remove ao final. Sem Docker: usa o PostgreSQL 18 local da máquina de desenvolvimento.
7. **Sem ASP.NET Core Identity nesta fatia.** Senha, tokens e login entram na fatia 3.

## Fora de escopo

Fundação de persistência dos outros módulos, replicação, pooling avançado, criptografia em repouso e estratégia de backup (OD-005), que seguem seus próprios itens.

## Correções posteriores à fatia 2

- Permissões do perfil (`roles.permissions text[]`) e empresas do usuário (`users.company_ids uuid[]` com `company_scope_all`) são arrays nativos, sem tabelas filhas. A migration que fez a troca copia os dados e depois apaga as tabelas antigas: é destrutiva e exige backup (OD-006).
- `users` e `roles` usam o `xmin` como token de concorrência. O `UnitOfWork` descarta o que estava rastreado e lança `ConcurrencyConflictException`.
- Perfil de sistema não é gravável por escritório; o banco exige `is_system = (office_id IS NULL)`.
- `users.role_id` tem chave estrangeira para `roles`; o domínio recusa perfil de outro escritório.
- `users.display_name` é limitado a 120 caracteres no domínio e no banco. A migration falha, sem alterar dados, se houver nome maior. O número é escolha técnica, revisável.
- O nome de usuário recusa caracteres invisíveis, de controle e de formatação, além de espaços. Registros já gravados não são reavaliados.

## Limites conhecidos

- **SQL direto ainda pode cruzar escritórios.** A chave estrangeira é simples (perfis de sistema têm `office_id` nulo), e a conferência do escritório do perfil vive no domínio.
- **Login correto com leitura velha não é detectado.** Se `RegisterSuccessfulLogin` não muda nenhum campo, o EF não faz `UPDATE` e o `xmin` não é conferido.
- **O conflito só é traduzido no `UnitOfWork`,** e o `ChangeTracker.Clear()` descarta todo o trabalho pendente daquele contexto, não só o agregado em conflito.
- **Sob `RepeatableRead` ou `Serializable`,** o conflito do PostgreSQL (SQLSTATE `40001`) não vira `ConcurrencyConflictException`; se o login usar um desses níveis de isolamento, precisa tratá-lo.

### Exigências para o caso de uso de login (fatia 3)

1. A cada conflito, reler o usuário e reavaliar a regra; limite de tentativas maior ou igual a `MaxFailedAttempts + 1`; esgotado o limite, negar.
2. Responder só depois de gravar.
3. No sucesso, forçar a escrita do usuário, ou bloquear a linha com `FOR UPDATE`, na mesma transação que cria a sessão.

## Pendências de Jeremias

Nenhuma foi decidida nas correções acima.

- Perfis globais ou copiados por escritório (reabre PROP-001 e PROP-002).
- Login por e-mail único (hoje o nome de usuário é único por escritório, conforme PROP-001 §3).
- Permissões dos perfis LOW/MEDIUM/HIGH/MASTER e como são instalados.
