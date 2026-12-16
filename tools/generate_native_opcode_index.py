"""Generate the metadata-only NA2016 index from the reviewed local client header.
No original binaries, code bodies, payloads or credentials are distributed.
Usage: python tools/generate_native_opcode_index.py <Fiesta2.bin.h> <output-directory>
"""
import hashlib
from pathlib import Path
import re
import sys

source = Path(sys.argv[1]).read_bytes()
digest = hashlib.sha256(source).hexdigest()
assert digest == "9cc2ab7b1f50a7311b444c35a676e71cbcd48ed5f297c2df9c69314cfbd2744a"
text = source.decode("utf-8", errors="replace")
dept = re.search(r"typedef enum PROTOCOL_COMMAND\s*\{(.*?)\}", text, re.S)
depts = {name[3:]: int(value) for name, value in re.findall(r"(NC_\w+)\s*=\s*(\d+)", dept[1])}
prefixes = sorted(depts, key=len, reverse=True)
blocks = [b for b in re.finditer(r"typedef enum ([A-Za-z0-9_]+)\s*\{(.*?)\}", text, re.S)
          if b[1].startswith("PROTOCOL") and re.search(r"NC_\w+\s*=\s*\d+", b[2])]
assert len(blocks) == 50
all_ids = set()
for part, group, span in [("a", blocks[:25], "1-25"), ("b", blocks[25:], "26-50")]:
    index = {}
    for block in group:
        if block[1] == "PROTOCOL_COMMAND":
            continue
        for name, value in re.findall(r"(NC_\w+)\s*=\s*(\d+)", block[2]):
            prefix = next((p for p in prefixes if name.startswith("NC_" + p + "_")), None)
            if prefix is None or int(value) > 1023:
                continue
            opcode = (depts[prefix] << 10) | int(value)
            names = index.setdefault(opcode, [])
            if name not in names:
                names.append(name)
    all_ids.update(index)
    lines = [f"# Fiesta2.bin.h SHA256 {digest}; blocks {span}"]
    lines += [f"{opcode:04X}\t" + ";".join(names) for opcode, names in sorted(index.items())]
    Path(sys.argv[2], f"na2016-opcodes-{part}.tsv").write_text("\n".join(lines)+"\n", encoding="utf-8", newline="\n")
assert len(all_ids) == 2814
