using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Fiesta.Collab.Shn.Crypto;

namespace FiestaLab.WorldManager;

// Compatibility check for reviewed NA2016 data, not account authentication or anti-cheat.
// The reference is loaded from trusted server files, never from a client's report.
public sealed class ZoneDataIntegrity
{
    private static readonly string[] files =
    [
        "AbState.shn",
        "ActiveSkill.shn",
        "CharacterTitleData.shn",
        "ChargedEffect.shn",
        "ClassName.shn",
        "Gather.shn",
        "GradeItemOption.shn",
        "ItemDismantle.shn",
        "ItemInfo.shn",
        "MapInfo.shn",
        "MiniHouse.shn",
        "MiniHouseFurniture.shn",
        "MiniHouseObjAni.shn",
        "MobInfo.shn",
        "PassiveSkill.shn",
        "Riding.shn",
        "SubAbState.shn",
        "UpgradeInfo.shn",
        "WeaponAttrib.shn",
        "WeaponTitleData.shn",
        "MiniHouseFurnitureObjEffect.shn",
        "MiniHouseEndure.shn",
        "DiceDividind.shn",
        "ActionViewInfo.shn",
        "MapLinkPoint.shn",
        "MapWayPoint.shn",
        "View/AbStateView.shn",
        "View/ActiveSkillView.shn",
        "View/CharacterTitleStateView.shn",
        "View/EffectViewInfo.shn",
        "View/ItemShopView.shn",
        "View/ItemViewInfo.shn",
        "View/MapViewInfo.shn",
        "View/MobViewInfo.shn",
        "View/NPCViewInfo.shn",
        "View/PassiveSkillView.shn",
        "View/ProduceView.shn",
        "View/CollectCardView.shn",
        "View/GTIView.shn",
        "View/ItemViewEquipTypeInfo.shn",
        "SingleData.shn",
        "MarketSearchInfo.shn",
        "ItemMoney.shn",
        "PupMain.shn",
        "ChatColor.shn",
        "TermExtendMatch.shn",
        "MinimonInfo.shn",
        "MinimonAutoUseItem.shn",
        "ChargedDeletableBuff.shn",
    ];
    public static IReadOnlyList<string> RequiredFiles { get; } = Array.AsReadOnly(files);
    private readonly byte[] expected;
    private ZoneDataIntegrity(byte[] expected) => this.expected = expected;

    public static ZoneDataIntegrity Load(string reviewedServerDataDirectory)
    {
        ArgumentException.ThrowIfNullOrEmpty(reviewedServerDataDirectory);
        byte[] expected = new byte[ZoneEntryCodec.ChecksumBytes];
        var crypto = new ShnCrypto();
        for (int i = 0; i < files.Length; i++)
        {
            string path = Path.Combine(reviewedServerDataDirectory, files[i]);
            using var stream = File.OpenRead(path);
            if (stream.Length is <= 36 or > 16 * 1024 * 1024)
                throw new InvalidDataException("Invalid SHN size: " + files[i]);
            byte[] data = new byte[(int)stream.Length];
            stream.ReadExactly(data);
            if (BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(32, 4)) != data.Length)
                throw new InvalidDataException("Invalid SHN envelope: " + files[i]);
            crypto.Crypt(data, 36, data.Length - 36);
            // The legacy protocol specifies MD5 of the full file with its body decrypted.
            // This is a compatibility check, not a cryptographic proof of a trusted client.
            string hex = Convert.ToHexString(MD5.HashData(data)).ToLowerInvariant();
            Encoding.ASCII.GetBytes(hex.AsSpan(), expected.AsSpan(i * 32, 32));
        }
        return new ZoneDataIntegrity(expected);
    }

    public bool Matches(ZoneLoginRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return request.Checksums.Length == expected.Length &&
            CryptographicOperations.FixedTimeEquals(request.Checksums.Span, expected);
    }
}
