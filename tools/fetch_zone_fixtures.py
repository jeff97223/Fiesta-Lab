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
    if not re.fullmatch(r"[a-zA-Z0-9_]+(?:/[a-zA-Z0-9_]+)?\.(?:shn|txt)", name) or not re.fullmatch(r"[0-9a-f]{40}", digest) or not 36 < size <= 16*1024*1024:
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

# Separate creation policy fixtures; never expand the client's 49-checksum contract.
creation_rows = [
    "3c673c3367ab34807e48ab0bb2b7850038b20d62 44814 BadNameFilter.shn",
    "01ee817b58edeab5c3042c62b648273c05a1ce8b 4444 FaceInfo.shn",
    "c32c0ec88f689c1aa1cea4b6515f03019df8fdeb 2636 HairColorInfo.shn",
    "c7e83a4f1fab0b0ee901cd9c89ac44b3d8ac0386 36032 HairInfo.shn",
]
with ThreadPoolExecutor(max_workers=4) as pool:
    list(pool.map(fetch, creation_rows))
print("4 reviewed creation policy data fixtures verified")

# Server-only combat skill inputs are not part of the 49 client data checks.
with ThreadPoolExecutor(max_workers=2) as pool:
    list(pool.map(fetch, [
        "8372be77e6913a3f9619f27225a64f4c7b2c7151 224396 ActiveSkillInfoServer.shn",
        "4f46316c08020b1f1149069e7a386fa15b82ff6d 2907 UseClassTypeInfo.shn",
    ]))
print("2 reviewed combat skill data fixtures verified")

# Additional server-side inventory class mapping, not a client checksum.
fetch("4c1a926aff7dcdb9e5297c6a75af923522e59e18 1816 ClassName.shn")
print("Reviewed inventory class mapping verified")

# Server-only merchant list fixtures. Never part of the 49 client data checks.
merchant_rows = [
    "4293bc12947f74b76b30e8852106c255be034638 8774 NPCItemList/AdlSkillEdwina.txt",
    "3c169636e41b901e5a852dd2f34d6d0775a76dcb 11809 NPCItemList/AlruinSkillPaela.txt",
    "eb3fe37e623bedf4b7bce7d5c16f352186e9a1f5 9867 NPCItemList/BeraSkillHal.txt",
    "584e5085804c6e1c1f69efb1495fe8fac786d4d8 14918 NPCItemList/EldPalSkillKeest.txt",
    "cecf3fc5f7d812f166e4f1e7ae9ea6ddde5b21bd 14782 NPCItemList/EldScoSkillDeikid.txt",
    "dde279c8565baebcfc125aaf48fd8071d3daf37b 14942 NPCItemList/EldWarSkillMarty.txt",
    "dc2bb800fa43aed1085612ca8c207b7b3bfd090d 14889 NPCItemList/EldWizSkillWishis.txt",
    "a6f44385c46ddeef9b73749b33e2e8a3bd8c8955 18072 NPCItemList/HednisSkillGrunt.txt",
    "bd2302c2aed5a9467e5bb798f51477e78c761a4d 6053 NPCItemList/Joker.txt",
    "77c38f154661ec46f14b715701059d6799139ffa 10065 NPCItemList/RouSkillRubi.txt",
    "5e4977dda35093be05c45068a136b9063f7c7c98 3471 NPCItemList/RouT_Skill.txt",
    "d2922a7a751fc9ad158b3583606b71a0b13143bb 9855 NPCItemList/TempSkill.txt",
    "6df37814f98b8e54008982fadb47957bcfbcd37c 13450 NPCItemList/Tiros.txt",
    "9bc5f573310c5a79a455cfe9edf273c5f93b33f8 12315 NPCItemList/UruSkillChyburn.txt",
]
with ThreadPoolExecutor(max_workers=4) as pool:
    list(pool.map(fetch, merchant_rows))
print("14 reviewed native NPC merchant tables verified")

# Server-only item authority table; not a client checksum.
fetch("1731750c104dc32c5bd196c6258625af63d622bb 576 BelongTypeInfo.shn")
print("Reviewed native item sale authority verified")

# Server-only consumable effects, independent of the client checksum contract.
fetch("654387af63062b0663c0bb065d0329a15e22daca 21676 ItemUseEffect.shn")
print("Reviewed native item use effects verified")
