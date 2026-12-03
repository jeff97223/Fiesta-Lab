"""RE017: independent decision cache experiment on RE015/016 synthetic maps."""
from collections import Counter, OrderedDict, deque
from heapq import heappush, heappop
from array import array
from random import Random
import hashlib, json, sys
from pathlib import Path
N=31; TICKS=40; RANGE=3; CAP=512
DIR=((1,0),(0,1),(-1,0),(0,-1))
def graph(case):
    walls=set() if case=='open' else {(15,y) for y in range(N) if case=='sealed' or y not in (14,15,16)}
    g={(x,y):[] for x in range(N) for y in range(N) if (x,y) not in walls}
    for x,y in g:g[x,y]=[(x+dx,y+dy) for dx,dy in DIR if (x+dx,y+dy) in g]
    return g
def targets(t,k):return [(23+2*(i%2),2+4*i+min((t+i)%8,8-(t+i)%8)) for i in range(k)]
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

def run(n,k,case,seed,capacity):
    g=graph(case);rng=Random(seed);pts=rng.sample([(x,y) for x in range(1,14) for y in range(1,30)],n)
    scores=[{i%k:500} for i in range(n)];ids=[i%k for i in range(n)]
    cache=OrderedDict();trace=hashlib.sha256();m=Counter();peak=0;contacts=0
    for t in range(TICKS):
        goals=targets(t,k)
        if t in (10,25):
            for i,s in enumerate(scores):
                who=(i+(1 if t==10 else 2))%k;dmg=700 if t==10 else 900
                s[who]=s.get(who,0)+dmg
                new=max(s,key=s.get);m['switches']+=new!=ids[i];ids[i]=new
        for i,p in enumerate(pts):
            goal=goals[ids[i]];key=(p,goal);m['requests']+=1
            if key in cache:
                status,dist,v=cache[key];cache.move_to_end(key);m['hits']+=1
            else:
                status,dist,v,e=astar(p,goal,g);m['expanded']+=e;m['searches']+=1
                if capacity and status!='budget':
                    cache[key]=(status,dist,v)
                    if len(cache)>capacity:cache.popitem(last=False);m['evictions']+=1
            assert len(cache)<=capacity
            peak=max(peak,len(cache))
            if status!='found':m[status]+=1;continue
            if dist<=RANGE:continue
            assert v in g[p];pts[i]=v;m['moves']+=1
        truth=[field(p,g) for p in goals]
        contacts=sum(truth[j].get(p,99999)<=RANGE for p,j in zip(pts,ids))
        m['contact_ticks']+=contacts
        assert all(p in g for p in pts) and len(pts)==n
        trace.update(repr((pts,ids)).encode())
    assert m['switches']==2*n and m['requests']==n*TICKS and m['requests']==m['hits']+m['searches']
    if case=='sealed':assert m['moves']==contacts==0
    return dict(n=n,players=k,case=case,seed=seed,capacity=capacity,trace=trace.hexdigest(),contacts_final=contacts,peak_entries=peak,**{key:m[key] for key in ('expanded','requests','hits','searches','evictions','switches','unreachable','budget','moves','contact_ticks')})

def compact_check():
    rows=[]
    for case in ('open','gate','sealed'):
        g=graph(case)
        for goal in targets(0,6):
            d=field(goal,g);a=array('h',[-1])*(N*N)
            for (x,y),dist in d.items():a[y*N+x]=dist
            assert all(a[y*N+x]==d.get((x,y),-1) for x in range(N) for y in range(N))
            rows.append(dict(case=case,goal=goal,reachable=len(d),dict_shallow_bytes=sys.getsizeof(d),array_bytes=sys.getsizeof(a),array_payload_bytes=len(a)*a.itemsize))
    return rows

def main():
    base=json.loads(Path(sys.argv[1]).read_text())['results'];rows=[]
    for ref in base:
        if ref['frame_budget'] is not None:continue
        for capacity in (0,512,2048):
            r=run(ref['n'],ref['players'],ref['case'],ref['seed'],capacity)
            assert r['trace']==ref['trace'] and r['contact_ticks']==ref['contact_ticks'],(ref,r)
            rows.append(r)
    print(json.dumps(dict(scenarios=len(rows),results=rows,compact_fields=compact_check()),indent=2))
if __name__=='__main__':main()
