"""Independent synthetic crowd baseline; not a retail simulation."""
from collections import defaultdict
from itertools import combinations
from random import Random
import json

def overlaps(a,b,r):
    return (a[0]-b[0])**2+(a[1]-b[1])**2 < r*r

def brute(points,r):
    pairs=set(); checks=0
    for i,j in combinations(range(len(points)),2):
        checks+=1
        if overlaps(points[i],points[j],r): pairs.add((i,j))
    return pairs,checks

def spatial(points,r):
    buckets=defaultdict(list); pairs=set(); checks=0
    for i,p in enumerate(points):
        x,y=p[0]//r,p[1]//r
        for dx in (-1,0,1):
            for dy in (-1,0,1):
                for j in buckets[x+dx,y+dy]:
                    checks+=1
                    if overlaps(p,points[j],r): pairs.add((j,i))
        buckets[x,y].append(i)
    return pairs,checks

def advance(t,elapsed):
    return list(range(t+100,elapsed,100))+([elapsed] if elapsed>t else [])

def rotation(t,turn_speed):
    return t*180000//(10*turn_speed)

def run():
    assert advance(0,250)==[100,200,250]
    assert advance(100,250)==[200,250]
    assert advance(0,100)==[100]
    assert advance(100,100)==[]
    assert rotation(1,1000)==18
    assert rotation(1,2000)==9
    assert rotation(2,2000)==18
    assert rotation(0,1000)==0
    rows=[]
    for n in (10,30,100,300):
        for scenario in ('open','corridor','stacked'):
            rng=Random(12000+n)
            if scenario=='open': pts=[(rng.randrange(-100,101),rng.randrange(-100,101)) for _ in range(n)]
            elif scenario=='corridor': pts=[(rng.randrange(-100,101),rng.randrange(-5,6)) for _ in range(n)]
            else: pts=[(0,0)]*n
            a,ac=brute(pts,10); b,bc=spatial(pts,10)
            assert a==b
            rows.append(dict(mobs=n,scenario=scenario,all_pairs=ac,grid_checks=bc,close_pairs=len(a)))
    print(json.dumps({'assertions':20,'radius':10,'results':rows},indent=2))
if __name__=='__main__': run()
