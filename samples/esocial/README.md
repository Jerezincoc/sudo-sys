# Exemplos fictícios do eSocial (leiaute S-1.3)

**Todos os dados são inventados.** Não transmita estes arquivos ao eSocial. CPFs e CNPJs só têm dígitos verificadores válidos.

| Arquivo | Evento | Conteúdo |
|---|---|---|
| `S-1010-rubrica-*.xml` | Tabela de rubricas | 9 rubricas (salário, horas extras, DSR, INSS, IRRF, vale-transporte e verbas de rescisão) |
| `S-2200-admissao-matricula-*.xml` | Admissão | 3 empregados; a matrícula 1 tem um dependente |
| `S-1200-remuneracao-2026-11-*.xml` | Remuneração | Lançamentos de 11/2026 das matrículas 1 e 2 |
| `S-1210-pagamento-2026-12-*.xml` | Pagamento | Pagamento em 04/12/2026 |
| `S-2299-desligamento-matricula-3.xml` | Desligamento | Saída em 30/11/2026; por isso a matrícula 3 não está no S-1200 |
| `empregados-sudosys.csv` | (não é eSocial) | Os mesmos 3 no CSV de importação do SudoSys |

Empregador: CNPJ 11.222.333/0001-81.

## O que foi conferido

Os 17 XML passam nos XSD S-1.3, com a assinatura digital tratada como opcional (não há certificado):

```
python3 valida.py <pasta dos XSD> .
python3 gen.py <pasta de saída>   # gera de novo
```

Os XSD usados são a cópia de [nfephp-org/sped-esocial](https://github.com/nfephp-org/sped-esocial) (`schemes/v_S_01_03_00`, commit de 04/12/2026), não o pacote baixado do portal. O pacote oficial vigente está em [gov.br/esocial, documentação técnica](https://www.gov.br/esocial/pt-br/documentacao-tecnica).

## O que NÃO foi conferido

- Regras de validação do eSocial além do XSD (ordem de envio, coerência entre eventos, tabelas).
- Os valores são ilustrativos, não são conferência de cálculo; as verbas de rescisão não têm descontos.
- As incidências das rubricas e o motivo de desligamento `07` não foram checados na tabela oficial.
- Não há S-1000, S-1005 nem S-1020, que um ambiente real exigiria antes.
- Se o Dexion aceita estes arquivos. O leiaute próprio de importação de lançamentos do Dexion, se existir, é desconhecido.
