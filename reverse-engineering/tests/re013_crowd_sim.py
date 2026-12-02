"""Independent synthetic crowd simulation; neither policy is retail Fiesta code."""
from collections import Counter, deque
from random import Random
import json
N=41; STEPS=100; RANGE=3
DIR=((1,0),(0,1),(-1,0),(0,-1))
def neighbors(p):
    return [(p[0]+x,p[1]+y) for x,y in DIR]
def inside(p):return 0<=p[0]<N and 0<=p[1]<N
def world(case):
    if case=='open': return set()
    return {(20,y) for y in range(N) if case=='sealed' or y not in (19,20,21)}
def dist_field(target,wall):
    d={target:0}; q=deque([target])
    while q:
        p=q.popleft()
        for v in neighbors(p):
            if inside(v) and v not in wall and v not in d:
                d[v]=d[p]+1;q.append(v)
    return d

def player(t):return (30, 12 if t<50 else 28)
def run(n,case,exclusive):
    wall=world(case); rng=Random(13000+n)
    pts=rng.sample([(x,y) for x in range(1,19) for y in range(1,40)],n)
    occ=Counter(pts); moves=waits=unreachable=contact=peak=0; fields=0; prev=None
    for t in range(STEPS):
        target=player(t)
        if target!=prev:d=dist_field(target,wall); fields+=1;prev=target
        # Rotating visitation order, same for both policies.
        for j in range(n):
            i=(t+j)%n; p=pts[i]; old=d.get(p)
            if old is None:unreachable+=1;continue
            if old<=RANGE:continue
            opts=[v for v in neighbors(p) if v in d and d[v]<old]
            if exclusive:opts=[v for v in opts if not occ[v]]
            if not opts:waits+=1;continue
            v=min(opts,key=lambda x:(d[x],x));assert v not in wall and inside(v)
            assert abs(v[0]-p[0])+abs(v[1]-p[1])==1
            occ[p]-=1
            if not occ[p]:del occ[p]
            pts[i]=v;occ[v]+=1;moves+=1
        assert sum(occ.values())==n and occ==Counter(pts)
        assert all(inside(p) and p not in wall for p in pts)
        if exclusive:assert max(occ.values())==1
        peak=max(peak,sum(v*(v-1)//2 for v in occ.values()))
        contact+=sum(d.get(p,99999)<=RANGE for p in pts)
    return dict(n=n,case=case,policy='exclusive' if exclusive else 'permissive',contacts_final=sum(d.get(p,99999)<=RANGE for p in pts),contact_ticks=contact,peak_same_cell_pairs=peak,final_max_stack=max(occ.values()),moves=moves,waits=waits,unreachable_ticks=unreachable,fields=fields)
def main():
    rows=[]
    for n in (10,30,100,300):
        for case in ('open','gate','sealed'):
            for exclusive in (False,True):
                r=run(n,case,exclusive);assert r==run(n,case,exclusive)
                if case=='sealed':assert r['moves']==0 and r['contacts_final']==0 and r['unreachable_ticks']==n*STEPS
                if exclusive:assert r['peak_same_cell_pairs']==0
                rows.append(r)
    print(json.dumps({'grid':N,'ticks':STEPS,'range_graph_cells':RANGE,'scenarios':len(rows),'results':rows},indent=2))
if __name__=='__main__':main()
