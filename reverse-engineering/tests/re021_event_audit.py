"""Read-only lexical inventory and symbol/registration checks, no Lua execution."""
import collections, hashlib, json, re, struct, subprocess, sys, zipfile
from pathlib import Path
# Lua short strings, long bracket strings/comments, line comments. Not a full parser.
TOKEN=re.compile(r'--\[(=*)\[.*?\]\1\]|--[^\n]*|\[(=*)\[.*?\]\2\]|"(?:\\.|[^"\\])*"|\'(?:\\.|[^\'\\])*\'',re.S)
def blank(m):return ''.join('\n' if c=='\n' else ' ' for c in m.group())
def scripts(path):
    groups={}; calls=collections.Counter(); files=[]
    with zipfile.ZipFile(path) as z:
        for name in sorted(z.namelist()):
            if not name.lower().endswith('.lua'):continue
            rel=name.split('/Shine/',1)[-1]; p=rel.split('/')
            group='/'.join(p[1:3]) if p[0]=='LuaScript' and p[1] in ('ID','KQ') else ('AIScript' if p[:2]==['LuaScript','AIScript'] else ('common' if p[-1]=='common.lua' else 'QuestEvent'))
            s=z.read(name).decode('latin1'); clean=TOKEN.sub(blank,s)
            c=collections.Counter(re.findall(r'\b(c[A-Z]\w*)\s*(?=\()',clean))
            # Include Lua shorthand cFunc "string" and cFunc {table} separately only if recognizable.
            calls.update(c); g=groups.setdefault(group,{'files':0,'calls':collections.Counter()});g['files']+=1;g['calls'].update(c)
            files.append({'path':rel,'sha256':hashlib.sha256(z.read(name)).hexdigest(),'calls':dict(c)})
    return groups,calls,files

def registrations(exe,symbols):
    b=Path(exe).read_bytes(); pe=struct.unpack_from('<I',b,60)[0]; n=struct.unpack_from('<H',b,pe+6)[0]; opt=struct.unpack_from('<H',b,pe+20)[0]; base=struct.unpack_from('<I',b,pe+24+28)[0]; sections=[]
    for i in range(n):
        p=pe+24+opt+40*i; vs,va,rs,raw=struct.unpack_from('<4I',b,p+8); sections.append((base+va,rs,raw))
    def cstring(va):
        for start,size,raw in sections:
            if start<=va<start+size:
                p=raw+va-start;return b[p:b.index(0,p,min(p+128,raw+size))].decode('ascii')
        raise ValueError('not mapped')
    sym={}; funcs={}
    for l in Path(symbols).read_text().splitlines():
        a,s=l.split(' ',1); a=int(a,16); sym[s]=a
        m=re.fullmatch(r'\?(c[A-Z]\w*)@@YAHPAUlua_State@@@Z',s)
        if m:funcs[m.group(1)]=a
    start=sym['?ls_FuncSet@LuaScriptScenario@@UAE_NXZ']; end=min(a for a in sym.values() if a>start)
    closure=sym['_lua_pushcclosure']; glob=sym['_lua_setglobal']
    d=subprocess.check_output(['objdump','-d','-Mintel',f'--start-address={start}',f'--stop-address={end}',exe],text=True)
    ins=[]
    for l in d.splitlines():
        m=re.match(r'\s*([0-9a-f]+):\s+(?:[0-9a-f]{2}\s+)+\s*(.*)',l)
        if m:ins.append((int(m[1],16),m[2].strip()))
    result={}
    for i,(addr,op) in enumerate(ins):
        if op!=f'call   0x{closure:x}':continue
        pp=[(a,int(m[1],16)) for a,x in ins[max(0,i-5):i] if (m:=re.fullmatch(r'push\s+0x([0-9a-f]+)',x))];
        if not pp:continue
        faddr=pp[-1][1]
        for j in range(i+1,min(i+9,len(ins))):
            if ins[j][1]==f'call   0x{glob:x}':
                for a,x in ins[i+1:j]:
                    m=re.fullmatch(r'push\s+0x([0-9a-f]+)',x)
                    if m:
                        try:name=cstring(int(m[1],16))
                        except (ValueError,UnicodeDecodeError):continue
                        result[name]={'address':hex(faddr),'register_at':hex(addr),'symbol_match':funcs.get(name)==faddr}
                break
    return {'registration_function':hex(start),'registered':result,'symbol_names':sorted(funcs)}

def main():
    archive,cn,cs,na,ns=sys.argv[1:];groups,calls,files=scripts(archive); versions={'CN2012':registrations(cn,cs),'NA2016':registrations(na,ns)}
    for v in versions.values():
        v['script_calls_registered']=sorted(set(calls)&set(v['registered']));v['script_calls_unmatched']=sorted(set(calls)-set(v['registered']));v['script_calls_symbol_only']=sorted((set(calls)&set(v['symbol_names']))-set(v['registered']))
    assert len(files)==51 and sum(g['files'] for g in groups.values())==51
    assert all(v['registered']['cMobRegen_XY']['symbol_match'] and v['registered']['cSetAbstate']['symbol_match'] for v in versions.values())
    print(json.dumps({'files':files,'groups':groups,'calls':calls,'versions':versions},sort_keys=True,indent=2))
if __name__=='__main__':main()
