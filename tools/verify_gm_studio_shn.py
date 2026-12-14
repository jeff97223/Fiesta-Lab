"""Run against the owner's LOCAL V13.3 archive; never upload game data to CI.
Usage: python tools/verify_gm_studio_shn.py PATH_TO_V13_3.zip PATH_TO_CHECKS_DLL_OR_EXECUTABLE
"""
import hashlib
import json
import pathlib
import sqlite3
import subprocess
import sys
import tempfile
import zipfile

archive, dll = map(pathlib.Path, sys.argv[1:])
dll = dll.resolve()
expected = "1fb06d2766c9e95cc61be9da7065dbde179f93858bc9f72d0f68ceea00b33e39"
assert hashlib.sha256(archive.read_bytes()).hexdigest() == expected, "Not the approved V13.3 archive"
def quote(s):
    return '"' + s.replace('"', '""') + '"'

with zipfile.ZipFile(archive) as z, tempfile.TemporaryDirectory() as temp:
    assert z.testzip() is None
    temp = pathlib.Path(temp)
    db = temp / "catalogue.sqlite"
    db.write_bytes(z.read("NA2016_SHN.sqlite"))
    conn = sqlite3.connect(db.as_uri() + "?mode=ro", uri=True)
    tables = {r[0] for r in conn.execute("select name from sqlite_master where type='table'")}
    seen, matched = set(), set()
    files = rows = cells = compared_rows = compared_cells = 0
    for member in z.namelist():
        if not member.lower().endswith(".shn"):
            continue
        name = pathlib.PurePosixPath(member).stem
        raw = z.read(member)
        digest = hashlib.sha256(raw).hexdigest()
        if (name, digest) in seen:
            continue
        seen.add((name, digest))
        path = temp / (name + ".shn")
        path.write_bytes(raw)
        command = ["dotnet", str(dll)] if dll.suffix == ".dll" else [str(dll)]
        output = subprocess.run(command + ["dump", str(path)],
                                capture_output=True, text=True, encoding="utf-8", check=True)
        lines = output.stdout.splitlines()
        meta = json.loads(lines[0])
        assert meta["Sha256"] == digest
        assert meta["UnverifiedColumns"] == 0, (name, meta)
        values = [json.loads(line) for line in lines[1:]]
        assert len(values) == meta["Records"]
        cols = len(meta["Columns"])
        assert all(len(row) == cols for row in values)
        assert hashlib.sha256(path.read_bytes()).hexdigest() == digest
        files += 1
        rows += len(values)
        cells += len(values) * cols
        if name in tables:
            assert name not in matched, "Divergent same-name source requires explicit mapping"
            matched.add(name)
            old = conn.execute(f"select * from {quote(name)} order by rowid").fetchall()
            assert len(old) == len(values), name
            skip = int(name in ("MapWayPoint", "MapLinkPoint"))
            for i, (actual, historical) in enumerate(zip(values, old)):
                if skip:
                    assert historical[0] == i
                assert len(historical) == cols + skip, name
                for j, (a, b) in enumerate(zip(actual, historical[skip:])):
                    assert a == b, (name, i + 1, j + 1, a, b)
            compared_rows += len(values)
            compared_cells += len(values) * cols
        if name == "ItemInfo":
            assert any(r[0] == 1250 and "ShortBow" in r and "Short Bow" in r for r in values)
        path.unlink()
        print(f"PASS {name}: {len(values)} rows, {cols} columns", flush=True)
    assert (files, rows, cells, len(matched), compared_rows, compared_cells) == (
        100, 152431, 2813377, 81, 109471, 2203214)
    print(f"PASS {files} SHN / {rows} rows / {cells} cells; {len(matched)} SQLite tables / "
          f"{compared_cells} values identical")
    conn.close()
