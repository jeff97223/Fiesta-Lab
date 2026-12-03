"""Independent event lifecycle model, no original scripts or game engine execution."""
from dataclasses import dataclass, field
import json, sys
from pathlib import Path

@dataclass
class Instance:
    identity: int
    deadline: int
    participants: set = field(default_factory=set)
    wave: int = 0
    alive: set = field(default_factory=set)
    phase: str = 'registration'
    now: int = 0
    awarded: set = field(default_factory=set)
    def join(self, player):
        if self.phase != 'registration' or player <= 0 or player in self.participants:return False
        self.participants.add(player);return True
    def start(self):
        if self.phase != 'registration' or not self.participants:return False
        self.phase='combat';self.spawn();return True
    def spawn(self):
        self.wave += 1
        self.alive={(self.identity,self.wave,i) for i in range(1,4)}
    def tick(self, now):
        if now < self.now:raise ValueError('clock moved backwards')
        self.now=now
        if self.phase in ('registration','combat') and now>=self.deadline:
            self.phase='failed';self.alive.clear()
    def defeat(self, handle):
        if self.phase!='combat' or handle not in self.alive:return False
        self.alive.remove(handle)
        if not self.alive:
            if self.wave==2:self.phase='success'
            else:self.spawn()
        return True
    def claim(self, player):
        if self.phase!='success' or player not in self.participants or player in self.awarded:return False
        self.awarded.add(player);return True


def main(path):
    j=json.loads(Path(path).read_text());v=j['versions'];calls=set(j['calls']);cn=set(v['CN2012']['registered']);na=set(v['NA2016']['registered'])
    matrix={name:dict(CN2012=name in cn,NA2016=name in na) for name in sorted(calls)}
    assert len(matrix)==107 and len(calls-cn)==31 and len(calls-na)==2 and len((calls-cn)&na)==29
    results=[]
    def check(label,cond):
        assert cond,label;results.append(label)
    a,b=Instance(1,100),Instance(2,100)
    check('cannot start empty',not a.start());check('join',a.join(5));check('reject duplicate',not a.join(5));check('separate participant',b.join(6));check('start',a.start() and b.start());check('late entry denied',not a.join(7));check('foreign handle denied',not a.defeat((2,1,1)));check('reward before success denied',not a.claim(5));check('first kill',a.defeat((1,1,1)));check('duplicate kill denied',not a.defeat((1,1,1)));check('other instance unaffected',len(b.alive)==3);check('wave advancement',a.defeat((1,1,2)) and a.defeat((1,1,3)) and a.wave==2 and len(a.alive)==3);check('stale wave handle denied',not a.defeat((1,1,2)));check('before deadline',a.tick(99) is None and a.phase=='combat');check('success after final wave',all(a.defeat(h) for h in sorted(a.alive)) and a.phase=='success');check('nonparticipant denied',not a.claim(6));check('first reward',a.claim(5));check('duplicate reward denied',not a.claim(5));check('timeout at deadline',b.tick(100) is None and b.phase=='failed' and not b.alive);check('failed reward denied',not b.claim(6));check('terminal success preserved',a.tick(100) is None and a.phase=='success');check('terminal failure preserved',b.tick(101) is None and b.phase=='failed');check('failed instance cannot restart',not b.start());
    try:b.tick(100)
    except ValueError:check('backward clock denied',True)
    else:raise AssertionError('backward clock accepted')
    print(json.dumps(dict(assertions=len(results),checks=results,api_matrix=matrix),indent=2,sort_keys=True))
if __name__=='__main__':main(sys.argv[1])
