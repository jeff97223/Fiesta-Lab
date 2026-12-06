# Fiesta Lab Control Center v0.9 — Windows, Python 3.9+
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
$controllers = @(Get-Service -Name $names -ErrorAction SilentlyContinue)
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
        $controller = $controllers | Where-Object Name -eq $n | Select-Object -First 1
        $required = @(); $dependent = @()
        if ($controller) {
            $required = @($controller.ServicesDependedOn | Where-Object Status -ne 'Running' | ForEach-Object Name)
            $dependent = @($controller.DependentServices | Where-Object Status -ne 'Stopped' | ForEach-Object Name)
        }
        [pscustomobject]@{requiresInactive=$required; dependentsActive=$dependent; name=$n; installed=$true; state=$s.State; mode=$s.StartMode; identity=$s.StartName; pid=$procId; ramMiB=$mem; cpuSeconds=$cpu; started=$started; listeners=$ports}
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
    $groups = @()
    $sessionError = $null
    $cmd = $c.CreateCommand()
    $cmd.CommandTimeout = 3
    $cmd.CommandText = @'
IF CONVERT(int, SERVERPROPERTY('ProductMajorVersion')) >= 16
BEGIN
    IF ISNULL(HAS_PERMS_BY_NAME(NULL,NULL,'VIEW SERVER PERFORMANCE STATE'),0) <> 1
        THROW 50001, 'VIEW SERVER PERFORMANCE STATE requis pour mesurer les sessions.', 1;
END
ELSE
BEGIN
    IF ISNULL(HAS_PERMS_BY_NAME(NULL,NULL,'VIEW SERVER STATE'),0) <> 1
        THROW 50001, 'VIEW SERVER STATE requis pour mesurer les sessions.', 1;
END;
SELECT s.original_login_name, c.net_transport, c.auth_scheme, COUNT(*) AS n
FROM sys.dm_exec_sessions AS s
OUTER APPLY (
    SELECT TOP (1) net_transport, auth_scheme
    FROM sys.dm_exec_connections
    WHERE session_id = s.session_id
    ORDER BY CASE WHEN parent_connection_id IS NULL THEN 0 ELSE 1 END, connection_id
) AS c
WHERE s.original_login_name IN (
    N'NT SERVICE\_Account', N'NT SERVICE\_AccountLog',
    N'NT SERVICE\_Character', N'NT SERVICE\_GameLog'
)
GROUP BY s.original_login_name, c.net_transport, c.auth_scheme;
'@
    try {
        $reader = $cmd.ExecuteReader()
        try {
            $groups = @(while ($reader.Read()) {
                [pscustomobject]@{
                    login=$reader.GetString(0)
                    transport=$(if ($reader.IsDBNull(1)) {'Inconnu'} else {$reader.GetString(1)})
                    auth=$(if ($reader.IsDBNull(2)) {'Inconnu'} else {$reader.GetString(2)})
                    count=$reader.GetInt32(3)
                }
            })
        } finally { $reader.Close() }
    } catch {
        $sessionError = $_.Exception.Message
        $groups = @()
    } finally { $cmd.Dispose() }
    [pscustomobject]@{connected=$true; databases=$items; error=$null; sessionsVisible=($null -eq $sessionError); sessionError=$sessionError; sessionGroups=$groups} | ConvertTo-Json -Depth 5 -Compress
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
service_refresh = threading.Event()

# Observed reference counts from the successful NA2016 startup (06 Dec 2026).
# Counts are SQL sessions, not worker readiness or hard service limits.
SQL_REFERENCE = {"_Account": 81, "_AccountLog": 162, "_Character": 81, "_GameLog": 81}

def summarize_sql_sessions(data, previous=None):
    if not data.get("connected") or data.get("sessionsVisible") is not True:
        return None
    prior = {r["name"]: r["count"] for r in (previous or {}).get("rows", [])}
    rows = []
    for name, reference in SQL_REFERENCE.items():
        login = ("NT SERVICE\\" + name).casefold()
        matches = [r for r in data["sessionGroups"] if r["login"].casefold() == login]
        count = sum(r["count"] for r in matches)
        rows.append({"name": name, "count": count, "reference": reference,
                     "delta": count - prior[name] if name in prior else None,
                     "transport": sorted({r["transport"] for r in matches}),
                     "auth": sorted({r["auth"] for r in matches})})
    return {"rows": rows, "total": sum(r["count"] for r in rows),
            "reference": sum(SQL_REFERENCE.values())}

def worker(key, script, interval, timeout):
    previous = {}
    previous_sql = None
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
            elif key == "sql":
                data["sessionSummary"] = summarize_sql_sessions(data, previous_sql)
                previous_sql = data["sessionSummary"]
            record = {"at": time.time(), "data": data, "error": None}
        except Exception as exc:
            previous = {}
            previous_sql = None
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
        delay = max(0.5, interval - (time.monotonic()-t))
        if key == "services":
            service_refresh.wait(delay)
            service_refresh.clear()
        else:
            stop.wait(delay)

# Native SCM requests. The monitoring worker, not the command sequence,
# reports observed service state. No artificial start/stop readiness gates.
group_state = {"running": False, "message": "", "steps": []}
group_lock = threading.Lock()
CORE = NAMES[:7]
ZONES = NAMES[7:]
GROUPS = {"all": NAMES, "core": CORE, "zones": ZONES}
SC = os.path.join(os.environ.get("SystemRoot", r"C:\Windows"), "System32", "sc.exe")
RESTART_STATES_PS = r"""
$names = @('_Account','_AccountLog','_Login','_Character','_GameLog','_WorldManager','_GamigoZR','_Zone0','_Zone1','_Zone2','_Zone3','_Zone4')
$states = @{}
Get-Service -Name $names -ErrorAction SilentlyContinue | ForEach-Object {
    $states[$_.Name] = [int]$_.Status
}
ConvertTo-Json -InputObject $states -Compress
"""

def native_request(action, name):
    if name not in NAMES or action not in ("start", "stop"):
        raise ValueError("Action invalide")
    # Timeout is a watchdog on a native call, never a fixed pause.
    r = subprocess.run([SC, action, name], capture_output=True, timeout=30,
                       encoding="oem" if os.name == "nt" else "utf-8",
                       errors="replace", creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0))
    detail = " | ".join(x.strip() for x in (r.stdout + "\n" + r.stderr).splitlines() if x.strip())[:1600]
    if r.returncode == 0:
        return True, "Demande SCM acceptée (code 0 ; état final à vérifier)" + (" — " + detail if detail else "")
    if (action, r.returncode) in (("start", 1056), ("stop", 1062)):
        return True, "SCM code " + str(r.returncode) + " (déjà actif/en démarrage ou déjà arrêté)" + (" — " + detail if detail else "")
    return False, "ERREUR SCM code " + str(r.returncode) + (" — " + detail if detail else "")

def group_plan(action, selected):
    ordered = [n for n in NAMES if n in selected]
    if action == "start":
        return [("start", n) for n in ordered]
    if action in ("stop", "restart"):
        # Keep v0.7 shutdown order: zones first, then core.
        return [("stop", n) for n in reversed(ordered)]
    raise ValueError("Action invalide")

def group_snapshot():
    with group_lock:
        return {**group_state, "steps": list(group_state["steps"])}

def group_log(message):
    line = time.strftime("[%H:%M:%S] ") + message
    with group_lock:
        group_state["steps"].append(line)
        group_state["message"] = message
    print(line, flush=True)

def request_logged(verb, name):
    try:
        ok, result = native_request(verb, name)
    except Exception as exc:
        ok, result = False, "ERREUR / résultat non confirmé : " + str(exc)[:500]
    group_log(verb + " " + name + " : " + result)
    return ok

def run_group(action, selected, individual=False):
    failures = 0
    accepted_stops = set()
    try:
        for verb, name in group_plan(action, selected):
            ok = request_logged(verb, name)
            failures += int(not ok)
            if verb == "stop" and ok:
                accepted_stops.add(name)
        if action == "restart":
            # Never start a service that is still stopping. Ready services
            # progress independently; a failed/slow service does not stall others.
            pending = [n for n in NAMES if n in accepted_stops]
            deadline = time.monotonic() + 30
            while pending:
                try:
                    states = collect(RESTART_STATES_PS, 8)
                except Exception as exc:
                    group_log("ERREUR lecture SCM pendant redémarrage : " + str(exc)[:500])
                    failures += len(pending)
                    break
                for name in pending[:]:
                    if name not in states:
                        group_log("ERREUR " + name + " : service non visible lors du redémarrage.")
                        failures += 1
                        pending.remove(name)
                    elif states[name] == 1:  # ServiceControllerStatus.Stopped
                        failures += int(not request_logged("start", name))
                        pending.remove(name)
                if not pending:
                    break
                if time.monotonic() >= deadline:
                    for name in pending:
                        group_log("ERREUR " + name + " : arrêt non confirmé, relance non effectuée.")
                        failures += 1
                    break
                # Only when a real stop is still pending; no sleep for start/stop.
                stop.wait(min(0.25, max(0, deadline - time.monotonic())))
                if stop.is_set():
                    failures += len(pending)
                    group_log("Fermeture du CC : relances restantes non envoyées.")
                    break
        message = ("Demandes terminées : " + str(failures) + " erreur(s). "
                   "Voir les états Windows et les ports dans la supervision ; disponibilité du jeu non vérifiée.")
    except Exception as exc:
        message = "Erreur inattendue de la séquence : " + str(exc)[:500] + ". Vérifier les états."
    finally:
        try:
            group_log(message)
        finally:
            with group_lock:
                group_state["running"] = False
            action_lock.release()
            service_refresh.set()


HTML = """<!doctype html><html lang="fr"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><title>Fiesta Lab | Control Center</title>
<style>
:root{color-scheme:dark;--bg:#111318;--panel:#171a20;--line:#2a2e36;--muted:#a1a8b3;--green:#73d39a;--red:#f18a8d;--amber:#e5b46b}
*{box-sizing:border-box}body{margin:0;background:var(--bg);color:#e6e9ef;font:13px system-ui,Segoe UI,sans-serif}main{max-width:1600px;margin:auto;padding:16px 20px}header,.actions,.section-head,.group-panel,.metrics,.service-buttons,.modes{display:flex;align-items:center;gap:8px;flex-wrap:wrap}header{justify-content:space-between;padding:0 0 12px;border-bottom:1px solid var(--line)}h1{font-size:20px;margin:0;font-weight:650;letter-spacing:-.4px}h2{font-size:15px;margin:0;font-weight:650}h3{font-size:14px;margin:0}.sub,.muted,.note{color:var(--muted)}.version{font-size:11px;font-weight:400;margin-left:8px;color:var(--muted)}.pill{font-size:11px;color:var(--muted)}button,.actions a{font:inherit;color:#e6e9ef;background:#20242c;border:1px solid #343943;border-radius:5px;padding:6px 10px;text-decoration:none;cursor:pointer;white-space:nowrap;box-shadow:none}button:hover:not(:disabled),.actions a:hover{background:#30353e}button:focus-visible,a:focus-visible,summary:focus-visible{outline:2px solid #8da7d9;outline-offset:2px}button:disabled{opacity:.42;cursor:not-allowed}.group-panel{padding:10px 0;border-bottom:1px solid var(--line);gap:12px}.group-panel h2{margin-right:4px}.modes{gap:2px;background:#1a1d23;padding:3px;border-radius:6px}.modes button{border:0;background:transparent;color:var(--muted);padding:5px 9px}.modes button[aria-pressed=true]{background:#363b45;color:white}.group-panel .actions{margin-left:auto}.gstart{color:var(--green)}.gstop{color:var(--red)}.section-head{padding:12px 0 8px;justify-content:space-between;gap:6px 14px}.metrics{font-size:11px;color:var(--muted);gap:6px 13px}.metrics b{font-weight:550;color:#e6e9ef}.ok{color:var(--green)}.bad{color:var(--red)}.warn{color:var(--amber)}.note{font-size:11px;line-height:1.45;margin:5px 0}.err{color:var(--amber);white-space:pre-wrap;overflow-wrap:anywhere}.err:empty{display:none}.table-wrap{overflow:auto}table{border-collapse:collapse;width:100%;font-size:12px}th,td{text-align:left;padding:5px 8px;border-bottom:1px solid #252932;vertical-align:middle}th{font-size:11px;font-weight:550;color:var(--muted);background:#191c23;white-space:nowrap}td{font-variant-numeric:tabular-nums}#service-table td:first-child{font-weight:650;white-space:nowrap}#service-table td:nth-child(6){overflow-wrap:anywhere}#service-table td:last-child{width:72px}#service-table tr.zone-first td{border-top:1px solid #505662}.service-buttons{gap:4px;flex-wrap:nowrap}.service-buttons button{width:30px;height:30px;padding:0;background:transparent;border:1px solid transparent;display:inline-flex;align-items:center;justify-content:center}.service-buttons button:hover:not(:disabled){background:#292e37}.service-buttons svg{width:15px;height:15px;fill:none;stroke:currentColor;stroke-width:1.7;stroke-linecap:round;stroke-linejoin:round}.service-buttons .start{color:var(--green)}.service-buttons .stop{color:var(--red)}.service-buttons .restart{color:#b4bdcb}.service-buttons button:disabled{color:#7a818c;opacity:.38}.service-buttons button:disabled:hover{background:transparent}details{margin-top:12px;border-top:1px solid var(--line);padding:9px 0}summary{cursor:pointer;font-weight:600;font-size:13px}#groupsteps{font:11px/1.6 ui-monospace,Consolas,monospace;white-space:pre-wrap;overflow-wrap:anywhere;max-height:144px;overflow:auto;background:var(--panel);padding:8px;margin:8px 0 0;border-radius:4px}.grid{display:grid;grid-template-columns:repeat(2,minmax(0,1fr));gap:16px}section{min-width:0}.wide{grid-column:1/-1}.db{display:flex;justify-content:space-between;gap:8px;padding:6px 0;border-bottom:1px solid var(--line)}.history{width:100%;max-height:180px;background:var(--panel);border-radius:4px}.legend{display:flex;gap:12px;font-size:11px}.legend span:first-child{color:#79e0ad}.legend span:last-child{color:#79b9ff}.footer{margin-top:14px}#databases{display:grid;grid-template-columns:repeat(auto-fit,minmax(min(100%,210px),1fr));gap:0 18px}
@media(max-width:850px){main{padding:10px}.group-panel .actions{margin-left:0}.section-head{align-items:flex-start}.metrics{margin-left:auto}.grid{grid-template-columns:1fr}#service-table{min-width:640px}h1{font-size:17px}th,td{padding:4px 5px}}
</style></head><body><main>
<header><h1>Fiesta Lab <span class="sub">/ Control Center</span><span class="version">v0.9</span></h1><div class="actions"><span class="pill" id="link">Connexion…</span><button id="refresh">Actualiser</button><a href="/api/export" download="fiestalab-diagnostic.json">Exporter JSON</a></div></header>
<div class="group-panel"><h2>Commandes générales</h2><div class="modes" role="group" aria-label="Périmètre"><button id="mall" aria-pressed="true">Tous (12)</button><button id="mcore" aria-pressed="false">Hors zones (7)</button><button id="mzones" aria-pressed="false">Zones (5)</button></div><div class="actions"><button id="gstart" class="gstart">▶ Démarrer</button><button id="gstop" class="gstop">■ Arrêter</button><button id="grestart">↻ Redémarrer</button></div></div>
<section><div class="section-head"><h2>Services Windows</h2><div class="metrics"><span>Services : <b id="installed">—</b></span><span class="ok">Actifs : <b id="running">—</b></span><span class="bad">Arrêtés : <b id="stopped">—</b></span><span>SQL : <b id="sqlstate">—</b></span><span>Bases ONLINE : <b id="dbcount">—</b></span><span>Sessions Fiesta : <b id="sqltotal">—</b></span><span>CPU : <b id="cpu">—</b></span><span>RAM : <b id="ram">—</b></span></div></div><div id="svcerr" class="err"></div><div class="table-wrap"><table id="service-table"><thead><tr><th>Service</th><th>Démarrage Windows</th><th>PID</th><th>RAM (Mio)</th><th>CPU (%)</th><th>Écoute TCP</th><th>Actions</th></tr></thead><tbody id="services"></tbody></table></div><p class="note" id="svcdate"></p></section>
<details id="execution" open><summary>Journal d’exécution</summary><p id="groupresult" class="note" role="status"></p><p id="actionresult" class="note" role="status"></p><pre id="groupsteps">Aucune commande groupée exécutée.</pre></details>
<details open><summary>Supervision SQL et bases</summary><section><h2>SQL &amp; bases</h2><p class="note" id="sqldate"></p><div id="sqlerr" class="err"></div><div id="databases"></div><h2 style="margin-top:16px">Sessions SQL Fiesta</h2><div id="sessionerr" class="err"></div><div class="table-wrap"><table><thead><tr><th>Service</th><th>État Windows</th><th>Sessions / référence</th><th>Variation</th><th>Transport</th><th>Authentification</th></tr></thead><tbody id="sqlsessions"></tbody></table></div><p class="note">Référence observée : 405 sessions (06/12/2026). Variation depuis la dernière collecte réussie consécutive ; zéro variation ne prouve pas un blocage. Comptage par les quatre identités Windows configurées, hors CC et SSMS. Une session SQL ne prouve pas la disponibilité du jeu.</p><h2 style="margin-top:16px">Moteur SQL</h2><p id="sqlresources">—</p><p class="note">Connexion locale avec ton identité Windows. NOT_VISIBLE signifie absente ou non visible avec ces droits. ONLINE ne valide pas les procédures de jeu.</p></section></details>
<details><summary>Performance et changements de services</summary><div class="grid" style="margin-top:14px"><section><h2>Historique des ressources</h2><div class="legend"><span>CPU (%)</span><span>RAM (%)</span></div><svg id="historychart" class="history" viewBox="0 0 640 150" role="img" aria-label="Historique CPU et RAM"></svg><p class="note" id="historynote">Collecte en cours…</p></section><section><h2>Changements de services</h2><div id="events"></div><p class="note">100 derniers changements observés depuis le lancement du panneau.</p></section><section class="wide"><h2>10 processus les plus gourmands en RAM</h2><table><thead><tr><th>Processus</th><th>PID</th><th>RAM résidente (Mio)</th></tr></thead><tbody id="top"></tbody></table><p class="note">Mémoire résidente, incluant des pages éventuellement partagées. Ne pas additionner ces valeurs pour déduire la RAM totale.</p></section></div>
</details>
<details><summary>Informations de supervision</summary><p class="note">Les commandes respectent les droits et la configuration Windows. Les anciens exécutables NA2016 ne sont pas tous vérifiés et AccountLog a fait l’objet d’une détection antivirus. Aucun changement de protection ou de mode de démarrage. Running est l’état déclaré par Windows, pas une preuve de disponibilité du jeu. CPU normalisé sur tous les cœurs. Écoute TCP observée, sans test de connexion. Les mesures de la session sont collectées toutes les 10 s ; SQL toutes les 10 s (collecte indépendante, durée réelle variable). Fermer la console arrête la supervision et peut interrompre une commande.</p></details>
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
 const sr=x.services,qr=x.sql,d=fresh(sr,40),q=fresh(qr,40);
 put('svcdate',date(sr));put('sqldate',date(qr));
 put('svcerr',sr?.error||d?.portError||(sr&&!d?'Collecte indisponible ou périmée.':''));
 put('sqlerr',qr?.error||q?.error||(qr&&!q?'Collecte indisponible ou périmée.':''));
 const rows=names.map(name=>d?.services.find(s=>s.name===name)||{name});
 lastRows=rows;dataFresh=!!d;renderGroup(x.group);
 put('installed',d?rows.filter(s=>s.installed).length+'/12':'—');
 put('running',d?rows.filter(s=>s.state==='Running').length:'—');
 put('stopped',d?rows.filter(s=>s.state==='Stopped').length:'—');
 put('cpu',val(d?.cpuLoad,' %'));
 put('ram',d?((d.totalMiB-d.freeMiB)/1024).toFixed(1)+' / '+(d.totalMiB/1024).toFixed(1)+' Gio':'—');
 const sqlSvc=d?.services.find(s=>s.name==='MSSQLSERVER');
 put('sqlresources',sqlSvc?'État : '+sqlSvc.state+' · RAM : '+val(sqlSvc.ramMiB,' Mio')+' · CPU : '+val(sqlSvc.cpuPercent,' %'):'Mesures indisponibles');
 put('sqlstate',q?.connected?'Connecté':q?'Non connecté':'Non mesuré');
 put('dbcount',q?.connected?q.databases.filter(s=>s.state==='ONLINE').length+'/7':'—');
 const summary=q?.sessionSummary;
 put('sqltotal',summary?summary.total+'/'+summary.reference:'—');
 put('sessionerr',q?.sessionError||(summary?'':q?.connected?'Sessions non mesurées.':'Collecte des sessions indisponible.'));
 $('sqlsessions').replaceChildren();
 for(const [name,reference] of [['_Account',81],['_AccountLog',162],['_Character',81],['_GameLog',81]]){
   const tr=document.createElement('tr'),s=rows.find(v=>v.name===name),r=summary?.rows.find(v=>v.name===name);
   cell(tr,name);
   cell(tr,({Running:'Actif',Stopped:'Arrêté','Start Pending':'Démarrage…','Stop Pending':'Arrêt…',Missing:'Non installé'})[s?.state]||s?.state||'—');
   cell(tr,r?r.count+'/'+reference:'—',r&&r.count<reference?'warn':'');
   cell(tr,r?.delta==null?'—':(r.delta>0?'+'+r.delta:String(r.delta)),r?.delta>0?'ok':r?.delta<0?'warn':'');
   cell(tr,r?.transport.join(', ')||'—');
   cell(tr,r?.auth.join(', ')||'—');
   $('sqlsessions').append(tr);
 }
 $('services').replaceChildren();
 for(const s of rows){
   const tr=document.createElement('tr');
   const label={Running:'Actif',Stopped:'Arrêté','Start Pending':'Démarrage…','Stop Pending':'Arrêt…',Missing:'Non installé'}[s.state]||s.state||'Inconnu';
   if(s.name==='_Zone0')tr.className='zone-first';
   cell(tr,s.name,s.state==='Running'?'ok':s.state==='Stopped'?'bad':s.state?.includes('Pending')?'warn':'muted');
   tr.children[0].title=label;
   tr.children[0].setAttribute('aria-label',s.name+' : '+label);
   cell(tr,s.mode==='Disabled'?'Désactivé':s.mode==='Manual'?'Manuel':s.mode==='Auto'?'Automatique':val(s.mode),s.mode==='Disabled'?'warn':'');
   const active=s.state==='Running';
   cell(tr,active?(s.pid||'—'):'—');cell(tr,active?val(s.ramMiB):'—');cell(tr,active?val(s.cpuPercent):'—');cell(tr,active?(d?.portError?'Non mesuré':s.listeners?.join(', ')||'—'):'—');
   const a=document.createElement('td');const controls=document.createElement('div');controls.className='service-buttons';
   const verb=s.state==='Running'?'stop':'start';
   for(const action of [verb,'restart']){
     const why=individualReason(s,action);
     const label={start:'Démarrer',stop:'Arrêter',restart:'Redémarrer'}[action];
     const btn=document.createElement('button');btn.className=action;btn.disabled=!!why;btn.title=why||label+' '+s.name;btn.setAttribute('aria-label',label+' '+s.name);btn.setAttribute('type','button');
     const wrap=document.createElement('span');wrap.title=btn.title;
     btn.append(actionIcon(action));btn.onclick=()=>serviceAction(action,s.name);wrap.append(btn);controls.append(wrap);
   }
   a.append(controls);tr.append(a);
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
let actionBusy=false,groupBusy=false,groupSubmitting=false,dataFresh=false,mode='all',lastRows=[];
const groups={all:names,core:names.slice(0,7),zones:names.slice(7)};
function actionIcon(action){
 const ns='http://www.w3.org/2000/svg',svg=document.createElementNS(ns,'svg');svg.setAttribute('viewBox','0 0 24 24');svg.setAttribute('aria-hidden','true');
 const path=document.createElementNS(ns,'path');path.setAttribute('d',action==='start'?'M8 5L19 12 8 19Z':action==='stop'?'M6 6H18V18H6Z':'M20 7V12H15 M20 12A8 8 0 1 1 17.7 6.3');
 if(action!=='restart')path.setAttribute('fill','currentColor');svg.append(path);return svg;
}
function lockedReason(){return actionBusy||groupBusy||groupSubmitting?'Commande en cours':!dataFresh?'État des services indisponible':''}
function individualReason(s,action){
 const locked=lockedReason();if(locked)return locked;
 if(!s.installed)return 'Service absent ou état inconnu';
 if(action==='start'&&s.state==='Running')return 'Déjà actif';
 if(action==='stop'&&s.state==='Stopped')return 'Déjà arrêté';
 return '';
}
function groupReason(action){
 const locked=lockedReason();if(locked)return locked;
 const rows=groups[mode].map(n=>lastRows.find(s=>s.name===n));
 if(action==='stop'&&rows.every(s=>s?.state==='Stopped'))return 'Tous les services sont arrêtés';
 if(action==='start'&&rows.every(s=>s?.state==='Running'))return 'Tous les services de ce groupe sont déjà actifs';
 return '';
}
function updateGroupControls(){
 for(const [id,m] of [['mall','all'],['mcore','core'],['mzones','zones']]){const e=$(id);e.setAttribute('aria-pressed',String(m===mode));e.disabled=actionBusy||groupBusy||groupSubmitting;}
 for(const [id,action] of [['gstart','start'],['gstop','stop'],['grestart','restart']]){const e=$(id),why=groupReason(action);e.disabled=!!why;e.title=why||e.textContent;}
}
function selectMode(m){if(!groups[m])return;mode=m;updateGroupControls();}
function renderGroup(g){
 if(g){groupBusy=!!g.running;put('groupresult',g.message||'');put('groupsteps',(g.steps||[]).join('\\n')||'Aucune commande groupée exécutée.');}
 updateGroupControls();
}
$('mall').onclick=()=>selectMode('all');$('mcore').onclick=()=>selectMode('core');$('mzones').onclick=()=>selectMode('zones');
async function groupAction(action){
 const label={start:'Démarrer',stop:'Arrêter',restart:'Arrêter puis démarrer'}[action];
 if(!label||groupReason(action))return;
 const chosen=groups[mode];
 const warning=mode==='core'&&action!=='start'&&lastRows.some(s=>s.name.startsWith('_Zone')&&s.state==='Running')?' Des zones sont encore actives. Les conséquences applicatives restent à vérifier.':'';
 if(!confirm(label+' : '+chosen.join(', ')+' ?'+warning))return;
 groupSubmitting=true;updateGroupControls();document.querySelectorAll('#services button').forEach(b=>b.disabled=true);
 $('execution').open=true;
 try{
  const r=await fetch('/api/group/'+action+'/'+mode,{method:'POST',headers:{'X-Fiesta-Token':'__ACTION_TOKEN__'},cache:'no-store'});
  const x=await r.json().catch(()=>({}));put('groupresult',x.message||('HTTP '+r.status));if(r.ok)groupBusy=true;
 }catch(e){put('groupresult','Résultat non confirmé : '+e.message+' ; vérifier les états.');}
 finally{groupSubmitting=false;updateGroupControls();refresh();}
}
$('gstart').onclick=()=>groupAction('start');$('gstop').onclick=()=>groupAction('stop');$('grestart').onclick=()=>groupAction('restart');
updateGroupControls();
async function serviceAction(action,name){
 const label={start:'Démarrer',stop:'Arrêter',restart:'Redémarrer'}[action];
 if(!label||!names.includes(name)||individualReason(lastRows.find(s=>s.name===name)||{},action)||!confirm(label+' '+name+' ?'+(action==='stop'?'':' Les protections et autorisations Windows restent applicables.')))return;
 actionBusy=true;updateGroupControls();document.querySelectorAll('#services button').forEach(b=>b.disabled=true);
 $('execution').open=true;
 put('actionresult','Demande en cours : '+name);
 try{
   const r=await fetch('/api/service/'+action+'/'+name,{method:'POST',headers:{'X-Fiesta-Token':'__ACTION_TOKEN__'},cache:'no-store'});
   const x=await r.json().catch(()=>({}));put('actionresult',x.message||('HTTP '+r.status+' : vérifier l’état avant de réessayer.'));if(r.ok)groupBusy=true;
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
        group = re.fullmatch(r"/api/group/(start|stop|restart)/(all|core|zones)", self.path)
        if group:
            action, mode = group.groups()
            selected = GROUPS[mode]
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
        with group_lock:
            group_state.update(running=True, message="Commande acceptée : " + action + " " + name, steps=[])
        try:
            threading.Thread(target=run_group, args=(action, [name], True), daemon=True).start()
        except Exception:
            with group_lock:
                group_state.update(running=False, message="Impossible de lancer la commande.")
            action_lock.release()
            self.action_response(500, "Impossible de lancer la commande.")
            return
        self.action_response(202, "Commande acceptée ; suivre le journal.")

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
    for args in [("services", SERVICE_PS, 10, 25), ("sql", SQL_PS, 10, 15)]:
        threading.Thread(target=worker, args=args, daemon=True).start()
    print(f"Fiesta Lab Control Center v0.9 — backend http://{HOST}:{PORT}\\nCtrl+C pour quitter. Commandes individuelles et groupées selon les droits Windows.")
    try:
        server.serve_forever()
    except KeyboardInterrupt:
        pass
    finally:
        stop.set()
        server.server_close()

if __name__ == "__main__":
    main()
