# PROP-005 — Backend da fase 2: primeiro acesso, API e cadastro mínimo

**Status:** implementado. A decisão da seção 1 é de Jeremias; as demais escolhas são técnicas e revisáveis. Nada aqui fecha item de [OPEN_DECISIONS.md](../OPEN_DECISIONS.md).

## 1. Decidido por Jeremias (2026-12-23)

- A v1 é de uso próprio, com **um escritório** por instalação.
- A entrada é só com **usuário e senha**; não há cadastro de escritórios.

Jeremias foi informado de duas suposições, que seguem **revisáveis** (não são decisão fechada):

1. O MASTER tem todas as permissões.
2. O access token é um JWT assinado com chave guardada fora do repositório.

## 2. Primeiro acesso

- `identity.offices` tem no máximo uma linha (índice único sobre uma constante). O `Office` ficou no módulo Identidade para que escritório, perfil e usuário nasçam numa transação só (OD-013). **Desvio de AD-011**, que prevê um módulo Escritórios/Empresas: hoje Empresa está no Cadastro e o Escritório na Identidade.
- O perfil `MASTER` é um perfil comum do escritório (não de sistema) com o catálogo inteiro. Além disso, o perfil apontado por `offices.master_role_id` **vale o catálogo inteiro na leitura**, então continua completo quando o catálogo cresce.
- A senha escolhida no primeiro acesso não exige troca.
- `POST /setup` exige o **código de primeiro acesso** (`setupCode`): 100 bits aleatórios, impresso no console enquanto não há escritório, guardado só em memória, comparado em tempo constante e gasto no sucesso. Assim um pedido repassado por um proxy local, que parece vir da própria máquina, não cria o escritório. As exigências de loopback continuam.
- **Proxy reverso não é suportado:** as regras por origem (loopback, TLS, limite de taxa) passariam a ver o proxy, não o cliente.
- Código de recuperação (PROP-001 D5): 160 bits, mostrado uma vez, guardado como SHA-256, auditado. O uso redefine a senha, desbloqueia, revoga as sessões, invalida o código e **emite outro** (escolha desta entrega: sem isso, a segunda recuperação seria impossível). Só existe na linha de comando (`recover-password`). Usuário desativado não é recuperado.

## 3. API

| Tema | Escolha |
|---|---|
| Access token | JWT HS256, 15 min, claims `sub`, `office`, `sid`, `iss`, `aud`, `exp`; sessão, usuário e permissões relidos do banco a cada requisição |
| Chave | variável `SUDOSYS_JWT_KEY`; sem ela, `SudoSys/jwt.key` no diretório de dados do usuário (0600; no Windows, ACL do perfil). Menos de 32 bytes ou arquivo aberto a outros impede subir; no Windows, `SudoSys:DataDirectory` fora do perfil do usuário é recusado |
| Refresh token | cookie `HttpOnly`, `SameSite=Strict`, `Path=/auth`, `Secure` exceto em http de loopback |
| CSRF | toda requisição que não é `GET`/`HEAD`/`OPTIONS` exige `X-SudoSys-Csrf: 1`; `Origin`, se houver, deve ser a própria API ou estar em `SudoSys:AllowedOrigins`. CORS não está habilitado |
| Rede | `http://localhost:5140` por padrão; http de fora do loopback recebe 403; `AllowedHosts` só com nomes de loopback (contra DNS rebinding); `/setup` só de loopback e sem cabeçalho de proxy |
| Limite por origem | **PROVISÓRIO**: 10/min por IP e rota em `/setup`, `/auth/login` e `/auth/password`; 60/min em `/auth/refresh` e `/auth/logout` |
| Erros | `application/problem+json` com `code`; o login recusa sempre igual |

Para hospedar em rede (servidor próprio) é preciso configurar HTTPS, `urls` e `AllowedHosts`; isso não foi testado.

## 4. Cadastro mínimo (`src/core/Registry`, schema `registry`)

- Empresa (razão social, CNPJ), Pessoa (nome, CPF) e Vínculo (empresa, pessoa, admissão, salário base, cargo), com Pessoa separada do Vínculo (OD-016). Mesmo CPF e nome reaproveitam a pessoa; CPF com outro nome é recusado.
- CNPJ numérico e alfanumérico, conforme o documento do Serpro citado em `DocumentTests`.
- Com escopo restrito, nome divergente, CPF ou CNPJ em uso por registro fora do alcance respondem só `registry.refused`. A recusa ainda indica que algo impede a gravação, porque CPF e CNPJ são únicos no escritório.
- Isolamento por `office_id` (filtro, guarda de escrita, FKs compostas), `xmin` contra edição sobre leitura velha, histórico de migrations no próprio schema.
- Sem `Contracts`: ainda não há consumidor.

## 5. Dívidas e pendências

1. **Permissões do Cadastro estão no catálogo da Identidade.** O desejado é cada módulo declarar as suas em `Contracts` e a API juntar; o catálogo estático, usado pelo `Role`, precisa mudar antes.
2. **Salário e cargo não têm vigência:** editar sobrescreve. OD-022 pede que dado histórico não seja reescrito; decidir o histórico salarial antes de ligar a folha.
3. **Sem trilha de quem criou, editou ou consultou dados pessoais** (OD-015). A trilha atual é só de acesso.
4. Sem exclusão, desligamento, endereço e demais dados cadastrais.
5. Sem gestão de usuários e perfis pela API.
6. Os limites conhecidos da PROP-003 §2 continuam (inclusive: quem conhece o nome de usuário pode bloquear a conta, agora com o limite por origem).
7. Sem assinatura com rotação de chave; trocar a chave invalida os access tokens (o refresh continua).
