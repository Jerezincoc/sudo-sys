# PROP-008 — Backup e restauração do banco

**Status:** comandos `backup` e `restore` implementados no host da API (OD-005 e OD-006, **[FECHADO]**). Os itens **[ABERTO]** da seção 4 aguardam Jeremias; o que o código faz neles é provisório.

## 1. O que existe

- `backup <arquivo>`: `pg_dump` em formato custom, sem dono nem privilégios, cifrado direto para o arquivo (o dump não passa em claro pelo disco). Só ganha o nome final depois de relido e verificado; não sobrescreve arquivo; no Linux e no macOS nasce com permissão `0600`.
- `restore <arquivo>`: verifica o arquivo inteiro (autenticação, tamanho e SHA-256 do dump), recusa migrations que a versão não conhece e só então cria o banco (se não existir) ou confere que está vazio. `pg_restore` em uma transação (`--single-transaction --exit-on-error`) e, ao final, conferência das migrations.
- Senha do arquivo em `SUDOSYS_BACKUP_PASSWORD`. Senha do banco só no ambiente do processo filho (`PGPASSWORD`), ou no `pgpass` quando a conexão não a traz; nunca em argumento nem em log. Das mensagens de erro do PostgreSQL saem `DETAIL` e `CONTEXT`, que podem trazer dados de pessoas.
- TLS: com `SSL Mode=VerifyFull` sem `Root Certificate` (nem `PGSSLROOTCERT` ou `root.crt` padrão), o filho recebe `PGSSLROOTCERT=system` (libpq 16 ou mais nova); `VerifyCA` nesse caso é recusado com a explicação.
- A conexão precisa informar `Database`.
- Módulo que o banco ainda não tem (backup antes do `migrate` de uma versão nova, ou banco vazio) entra no manifesto sem migrations.
- Ctrl+C, SIGTERM e SIGHUP apagam o `.partial`. Se o processo morrer sem poder limpar (queda de energia, SIGKILL), o próximo backup com o mesmo nome explica e pede para apagá-lo.
- Versões: `pg_dump` mais antigo que o servidor é recusado; `pg_restore` mais antigo que o `pg_dump` do backup e servidor de destino mais antigo que o de origem também. Ferramenta de versão maior que a do servidor de destino pode ser recusada pelo próprio servidor; use a mesma versão maior.

## 2. Manifesto (versão 1)

JSON dentro da parte cifrada: `version`, `createdAtUtc`, `appVersion`, `postgresVersion`, `pgDumpVersion`, `migrations` (por módulo: `identity`, `registry`, `payroll`), `dumpLength` e `dumpSha256`. As migrations são lidas na mesma fotografia do banco que o `pg_dump` usa (`pg_export_snapshot`).

## 3. Formato do arquivo (versão 1)

| Parte | Bytes |
|---|---|
| Magic `SUDOBKP\0` | 8 |
| Versão do formato (`1`) | 1 |
| Iterações do PBKDF2 (big-endian; grava 600 000) | 4 |
| Salt aleatório | 16 |
| Blocos: texto cifrado e tag GCM | (até 65 536) + 16, cada |

- Chave: PBKDF2-HMAC-SHA256(senha, salt, iterações), 32 bytes. Um salt por arquivo, logo uma chave por arquivo.
- Cada bloco é AES-256-GCM, com o cabeçalho (29 bytes) como dado autenticado. Todos têm 64 KiB de texto claro, menos o último, que pode ser menor.
- Nonce (12 bytes): 3 zeros, contador do bloco em 8 bytes big-endian e 1 byte que vale `1` só no último (construção STREAM, como no formato age). Bloco trocado, repetido ou removido, arquivo cortado ou com sobra não autentica.
- Texto claro concatenado: dump, manifesto (UTF-8) e tamanho do manifesto (4 bytes, big-endian).

Só AES-GCM e PBKDF2 do .NET; não há algoritmo próprio.

## 4. Em aberto

- **[ABERTO]** Agendamento, retenção, destino (outra máquina ou nuvem) e aviso de backup atrasado. Hoje o backup é manual.
- **[ABERTO]** Rotina de restauração dos backups reais: a OD-005 pede uma. Há o teste de ida e volta no CI, com dados sintéticos; nada testa periodicamente o arquivo do usuário.
- **[ABERTO]** Gestão da senha do backup (quem guarda, secret store do SO pela OD-007, troca). Hoje é variável de ambiente.
- **[ABERTO]** Storage: a OD-005 pede banco e storage consistentes, mas ainda não há storage (OD-004). Entra no mesmo arquivo quando existir, com nova versão do manifesto.
- **[ABERTO]** `jwt.key`, configuração e futuros certificados ficam fora do backup; decidir se e como entram.
- **[ABERTO]** Backup obrigatório antes de migration destrutiva (OD-006): o `migrate` ainda não verifica nem exige.
- **[ABERTO]** Instalação que entregue `pg_dump` e `pg_restore` junto, sobretudo no Windows.
