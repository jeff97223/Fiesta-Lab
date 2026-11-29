"""Summarize selected upstream xUnit cases; reject empty/skipped/failed runs."""
import sys
from pathlib import Path
import xml.etree.ElementTree as ET
p = Path(sys.argv[1])
root = ET.parse(p).getroot()
c = root.find(".//{*}ResultSummary/{*}Counters")
if c is None:
    raise SystemExit("Missing TRX counters")
print("TRX:", " ".join(f"{k}={v}" for k, v in c.attrib.items()))
total = int(c.get("total", "0"))
executed = int(c.get("executed", "0"))
passed = int(c.get("passed", "0"))
failed = int(c.get("failed", "0"))
if total < 302 or executed != total or passed != total or failed:
    raise SystemExit("Selected baseline incomplete or failing (minimum 302 executed, all pass)")
print(f"Emu Zone baseline: {passed}/{total} passed; no omitted cases in this selected run")
