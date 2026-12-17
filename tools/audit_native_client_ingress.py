#!/usr/bin/env python3
"""Read only local decompiled registration tables; no network, no packet generation."""
import csv, hashlib, re, sys
from pathlib import Path
if len(sys.argv) != 4:
    raise SystemExit('usage: audit_native_client_ingress.py Zone.c WorldManager.c FiestaLab_checkout')
zone, world, repo = map(Path,sys.argv[1:])
names={}
for p in (repo/'src/FiestaLab.Diagnostics').glob('na2016-opcodes*.tsv'):
    for line in p.read_text().splitlines():
        if line.startswith('#') or '\t' not in line: continue
        code,name=line.split('\t',1)
        names[int(code,16)]=name
wm=repo/'src/FiestaLab.WorldManager'
def words(s):return {int(n,16) for n in s.split()}
def cases(f):
    return {int(n,16) for n in re.findall(r'\bcase (0x[0-9A-Fa-f]+)\b',(wm/f).read_text())}
known={
'Zone': [('admission',words('1801')),('load-confirm',words('1803')),
         ('inert-exact-body',words('201C 301C 301E 3020 3028 4416')),
         ('deferred-state-change',words('304A 2027 202A')),('gameplay-dispatch',cases('ZoneGameplayTransport.cs'))],
'World':[('admission',words('0C0F')),('world-lobby-dispatch',cases('WorldLobbyTransport.cs')),
         ('preferences-session-only',words('7037 7039 703B')),
         ('deferred-exact-body',words('107C 3854')),
         ('legacy-option-consumed',words('7010 7011 7012 7013 7014 7015 7016')),
         ('world-load/gameplay-dispatch',words('0C18 0804 0805 080D 7001 7006 700E 7004 700C 7C06 541D 581B'))]}
anchors={'Zone':(173183,173677,245,'ddffae6e3705f14369b6ad2f1caa7f0fc7b65016408a9c0d1522150216cc41f3'),
         'World':(27258,27622,167,'5e1640c30ab47d2842d46613956ac90652238d893b4df7c4a5a7e20a4fbd27e3')}
def phase(channel, code):
    if channel=='World':
        return 'first-world-entry' if code==0x0C0F else 'admitted-parser; handler preconditions not inferred'
    if code==0x1801:return 'first-zone-entry'
    if code==0x1803:return 'load-complete transition'
    if code in (0x0805,0x200B):return 'during-initial-load and admitted-parser'
    return 'admitted-parser; loading exclusions/handler preconditions not inferred'
writer=csv.writer(sys.stdout,lineterminator='\n')
writer.writerow(['channel','direction','opcode','native_label','native_reg_line','preferred_image_address','native_parser_phase','fiestalab_ingress_evidence'])
pat=r'pft_Store\s*\([^,]+,\s*(\w+),\s*(\w+),\s*\([^)]*\)\s*(0x\w+)\)'
for channel,path in [('Zone',zone),('World',world)]:
    first,last,expected,digest=anchors[channel]
    assert hashlib.sha256(path.read_bytes()).hexdigest()==digest, path
    body='\n'.join(path.read_text(errors='replace').splitlines()[first-1:last])
    rows={}
    for m in re.finditer(pat,body):
        dept,cmd,address=(int(n,0) for n in m.groups())
        assert dept<64 and cmd<1024
        code=dept<<10|cmd
        assert code not in rows
        rows[code]=(first+body.count('\n',0,m.start()),address)
    assert len(rows)==expected, (channel,len(rows))
    for code,(line,address) in sorted(rows.items()):
        status='; '.join(k for k,ops in known[channel] if code in ops)
        writer.writerow([channel,'client_to_server',f'0x{code:04X}',names.get(code,''),line,f'0x{address:X}',
                         phase(channel,code),status or 'not routed by reviewed ingress'])
