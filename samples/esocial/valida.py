"""Valida os XML contra os XSD S-1.3; a assinatura digital fica opcional, pois não há certificado."""
import sys, glob, os, shutil, tempfile, re
from lxml import etree
xsd, pasta = sys.argv[1], sys.argv[2]
tmp=tempfile.mkdtemp()
for f in glob.glob(xsd+'/*.xsd'):
    t=open(f,encoding='utf-8').read()
    t=re.sub(r'<xs:element ref="ds:Signature"\s*/>','<xs:element ref="ds:Signature" minOccurs="0"/>',t)
    open(os.path.join(tmp,os.path.basename(f)),'w',encoding='utf-8').write(t)
cache={}; bad=0; files=sorted(glob.glob(pasta+'/*.xml'))
for f in files:
    d=etree.parse(f); name=etree.QName(d.getroot()[0]).localname
    s=cache.setdefault(name, etree.XMLSchema(etree.parse(os.path.join(tmp,name+'.xsd'))))
    if not s.validate(d):
        bad+=1; print(os.path.basename(f), str(s.error_log.last_error.message)[:400])
print(len(files),'arquivos,',bad,'inválidos')
