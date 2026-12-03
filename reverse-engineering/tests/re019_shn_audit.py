"""Read-only aggregate audit of CN2012 SHN tables from a local authorized ZIP.
No executable or raw table exported. SHN layout and decoding based on the
Estrella SHNFile/SHNColumn/FileCrypto implementations in the project archive.
"""
from collections import Counter
from pathlib import Path
import hashlib, json, struct, sys, zipfile

def table(z, name):
    p='CN2012-main/Server/9Data/Shine/'+name+'.shn'
    b=z.read(p)
    assert struct.unpack_from('<I',b,32)[0]==len(b)
    d=bytearray(b[36:]); key=len(d)&255
    for i in range(len(d)-1,-1,-1):
        d[i]^=key; key=((i&15)+85)^((i*11)&255)^key^170
    header,n,w,c=struct.unpack_from('<4I',d)
    cols={}; offset=0
    for i in range(c):
        p=16+i*56; name=d[p:p+48].split(b'\0')[0].decode('ascii')
        t,l=struct.unpack_from('<II',d,p+48)
        assert name not in cols
        cols[name]=(offset,t,l);offset+=l
    p=16+c*56
    assert offset+2==w and p+n*w==len(d)
    rows=[]
    for i in range(n):
        assert struct.unpack_from('<H',d,p)[0]==w
        rows.append(d[p+2:p+w]);p+=w
    return cols,rows,dict(sha256=hashlib.sha256(b).hexdigest(),rows=n,width=w,columns=c)

def value(row,cols,name):
    o,t,l=cols[name];v=row[o:o+l]
    if t==9:return v.split(b'\0')[0].decode('ascii','replace')
    assert t in (1,2,3,11) and l in (1,2,4)
    return int.from_bytes(v,'little')

def audit(z):
    cols,rows,meta=table(z,'MobInfoServer')
    fields=['PceHPRcvDly','PceHPRcv','AtkHPRcvDly','AtkHPRcv']
    assert [cols[f] for f in fields]==[(72,2,2),(74,2,2),(76,2,2),(78,2,2)]
    stats={}
    for f in fields:
        c=Counter(value(r,cols,f) for r in rows)
        stats[f]=dict(nonzero=len(rows)-c[0],zero=c[0],unique=len(c),min=min(c),max=max(c),top=c.most_common(10))
    result=dict(MobInfoServer=meta,fields=stats,all_four_zero=sum(not any(value(r,cols,f) for f in fields) for r in rows))
    for name in ('AbState','SubAbState'):
        cols,rows,meta=table(z,name)
        keys=['ID','InxName','AbStataIndex','SubAbState'] if name=='AbState' else ['ID','InxName','Type','SubType','Strength','KeepTime']
        result[name]=dict(meta,selected=[{k:value(r,cols,k) for k in keys} for r in rows if value(r,cols,'InxName') in ('StaMobImmortal','SubStaDefault')])
    assert result['AbState']['selected'][0]['AbStataIndex']==346
    assert result['fields']['PceHPRcv']['nonzero']==1619
    assert result['fields']['AtkHPRcv']['nonzero']==73
    return result
if __name__=='__main__':
    with zipfile.ZipFile(Path(sys.argv[1])) as z: print(json.dumps(audit(z),indent=2))
