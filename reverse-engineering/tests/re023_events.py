"""Independent event transaction model. No original server or Lua execution."""
import sqlite3, tempfile, json
from pathlib import Path
from concurrent.futures import ThreadPoolExecutor

class Store:
    def __init__(self,path):
        self.db=sqlite3.connect(path,timeout=10,isolation_level=None)
        self.db.executescript('''
        CREATE TABLE IF NOT EXISTS event(id INTEGER PRIMARY KEY,gen INTEGER,deadline INTEGER,now INTEGER,phase TEXT,wave INTEGER);
        CREATE TABLE IF NOT EXISTS participant(id INTEGER,gen INTEGER,player INTEGER,PRIMARY KEY(id,gen,player));
        CREATE TABLE IF NOT EXISTS kill(id INTEGER,gen INTEGER,wave INTEGER,mob INTEGER,PRIMARY KEY(id,gen,wave,mob));
        CREATE TABLE IF NOT EXISTS reward(id INTEGER,gen INTEGER,player INTEGER,PRIMARY KEY(id,gen,player));
        CREATE TABLE IF NOT EXISTS balance(player INTEGER PRIMARY KEY,amount INTEGER);
        ''')
    def close(self):self.db.close()
    def tx(self,f):
        self.db.execute('BEGIN IMMEDIATE')
        try:
            r=f();self.db.commit();return r
        except BaseException:self.db.rollback();raise
    def create(self,i,now,deadline):
        if i<=0 or now<0 or deadline<=now:raise ValueError('invalid event')
        def op():
            r=self.db.execute('SELECT gen,phase,now FROM event WHERE id=?',(i,)).fetchone()
            if r and (r[1] not in ('success','failed') or now<r[2]):return None
            gen=r[0]+1 if r else 1
            self.db.execute('INSERT OR REPLACE INTO event VALUES(?,?,?,?,?,?)',(i,gen,deadline,now,'registration',0));return gen
        return self.tx(op)
    def command(self,i,g,t,action,player=0,handle=None,fail=False):
        if action not in ('join','start','kill','claim','tick'):raise ValueError('unknown action')
        def op():
            r=self.db.execute('SELECT deadline,now,phase,wave FROM event WHERE id=? AND gen=?',(i,g)).fetchone()
            if r is None:return False
            deadline,now,phase,wave=r
            if t<now:return False
            if phase in ('registration','combat') and t>=deadline:phase='failed'
            self.db.execute('UPDATE event SET now=?,phase=? WHERE id=?',(t,phase,i))
            if action=='tick':return True
            if action=='join' and phase=='registration' and player>0:
                return self.db.execute('INSERT OR IGNORE INTO participant VALUES(?,?,?)',(i,g,player)).rowcount==1
            if action=='start' and phase=='registration' and self.db.execute('SELECT 1 FROM participant WHERE id=? AND gen=?',(i,g)).fetchone():
                self.db.execute("UPDATE event SET phase='combat',wave=1 WHERE id=?",(i,));return True
            if action=='kill' and phase=='combat' and handle and handle[:3]==(i,g,wave) and handle[3] in (1,2,3):
                if not self.db.execute('INSERT OR IGNORE INTO kill VALUES(?,?,?,?)',handle).rowcount:return False
                n=self.db.execute('SELECT COUNT(*) FROM kill WHERE id=? AND gen=? AND wave=?',(i,g,wave)).fetchone()[0]
                if n==3:self.db.execute('UPDATE event SET wave=?,phase=? WHERE id=?',(min(wave+1,2),'success' if wave==2 else 'combat',i))
                return True
            if action=='claim' and phase=='success' and self.db.execute('SELECT 1 FROM participant WHERE id=? AND gen=? AND player=?',(i,g,player)).fetchone():
                if not self.db.execute('INSERT OR IGNORE INTO reward VALUES(?,?,?)',(i,g,player)).rowcount:return False
                if fail:raise RuntimeError('injected failure')
                self.db.execute('INSERT INTO balance VALUES(?,10) ON CONFLICT(player) DO UPDATE SET amount=amount+10',(player,));return True
            return False
        return self.tx(op)
    def state(self,i):return self.db.execute('SELECT gen,phase,wave,now FROM event WHERE id=?',(i,)).fetchone()
    def balance(self,p):
        r=self.db.execute('SELECT amount FROM balance WHERE player=?',(p,)).fetchone();return r[0] if r else 0

def main():
    checks=[]
    def check(name,v):assert v,name;checks.append(name)
    with tempfile.TemporaryDirectory() as d:
        path=Path(d)/'events.db';s=Store(path)
        check('create generation',s.create(1,0,10)==1);check('second instance',s.create(2,0,10)==1)
        check('reject active reuse',s.create(1,0,20) is None)
        c=s.command
        check('reject empty start',not c(1,1,0,'start'));check('join',c(1,1,1,'join',5));check('duplicate join',not c(1,1,1,'join',5));check('start',c(1,1,1,'start'))
        check('reject foreign kill',not c(1,1,2,'kill',handle=(2,1,1,1)))
        check('reject reward before success',not c(1,1,2,'claim',5));check('first kill',c(1,1,2,'kill',handle=(1,1,1,1)))
        check('duplicate kill',not c(1,1,2,'kill',handle=(1,1,1,1)))
        check('reject backwards time',not c(1,1,1,'kill',handle=(1,1,1,2)))
        s.close();s=Store(path);c=s.command
        check('restart preserves progress',s.state(1)==(1,'combat',1,2));check('restart preserves kill dedup',not c(1,1,3,'kill',handle=(1,1,1,1)))
        check('advance wave',all(c(1,1,3,'kill',handle=(1,1,1,i)) for i in (2,3)) and s.state(1)[2]==2)
        check('stale wave rejected',not c(1,1,3,'kill',handle=(1,1,1,2)))
        check('success',all(c(1,1,9,'kill',handle=(1,1,2,i)) for i in (1,2,3)) and s.state(1)[1]=='success')
        check('other instance unaffected',s.state(2)==(1,'registration',0,0));check('outsider reward denied',not c(1,1,9,'claim',6))
        try:c(1,1,9,'claim',5,fail=True)
        except RuntimeError:check('rollback injected failure',s.balance(5)==0)
        else:raise AssertionError('failure not raised')
        s.close()
        def claim(_):
            q=Store(path)
            try:return q.command(1,1,9,'claim',5)
            finally:q.close()
        with ThreadPoolExecutor(max_workers=8) as pool:out=list(pool.map(claim,range(8)))
        check('concurrent claims exactly one',sum(out)==1);s=Store(path);c=s.command
        check('durable credit',s.balance(5)==10);check('restart duplicate denied',not c(1,1,10,'claim',5))
        check('join second instance',c(2,1,1,'join',5));check('start second instance',c(2,1,1,'start'))
        check('deadline before kill without tick',not c(2,1,10,'kill',handle=(2,1,1,1)) and s.state(2)[1]=='failed')
        check('failed claim denied',not c(2,1,10,'claim',5));check('success survives deadline',c(1,1,10,'tick') and s.state(1)[1]=='success')
        check('new generation',s.create(1,11,30)==2);check('stale claim rejected',not c(1,1,11,'claim',5));check('new generation can join',c(1,2,11,'join',5));check('new generation starts',c(1,2,11,'start'))
        check('stale generation handle rejected',not c(1,2,11,'kill',handle=(1,1,1,1)))
        check('balance remains unchanged',s.balance(5)==10);s.close()
    print(json.dumps({'assertions':len(checks),'checks':checks,'parallel_claims':8,'accepted_claims':sum(out)},indent=2))
if __name__=='__main__':main()
