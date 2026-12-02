"""RE014: synthetic crowd policies, not retail or production simulation.
Run next to the unmodified RE013 script (or pass its folder as argv[1])."""
from collections import Counter
from random import Random
import json, sys
from pathlib import Path
if len(sys.argv)>1: sys.path.insert(0,sys.argv[1])
from re013_crowd_sim import N, STEPS, RANGE, neighbors, inside, world, dist_field, player, run as baseline

def soft(n,case,weight=2,cap=4):
    wall=world(case); rng=Random(13000+n)
    pts=rng.sample([(x,y) for x in range(1,19) for y in range(1,40)],n)
    occ=Counter(pts); moves=waits=unreachable=contact=peak=fields=checks=sideways=backward=0; prev=None
    for t in range(STEPS):
        target=player(t)
        if target!=prev: d=dist_field(target,wall); fields+=1; prev=target
        for j in range(n):
            i=(t+j)%n; p=pts[i]; old=d.get(p)
            if old is None: unreachable+=1; continue
            # Penalty is bounded: a crowded cell is costly, not forbidden.
            # Keep current cell on ties to avoid gratuitous moves.
            def cost(v):
                k=occ[v]-(v==p)
                return max(0,d[v]-RANGE)*3+weight*min(k,cap)
            score=cost(p); v=p
            ns=neighbors(p); offset=(i+t)%4; ns=ns[offset:]+ns[:offset]
            for q in ns:
                checks+=1
                if q not in d or q==target: continue
                if old<=RANGE and d[q]>RANGE: continue
                z=cost(q)
                if z<score: score=z; v=q
            if v==p:
                waits+=old>RANGE; continue
            assert inside(v) and v not in wall and abs(v[0]-p[0])+abs(v[1]-p[1])==1
            sideways+=d[v]==old; backward+=d[v]>old
            occ[p]-=1
            if not occ[p]: del occ[p]
            pts[i]=v;occ[v]+=1;moves+=1
        assert sum(occ.values())==n and occ==Counter(pts)
        assert all(inside(p) and p not in wall for p in pts)
        peak=max(peak,sum(v*(v-1)//2 for v in occ.values()))
        contact+=sum(d.get(p,99999)<=RANGE for p in pts)
    return dict(n=n,case=case,policy='soft',weight=weight,cap=cap,contacts_final=sum(d.get(p,99999)<=RANGE for p in pts),contact_ticks=contact,peak_same_cell_pairs=peak,final_max_stack=max(occ.values()),moves=moves,waits=waits,unreachable_ticks=unreachable,fields=fields,neighbor_checks=checks,sideways_moves=sideways,backward_moves=backward)

def progress_first(n,case):
    """Progress first outside range; balance local loads after arrival."""
    wall=world(case); rng=Random(13000+n)
    pts=rng.sample([(x,y) for x in range(1,19) for y in range(1,40)],n)
    occ=Counter(pts); moves=waits=unreachable=contact=peak=fields=checks=0; prev=None
    for t in range(STEPS):
        target=player(t)
        if target!=prev: d=dist_field(target,wall); fields+=1; prev=target
        for j in range(n):
            i=(t+j)%n; p=pts[i]; old=d.get(p)
            if old is None: unreachable+=1; continue
            ns=neighbors(p); offset=(i+t)%4; ns=ns[offset:]+ns[:offset]
            checks+=len(ns)
            if old>RANGE:
                opts=[q for q in ns if q in d and d[q]<old and q!=target]
            else:
                # A transfer must reduce the difference in occupancy, avoiding equal-load oscillations.
                opts=[q for q in ns if q in d and d[q]<=RANGE and q!=target and occ[q]+1<occ[p]]
            if not opts:
                waits+=old>RANGE; continue
            v=min(opts,key=lambda q:occ[q]); assert inside(v) and v not in wall
            assert abs(v[0]-p[0])+abs(v[1]-p[1])==1
            occ[p]-=1
            if not occ[p]:del occ[p]
            pts[i]=v;occ[v]+=1;moves+=1
        assert sum(occ.values())==n and occ==Counter(pts)
        assert all(inside(p) and p not in wall for p in pts)
        peak=max(peak,sum(v*(v-1)//2 for v in occ.values()))
        contact+=sum(d.get(p,99999)<=RANGE for p in pts)
    return dict(n=n,case=case,policy='progress_first',contacts_final=sum(d.get(p,99999)<=RANGE for p in pts),contact_ticks=contact,peak_same_cell_pairs=peak,final_max_stack=max(occ.values()),moves=moves,waits=waits,unreachable_ticks=unreachable,fields=fields,neighbor_checks=checks)

def main():
    rows=[]; tuning=[]
    for n in (10,30,100,300):
        for case in ('open','gate','sealed'):
            for ex in (False,True):
                r=baseline(n,case,ex);assert r==baseline(n,case,ex);rows.append(r)
            r=soft(n,case);assert r==soft(n,case)
            if case=='sealed':assert r['moves']==r['contacts_final']==0 and r['unreachable_ticks']==n*STEPS
            assert r['neighbor_checks']<=4*n*STEPS
            rows.append(r)
            r=progress_first(n,case);assert r==progress_first(n,case)
            if case=='sealed':assert r['moves']==r['contacts_final']==0 and r['unreachable_ticks']==n*STEPS
            assert r['neighbor_checks']<=4*n*STEPS
            rows.append(r)
    for w in (1,2,4):
        for cap in (4,16,300):
            for case in ('open','gate'):
                r=soft(300,case,w,cap);assert r==soft(300,case,w,cap);tuning.append(r)
    print(json.dumps(dict(grid=N,ticks=STEPS,scenarios=len(rows),sensitivity_cases=len(tuning),results=rows,sensitivity=tuning),indent=2))
if __name__=='__main__':main()
