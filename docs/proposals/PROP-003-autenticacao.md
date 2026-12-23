# PROP-003 — Núcleo de autenticação da Identidade

**Status:** núcleo implementado dentro de OD-003, PROP-001 (D2, D6, D7) e PROP-002. As escolhas técnicas abaixo são revisáveis por Jeremias. A exposição em HTTP veio na [PROP-005](PROP-005-backend-fase2.md). Os itens da seção 3 que ela não trata continuam **[ABERTO]**.

## 1. Implementado

As observações "fica fora" abaixo são do núcleo; a API (PROP-005) traduz o usuário digitado, emite o access token e chama o primeiro acesso.

`AuthenticationService` (Application) recebe `(OfficeId, UserId, senha)`. Traduzir o que a pessoa digita nesse par fica fora.

| Operação | Comportamento |
|---|---|
| Login | Recusa sempre com o mesmo erro. Usuário inexistente ou sem senha verifica um hash fictício. Cria sessão, refresh token e evento numa única gravação. |
| Troca obrigatória | Login correto com troca pendente não abre sessão. A troca usa senha atual e nova, com o mesmo bloqueio. |
| Refresh | Consome o token e emite o próximo. Reuso revoga a sessão, audita, grava e só então falha. Usuário desativado ou com troca pendente perde a sessão. |
| Logout | Revoga a sessão; idempotente. |
| Troca de senha | Exige a senha atual (erro conta para o bloqueio). Novo hash, revogação de todas as sessões e evento na mesma gravação. |

- Senha: `PasswordHasher` do ASP.NET Core Identity, sem `UserManager`, atrás de `IPasswordHasher`. `users.password_hash` nulo não autentica.
- Refresh token: `officeId.segredo` (32 bytes aleatórios); o banco guarda só o SHA-256 do token inteiro.
- Padrões (`AuthenticationOptions`): 5 falhas, 15 min de bloqueio, 8 h de inatividade, 30 dias absolutos. No instante exato do limite a sessão já expirou e o bloqueio já acabou.
- Bloqueio por falhas não derruba sessões abertas.
- Concorrência: cada tentativa abre um contexto novo, preso ao escritório; há `MaxFailedAttempts + 1` tentativas e, esgotadas, a operação é negada. O login força o `UPDATE` do usuário, o refresh força o da sessão, e `refresh_tokens.consumed_at` é token de concorrência.
- Revogação por logout, reuso ou usuário inelegível não usa concorrência otimista: `UPDATE ... WHERE revoked_at IS NULL` na mesma transação do evento. Sessão já revogada não gera novo evento. A troca de senha grava o usuário e depois, na mesma transação, revoga as sessões do mesmo modo, então rotações concorrentes não a impedem.
- Cancelamento: contagem de falha e revogação usam token próprio, de 5 s, e não o de quem chamou. Isso vale também para as releituras feitas depois de uma senha recusada ou de um conflito no refresh.
- `access_events`: tipo, usuário, autor, sessão, correlação (`Guid`) e instante em UTC. Sem IP, user-agent nem login digitado. A guarda do `SaveChanges` recusa alterar ou apagar.
- Senha inicial: `User.SetInitialPassword` só define a primeira senha e mantém a troca obrigatória. Ainda não há caso de uso que a chame.
- O access token não é emitido aqui; o resultado traz os ids de usuário e sessão para quem for emiti-lo.

## 2. Limites conhecidos

- **Sem limite por origem.** Quem conhece o par (escritório, usuário) consegue bloquear a conta, e tentativas com ids aleatórios geram eventos sem limite.
- **A trilha só é protegida na aplicação.** SQL direto ou `ExecuteUpdate`/`ExecuteDelete` passam pela guarda; falta restrição no banco (permissões ou gatilho).
- **Desativação concorrente com um refresh** pode deixar sair um token; o refresh seguinte revoga. O futuro caso de uso de desativar (e o de redefinir senha) deve revogar as sessões na mesma gravação, senão reativar o usuário revive as sessões que ninguém renovou.
- **Tempo de resposta:** o hash é sempre verificado, mas os caminhos fazem quantidades diferentes de acesso ao banco.
- Hash que o Identity marca como desatualizado é aceito e não é regravado. A senha não passa por normalização Unicode.
- Não há limpeza de sessões e tokens antigos.
- O `Down` da migration `Sessions` apaga `access_events`, `sessions` e `refresh_tokens`, ou seja, a trilha inteira. **Não serve de rollback em produção**; lá, restaurar backup ou corrigir com nova migration (OD-006).

## 3. Aberto para Jeremias

Em 2026-12-23 Jeremias decidiu que a v1 tem um escritório só e que se entra com usuário e senha (PROP-005 §1). Ele foi informado de duas suposições **revisáveis**: o MASTER tem todas as permissões, e o access token é um JWT com chave fora do repositório. O resto abaixo não foi decidido.

| Tema | Situação na v1 | Observação |
|---|---|---|
| Formato do access token | **Suposição revisável:** JWT HS256, chave fora do repositório, sessão conferida no banco a cada requisição | Assim logout e troca de senha valem na hora. |
| Login: e-mail único ou escritório + usuário | **Decidido para a v1:** usuário + senha; o escritório é o único | Volta a ser questão se houver mais de um escritório. |
| Transporte do refresh token | Implementado como cookie (PROP-005 §3), revisável | Um cliente desktop pode preferir o armazenamento seguro do sistema. |
| Limite por IP | Implementado com números **PROVISÓRIOS** (PROP-005 §3) | |
| Regra de senha | Mantido **PROVISÓRIO**: mínimo 12 e máximo 1024, configuráveis, sem composição; a nova difere da atual | Falta decidir lista de senhas vazadas. |
| Retenção da auditoria | Aberto | OD-015; hoje nada é apagado. |
