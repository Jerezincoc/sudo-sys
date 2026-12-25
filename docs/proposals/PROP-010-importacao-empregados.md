# PROP-010 — Importação de empregados por CSV

Status: implementado o que não depende de decisão; itens da §3 seguem **[ABERTO]**.

## 1. O que faz

Na lista de empregados de uma empresa: baixar o modelo, escolher o arquivo, ver a prévia com os erros por linha e confirmar. Grava tudo numa transação ou nada. Exige `registry.employees.create` e respeita o alcance por empresa.

- Regras e trilha são as do cadastro manual (PD-019): o serviço do cadastro faz a admissão nos dois caminhos.
- O formato do arquivo vive num adapter na API (OD-018); o módulo de cadastro recebe valores já lidos.
- Prévia e confirmação recebem o mesmo arquivo; o servidor valida de novo e não guarda o arquivo.

## 2. Formato (versão 1)

Cabeçalho `nome;cpf;admissao;salario;cargo`, em qualquer ordem, sem colunas extras.

| Item | Aceito |
|---|---|
| Separador | `;` ou `,` (com `,`, valores com vírgula entre aspas) |
| Codificação | UTF-8 (com ou sem BOM) ou Windows-1252; UTF-8 com byte inválido é recusado, não relido como 1252 |
| Admissão | dia/mês/ano com quatro algarismos |
| Salário | `2345,67`, `2.345,67`, `R$ 2.345,67`; `2345.67` é recusado por ser ambíguo |
| CPF | com ou sem pontuação; só algarismos, de 6 a 10, recebem os zeros à esquerda que a planilha tirou (os dígitos verificadores continuam valendo) |
| Limites | 1.000 linhas e 256 KB |

A importação trava a empresa enquanto confere e grava, para duas ao mesmo tempo não duplicarem vínculo. Como a prévia responde se um CPF já existe, prévia e gravação têm limite de 10 pedidos por minuto por origem cada (`SudoSys:RateLimit:ImportPerMinute`, PROVISÓRIO) e cada uso vai para o log com usuário, empresa e contagens, sem dados pessoais.

## 2.1 XML de admissão do eSocial (S-2200)

A mesma prévia e gravação aceitam `evtAdmissao`: um arquivo, um retorno que o contenha ou vários reunidos sob um elemento raiz (a tela reúne os escolhidos). Entram nome, CPF, `dtAdm`, `vrSalFx` mensal (`undSalFixo` = 5) e `nmCargo`; o resto do evento é ignorado, porque o cadastro ainda não o guarda. A linha é recusada quando o empregador não é a empresa, não é celetista, informa desligamento ou o salário não é mensal. A assinatura digital **não é conferida**, e `indRetif`/recibo não são interpretados: original e retificação juntos aparecem como CPF repetido. Exemplos fictícios em [`samples/esocial`](../../samples/esocial/README.md).

## 3. Decisões para Jeremias

1. **Atualizar por importação [ABERTO].** Hoje só cria: CPF com qualquer vínculo na empresa, mesmo desligado, é erro. Alternativas: atualizar salário/cargo com vigência; permitir readmissão com outra data (o cadastro manual permite).
2. **Pessoa que já existe em outra empresa do Escritório.** Hoje é reaproveitada se o nome for o mesmo, como no cadastro manual (OD-016); nome diferente é erro. Confirmar.
3. **Limites** de 1.000 linhas e 256 KB: suficientes?
4. **Outras colunas** (dependentes, desligamento, outros dados) e outros formatos (.xlsx) ficaram de fora.

5. **Sondagem de CPF:** basta o limite e o log, ou a conferência precisa de trilha gravada no banco?

## 4. Limitações

- Um erro de cadastro por linha de cada vez; linha com data ou salário ilegível só tem as demais regras conferidas depois de corrigida.
- A importação não é identificada como origem própria na trilha; aparece como criação de cadastro.
