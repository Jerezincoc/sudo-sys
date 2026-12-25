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
2. ~~Salário e cargo não têm vigência.~~ Resolvido em [PROP-006](PROP-006-historico-salarial.md).
3. Criação e edição têm trilha ([PROP-009](PROP-009-trilha-de-alteracoes.md)). **Sem trilha de quem consultou dados pessoais** (OD-015).
4. Sem exclusão, endereço e demais dados cadastrais. O desligamento está na seção 7.
5. ~~Sem gestão de usuários e perfis pela API.~~ Resolvido: `/users`, `/roles` e `/permissions`, com a tela de usuários. Escolhas técnicas, revisáveis: ninguém concede permissão ou empresa que não tem, nem altera quem tem mais; o perfil MASTER só é atribuído por quem o tem e não é editável; o usuário MASTER da instalação (o do código de recuperação) não pode ser desativado nem alterado pela API; gerir perfis exige acesso a todas as empresas; a senha definida por outra pessoa é provisória. As alterações ficam em `access_events`, com antes e depois. Falta tela ou rota para consultar essa trilha e para excluir perfis.
6. Os limites conhecidos da PROP-003 §2 continuam (inclusive: quem conhece o nome de usuário pode bloquear a conta, agora com o limite por origem).
7. Sem assinatura com rotação de chave; trocar a chave invalida os access tokens (o refresh continua).

## 6. Tela (`src/ui`)

Escolhas técnicas, revisáveis; nada aqui fecha item [ABERTO] de UX ou de ambiente.

- React + TypeScript + Vite; em execução só `react` e `react-dom`. Sem roteador nem biblioteca de componentes. pnpm 10.28.0 fixado em `packageManager`.
- Telas: primeiro acesso (com o código do console e o código de recuperação mostrado uma vez), entrar, trocar senha, sair, empresas e empregados.
- Direção do [UI_UX_DIRECTION](../UI_UX_DIRECTION.md): abas de trabalho (Empresas e uma por empresa aberta) e janelas contextuais sobre a aba, com o `dialog` nativo (modais; a regra modal × janela interna segue em aberto). **Painel lateral ainda não existe.** O protótipo da Proposta 2 não está no repositório; cores, fonte (a do sistema) e densidade são provisórias, em variáveis no `styles.css`.
- Access token só em memória. Refresh, login, logout e troca de senha passam por um lock compartilhado entre abas (Web Locks). Se depois da renovação o usuário for outro, a aba volta para a entrada.
- Teclado: setas, Home e End nas linhas e abas, Enter abre, F2 edita, N cria, Delete fecha a aba, Esc fecha a janela. Textos em `src/i18n/pt-BR.ts`.
- A API serve o build em `wwwroot` (o `dotnet publish` compila a tela; `-p:SkipUiBuild=true` pula). Endereço desconhecido abre a tela, menos sob `/auth`, `/companies`, `/employees`, `/health`, `/me`, `/payroll`, `/payslips` e `/setup`. CSP `default-src 'self'` e cabeçalhos básicos em todas as respostas.

Faltam: seletor de tema e de densidade, persistência do workspace (depende de decisão), busca e filtros nas listas, e auditoria de acessibilidade com leitor de tela.

## 7. Desligamento do vínculo

Escolhas técnicas, revisáveis; aplica [PD-003](../PRODUCT_DECISIONS.md) (encerrar o vínculo não apaga a pessoa nem o histórico).

- `registry.employments` tem `termination_date` (último dia do vínculo) e `termination_reason` (até 500 caracteres, uma linha), os dois juntos ou nenhum. A data não pode ser anterior à admissão, e a admissão não pode ser corrigida para depois dela. Data futura é aceita.
- `PUT /employees/{id}/termination` `{ terminationDate, reason, version }`, permissão `registry.employees.edit`, responde o empregado. Data nula remove. O empregado traz `terminationDate` e `terminationReason`.
- Cada registro, correção ou remoção grava antes e depois, autor e instante UTC em `registry.termination_changes`, que o banco só deixa receber inserção. A consulta está na [PROP-009](PROP-009-trilha-de-alteracoes.md).
- Códigos: `employment.termination_before_admission`, `employment.termination_reason.invalid` (400), `employment.admission_after_termination` (409).
- Na tela: ação "Desligar" no cadastro (tecla D), indicação na lista e na ficha, correção e remoção com confirmação.
- A migration `Termination` só acrescenta; a volta perde os desligamentos e a trilha deles (OD-006).
- Os efeitos na folha e no holerite estão na [PROP-007](PROP-007-folha-mensal.md). Não há rescisão nem proporcional.
