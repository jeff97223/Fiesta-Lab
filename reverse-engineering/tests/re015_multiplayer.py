"""RE015: synthetic multiplayer navigation; not retail or production code."""
from collections import Counter, OrderedDict, deque
from heapq import heappush, heappop
from random import Random
import json, hashlib
N=31; TICKS=40; RANGE=3; CACHE=16; CAP=512
DIR=((1,0),(0,1),(-1,0),(0,-1))
def graph(case):
    walls=set() if case=='open' else {(15,y) for y in range(N) if case=='sealed' or y not in (14,15,16)}
    g={(x,y):[] for x in range(N) for y in range(N) if (x,y) not in walls}
    for x,y in g:g[x,y]=[(x+dx,y+dy) for dx,dy in DIR if (x+dx,y+dy) in g]
    return g

def targets(t,k):
    return [(23+2*(i%2),2+4*i+min((t+i)%8,8-(t+i)%8)) for i in range(k)]
def field(goal,g):
    d={goal:0}; q=deque([goal])
    while q:
        p=q.popleft()
        for v in g[p]:
            if v not in d:d[v]=d[p]+1;q.append(v)
    return d

def astar(start,goal,g):
    def h(p):return abs(p[0]-goal[0])+abs(p[1]-goal[1])
    queue=[(h(start),-1,h(start),0,start)];best={start:(0,-1)};expanded=0
    while queue:
        _,first,_,cost,p=heappop(queue)
        if best[p]!=(cost,first):continue
        if expanded==CAP:return 'budget',None,None,expanded
        expanded+=1
        if p==goal:return 'found',cost,(g[start][first] if cost else start),expanded
        for i,v in enumerate(g[p]):
            f=i if cost==0 else first;key=(cost+1,f)
            if v in best and best[v]<=key:continue
            best[v]=key;hv=h(v);heappush(queue,(cost+1+hv,f,hv,cost+1,v))
    return 'unreachable',None,None,expanded

def run(n,k,case,seed,policy):
    g=graph(case);rng=Random(seed);pts=rng.sample([(x,y) for x in range(1,14) for y in range(1,30)],n)
    scores=[{i%k:500} for i in range(n)];ids=[i%k for i in range(n)]
    cache=OrderedDict();trace=hashlib.sha256();m=Counter();contacts=0
    for t in range(TICKS):
        goals=targets(t,k);assert all(p in g for p in goals)
        # Synthetic damage events, not a full aggro lifecycle.
        if t in (10,25):
            for i,s in enumerate(scores):
                who=(i+(1 if t==10 else 2))%k;dmg=700 if t==10 else 900
                s[who]=s.get(who,0)+dmg*1000//1000
                new=max(s,key=s.get);m['switches']+=new!=ids[i];ids[i]=new
        fields={};built=0
        if policy!='astar':
            demand=set(ids)
            for off in range(k):
                j=(t+off)%k
                if j not in demand:continue
                goal=goals[j]
                if goal in cache:
                    cache.move_to_end(goal);fields[j]=cache[goal];m['cache_hits']+=1
                elif policy=='shared' or built<2:
                    d=field(goal,g);cache[goal]=d;fields[j]=d;built+=1
                    m['builds']+=1;m['expanded']+=len(d)
                    if len(cache)>CACHE:cache.popitem(last=False)
            assert len(cache)<=CACHE
            if policy=='bounded':assert built<=2
        for i,p in enumerate(pts):
            j=ids[i];goal=goals[j];m['requests']+=1
            if policy=='astar':
                status,dist,v,e=astar(p,goal,g);m['expanded']+=e;m['searches']+=1
            elif j not in fields:
                m['deferred']+=1;continue
            else:
                d=fields[j];dist=d.get(p);status='found' if dist is not None else 'unreachable';v=p
                if dist is not None and dist>RANGE:v=next(q for q in g[p] if d.get(q)==dist-1)
            if status!='found':m[status]+=1;continue
            if dist<=RANGE:continue
            assert v in g[p];pts[i]=v;m['moves']+=1
        # Ground truth for metrics only, excluded from planner counters.
        truth=[field(p,g) for p in goals]
        contacts=sum(truth[j].get(p,99999)<=RANGE for p,j in zip(pts,ids))
        m['contact_ticks']+=contacts
        assert len(pts)==n and all(p in g for p in pts)
        trace.update(repr((pts,ids)).encode())
    assert m['switches']==2*n and m['requests']==n*TICKS
    if case=='sealed':assert m['moves']==contacts==0
    return dict(n=n,players=k,case=case,seed=seed,policy=policy,contacts_final=contacts,trace=trace.hexdigest(),**{key:m[key] for key in ('switches','requests','expanded','searches','builds','cache_hits','deferred','unreachable','budget','moves','contact_ticks')})

def main():
    rows=[]
    for seed in (15001,15002,15003):
        for n in (30,300):
            for k in (2,6):
                for case in ('open','gate'):
                    a=run(n,k,case,seed,'astar');s=run(n,k,case,seed,'shared');b=run(n,k,case,seed,'bounded')
                    assert a['budget']==0 and a['trace']==s['trace'],(n,k,case,seed)
                    assert b['builds']<=2*TICKS
                    rows.extend((a,s,b))
    for policy in ('astar','shared','bounded'):rows.append(run(30,6,'sealed',15001,policy))
    for policy in ('astar','shared','bounded'):
        r=next(r for r in rows if (r['n'],r['players'],r['case'],r['seed'],r['policy'])==(300,6,'gate',15001,policy))
        assert r==run(300,6,'gate',15001,policy)
    print(json.dumps(dict(grid=N,ticks=TICKS,cache_capacity=CACHE,field_build_cap=2,astar_cap=CAP,results=rows),indent=2))
if __name__=='__main__':main()
