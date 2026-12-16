"""Exercise actual packaged ServerHost startup/stop and standalone LoginHost.
The --check-play-host path shares --play composition, listeners and actors,
but uses temporary saves, ephemeral ports, no admission provider and clean cancellation.
Only an unauthenticated loopback connection is made, with no credential data.
"""
import json
import os
from pathlib import Path
import socket
import subprocess
import sys
import tempfile
import time

server, shine, login = map(lambda value: str(Path(value).resolve()), sys.argv[1:])

def read_events(run):
    result = []
    for part in sorted(run.glob("events_*.jsonl")):
        try:
            for line in part.read_text(encoding="utf-8").splitlines():
                try:
                    result.append(json.loads(line))
                except json.JSONDecodeError:
                    # An in-progress write can be observed before the final LF.
                    continue
        except (OSError, UnicodeDecodeError):
            continue
    return result

def validate(run, stdout):
    assert "Logs: " + str(run) in stdout, stdout
    assert (run / ".completed").is_file()
    assert (run / "server_0001.log").is_file()
    assert (run / "errors_0001.log").is_file()
    events = [json.loads(line) for part in sorted(run.glob("events_*.jsonl")) for line in part.read_text(encoding="utf-8").splitlines()]
    assert events[0]["message"] == "run.started"
    assert events[-1]["message"] == "run.stopped"
    assert [e["run_sequence"] for e in events] == list(range(1, len(events) + 1))
    assert events[-1]["data"]["dropped_events"] == 0
    return events

with tempfile.TemporaryDirectory(prefix="fiesta-host-diagnostics-") as temp:
    root = Path(temp) / "runs"
    root.mkdir()
    env = dict(os.environ, FIESTALAB_LOG_DIR=str(root), FIESTALAB_LOGIN_DIAGNOSTICS="0")
    # Discovery can print one diagnostic per unmounted field before opening
    # listeners. A Windows stdout pipe fills while the probe is still waiting
    # on the JSON listener event, so direct child output to files instead.
    with tempfile.TemporaryFile() as child_stdout, tempfile.TemporaryFile() as child_stderr:
        with subprocess.Popen([server, "--check-play-host", shine], env=env, text=True, errors="replace",
                              stdin=subprocess.PIPE, stdout=child_stdout, stderr=child_stderr) as p:
            try:
                deadline = time.monotonic() + 60
                connected = False
                while time.monotonic() < deadline and p.poll() is None:
                    for run in root.iterdir():
                        ports = {e["component"]: e["data"]["local_port"] for e in read_events(run)
                                 if e["message"] == "Listening"}
                        if {"Login", "Zone"} <= ports.keys():
                            for service in ("Login", "Zone"):
                                with socket.create_connection(("127.0.0.1", ports[service]), timeout=2):
                                    pass
                            p.stdin.write("&mark lag combat\n")
                            p.stdin.flush()
                            connected = True
                            break
                    if connected:
                        break
                    time.sleep(0.03)
                if connected:
                    p.communicate(timeout=15)
            finally:
                if p.poll() is None:
                    p.kill()
                    p.wait()
            child_stdout.seek(0)
            child_stderr.seek(0)
            stdout = child_stdout.read().decode("utf-8", errors="replace")
            stderr = child_stderr.read().decode("utf-8", errors="replace")
            if not connected:
                raise RuntimeError(f"No live login listener observed ({p.returncode})\n{stdout[-4000:]}\n{stderr[-4000:]}")
            if p.returncode or "PASS diagnostic host: listeners and map actors stopped." not in stdout:
                raise RuntimeError(f"Host diagnostic failed: {p.returncode}\n{stdout[-4000:]}\n{stderr[-4000:]}")
    runs = list(root.iterdir())
    assert len(runs) == 1, runs
    events = validate(runs[0], stdout)
    assert {e["component"] for e in events if e["message"] == "Listening"} == {"Login", "WorldManager", "Zone"}
    messages = {e["message"] for e in events}
    assert {"LoginPeer.PeerAccepted", "LoginPeer.ProviderUnavailable", "LoginPeer.PeerFinished"} <= messages, messages
    opened = [e for e in events if e["message"] == "connection.opened"]
    assert {e["component"] for e in opened} == {"Login", "Zone"}, opened
    assert len({e["connection_id"] for e in opened}) == 2, opened
    listening = {e["component"]: e["data"]["local_port"] for e in events if e["message"] == "Listening"}
    assert all(e["local_port"] == listening[e["component"]] for e in opened), opened
    assert next(e for e in opened if e["component"] == "Zone")["session_id"] is None
    assert any(e["message"] == "incident.marker" and e["note"] == "lag combat" for e in events)
    assert (runs[0] / "run-summary.md").is_file() and (runs[0] / "unsupported.csv").is_file()
    assert "lag combat" in (runs[0] / "run-summary.md").read_text(encoding="utf-8")
    print("PASS automatic ServerHost logs, console marker, summary and graceful listener stop")

    # Verify the default path without any required logging environment variable.
    env.pop("FIESTALAB_LOG_DIR")
    default_root = Path(login).parent / "Logs"
    before = set(default_root.iterdir()) if default_root.exists() else set()
    p = subprocess.run(["dotnet", login, "--check-protocol"], env=env, text=True, errors="replace", capture_output=True, timeout=30)
    assert p.returncode == 0 and "NA2016 protocol table verified" in p.stdout, p.stderr
    runs = set(default_root.iterdir()) - before
    assert len(runs) == 1, runs
    events = validate(runs.pop(), p.stdout)
    assert any(e["message"] == "ProtocolVerified" and e["component"] == "LoginHost" for e in events)
    print("PASS standalone LoginHost automatic default log directory and completed run")
