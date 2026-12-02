"""RE016: independent synthetic hybrid planner. Requires RE015 on PYTHONPATH."""
from collections import Counter, OrderedDict, defaultdict
from random import Random
import hashlib, json, argparse
from pathlib import Path
from re015_multiplayer import N,TICKS,RANGE,CACHE,CAP,graph,targets,field,astar

def run(n,k,case,seed,budget):
    g=graph(case);rng=Random(seed);pts=rng.sample([(x,y) for x in range(1,14) for y in range(1,30)],n)
    scores=[{i%k:500} for i in range(n)];ids=[i%k for i in range(n)]
    cache=OrderedDict();trace=hashlib.sha256();m=Counter();ages=[0]*n
    contacts=0; ratio=1.0; max_tick=0; peak_cache=0; max_age=0
    for t in range(TICKS):
        goals=targets(t,k);assert all(p in g for p in goals)
        if t in (10,25):
            for i,s in enumerate(scores):
                who=(i+(1 if t==10 else 2))%k;dmg=700 if t==10 else 900
                s[who]=s.get(who,0)+dmg
                new=max(s,key=s.get);m['switches']+=new!=ids[i];ids[i]=new
        groups=defaultdict(list)
        for i,j in enumerate(ids):groups[j].append(i)
        lower=[abs(p[0]-goals[j][0])+abs(p[1]-goals[j][1])+1 for p,j in zip(pts,ids)]
        estimates={j:sum(min(CAP,lower[i]*ratio) for i in ii) for j,ii in groups.items()}
        fields={}; spent=0; built=0
        for j in sorted(groups):
            goal=goals[j]
            if goal in cache:
                cache.move_to_end(goal);fields[j]=cache[goal];m['cache_hits']+=1
        candidates=sorted((j for j in groups if j not in fields),key=lambda j:(-max(ages[i] for i in groups[j]),-estimates[j],(j-t)%k))
        for j in candidates:
            goal=goals[j]
            if goal in cache:
                cache.move_to_end(goal);fields[j]=cache[goal];m['cache_hits']+=1;continue
            if estimates[j]<len(g) or built==2:continue
            reserve=CAP if any(h!=j and h not in fields and goals[h]!=goal for h in groups) else 0
            if budget is not None and spent+len(g)+reserve>budget:continue
            d=field(goal,g);cache[goal]=d;fields[j]=d;spent+=len(d);built+=1;m['builds']+=1
            if len(cache)>CACHE:cache.popitem(last=False)
        assert len(cache)<=CACHE and built<=2
        peak_cache=max(peak_cache,sum(len(x) for x in cache.values()))
        order=sorted(range(n),key=lambda i:(-ages[i],(i-t)%n))
        observed_lower=observed_cost=0
        for i in order:
            p=pts[i];j=ids[i];goal=goals[j];m['requests']+=1
            if j in fields:
                d=fields[j];dist=d.get(p);status='found' if dist is not None else 'unreachable';v=p
                if dist is not None and dist>RANGE:v=next(q for q in g[p] if d.get(q)==dist-1)
                m['field_requests']+=1
            else:
                if budget is not None and budget-spent<CAP:
                    m['deferred']+=1;ages[i]+=1;continue
                status,dist,v,e=astar(p,goal,g);spent+=e;m['searches']+=1
                observed_lower+=lower[i];observed_cost+=e
            ages[i]=0
            if status!='found':m[status]+=1;continue
            if dist<=RANGE:continue
            assert v in g[p];pts[i]=v;m['moves']+=1
        if observed_lower:ratio=max(1,min(20,0.75*ratio+0.25*observed_cost/observed_lower))
        assert budget is None or spent<=budget
        m['expanded']+=spent;max_tick=max(max_tick,spent);max_age=max(max_age,max(ages))
        truth=[field(p,g) for p in goals] # metrics only, excluded from planner counter
        contacts=sum(truth[j].get(p,99999)<=RANGE for p,j in zip(pts,ids))
        m['contact_ticks']+=contacts
        assert len(pts)==n and all(p in g for p in pts)
        trace.update(repr((pts,ids)).encode())
    assert m['switches']==2*n and m['requests']==n*TICKS
    if case=='sealed':assert m['moves']==contacts==0
    return dict(n=n,players=k,case=case,seed=seed,frame_budget=budget,contacts_final=contacts,trace=trace.hexdigest(),max_tick=max_tick,max_consecutive_deferrals=max_age,peak_cached_cells=peak_cache,**{key:m[key] for key in ('switches','requests','expanded','searches','builds','cache_hits','field_requests','deferred','unreachable','budget','moves','contact_ticks')})

def main():
    ap=argparse.ArgumentParser();ap.add_argument('--baseline',required=True);args=ap.parse_args()
    base=json.loads(Path(args.baseline).read_text())['results'];rows=[]
    for r in base:
        if r['policy']!='astar':continue
        for budget in (None,4096,2048):
            v=run(r['n'],r['players'],r['case'],r['seed'],budget)
            if budget is None:assert v['trace']==r['trace'],(r,v)
            rows.append(v)
    sample=next(v for v in rows if (v['n'],v['players'],v['case'],v['seed'],v['frame_budget'])==(300,6,'gate',15001,2048))
    assert sample==run(300,6,'gate',15001,2048)
    print(json.dumps(dict(scenarios=len(rows),cache_capacity=CACHE,max_new_fields_per_tick=2,results=rows),indent=2))
if __name__=='__main__':main()
