"""Fetch only the pinned reviewed NA2016 data used in Zone compatibility tests."""
from concurrent.futures import ThreadPoolExecutor
from hashlib import sha1
from pathlib import Path
import re
import urllib.request

ROOT = Path(".upstream/na2016-fixture")
BASE = "https://raw.githubusercontent.com/FiestaHeroes/NA2016/e796e73a3821905f8a3a76889c1c1cc134631441/Server/9Data/Shine/"
MANIFEST = Path("tests/FiestaLab.WorldManagerChecks/na2016-zone-files.txt")

def fetch(row):
    digest, size_text, name = row.split()
    size = int(size_text)
    if not re.fullmatch(r"[a-zA-Z0-9]+(?:/[a-zA-Z0-9]+)?\.shn", name) or not re.fullmatch(r"[0-9a-f]{40}", digest) or not 36 < size <= 16*1024*1024:
        raise ValueError("Invalid fixture manifest")
    path = ROOT / name
    if path.exists():
        data = path.read_bytes()
    else:
        with urllib.request.urlopen(BASE + name, timeout=30) as response:
            data = response.read(size + 1)
    if len(data) != size or sha1(f"blob {size}\0".encode() + data).hexdigest() != digest:
        raise ValueError(f"Fixture mismatch: {name}")
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_bytes(data)

rows = MANIFEST.read_text().splitlines()
if len(rows) != 49 or len({r.split()[2] for r in rows}) != 49:
    raise ValueError("Expected 49 unique fixture files")
with ThreadPoolExecutor(max_workers=4) as pool:
    list(pool.map(fetch, rows))
print("49 reviewed Zone data fixtures verified")
