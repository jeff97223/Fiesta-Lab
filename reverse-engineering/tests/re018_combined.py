"""RE018: synthetic combined planner; requires unmodified re017_cache.py.
Budget counts expanded nodes, not CPU time. No retail execution."""
from collections import Counter, OrderedDict, defaultdict
from array import array
from random import Random
import hashlib, json, sys
from pathlib import Path
from re017_cache import N,TICKS,RANGE,CAP,graph,targets,field,astar

class Compact:
    def __init__(self,d):
        if any(not 0<=v<=32767 for v in d.values()):raise OverflowError('int16 distance')
        self.a=array('h',[-1])*(N*N);self.count=len(d)
        for (x,y),v in d.items():self.a[y*N+x]=v
    def get(self,p,default=None):
        x,y=p
        if not (0<=x<N and 0<=y<N):return default
        v=self.a[y*N+x];return default if v<0 else v

class Cache:
    def __init__(self):self.epoch=None;self.fields=OrderedDict();self.decisions=OrderedDict()
    def bind(self,epoch):
        if epoch!=self.epoch:self.fields.clear();self.decisions.clear();self.epoch=epoch
    def get(self,which,key):
        s=getattr(self,which)
        if key not in s:return None
        s.move_to_end(key);return s[key]
    def put(self,which,key,val):
        s=getattr(self,which);cap=16 if which=='fields' else 2048
        s[key]=val;s.move_to_end(key)
        if len(s)>cap:s.popitem(last=False)
        assert len(s)<=cap

def run(n,k,case,seed,budget):
    g=graph(case);rng=Random(seed);pts=rng.sample([(x,y) for x in range(1,14) for y in range(1,30)],n)
    scores=[{i%k:500} for i in range(n)];ids=[i%k for i in range(n)]
    c=Cache();c.bind((case,0,'unit'));trace=hashlib.sha256();m=Counter();ages=[0]*n
    ratio=1.;max_tick=max_age=peak_arrays=peak_decisions=0
    for t in range(TICKS):
        goals=targets(t,k)
        if t in (10,25):
            for i,s in enumerate(scores):
                who=(i+(1 if t==10 else 2))%k;s[who]=s.get(who,0)+(700 if t==10 else 900)
                new=max(s,key=s.get);m['switches']+=new!=ids[i];ids[i]=new
        groups=defaultdict(list)
        for i,j in enumerate(ids):groups[j].append(i)
        lower=[abs(p[0]-goals[j][0])+abs(p[1]-goals[j][1])+1 for p,j in zip(pts,ids)]
        est={}
        for j,ii in groups.items():
            seen=set();est[j]=0
            for i in ii:
                key=(pts[i],goals[j])
                if key in c.decisions or key in seen:continue
                seen.add(key);est[j]+=min(CAP,lower[i]*ratio)
        fields={};spent=built=0
        for j in sorted(groups):
            d=c.get('fields',goals[j])
            if d is not None:fields[j]=d;m['cache_hits']+=1
        for j in sorted((j for j in groups if j not in fields),key=lambda j:(-max(ages[i] for i in groups[j]),-est[j],(j-t)%k)):
            goal=goals[j];d=c.get('fields',goal)
            if d is not None:fields[j]=d;m['cache_hits']+=1;continue
            if est[j]<len(g) or built==2:continue
            reserve=CAP if any(h!=j and h not in fields and goals[h]!=goal for h in groups) else 0
            if budget is not None and spent+len(g)+reserve>budget:continue
            d=Compact(field(goal,g));c.put('fields',goal,d);fields[j]=d;spent+=d.count;built+=1;m['builds']+=1
        active={id(x):x for x in list(c.fields.values())+list(fields.values())}
        peak_arrays=max(peak_arrays,sum(sys.getsizeof(x.a) for x in active.values()))
        observed_lower=observed_cost=0
        for i in sorted(range(n),key=lambda i:(-ages[i],(i-t)%n)):
            p=pts[i];j=ids[i];goal=goals[j];key=(p,goal);m['requests']+=1
            if j in fields:
                d=fields[j];dist=d.get(p);status='found' if dist is not None else 'unreachable';v=p
                if dist is not None and dist>RANGE:v=next(q for q in g[p] if d.get(q)==dist-1)
                m['field_requests']+=1
            else:
                hit=c.get('decisions',key)
                if hit is not None:status,dist,v=hit;m['decision_hits']+=1
                else:
                    if budget is not None and budget-spent<CAP:m['deferred']+=1;ages[i]+=1;continue
                    status,dist,v,e=astar(p,goal,g);spent+=e;m['searches']+=1;observed_lower+=lower[i];observed_cost+=e
                    if status!='budget':c.put('decisions',key,(status,dist,v))
            ages[i]=0
            if status!='found':m[status]+=1;continue
            if dist<=RANGE:continue
            assert v in g[p];pts[i]=v;m['moves']+=1
        if observed_lower:ratio=max(1,min(20,.75*ratio+.25*observed_cost/observed_lower))
        assert budget is None or spent<=budget
        m['expanded']+=spent;max_tick=max(max_tick,spent);max_age=max(max_age,max(ages));peak_decisions=max(peak_decisions,len(c.decisions))
        truth=[field(p,g) for p in goals];contacts=sum(truth[j].get(p,99999)<=RANGE for p,j in zip(pts,ids));m['contact_ticks']+=contacts
        assert len(pts)==n and all(p in g for p in pts);trace.update(repr((pts,ids)).encode())
    assert m['switches']==2*n and m['requests']==n*TICKS
    assert m['requests']==m['field_requests']+m['decision_hits']+m['searches']+m['deferred']
    if case=='sealed':assert m['moves']==contacts==0
    return dict(n=n,players=k,case=case,seed=seed,frame_budget=budget,contacts_final=contacts,trace=trace.hexdigest(),max_tick=max_tick,max_consecutive_deferrals=max_age,peak_active_array_bytes=peak_arrays,peak_decisions=peak_decisions,**{key:m[key] for key in ('switches','requests','expanded','searches','builds','cache_hits','field_requests','decision_hits','deferred','unreachable','budget','moves','contact_ticks')})

def invalidation():
    c=Cache();c.bind(('map1',0,'unit'));g=graph('open');key=((14,0),(16,0));v=astar(*key,g);assert v[:2]==('found',2)
    c.put('decisions',key,v[:3]);c.put('fields',key[1],Compact(field(key[1],g)))
    c.bind(('map1',0,'unit'));assert c.get('decisions',key)==v[:3]
    c.bind(('map1',1,'unit'));assert not c.decisions and not c.fields
    g=graph('sealed');assert astar(*key,g)[0]=='unreachable';assert Compact(field(key[1],g)).get(key[0]) is None
    c.put('decisions',key,('unreachable',None,None));c.bind(('map2',1,'unit'));assert not c.decisions
    c.put('fields',key[1],Compact(field(key[1],g)));c.bind(('map2',1,'changed-cost'));assert not c.fields
    for i in range(2049):c.put('decisions',i,i)
    assert list(c.decisions)==list(range(1,2049))
    try:Compact({(0,0):32768});raise AssertionError('overflow accepted')
    except OverflowError:pass
    return 'passed: geometry revision, map identity, policy, LRU, int16 overflow and disconnected graph'

def main():
    base=json.loads(Path(sys.argv[1]).read_text())['results'];rows=[]
    for r in base:
        v=run(r['n'],r['players'],r['case'],r['seed'],r['frame_budget'])
        if r['frame_budget'] is None:assert v['trace']==r['trace'],(r,v)
        rows.append(v)
    print(json.dumps(dict(scenarios=len(rows),invalidation=invalidation(),results=rows),indent=2))
if __name__=='__main__':main()
