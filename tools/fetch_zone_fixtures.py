"""Fetch only the pinned reviewed NA2016 data used in Zone compatibility tests."""
from concurrent.futures import ThreadPoolExecutor
from hashlib import sha1
from pathlib import Path
import re
import urllib.request

ROOT = Path(".upstream/na2016-fixture")
BASE = "https://raw.githubusercontent.com/FiestaHeroes/NA2016/e796e73a3821905f8a3a76889c1c1cc134631441/Server/9Data/Shine/"
MANIFEST = Path("tests/FiestaLab.WorldManagerChecks/na2016-zone-files.txt")

def fetch(row, root=ROOT):
    digest, size_text, name = row.split()
    size = int(size_text)
    if not re.fullmatch(r"[a-zA-Z0-9_]+(?:/[a-zA-Z0-9_]+)?\.(?:shn|txt|shbd)", name) or not re.fullmatch(r"[0-9a-f]{40}", digest) or not 36 < size <= 16*1024*1024:
        raise ValueError("Invalid fixture manifest")
    path = root / name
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
fetch("b6ecbbe8c40ae0627e8da7b0095beeff9ab7f0b0 81902 ActiveSkillGroup.shn")
print("Reviewed native active skill groups verified")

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
fetch("09753c755f0f3bc49950fa8d0630034c475a8d5e 1193 World/ItemUseFunction.txt")
fetch("654387af63062b0663c0bb065d0329a15e22daca 21676 ItemUseEffect.shn")
print("Reviewed native item use effects verified")

# All original ordinary item/weapon/title merchant tables matched to NPC.txt.
ordinary_merchant_rows = [
    "66f85e503b2456cf2c0f02f80218474c984b2092 1799 NPCItemList/AdlAertsina.txt",
    "1479907e4b3618c5eb3a75c5e5644f9856c213c7 1569 NPCItemList/AdlLoussier.txt",
    "77cdfe90a5fbaff6742e6d82a98e55c50469f5a1 2010 NPCItemList/AdlSmithAlexia.txt",
    "0a78021ee1757bda480deddfdb50f18a31c14a89 1278 NPCItemList/AlruinItemMctGeric.txt",
    "19395670bbe62b6cf475e26cfaa9d2f0d31177c5 3416 NPCItemList/AlruinSmithMacurdos.txt",
    "572e6b1df0acb7b0abb8ae2d67bae3eb1ea74265 1229 NPCItemList/BeraGuardArcher.txt",
    "f6c3a27b3fba4b1a3f4b2a4052646ee04d45e089 518 NPCItemList/BeraItemEdmong.txt",
    "d056d75aa8a200da19ee9c5b700d2d93b017a2a1 607 NPCItemList/BeraItemMilly.txt",
    "872e425546b25127f6e69925ae8f3c68d8d946b3 3227 NPCItemList/BeraSmithMcDilan.txt",
    "dab32ca1e2ae331aeb9d300757e5a5faf05433b6 1566 NPCItemList/Chaoming.txt",
    "3dd9732e760558485ae91db4daf8d7ec073bc096 410 NPCItemList/Daliy_Merchant.txt",
    "1c1ecbc867c9a23e9492f5f77d91178b0a2c94d6 392 NPCItemList/Egg_Digger.txt",
    "4906d1275821d577e76d2da7f8c804b1c439fb10 1995 NPCItemList/EldArcGuard03.txt",
    "0f114b8f514d599c2f48e49d7aaefe241855c696 812 NPCItemList/EldFurnitureForestTall.txt",
    "395f0cc06295eaf3986326d89b59b1047b62a676 572 NPCItemList/EldItemMctKenton.txt",
    "dc93d85449e420e361595b3668e689f2d675b237 597 NPCItemList/EldItemMctNina.txt",
    "2d4f7891252e6e4dcc1cc7e3d10dff19c705a803 4808 NPCItemList/EldSmithKarls.txt",
    "2f18b6c1653e4158c062ffded04b799f0fb0f308 1126 NPCItemList/EldWeaponTitleMctBran.txt",
    "a3cf8be5f019cb97d654eb9f97573b94031b2f2d 561 NPCItemList/GB_MasterRoan.txt",
    "0533108f62e09bf1e10e3dd0e2e6772eef9f1162 3061 NPCItemList/HednisSmithRohan.txt",
    "58fc142fe60ebfaef087e3cbe9e9871406d59d1a 3927 NPCItemList/IM_Arena01.txt",
    "adc643795ff7b6f067f589dd9cb3623710a5965f 5154 NPCItemList/IM_Arena02.txt",
    "d88856249dcce15bac45d4eadc34c2255e2b814d 363 NPCItemList/IM_Arena_TE.txt",
    "600ca866cf101819805a8045585ae38ed9a733aa 518 NPCItemList/ItemMctJelluin.txt",
    "b7b55d0aa8a399c4f36f97e44f0d4372a16779f9 379 NPCItemList/KQSpring_Bman.txt",
    "b7b55d0aa8a399c4f36f97e44f0d4372a16779f9 379 NPCItemList/KQSpring_Rman.txt",
    "87f941b0f12d164225f8b0d424bdb716ddd06631 1478 NPCItemList/LC_MachineBlue.txt",
    "f8dd6eb215bb2866769e691b8cc841fd34d501a6 1478 NPCItemList/LC_MachineRed.txt",
    "e334f3fc5d2eb8ab6069153ad9dc3654bdfee713 405 NPCItemList/MineDigger.txt",
    "f55aab66ded633943828411fb035f1f3219ad208 810 NPCItemList/RouFurnitureForestTom.txt",
    "1f35b559f2b0efe26597ad51f93233f9ef4a94f6 551 NPCItemList/RouItemMctPey.txt",
    "18782b70ab29a746effef410e993423975614fee 3023 NPCItemList/RouSmithJames.txt",
    "394069529aeb56276bbf0a558f362fcb8bd602b1 1387 NPCItemList/RouT_Smith.txt",
    "ac0445accff17b21525ad96d520b7c286902d39f 903 NPCItemList/RouWeaponTitleMctZach.txt",
    "9de4c8981d4c37dfb5ac217cf2c5d340e4df6780 1200 NPCItemList/SD_Futureming.txt",
    "45ac73e50b026664bac109c2e8adb627de94f2b9 753 NPCItemList/UrgSwaItemMct.txt",
    "2fdfc645b465a127279b84e9efe79533e4305270 812 NPCItemList/UruFurnitureForestTeem.txt",
    "45ac73e50b026664bac109c2e8adb627de94f2b9 753 NPCItemList/UruItemMctVellon.txt",
    "5533785eaabbf569078557a24f2dc0fd1bf727cc 2854 NPCItemList/UruSmithHans.txt",
    "ebd4c6dd07666fc247f558db8edf19be3bc8813a 419 NPCItemList/WeddingDreian.txt",
]
with ThreadPoolExecutor(max_workers=4) as pool:
    list(pool.map(fetch, ordinary_merchant_rows))
print("40 reviewed ordinary NPC merchant tables verified")

# Abnormal state gameplay tables; keep the existing 49-checksum contract.
fetch("4d96d5cb196e3924a46fd6e4253b7c5d110b9533 227223 AbState.shn")
fetch("37f252a459e5ad454209943a9ddfae612ae359fa 166157 SubAbState.shn")
print("Reviewed abnormal state definitions and strength rows verified")
fetch("8676b67153ba740a2623f570f9fcb591a4cece80 312 AbStateSaveTypeInfo.shn")
print("Reviewed abnormal state save policies verified")

# Native equipment placement/conflict authority, server-only (not a client checksum).
fetch("9e2a598da3484545b5681eb154ca824b136b8d7b 3360780 ItemInfoServer.shn")
fetch("b682a2ec51e99e2146296acdb49e873771014986 2562 ItemServerEquipTypeInfo.shn")
print("Reviewed native item equip authority verified")

# Bracelet upgrade profile, server-only; level zero is not zero bonus.
fetch("faaf8d01906ed9af9ac15ded9ed101efc4dababc 1888 BRAccUpgradeInfo.shn")
print("Reviewed native bracelet level-zero profiles verified")

# Fixed grade options, server-only; not per-instance random options.
fetch("cd6c1dfbae976ce9512a887af4c6f87a5f221bc6 247796 GradeItemOption.shn")
print("Reviewed native grade item options verified")

# Server-only relations for circular field skill admission and PvE targeting.
fetch("339623407a413cd3fd6af98a9df9ca6f8f2745d7 6956 AreaSkill.shn")
fetch("5ef417746777ee788d58b1c72571a33d82acd521 8452 MultiHitType.shn")
fetch("27b7237d83d5226f6cb8db5a4e8a67ce47dfd793 460 ToggleSkill.shn")
fetch("474652e25d5cee43405bbc280cd5689c9ca164c3 303 MobKillAble.shn")

# Server-only mounted movement formulas; Riding.shn is already in the 49 client checks.
fetch("f5bc48941f476362d34afa1abef4d2d8b1edd739 24933 MoverMain.shn")
fetch("8fc72d084bd44fd9b1a8bb2f386e9e43d4791f45 962 MoverUpgradeEffect.shn")
fetch("5ad18f6d2504d870d8f897fc41873a09ac8f2767 132 RareMoverSubRate.shn")

# Native normal-attack movement capability, server-only.
fetch("625788a26527e55d0c7ba51db3557d2975519dac 598 WeaponAttrib.shn")

# Independent map-discovery fixture: do not expand the historical four-map package
# checks, nor the native 49-file checksum contract.
EXTRA_MAP = ROOT.with_name("na2016-extra-map")
fetch("6d0d8629e1475918b66158d029273b5cebc3f5f3 22703 MobRegen/RouCos03.txt", EXTRA_MAP)
fetch("5c7b89fc409351e4b37096ca485409e786b0d952 2097160 BlockInfo/RouCos03.shbd", EXTRA_MAP)

# Native passive triggers, server-only; used to distinguish conditional
# abnormal-state entries from the implemented permanent MaxSP projection.
fetch("29640121d9795fb9b03aba2c881d3fa3d3d15c34 1500 PSkillSetAbstate.shn")

# Advanced classes used by the native Cure/Dispel TCP fixture.
fetch("744e2147ffd02251cde218653c2ef55f25d2f896 22117 World/ParamHighClericServer.txt")
fetch("58ccac4512a3393a0a6dcfa054744a52a45a1716 22073 World/ParamWizMageServer.txt")
fetch("5d08373b2778f0da8fed6a1a9671600ea8bd9334 22487 World/ParamChaserServer.txt")

# Original Cleric promotions for native passive support checks.
fetch("65a13f52ca1d4e1d5b3d3ffce8b5d34ad7ebe1ab 22117 World/ParamGuardianServer.txt")
fetch("28a4b6c19460d033a17ddb09fed5343f2d6914cf 22117 World/ParamHolyKnightServer.txt")
