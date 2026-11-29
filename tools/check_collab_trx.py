"""Reject absent, skipped or failing cases in the synthetic format baseline."""
import sys
import xml.etree.ElementTree as ET
for path, minimum in [(sys.argv[1], 8), (sys.argv[2], 20)]:
    counters = ET.parse(path).getroot().find(".//{*}ResultSummary/{*}Counters")
    if counters is None:
        raise SystemExit(f"Missing counters: {path}")
    print(path, counters.attrib)
    total, executed, passed, failed = (int(counters.get(k, "0")) for k in ("total", "executed", "passed", "failed"))
    if total < minimum or executed != total or passed != total or failed:
        raise SystemExit(f"Failed completeness gate: {path}")
    print(f"{passed}/{total} passed")
