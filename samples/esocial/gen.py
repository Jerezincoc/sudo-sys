"""Gera XML fictícios do eSocial S-1.3 e o CSV correspondente."""
import os, sys
out = sys.argv[1]; os.makedirs(out, exist_ok=True)
CNPJ='11222333000181'; RAIZ=CNPJ[:8]; SIND='44555666000181'
NS='http://www.esocial.gov.br/schema/evt/{}/v_S_01_03_00'
seq=0
def el(n,v):
    if isinstance(v,list): return f'<{n}>'+''.join(el(*x) for x in v)+f'</{n}>'
    return f'<{n}>{v}</{n}>'
def evento(arquivo,tag,corpo):
    global seq; seq+=1
    ident=f'ID1{RAIZ}000000{20261201120000}{seq:05d}'
    xml=f'<?xml version="1.0" encoding="UTF-8"?>\n<eSocial xmlns="{NS.format(tag)}">'+f'<{tag} Id="{ident}">'+''.join(el(*x) for x in corpo)+f'</{tag}></eSocial>\n'
    open(os.path.join(out,arquivo),'w').write(xml)
BASE=[('tpAmb',2),('procEmi',1),('verProc','ficticio-1.0')]
TRAB=[('indRetif',1)]+BASE
EMP=('ideEmpregador',[('tpInsc',1),('nrInsc',RAIZ)])

# matrícula, cpf, nome, sexo, nascimento, admissão, salário, cargo, CBO
PESSOAS=[
 ('1','11144477735','Ana Exemplo da Silva','F','1992-03-14','2026-02-02','2500.00','Auxiliar administrativo','411005'),
 ('2','12345678909','Bruno Teste Pereira','M','1987-07-21','2026-06-15','3200.00','Assistente financeiro','413110'),
 ('3','98765432100','Carla Fictícia Souza','F','2000-11-05','2026-08-03','1621.00','Recepcionista','422105'),
]

# código, descrição, natureza, tipo (1 provento, 2 desconto), CP, IRRF, FGTS
RUBRICAS=[
 ('97','Salario mensal','1000',1,'11','11','11'),
 ('150','Horas extras 50%','1003',1,'11','11','11'),
 ('160','DSR sobre horas extras','1002',1,'11','11','11'),
 ('1074','INSS mensal','9201',2,'31','41','00'),
 ('1080','IRRF mensal','9203',2,'00','31','00'),
 ('1210','Desconto de vale-transporte','9216',2,'00','9','00'),
 ('300','Saldo de salario na rescisao','6000',1,'11','11','11'),
 ('310','13o proporcional na rescisao','6002',1,'12','12','12'),
 ('320','Ferias proporcionais mais 1/3','6006',1,'00','7','00'),
]
for cod,dsc,nat,tp,cp,ir,fgts in RUBRICAS:
    evento(f'S-1010-rubrica-{cod}.xml','evtTabRubrica',[('ideEvento',BASE),EMP,('infoRubrica',[('inclusao',[
        ('ideRubrica',[('codRubr',cod),('ideTabRubr','TAB01'),('iniValid','2026-01')]),
        ('dadosRubrica',[('dscRubr',dsc),('natRubr',nat),('tpRubr',tp),('codIncCP',cp),('codIncIRRF',ir),('codIncFGTS',fgts)])])])])

for mat,cpf,nome,sexo,nasc,adm,sal,cargo,cbo in PESSOAS:
    trab=[('cpfTrab',cpf),('nmTrab',nome),('sexo',sexo),('racaCor',1),('estCiv',1),('grauInstr','07'),
      ('nascimento',[('dtNascto',nasc),('paisNascto','105'),('paisNac','105')]),
      ('endereco',[('brasil',[('tpLograd','R'),('dscLograd','Rua Exemplo'),('nrLograd','100'),('bairro','Centro'),('cep','70000000'),('codMunic','5300108'),('uf','DF')])])]
    if mat=='1':
        trab.append(('dependente',[('tpDep','03'),('nmDep','Davi Exemplo da Silva'),('dtNascto','2019-05-10'),('cpfDep','52998224725'),('sexoDep','M'),('depIRRF','S'),('depSF','N'),('incTrab','N')]))
    trab.append(('contato',[('fonePrinc','61900000000'),('emailPrinc','pessoa@example.com')]))
    vinc=[('matricula',mat),('tpRegTrab',1),('tpRegPrev',1),('cadIni','N'),
      ('infoRegimeTrab',[('infoCeletista',[('dtAdm',adm),('tpAdmissao',1),('indAdmissao',1),('tpRegJor',1),('natAtividade',1),('dtBase','05'),('cnpjSindCategProf',SIND)])]),
      ('infoContrato',[('nmCargo',cargo),('CBOCargo',cbo),('codCateg','101'),('remuneracao',[('vrSalFx',sal),('undSalFixo',5)]),('duracao',[('tpContr',1)]),
        ('localTrabalho',[('localTrabGeral',[('tpInsc',1),('nrInsc',CNPJ)])]),
        ('horContratual',[('qtdHrsSem','44.00'),('tpJornada',9),('tmpParc',0),('horNoturno','N'),('dscJorn','Segunda a sexta, 8h as 18h, com intervalo; sabado 4h.')])])]
    evento(f'S-2200-admissao-matricula-{mat}.xml','evtAdmissao',[('ideEvento',TRAB),EMP,('trabalhador',trab),('vinculo',vinc)])

def itens(lista):
    return [('itensRemun',[('codRubr',c),('ideTabRubr','TAB01')]+([('qtdRubr',q)] if q else [])+[('vrRubr',v),('indApurIR',0)]) for c,q,v in lista]
# 2026-11: valores ilustrativos, para teste de leitura; não são conferência de cálculo.
FOLHA={'1':[('97',None,'2500.00'),('150','10.00','170.45'),('160',None,'42.61'),('1074',None,'219.86'),('1210',None,'150.00')],
       '2':[('97',None,'3200.00'),('1074',None,'272.60')]}
def liquido(l): 
    desc={'1074','1080','1210'}
    return f'{sum(-float(v) if c in desc else float(v) for c,_,v in l):.2f}'
for mat,cpf,*_ in PESSOAS[:2]:
    evento(f'S-1200-remuneracao-2026-11-matricula-{mat}.xml','evtRemun',[('ideEvento',[('indRetif',1),('indApuracao',1),('perApur','2026-11')]+BASE),EMP,
      ('ideTrabalhador',[('cpfTrab',cpf)]),
      ('dmDev',[('ideDmDev',f'FOL202611M{mat}'),('codCateg','101'),('infoPerApur',[('ideEstabLot',[('tpInsc',1),('nrInsc',CNPJ),('codLotacao','LOT01'),('remunPerApur',[('matricula',mat)]+itens(FOLHA[mat]))])])])])
    evento(f'S-1210-pagamento-2026-12-matricula-{mat}.xml','evtPgtos',[('ideEvento',[('indRetif',1),('perApur','2026-12')]+BASE),EMP,
      ('ideBenef',[('cpfBenef',cpf),('infoPgto',[('dtPgto','2026-12-04'),('tpPgto',1),('perRef','2026-11'),('ideDmDev',f'FOL202611M{mat}'),('vrLiq',liquido(FOLHA[mat]))])])])

mat,cpf=PESSOAS[2][0],PESSOAS[2][1]
evento(f'S-2299-desligamento-matricula-{mat}.xml','evtDeslig',[('ideEvento',TRAB),EMP,('ideVinculo',[('cpfTrab',cpf),('matricula',mat)]),
  ('infoDeslig',[('mtvDeslig','07'),('dtDeslig','2026-11-30'),('indPagtoAPI','N'),('pensAlim',0),
    ('verbasResc',[('dmDev',[('ideDmDev',f'RESC202611M{mat}'),('infoPerApur',[('ideEstabLot',[('tpInsc',1),('nrInsc',CNPJ),('codLotacao','LOT01'),
      ('detVerbas',[('codRubr','300'),('ideTabRubr','TAB01'),('vrRubr','1621.00'),('indApurIR',0)]),
      ('detVerbas',[('codRubr','310'),('ideTabRubr','TAB01'),('vrRubr','540.33'),('indApurIR',0)]),
      ('detVerbas',[('codRubr','320'),('ideTabRubr','TAB01'),('vrRubr','720.44'),('indApurIR',0)])])])])])])])

open(os.path.join(out,'empregados-sudosys.csv'),'w',encoding='utf-8-sig',newline='').write('nome;cpf;admissao;salario;cargo\r\n'+''.join(
    f"{n};{c};{a[8:]}/{a[5:7]}/{a[:4]};{s.replace('.',',')};{cg}\r\n" for _,c,n,_,_,a,s,cg,_ in PESSOAS))
