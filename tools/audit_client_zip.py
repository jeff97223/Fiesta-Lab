"""Read-only P1 client ZIP comparison; never extracts or executes archive entries."""
import argparse
import hashlib
import json
from pathlib import Path
import zipfile

REFERENCE = "01196b20abe4fb542ee8c4685f57224ef29051b2bf24196eed80a9b2a95ae4fb"
MANIFEST = Path(__file__).resolve().parents[1] / "tests/FiestaLab.WorldManagerChecks/na2016-zone-files.txt"


def digest(stream, size):
    sha = hashlib.sha256()
    git = hashlib.sha1(f"blob {size}\0".encode())
    total = 0
    for chunk in iter(lambda: stream.read(1024 * 1024), b""):
        total += len(chunk)
        if total > size:
            raise ValueError("Entry exceeds declared size")
        sha.update(chunk)
        git.update(chunk)
    if total != size:
        raise ValueError("Entry truncated")
    return sha.hexdigest(), git.hexdigest()


def audit(path, manifest, reference=REFERENCE):
    rows = [line.split() for line in manifest.read_text(encoding="utf-8").splitlines() if line.strip()]
    names = [name.rsplit("/", 1)[-1].casefold() for _, _, name in rows]
    if len(rows) != 49 or len(set(names)) != 49:
        raise ValueError("Expected 49 unique reference table names")
    with zipfile.ZipFile(path) as archive:
        entries = {}
        for entry in archive.infolist():
            if not entry.is_dir():
                key = entry.filename.replace("\\", "/").casefold()
                entries.setdefault(key, []).append(entry)
        binaries = [e for k, es in entries.items() if k.rsplit("/", 1)[-1] == "fiesta.bin" for e in es]
        if len(binaries) != 1:
            raise ValueError(f"Expected exactly one Fiesta.bin; found {len(binaries)}")
        binary = binaries[0]
        if not 0 < binary.file_size <= 64 * 1024 * 1024:
            raise ValueError("Unexpected executable size")
        with archive.open(binary) as stream:
            sha, _ = digest(stream, binary.file_size)
        root = binary.filename.replace("\\", "/").casefold().removesuffix("fiesta.bin") + "ressystem/"
        results = []
        for expected, size_text, name in rows:
            size = int(size_text)
            if not 0 < size <= 16 * 1024 * 1024:
                raise ValueError("Invalid manifest size")
            # Original client flattens server View/ tables; do not silently pick duplicates.
            keys = {root + name.casefold(), root + name.rsplit("/", 1)[-1].casefold()}
            candidates = [e for key in keys for e in entries.get(key, [])]
            result = {"name": name, "status": "missing" if not candidates else "ambiguous"}
            if len(candidates) == 1:
                entry = candidates[0]
                result.update(path=entry.filename, size=entry.file_size)
                result["status"] = "size_mismatch"
                if entry.file_size == size:
                    with archive.open(entry) as stream:
                        _, git = digest(stream, size)
                    result.update(git_blob_sha1=git, status="match" if git == expected else "hash_mismatch")
            results.append(result)
    return {"client": {"path": binary.filename, "size": binary.file_size, "sha256": sha, "matches_reference": sha == reference},
            "matching_tables": sum(r["status"] == "match" for r in results), "tables": results}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("archive", type=Path)
    parser.add_argument("--manifest", type=Path, default=MANIFEST)
    args = parser.parse_args()
    report = audit(args.archive, args.manifest)
    print(json.dumps(report, indent=2, ensure_ascii=False))
    return 0 if report["client"]["matches_reference"] and report["matching_tables"] == 49 else 1


if __name__ == "__main__":
    raise SystemExit(main())
