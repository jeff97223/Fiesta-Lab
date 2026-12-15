"""Exercise the actual packaged ServerHost startup/stop, and standalone LoginHost.
The --check-play-host path shares --play composition, listeners and actors,
but uses temporary saves, ephemeral ports, and an automatic clean cancellation.
No client authentication is attempted.
"""
import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile

server, shine, login = map(lambda value: str(Path(value).resolve()), sys.argv[1:])
with tempfile.TemporaryDirectory(prefix="fiesta-host-diagnostics-") as temp:
    root = Path(temp)
    env = dict(os.environ, FIESTALAB_LOG_DIR=str(root), FIESTALAB_LOGIN_DIAGNOSTICS="0")
    for command, expected in [
        ([server, "--check-play-host", shine], "PASS diagnostic host: listeners and map actors stopped."),
        (["dotnet", login, "--check-protocol"], "NA2016 protocol table verified"),
    ]:
        before = set(root.iterdir())
        p = subprocess.run(command, env=env, text=True, capture_output=True, timeout=90)
        if p.returncode or expected not in p.stdout:
            raise RuntimeError(f"Host diagnostic failed: {p.returncode}\n{p.stdout}\n{p.stderr}")
        runs = set(root.iterdir()) - before
        assert len(runs) == 1, runs
        run = runs.pop()
        assert "Logs: " + str(run) in p.stdout
        assert (run / ".completed").is_file()
        assert (run / "server_0001.log").is_file()
        assert (run / "errors_0001.log").is_file()
        events = [json.loads(line) for part in sorted(run.glob("events_*.jsonl")) for line in part.read_text(encoding="utf-8").splitlines()]
        assert events[0]["message"] == "run.started"
        assert events[-1]["message"] == "run.stopped"
        assert [e["run_sequence"] for e in events] == list(range(1, len(events) + 1))
        assert events[-1]["data"]["dropped_events"] == 0
        if "--check-play-host" in command:
            assert {e["component"] for e in events if e["message"] == "Listening"} == {"Login", "WorldManager", "Zone"}
        print("PASS automatic diagnostics and completed run: " + Path(command[0]).name)
