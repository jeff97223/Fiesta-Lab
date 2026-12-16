#!/usr/bin/env python3
"""Exercise ServerHost's actual play startup, using ephemeral listener ports."""
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile

host = [sys.argv[1], str(Path(sys.argv[2]).resolve())]
shine = Path(sys.argv[3]).resolve()
env = os.environ.copy()
env.pop("FIESTALAB_MAPS", None)

with tempfile.TemporaryDirectory(prefix="fiestalab-map-isolation-") as tmp:
    copy = Path(tmp, "Shine")
    shutil.copytree(shine, copy)

    def start(config=None):
        local = env.copy()
        log = Path(tmp, "logs")
        if log.exists():
            shutil.rmtree(log)
        local["FIESTALAB_LOG_DIR"] = str(log)
        if config is not None:
            local["FIESTALAB_MAPS"] = config
        run = subprocess.run(host + ["--check-play-host", str(copy)], env=local,
                             cwd=tmp, capture_output=True, text=True, timeout=120)
        output = run.stdout + run.stderr
        print(output, end="")
        events = [json.loads(line) for path in log.rglob("events_*.jsonl")
                  for line in path.read_text(encoding="utf-8-sig").splitlines()]
        errors = "\n".join(p.read_text(encoding="utf-8-sig") for p in log.rglob("errors_*.log"))
        return run.returncode, output, events, errors

    # Existing file: discovery accepts it; only genuine warm-up detects corruption.
    Path(copy, "BlockInfo", "RouCos01.shbd").write_bytes(b"invalid")
    rc, output, events, errors = start()
    assert rc == 0 and "RouCos01 (map " in output and "MISSING_DATA" in output
    assert "PASS diagnostic host" in output and output.count(" : port ") == 3
    assert "RouCos01" not in next(line for line in output.splitlines() if "Cartes       :" in line)
    skipped = [e for e in events if e.get("reason_code") == "MapRuntime" and e.get("gap_kind") == "MISSING_DATA"]
    assert any(e.get("map_name") == "RouCos01" and isinstance(e.get("map_id"), int)
               and e.get("exception_message") == "Invalid bitmap envelope" for e in skipped), skipped
    assert any(e.get("reason_code") == "PortalRuntime" and e.get("gap_kind") == "MISSING_DATA"
               and e.get("data", {}).get("link_id") is not None for e in events)
    rc, output, events, errors = start("RouN,RouCos01")
    assert rc != 0 and " : port " not in output
    assert "PreparationFailed" in errors and "Invalid bitmap envelope" in errors and "map_name=RouCos01" in errors
    Path(copy, "BlockInfo", "RouN.shbd").write_bytes(b"invalid")
    rc, output, events, errors = start()
    assert rc != 0 and " : port " not in output
    assert "PreparationFailed" in errors and "Invalid bitmap envelope" in errors and "map_name=RouN" in errors
print("PASS: optional map isolated, explicit selection and starter fail closed")
