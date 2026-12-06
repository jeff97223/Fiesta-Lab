# Fiesta Lab Control Center v0.6.1 — Windows, Python 3.9+
# Local service monitoring and explicit SCM requests; no elevation, ACL or firewall changes.
import json
import re
from collections import deque
import os
import subprocess
import socket
import secrets
import threading
import time
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

HOST, PORT = "127.0.0.2", 18080
LOCAL_NAME = "fiestalab.lh"
ACTION_TOKEN = secrets.token_urlsafe(32)
ACTION_ORIGIN = "http://fiestalab.lh"
action_lock = threading.Lock()
PS = os.path.join(os.environ.get("SystemRoot", r"C:\Windows"),
                  "System32", "WindowsPowerShell", "v1.0", "powershell.exe")
NAMES = ["_Account", "_AccountLog", "_Login", "_Character", "_GameLog",
         "_WorldManager", "_GamigoZR"] + ["_Zone" + str(i) for i in range(5)]
DBS = ["Account", "AccountLog", "OperatorTool", "Options", "StatisticsData",
       "World00_Character", "World00_GameLog"]
PREFIX = "$ErrorActionPreference='Stop'; [Console]::OutputEncoding=[System.Text.Encoding]::UTF8; "
SERVICE_PS = r"""
$names = @('_Account','_AccountLog','_Login','_Character','_GameLog','_WorldManager','_GamigoZR','_Zone0','_Zone1','_Zone2','_Zone3','_Zone4','MSSQLSERVER')
$filter = ($names | ForEach-Object {"Name='$_'"}) -join ' OR '
$rows = @(Get-CimInstance Win32_Service -Filter $filter)
$os = Get-CimInstance Win32_OperatingSystem
$cpus = @(Get-CimInstance Win32_Processor)
$logical = [int](($cpus | Measure-Object NumberOfLogicalProcessors -Sum).Sum)
$load = ($cpus | Measure-Object LoadPercentage -Average).Average
$portError = $null
$listeners = @()
try {
    $listeners = @(Get-NetTCPConnection -State Listen -ErrorAction Stop)
} catch { $portError = $_.Exception.Message }
$top = @(
    Get-Process -ErrorAction SilentlyContinue |
    Sort-Object WorkingSet64 -Descending | Select-Object -First 10 |
    ForEach-Object {
        [pscustomobject]@{name=$_.ProcessName; pid=$_.Id; ramMiB=[math]::Round($_.WorkingSet64/1MB,1)}
    }
)
$items = @(
    foreach ($n in $names) {
        $s = $rows | Where-Object Name -eq $n | Select-Object -First 1
        if ($null -eq $s) {
            [pscustomobject]@{name=$n; installed=$false; state='Missing'}
            continue
        }
        $procId = [int]$s.ProcessId
        $proc = $null
        if ($procId -gt 0) { $proc = Get-Process -Id $procId -ErrorAction SilentlyContinue }
        $mem = $null; $cpu = $null; $started = $null
        if ($null -ne $proc) {
            $mem = [math]::Round($proc.WorkingSet64 / 1MB, 1)
            try { $cpu = $proc.TotalProcessorTime.TotalSeconds; $started = $proc.StartTime.ToUniversalTime().ToString('o') } catch {}
        }
        $ports = @()
        if ($procId -gt 0 -and $null -eq $portError) {
            $ports = @($listeners | Where-Object OwningProcess -eq $procId | ForEach-Object {"$($_.LocalAddress):$($_.LocalPort)"} | Sort-Object -Unique)
        }
        [pscustomobject]@{name=$n; installed=$true; state=$s.State; mode=$s.StartMode; identity=$s.StartName; pid=$procId; ramMiB=$mem; cpuSeconds=$cpu; started=$started; listeners=$ports}
    }
)
[pscustomobject]@{services=$items; totalMiB=[math]::Round($os.TotalVisibleMemorySize/1024); freeMiB=[math]::Round($os.FreePhysicalMemory/1024); logical=$logical; cpuLoad=$load; portError=$portError; top=$top} | ConvertTo-Json -Depth 6 -Compress
"""
SQL_PS = r"""
$names = @('Account','AccountLog','OperatorTool','Options','StatisticsData','World00_Character','World00_GameLog')
$c = New-Object System.Data.SqlClient.SqlConnection
$c.ConnectionString = 'Server=(local);Database=master;Integrated Security=SSPI;Encrypt=True;TrustServerCertificate=True;Connect Timeout=3;Application Name=FiestaLab Monitor'
try {
    $c.Open()
    $cmd = $c.CreateCommand()
    $cmd.CommandTimeout = 3
    $cmd.CommandText = 'SELECT name,state_desc FROM sys.databases'
    $reader = $cmd.ExecuteReader()
    $rows = @{}
    try {
        while ($reader.Read()) { $rows[$reader.GetString(0)] = $reader.GetString(1) }
    } finally { $reader.Close(); $cmd.Dispose() }
    $items = @(foreach ($n in $names) {
        $state = if ($rows.ContainsKey($n)) { $rows[$n] } else { 'NOT_VISIBLE' }
        [pscustomobject]@{name=$n; state=$state}
    })
    [pscustomobject]@{connected=$true; databases=$items; error=$null} | ConvertTo-Json -Depth 4 -Compress
} catch {
    [pscustomobject]@{connected=$false; databases=@(); error=$_.Exception.Message} | ConvertTo-Json -Depth 4 -Compress
} finally { $c.Dispose() }
"""
def collect(script, timeout):
    result = subprocess.run([PS, "-NoProfile", "-NonInteractive", "-Command", PREFIX + script],
                            capture_output=True, timeout=timeout, encoding="utf-8",
                            errors="replace", creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0))
    if result.returncode:
        raise RuntimeError((result.stderr or "Erreur PowerShell")[:800])
    data = json.loads(result.stdout.strip().lstrip("\ufeff"))
    if not isinstance(data, dict):
        raise ValueError("Format de collecte inattendu")
    return data

cache = {"services": None, "sql": None}
history = deque(maxlen=180)
events = deque(maxlen=100)
last_states = {}
lock = threading.Lock()
stop = threading.Event()

def worker(key, script, interval, timeout):
    previous = {}
    while not stop.is_set():
        t = time.monotonic()
        try:
            data = collect(script, timeout)
            if key == "services":
                current = {}
                for s in data["services"]:
                    s["cpuPercent"] = None
                    if s.get("pid", 0) and s.get("started") and s.get("cpuSeconds") is not None:
                        ident = (s["pid"], s["started"])
                        old = previous.get(ident)
                        if old and t > old[0] and data.get("logical", 0) > 0:
                            s["cpuPercent"] = round(max(0, min(100, 100*(s["cpuSeconds"]-old[1])/(t-old[0])/data["logical"])), 1)
                        current[ident] = (t, s["cpuSeconds"])
                previous = current
            record = {"at": time.time(), "data": data, "error": None}
        except Exception as exc:
            previous = {}
            record = {"at": time.time(), "data": None, "error": str(exc)[:800]}
        with lock:
            cache[key] = record
            if key == "services" and record["data"] is not None:
                d = record["data"]
                total = d.get("totalMiB", 0)
                sql = next((v for v in d["services"] if v["name"] == "MSSQLSERVER"), {})
                history.append({"at": record["at"], "cpu": d.get("cpuLoad"),
                                "ram": round(100*(total-d["freeMiB"])/total,1) if total else None,
                                "sqlMiB": sql.get("ramMiB")})
                for v in d["services"]:
                    n = v["name"]
                    state = (v.get("state"), v.get("mode"))
                    old = last_states.get(n)
                    if old is not None and old != state:
                        events.append({"at": record["at"], "name": n,
                                       "before": " / ".join(x or "?" for x in old),
                                       "after": " / ".join(x or "?" for x in state)})
                    last_states[n] = state
        stop.wait(max(0.5, interval - (time.monotonic()-t)))

# The group uses the same fixed Windows service scope and current identity.
# No configuration changes; each requested state is checked before proceeding.
group_state = {"running": False, "message": "", "steps": []}
group_lock = threading.Lock()
GROUP_PS = r"""
$n = $env:FIESTA_SERVICE
$a = $env:FIESTA_ACTION
$s = Get-Service -Name $n -ErrorAction Stop
if ($a -eq 'check') {
    if ($s.StartType -eq 'Disabled') { throw "$n : demarrage desactive dans Windows." }
    if ($s.Status -notin @('Running','Stopped')) { throw "$n : etat transitoire." }
    return
}
if ($a -eq 'start') {
    if ($s.Status -eq 'Running') { Write-Output 'Deja actif'; return }
    if ($s.StartType -eq 'Disabled' -or $s.Status -ne 'Stopped') { throw "$n : demarrage impossible dans cet etat." }
    $required = @($s.ServicesDependedOn | Where-Object { $_.Status -ne 'Running' })
    if ($required.Count) { throw ('Dependances non actives : ' + (($required | ForEach-Object Name) -join ', ')) }
    Start-Service -Name $n -ErrorAction Stop
    $s.WaitForStatus([System.ServiceProcess.ServiceControllerStatus]::Running,[TimeSpan]::FromSeconds(20))
} elseif ($a -eq 'stop') {
    if ($s.Status -eq 'Stopped') { Write-Output 'Deja arrete'; return }
    if ($s.Status -ne 'Running') { throw "$n : etat transitoire." }
    $dependents = @($s.DependentServices | Where-Object { $_.Status -ne 'Stopped' })
    if ($dependents.Count) { throw ('Services dependants encore actifs : ' + (($dependents | ForEach-Object Name) -join ', ')) }
    Stop-Service -Name $n -ErrorAction Stop
    $s.WaitForStatus([System.ServiceProcess.ServiceControllerStatus]::Stopped,[TimeSpan]::FromSeconds(20))
} else { throw 'Action inconnue.' }
$s.Refresh()
Write-Output $s.Status.ToString()
"""
def group_step(action, name):
    if name not in NAMES or action not in ("check", "start", "stop"):
        raise ValueError("Action invalide")
    env = dict(os.environ, FIESTA_SERVICE=name, FIESTA_ACTION=action)
    result = subprocess.run([PS, "-NoProfile", "-NonInteractive", "-Command", PREFIX + GROUP_PS],
                            env=env, capture_output=True, timeout=30, encoding="utf-8",
                            errors="replace", creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0))
    if result.returncode:
        raise RuntimeError((result.stderr or result.stdout or "Refus Windows")[:450])
    return result.stdout.strip() or "OK"

def group_plan(action, selected):
    ordered = [n for n in NAMES if n in selected]
    steps = []
    if action in ("stop", "restart"):
        steps.extend(("stop", n) for n in reversed(ordered))
    if action in ("start", "restart"):
        first_zone = True
        for n in ordered:
            if n.startswith("_Zone") and first_zone:
                steps.append(("wait", "5 s"))
                first_zone = False
            steps.append(("start", n))
    return steps

def group_snapshot():
    with group_lock:
        return {**group_state, "steps": list(group_state["steps"])}

def run_group(action, selected):
    current = "Vérification"
    try:
        # Check startability before a restart stops any selected service.
        if action in ("start", "restart"):
            for name in selected:
                current = "Vérification " + name
                group_step("check", name)
        for verb, name in group_plan(action, selected):
            current = ("Attente " if verb == "wait" else verb + " ") + name
            with group_lock:
                group_state["message"] = current
            if verb == "wait":
                time.sleep(5)
                result = "OK"
            else:
                result = group_step(verb, name)
            with group_lock:
                group_state["steps"].append(current + " : " + result)
        message = "Séquence terminée ; états Windows vérifiés, disponibilité du jeu non vérifiée."
    except Exception as exc:
        message = "Séquence interrompue : " + current + " — " + str(exc)[:500] + ". Vérifier les états avant de réessayer."
    finally:
        with group_lock:
            group_state["message"] = message
            group_state["running"] = False
        action_lock.release()

HTML = """<!doctype html><html lang="fr"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><title>Fiesta Lab | Control Center</title>
<style>
*{box-sizing:border-box}body{margin:0;background:#101722;color:#e5edf7;font:14px system-ui,sans-serif}main{max-width:1300px;margin:auto;padding:28px}header{display:flex;justify-content:space-between;align-items:center;gap:12px;flex-wrap:wrap}h1{font-size:26px;margin:0}h2{font-size:18px;margin:0 0 16px}.sub{color:#9baec5} .cards{display:grid;grid-template-columns:repeat(auto-fit,minmax(170px,1fr));gap:12px;margin:22px 0}.card,section{background:#192435;border:1px solid #30435b;border-radius:12px;padding:18px}.number{font-size:27px;font-weight:650;margin-top:8px}.grid{display:grid;grid-template-columns:minmax(0,2fr) minmax(240px,1fr);gap:14px}section{overflow:auto}table{border-collapse:collapse;width:100%;font-size:13px}th,td{text-align:left;padding:11px 8px;border-bottom:1px solid #30435b;vertical-align:top}th{color:#a7bad0;font-weight:500;white-space:nowrap}td:last-child{overflow-wrap:anywhere;max-width:200px}.ok{color:#79e0ad}.warn{color:#f5c377}.bad{color:#ff9090}.muted{color:#9baec5}button{background:#2c405b;color:white;border:1px solid #506989;border-radius:7px;padding:8px 12px;cursor:pointer}button:disabled{opacity:.5}.db{display:flex;justify-content:space-between;gap:8px;padding:11px 0;border-bottom:1px solid #30435b}.note{font-size:12px;color:#a7bad0;line-height:1.55}.err{white-space:pre-wrap;overflow-wrap:anywhere;color:#f5c377}.pill{font-size:12px;padding:4px 9px;border:1px solid #405672;border-radius:20px}.footer{margin-top:16px}@media(max-width:850px){.grid{grid-template-columns:1fr}main{padding:14px}}
.wide{grid-column:1/-1}.history{width:100%;height:auto;max-height:200px;background:#111b29;border-radius:8px}.actions{display:flex;gap:8px;align-items:center;flex-wrap:wrap}.actions a{color:#e5edf7;text-decoration:none;background:#2c405b;border:1px solid #506989;border-radius:7px;padding:8px 12px}.legend{display:flex;gap:20px;flex-wrap:wrap;margin:8px 0}.legend span:first-child{color:#79e0ad}.legend span:last-child{color:#79b9ff}
/* Service controls have their own responsive layout. */
main{max-width:1440px;padding:24px}
.service-grid{grid-template-columns:minmax(0,1fr)}
.service-grid section{min-width:0}
#service-table{table-layout:auto}
#service-table td{overflow-wrap:normal;max-width:none;vertical-align:middle}
#service-table td:first-child{font-weight:600;white-space:nowrap}
#service-table td:nth-child(7){overflow-wrap:anywhere;min-width:80px}
#service-table td:last-child{width:1%;white-space:normal;max-width:none}
.service-buttons{display:flex;align-items:center;gap:6px;flex-wrap:wrap}
.service-buttons button{white-space:nowrap;word-break:normal;overflow-wrap:normal;padding:7px 10px;min-height:34px;font-size:12px}
.service-buttons button:disabled{opacity:.65;cursor:not-allowed}
.service-buttons button:not(:disabled){border-color:#a6c1df}
#databases{display:grid;grid-template-columns:repeat(auto-fit,minmax(min(100%,230px),1fr));gap:0 24px}
@media(min-width:1051px){#service-table .service-buttons{flex-wrap:nowrap}}
@media(max-width:1050px){
 main{padding:16px}
 .cards{grid-template-columns:repeat(auto-fit,minmax(min(100%,145px),1fr));gap:9px;margin:16px 0}
 .card,section{padding:14px}
 .number{font-size:23px}
 .grid{grid-template-columns:minmax(0,1fr)}
 #service-table,#service-table tbody{display:block;width:100%}
 #service-table thead{position:absolute;width:1px;height:1px;overflow:hidden;clip-path:inset(50%);white-space:nowrap}
 #service-table tbody{display:grid;grid-template-columns:repeat(2,minmax(0,1fr));gap:10px}
 #service-table tr{display:grid;grid-template-columns:repeat(2,minmax(0,1fr));gap:8px 10px;padding:12px;border:1px solid #30435b;border-radius:8px;background:#111b29;align-content:start;min-width:0}
 #service-table td{display:block;border:0;padding:0;min-width:0;max-width:none;overflow-wrap:anywhere}
 #service-table td:nth-child(7){min-width:0}
 #service-table td::before{content:attr(data-label);display:block;color:#a7bad0;font-size:11px;margin-bottom:3px}
 #service-table td:first-child{font-size:14px;white-space:normal}
 #service-table td:first-child::before,#service-table td:nth-child(2)::before{display:none}
 #service-table td:nth-child(2){text-align:right;font-weight:600}
 #service-table td:nth-child(7),#service-table td:last-child{grid-column:1/-1;width:auto}
 #service-table td:last-child{padding-top:8px;border-top:1px solid #30435b}
 #service-table td:last-child::before{display:none}
 .service-buttons button{flex:1 0 auto}
}
@media(max-width:680px){
 main{padding:10px}
 h1{font-size:21px}
 #service-table tbody{grid-template-columns:minmax(0,1fr)}
 .actions{gap:6px}
 .actions button,.actions a{padding:7px 9px}
}
.group-panel{border:1px solid #405672;border-radius:9px;padding:12px;margin:12px 0}.group-select{display:flex;flex-wrap:wrap;gap:7px 12px;margin:10px 0}.group-select label{white-space:nowrap;display:flex;align-items:center;gap:4px}.group-select input{accent-color:#79b9ff}.group-panel h3{margin:0;font-size:15px}.group-panel .actions{margin-top:8px}.group-panel pre{white-space:pre-wrap;overflow-wrap:anywhere;max-height:160px;overflow:auto;margin:8px 0 0;font:12px system-ui}.group-panel #groupresult{margin:8px 0 0}.group-panel #gstart{background:#185b43}.group-panel #gstop{background:#63363d}
</style></head><body><main>
<header><div><h1>Fiesta Lab <span class="sub">/ Control Center</span></h1><p class="sub">NA2016 · Supervision locale · v0.6.1</p></div><div class="actions"><span class="pill" id="link">Connexion…</span><button id="refresh">Actualiser</button><a href="/api/export" download="fiestalab-diagnostic.json">Exporter JSON</a></div></header>
<div class="cards"><div class="card">Services installés<div class="number" id="installed">—</div></div><div class="card">Services démarrés<div class="number" id="running">—</div></div><div class="card">SQL Server<div class="number" id="sqlstate">—</div></div><div class="card">Bases ONLINE<div class="number" id="dbcount">—</div></div><div class="card">CPU machine<div class="number" id="cpu">—</div></div><div class="card">RAM machine<div class="number" id="ram">—</div></div></div>
<div class="grid service-grid"><section><h2>Services Windows</h2><p class="note" id="svcdate"></p><div id="svcerr" class="err"></div><p class="note warn">Les commandes sont soumises aux autorisations et à la configuration Windows. Attention : les anciens exécutables NA2016 ne sont pas tous vérifiés et AccountLog a fait l’objet d’une détection antivirus. Aucun changement de protection ou de mode de démarrage.</p><div class="group-panel"><h3>Commandes groupées <span class="pill" id="groupcount">12 / 12</span></h3><div class="actions"><button id="gall">Tout sélectionner</button><button id="gnone">Aucun</button><button id="gcore">Sans zones</button></div><div class="group-select" id="groupselect"></div><div class="actions"><button id="gstart">Démarrer la sélection</button><button id="gstop">Arrêter la sélection</button><button id="grestart">Redémarrer la sélection</button></div><p id="groupresult" class="note" role="status"></p><pre id="groupsteps"></pre></div><p id="actionresult" class="note" role="status"></p><table id="service-table"><thead><tr><th>Service</th><th>État</th><th>Démarrage</th><th>PID</th><th>RAM (Mio)</th><th>CPU (%)</th><th>Écoute TCP</th><th>Actions</th></tr></thead><tbody id="services"></tbody></table><p class="note">Running = processus déclaré actif par Windows, pas une preuve de fonctionnement du jeu. CPU par service normalisé sur tous les cœurs. Les ports correspondent aux PID observés, pas à un test de connexion.</p></section>
<section><h2>SQL &amp; bases</h2><p class="note" id="sqldate"></p><div id="sqlerr" class="err"></div><div id="databases"></div><h2 style="margin-top:22px">Moteur SQL</h2><p id="sqlresources">—</p><p class="note">Connexion locale avec ton identité Windows. NOT_VISIBLE signifie absente ou non visible avec ces droits. ONLINE ne valide pas les procédures de jeu.</p></section></div>
<div class="grid" style="margin-top:14px"><section><h2>Historique des ressources</h2><div class="legend"><span>CPU (%)</span><span>RAM (%)</span></div><svg id="historychart" class="history" viewBox="0 0 640 150" role="img" aria-label="Historique CPU et RAM"></svg><p class="note" id="historynote">Collecte en cours…</p></section><section><h2>Changements de services</h2><div id="events"></div><p class="note">100 derniers changements observés depuis le lancement du panneau.</p></section><section class="wide"><h2>10 processus les plus gourmands en RAM</h2><table><thead><tr><th>Processus</th><th>PID</th><th>RAM résidente (Mio)</th></tr></thead><tbody id="top"></tbody></table><p class="note">Mémoire résidente, incluant des pages éventuellement partagées. Ne pas additionner ces valeurs pour déduire la RAM totale.</p></section></div>
<p class="note footer">Collecte services, RAM, CPU, processus et ports : 10 s. SQL : 30 s. Démarrage, arrêt et redémarrage individuels ou groupés sur demande, selon les droits Windows. Aucun changement de configuration ni arrêt forcé. Fermer la console arrête la supervision.</p>
</main><script>
const $=id=>document.getElementById(id);
const put=(id,v)=>{$(id).textContent=v};
const val=(v,unit='')=>v==null?'—':String(v)+unit;
const names=['_Account','_AccountLog','_Login','_Character','_GameLog','_WorldManager','_GamigoZR','_Zone0','_Zone1','_Zone2','_Zone3','_Zone4'];
const dbnames=['Account','AccountLog','OperatorTool','Options','StatisticsData','World00_Character','World00_GameLog'];
function cell(row,v,cls){const t=document.createElement('td');t.textContent=v;if(cls)t.className=cls;row.append(t)}
function date(r){return r?'Collecté : '+new Date(r.at*1000).toLocaleTimeString('fr-FR'):'Collecte initiale…'}
function fresh(r,limit){return r&&r.data&&Date.now()/1000-r.at<limit?r.data:null}
function chart(samples){
 const svg=$('historychart');svg.replaceChildren();
 const ns='http://www.w3.org/2000/svg';
 const add=(tag,attrs,content)=>{const e=document.createElementNS(ns,tag);for(const [k,v] of Object.entries(attrs))e.setAttribute(k,String(v));if(content)e.textContent=content;svg.append(e)};
 const end=samples.length?samples[samples.length-1].at:0;
 const start=end-1800;
 for(const v of [0,25,50,75,100]){
   const y=128-v*1.1;
   add('line',{x1:42,y1:y,x2:630,y2:y,stroke:'#30435b'});
   add('text',{x:5,y:y+4,fill:'#a7bad0','font-size':11},v+'%');
 }
 for(const [key,color] of [['cpu','#79e0ad'],['ram','#79b9ff']]){
   let segment=[],last=null;
   const flush=()=>{if(segment.length>1)add('polyline',{points:segment.join(' '),fill:'none',stroke:color,'stroke-width':2});else if(segment.length===1){const [cx,cy]=segment[0].split(',');add('circle',{cx,cy,r:2.5,fill:color})}segment=[]};
   for(const p of samples){
     if(p.at<start)continue;
     if(!Number.isFinite(p[key])||(last!==null&&p.at-last>30))flush();
     if(Number.isFinite(p[key]))segment.push((42+588*(p.at-start)/1800)+','+(128-1.1*Math.max(0,Math.min(100,p[key]))));
     last=p.at;
   }flush();
 }
 put('historynote',samples.length?samples.length+' mesures · fenêtre de 30 min · données de la session':'Aucune mesure disponible.');
}
function render(x){
 renderGroup(x.group);
 const sr=x.services,qr=x.sql,d=fresh(sr,40),q=fresh(qr,100);
 put('svcdate',date(sr));put('sqldate',date(qr));
 put('svcerr',sr?.error||d?.portError||(sr&&!d?'Collecte indisponible ou périmée.':''));
 put('sqlerr',qr?.error||q?.error||(qr&&!q?'Collecte indisponible ou périmée.':''));
 const rows=d?d.services.filter(s=>names.includes(s.name)):names.map(name=>({name}));
 put('installed',d?rows.filter(s=>s.installed).length+'/12':'—');
 put('running',d?rows.filter(s=>s.state==='Running').length+'/12':'—');
 put('cpu',val(d?.cpuLoad,' %'));
 put('ram',d?((d.totalMiB-d.freeMiB)/1024).toFixed(1)+' / '+(d.totalMiB/1024).toFixed(1)+' Gio':'—');
 const sqlSvc=d?.services.find(s=>s.name==='MSSQLSERVER');
 put('sqlresources',sqlSvc?'État : '+sqlSvc.state+' · RAM : '+val(sqlSvc.ramMiB,' Mio')+' · CPU : '+val(sqlSvc.cpuPercent,' %'):'Mesures indisponibles');
 put('sqlstate',q?.connected?'Connecté':q?'Non connecté':sqlSvc?sqlSvc.state:'—');
 put('dbcount',q?.connected?q.databases.filter(s=>s.state==='ONLINE').length+'/7':'—');
 $('services').replaceChildren();
 for(const s of rows){
   const tr=document.createElement('tr');
   const label={Running:'Actif',Stopped:'Arrêté','Start Pending':'Démarrage…','Stop Pending':'Arrêt…',Missing:'Non installé'}[s.state]||s.state||'Inconnu';
   cell(tr,s.name);cell(tr,label,s.state==='Running'?'ok':s.state==='Missing'?'bad':'muted');
   cell(tr,s.mode==='Disabled'?'Désactivé':s.mode==='Manual'?'Manuel':s.mode==='Auto'?'Automatique':val(s.mode),s.mode==='Disabled'?'warn':'');
   cell(tr,s.pid||'—');cell(tr,val(s.ramMiB));cell(tr,val(s.cpuPercent));cell(tr,d?.portError?'Non mesuré':s.listeners?.join(', ')||'—');
   const a=document.createElement('td');const controls=document.createElement('div');controls.className='service-buttons';
   const canStart=s.installed&&s.state==='Stopped'&&s.mode!=='Disabled'&&!!s.mode;
   const canStop=s.installed&&s.state==='Running';
   const canRestart=canStop&&s.mode!=='Disabled'&&!!s.mode;
   for(const [action,label,allowed] of [['start','Démarrer',canStart],['stop','Arrêter',canStop],['restart','Redémarrer',canRestart]]){
     const b=document.createElement('button');b.textContent=label;b.disabled=actionBusy||groupBusy||groupSubmitting||!allowed;
     b.title=actionBusy?'Action en cours':allowed?'Demander à Windows : '+label:(!s.installed?'Service absent ou état inconnu':s.mode==='Disabled'&&action!=='stop'?'Démarrage désactivé dans Windows':'Action incompatible avec l’état actuel');
     b.onclick=()=>serviceAction(action,s.name);controls.append(b);
   }
   a.append(controls);tr.append(a);
   ['Service','État','Démarrage Windows','PID','RAM (Mio)','CPU (%)','Écoute TCP','Actions'].forEach((label,i)=>tr.children[i].setAttribute('data-label',label));
   tr.title=s.identity||'';$('services').append(tr);
 }
 $('top').replaceChildren();
 for(const p of (d?.top||[])){const tr=document.createElement('tr');cell(tr,p.name);cell(tr,p.pid);cell(tr,val(p.ramMiB));$('top').append(tr)}
 $('events').replaceChildren();
 for(const e of (x.events||[]).slice(-12).reverse()){const row=document.createElement('div');row.className='db';row.textContent=new Date(e.at*1000).toLocaleTimeString('fr-FR')+' · '+e.name+' : '+e.before+' → '+e.after;$('events').append(row)}
 if(!(x.events||[]).length) $('events').textContent='Aucun changement observé.';
 chart(x.history||[]);
 $('databases').replaceChildren();
 for(const n of dbnames){const row=document.createElement('div');row.className='db';const a=document.createElement('span'),b=document.createElement('span');a.textContent=n;b.textContent=q?.databases.find(s=>s.name===n)?.state||'—';b.className=b.textContent==='ONLINE'?'ok':'muted';row.append(a,b);$('databases').append(row)}
}
let actionBusy=false,groupBusy=false,groupSubmitting=false;
const selected=new Set(names);
function updateGroupControls(){
 const locked=groupBusy||groupSubmitting||actionBusy;
 put('groupcount',selected.size+' / '+names.length);
 for(const id of ['gstart','gstop','grestart']) $(id).disabled=locked||!selected.size;
 for(const id of ['gall','gnone','gcore']) $(id).disabled=locked;
 for(const el of $('groupselect').querySelectorAll('input')){el.checked=selected.has(el.value);el.disabled=locked;}
}
function selectGroup(predicate){selected.clear();names.filter(predicate).forEach(n=>selected.add(n));updateGroupControls();}
function renderGroup(g){
 if(g){groupBusy=!!g.running;put('groupresult',g.message||'');put('groupsteps',(g.steps||[]).join('\\n'));}
 updateGroupControls();
}
for(const name of names){
 const label=document.createElement('label'),input=document.createElement('input');
 input.type='checkbox';input.value=name;input.checked=true;
 input.onchange=()=>{if(input.checked)selected.add(name);else selected.delete(name);updateGroupControls();};
 label.append(input,document.createTextNode(name));$('groupselect').append(label);
}
$('gall').onclick=()=>selectGroup(()=>true);
$('gnone').onclick=()=>selectGroup(()=>false);
$('gcore').onclick=()=>selectGroup(n=>!n.startsWith('_Zone'));
async function groupAction(action){
 const label={start:'Démarrer',stop:'Arrêter',restart:'Arrêter puis démarrer'}[action];
 if(actionBusy||groupBusy||groupSubmitting||!label||!selected.size)return;
 const chosen=names.filter(n=>selected.has(n));
 if(!confirm(label+' : '+chosen.join(', ')+' ?'))return;
 const mask=names.map(n=>selected.has(n)?'1':'0').join('');
 groupSubmitting=true;updateGroupControls();document.querySelectorAll('#services button').forEach(b=>b.disabled=true);
 try{
  const r=await fetch('/api/group/'+action+'/'+mask,{method:'POST',headers:{'X-Fiesta-Token':'__ACTION_TOKEN__'},cache:'no-store'});
  const x=await r.json().catch(()=>({}));
  put('groupresult',x.message||('HTTP '+r.status));
  if(r.ok)groupBusy=true;
 }catch(e){put('groupresult','Résultat non confirmé : '+e.message+' ; vérifier les états.');}
 finally{groupSubmitting=false;updateGroupControls();refresh();}
}
$('gstart').onclick=()=>groupAction('start');
$('gstop').onclick=()=>groupAction('stop');
$('grestart').onclick=()=>groupAction('restart');
updateGroupControls();
async function serviceAction(action,name){
 const label={start:'Démarrer',stop:'Arrêter',restart:'Redémarrer'}[action];
 if(actionBusy||groupBusy||groupSubmitting||!label||!names.includes(name)||!confirm(label+' '+name+' ?'+(action==='stop'?'':' Les protections et autorisations Windows restent applicables.')))return;
 actionBusy=true;updateGroupControls();document.querySelectorAll('#services button').forEach(b=>b.disabled=true);
 put('actionresult','Demande en cours : '+name);
 try{
   const r=await fetch('/api/service/'+action+'/'+name,{method:'POST',headers:{'X-Fiesta-Token':'__ACTION_TOKEN__'},cache:'no-store'});
   const x=await r.json().catch(()=>({}));put('actionresult',x.message||('HTTP '+r.status+' : vérifier l’état avant de réessayer.'));
 }catch(e){put('actionresult','Résultat non confirmé : '+e.message+' ; vérifier l’état avant de réessayer.');}
 finally{actionBusy=false;updateGroupControls();refresh();}
}
let busy=false;
async function refresh(){if(busy)return;busy=true;$('refresh').disabled=true;try{const r=await fetch('/api/status',{cache:'no-store'});if(!r.ok)throw Error('HTTP '+r.status);render(await r.json());put('link','Local · connecté')}catch(e){put('link','Déconnecté');render({});}finally{busy=false;$('refresh').disabled=false}}
$('refresh').onclick=refresh;refresh();let lastPoll=Date.now();setInterval(()=>{if(groupBusy||Date.now()-lastPoll>=10000){lastPoll=Date.now();refresh();}},2000);
</script></body></html>"""

class LocalHTTPServer(ThreadingHTTPServer):
    # Never share the listening endpoint with another process.
    allow_reuse_address = False
    def server_bind(self):
        if os.name == "nt" and hasattr(socket, "SO_EXCLUSIVEADDRUSE"):
            self.socket.setsockopt(socket.SOL_SOCKET, socket.SO_EXCLUSIVEADDRUSE, 1)
        super().server_bind()

class Handler(BaseHTTPRequestHandler):
    def action_response(self, code, message):
        payload = json.dumps({"message": message}, ensure_ascii=False).encode("utf-8")
        self.send_response(code)
        self.send_header("Content-Type", "application/json; charset=utf-8")
        self.send_header("Content-Length", str(len(payload)))
        self.send_header("Cache-Control", "no-store")
        self.send_header("X-Content-Type-Options", "nosniff")
        self.end_headers()
        self.wfile.write(payload)

    def do_POST(self):
        if (self.headers.get("Host", "").lower() != f"{HOST}:{PORT}"
                or self.headers.get("Origin") != ACTION_ORIGIN
                or not secrets.compare_digest(self.headers.get("X-Fiesta-Token", ""), ACTION_TOKEN)
                or self.headers.get("Content-Length", "0") != "0"
                or self.headers.get("Transfer-Encoding")):
            self.action_response(403, "Requête refusée.")
            return
        group = re.fullmatch(r"/api/group/(start|stop|restart)/([01]{12})", self.path)
        if group:
            action, mask = group.groups()
            selected = [n for n, bit in zip(NAMES, mask) if bit == "1"]
            if not selected:
                self.action_response(400, "Aucun service sélectionné.")
                return
            if not action_lock.acquire(blocking=False):
                self.action_response(409, "Une autre action est déjà en cours.")
                return
            with group_lock:
                group_state.update(running=True, message="Séquence acceptée : " + action, steps=[])
            try:
                threading.Thread(target=run_group, args=(action, selected), daemon=True).start()
            except Exception:
                with group_lock:
                    group_state.update(running=False, message="Impossible de lancer la séquence.")
                action_lock.release()
                self.action_response(500, "Impossible de lancer la séquence.")
                return
            self.action_response(202, "Séquence acceptée ; suivre les résultats.")
            return
        parts = self.path.split("/")
        if (len(parts) != 5 or parts[:3] != ["", "api", "service"]
                or parts[3] not in ("start", "stop", "restart") or parts[4] not in NAMES):
            self.action_response(403, "Action ou service non autorisé.")
            return
        action, name = parts[3], parts[4]
        if not action_lock.acquire(blocking=False):
            self.action_response(409, "Une autre action est déjà en cours.")
            return
        try:
            # Fixed command, exact allowlisted names, current Windows identity only.
            # No changes to service mode, ACLs, Defender or other protections.
            if action == "restart":
                env = dict(os.environ, FIESTA_SERVICE=name)
                restart_ps = r"""
$n = $env:FIESTA_SERVICE
$s = Get-Service -Name $n -ErrorAction Stop
if ($s.StartType -eq 'Disabled') { throw 'Démarrage désactivé dans Windows.' }
if ($s.Status -ne 'Running') { throw 'Le service doit être actif pour être redémarré.' }
Restart-Service -Name $n -ErrorAction Stop
(Get-Service -Name $n -ErrorAction Stop).Status.ToString()
"""
                result = subprocess.run([PS, "-NoProfile", "-NonInteractive", "-Command", PREFIX + restart_ps],
                                        env=env, capture_output=True, timeout=30, encoding="utf-8",
                                        errors="replace", creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0))
            else:
                sc = os.path.join(os.environ.get("SystemRoot", r"C:\Windows"), "System32", "sc.exe")
                result = subprocess.run([sc, action, name], capture_output=True,
                                        timeout=30, errors="replace",
                                        creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0))
            if result.returncode == 0:
                code, msg = 200, name + " : demande " + action + " acceptée ; vérifier l’état réel dans le tableau."
            else:
                code, msg = 409, name + " : action refusée ou impossible par Windows (code " + str(result.returncode) + "). " + (result.stdout + result.stderr).strip()[:700]
        except subprocess.TimeoutExpired:
            code, msg = 504, name + " : délai dépassé ; état à vérifier avant toute nouvelle demande."
        except Exception as exc:
            code, msg = 500, "Erreur locale : " + str(exc)[:300]
        finally:
            action_lock.release()
        self.action_response(code, msg)

    def do_GET(self):
        if self.headers.get("Host", "").lower() not in (HOST, LOCAL_NAME, f"{HOST}:{PORT}", f"{LOCAL_NAME}:{PORT}"):
            self.send_error(403)
            return
        if self.path == "/":
            payload, mime = HTML.replace("__ACTION_TOKEN__", ACTION_TOKEN).encode("utf-8"), "text/html; charset=utf-8"
        elif self.path in ("/api/status", "/api/export"):
            with lock:
                snapshot = {**cache, "history": list(history), "events": list(events), "group": group_snapshot()}
                payload = json.dumps(snapshot, ensure_ascii=False).encode("utf-8")
            mime = "application/json; charset=utf-8"
        else:
            self.send_error(404)
            return
        self.send_response(200)
        self.send_header("Content-Type", mime)
        self.send_header("Content-Length", str(len(payload)))
        self.send_header("Cache-Control", "no-store")
        if self.path == "/api/export":
            self.send_header("Content-Disposition", 'attachment; filename="fiestalab-diagnostic.json"')
        self.send_header("X-Content-Type-Options", "nosniff")
        self.send_header("X-Frame-Options", "DENY")
        self.send_header("Content-Security-Policy", "default-src 'none'; script-src 'unsafe-inline'; style-src 'unsafe-inline'; connect-src 'self'; frame-ancestors 'none'; base-uri 'none'")
        self.end_headers()
        self.wfile.write(payload)
    def log_message(self, *_):
        pass

def main():
    if os.name != "nt":
        raise SystemExit("Ce collecteur nécessite Windows.")
    try:
        server = LocalHTTPServer((HOST, PORT), Handler)
    except OSError as exc:
        raise SystemExit(f"Impossible d'ouvrir {HOST}:{PORT}: {exc}. Aucun autre service ne sera modifie.")
    for args in [("services", SERVICE_PS, 10, 25), ("sql", SQL_PS, 30, 12)]:
        threading.Thread(target=worker, args=args, daemon=True).start()
    print(f"Fiesta Lab Control Center v0.6.1 — backend http://{HOST}:{PORT}\\nCtrl+C pour quitter. Commandes individuelles et groupées selon les droits Windows.")
    try:
        server.serve_forever()
    except KeyboardInterrupt:
        pass
    finally:
        stop.set()
        server.server_close()

if __name__ == "__main__":
    main()
