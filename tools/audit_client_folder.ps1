# Fiesta Lab M026 - read-only audit of an extracted client folder.
# Paste the entire block into PowerShell opened in the folder containing Fiesta.bin.
# Reference manifest snapshot: 13d664a1b2f4b6c23c9b4e6800bf8c508201e4ac (na2016-zone-files.txt).
& {
    $root = (Get-Location).ProviderPath
    $binary = Join-Path $root 'Fiesta.bin'
    $reference = '01196b20abe4fb542ee8c4685f57224ef29051b2bf24196eed80a9b2a95ae4fb'
    $manifest = @'
4d96d5cb196e3924a46fd6e4253b7c5d110b9533 227223 AbState.shn
b12473be31ca662449d6588a692de9699b084b4a 1883771 ActiveSkill.shn
666fe80ce73b6b3b0717b6ca886c0d4a71313943 23164 CharacterTitleData.shn
65b1c6327c48ae9c12718fab217da7f269d4ece2 204958 ChargedEffect.shn
4c1a926aff7dcdb9e5297c6a75af923522e59e18 1816 ClassName.shn
2bbbc9ed8e81854a3bf0cbe3507269ed3fcb6d17 1612 Gather.shn
cd6c1dfbae976ce9512a887af4c6f87a5f221bc6 247796 GradeItemOption.shn
8bb30fe78cdb9152656b32c409ee61d5e3b4b296 2916 ItemDismantle.shn
1f42d888874f83e8c44141189b4c7e43121ecd5c 5702864 ItemInfo.shn
2d1c7f3216b853bdf2a0d85e920c104ce803555c 11376 MapInfo.shn
08e135ea334455dc3347c676dcef298afbfde473 40896 MiniHouse.shn
e40570b0a40f1c971dab4ce37476610812ac084d 14354 MiniHouseFurniture.shn
76d60f3625de1b143f45174ef22f61eaa6088970 8339 MiniHouseObjAni.shn
690a7c19c424b839bcca0510c18d301fcf06a7b7 317472 MobInfo.shn
acd928d39a57ad52fb1ce825426e6b7347e6142b 131508 PassiveSkill.shn
7383c96d8bce409eb2f86deadedbbfad81291787 2092 Riding.shn
37f252a459e5ad454209943a9ddfae612ae359fa 166157 SubAbState.shn
2e401e61d97b660a818454a7ba741c43d7a4fce4 626812 UpgradeInfo.shn
625788a26527e55d0c7ba51db3557d2975519dac 598 WeaponAttrib.shn
6fa58861e67fff6ea8a7136ba8f30f1446dcddf8 131034 WeaponTitleData.shn
822ded2fa1f14800c25fa7cb5124bd0d42cd43ab 3816 MiniHouseFurnitureObjEffect.shn
e0847afdbe54535ff1cafe0acf005dabe80dfbfd 380 MiniHouseEndure.shn
4f121121edb6c89962223704e48bd4761ae37e4a 981 DiceDividind.shn
db4028ae91affa6a8305815f09238ae18f2fe602 12792 ActionViewInfo.shn
5a428c9a1ca657752a26b31c3202e123b0863699 269892 MapLinkPoint.shn
371e524376258864ac14eaa0aa15f385138412f3 193794 MapWayPoint.shn
555d883cf53ce3d68795de6789a8dde1165fa7db 411732 View/AbStateView.shn
cf848469401655bc9bd81d1066ac42a569143813 2720278 View/ActiveSkillView.shn
baa9f8e00d1dca8eec1dd7c8d200ed7acf3467b6 216669 View/CharacterTitleStateView.shn
20fa1d2c8b4b6786b188b1f08eb5855630972894 1152 View/EffectViewInfo.shn
a71c08477b48c655a32f739e9a362601c0970b05 2271366 View/ItemShopView.shn
2cd38c083145d97388bc03ee5fbdc4fc6ae8b46f 9570926 View/ItemViewInfo.shn
fb2840290ac0b86578c72ff5025e09f4b47ec600 31424 View/MapViewInfo.shn
103e4ff795c3a8f2aedfacc1b1080c818ac7ca33 896062 View/MobViewInfo.shn
727b28c846d593ecbe5215da65ccd1679d41725a 359886 View/NPCViewInfo.shn
1c5a59457062e3c647b1a186ae1ff3dac28bfe92 175656 View/PassiveSkillView.shn
c1c0a1efecaa3eab5cc10c0e0595608b9ebd48f1 1504 View/ProduceView.shn
fcd9fade2468b36176f91845a91206d91a4a00b3 130314 View/CollectCardView.shn
fef2a75a2a6c9a69c549a8a0fad1d159add6ed51 1656 View/GTIView.shn
cfaf0982e43d05a652cdb6fb065300783674d96b 442 View/ItemViewEquipTypeInfo.shn
bf97f4ba8a81f36ed87505eaf1ca5655aad0cbd9 1640 SingleData.shn
b9d1769b92b638b6e267611f90fd82d30fc754f6 504 MarketSearchInfo.shn
bd50682632922b35e8f655927cb16182c433938b 36940 ItemMoney.shn
65eebc03a73e3d0c6e24f432150a611aa86263eb 492 PupMain.shn
cbf0d75fa64ae0c4c484db528beffd49f6769c48 408 ChatColor.shn
09c17ab3290e5ecdfa851b0dfdb8e0c9c47292e9 20756 TermExtendMatch.shn
9a3f1e9c48303bc40e6455b26e4a377f7661eeb7 22648 MinimonInfo.shn
ea081dde7c9c42ba58867de9406f0fa8c2bd2d92 8562 MinimonAutoUseItem.shn
6b061d456d8462d90b710c5cd9fa13b8518e5fa2 244 ChargedDeletableBuff.shn
'@
    $binaryStatus = 'MISSING'
    $binaryHash = '-'
    if (Test-Path -LiteralPath $binary -PathType Leaf) {
        try {
            $binaryHash = (Get-FileHash -LiteralPath $binary -Algorithm SHA256 -ErrorAction Stop).Hash.ToLowerInvariant()
            $binaryStatus = if ($binaryHash -eq $reference) { 'MATCH' } else { 'HASH_MISMATCH' }
        } catch { $binaryStatus = 'READ_ERROR' }
    }
    $data = Join-Path $root 'ressystem'
    $results = foreach ($line in ($manifest -split '\r?\n')) {
        $expected, $sizeText, $name = $line -split ' ', 3
        $expectedSize = [int]$sizeText
        $relative = $name.Replace('/', '\')
        $flat = [IO.Path]::GetFileName($relative)
        $paths = @((Join-Path $data $relative), (Join-Path $data $flat)) | Sort-Object -Unique
        $files = @($paths | ForEach-Object { if (Test-Path -LiteralPath $_ -PathType Leaf) { Get-Item -LiteralPath $_ -ErrorAction SilentlyContinue } })
        $status = 'MISSING'
        $actual = '-'
        if ($files.Count -gt 1) { $status = 'AMBIGUOUS' }
        elseif ($files.Count -eq 1) {
            $file = $files[0]
            $status = 'SIZE_MISMATCH'
            if ($file.Length -eq $expectedSize) {
                $sha = $null
                try {
                    $bytes = [IO.File]::ReadAllBytes($file.FullName)
                    if ($bytes.Length -ne $expectedSize) { throw 'Size changed during read' }
                    $header = [Text.Encoding]::ASCII.GetBytes("blob $expectedSize" + [char]0)
                    $sha = [Security.Cryptography.SHA1]::Create()
                    [void]$sha.TransformBlock($header, 0, $header.Length, $header, 0)
                    [void]$sha.TransformFinalBlock($bytes, 0, $bytes.Length)
                    $actual = [BitConverter]::ToString($sha.Hash).Replace('-', '').ToLowerInvariant()
                    $status = if ($actual -eq $expected) { 'MATCH' } else { 'HASH_MISMATCH' }
                } catch { $status = 'READ_ERROR' }
                finally { if ($null -ne $sha) { $sha.Dispose() } }
            }
        }
        [PSCustomObject]@{ Table = $name; Status = $status }
    }
    $matches = @($results | Where-Object { $_.Status -eq 'MATCH' }).Count
    Write-Output '=== FIESTA LAB M026 - CLIENT AUDIT ==='
    Write-Output "Fiesta.bin SHA256: $binaryHash"
    Write-Output "Fiesta.bin: $binaryStatus"
    Write-Output "Tables: $matches / 49 MATCH"
    $results | Where-Object { $_.Status -ne 'MATCH' } | Format-Table -AutoSize
    Write-Output 'Read-only audit. Matching files do not establish authorization, safety or live compatibility.'
}
