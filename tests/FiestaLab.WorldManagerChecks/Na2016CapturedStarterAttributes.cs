using FiestaLab.Content;

namespace FiestaLab.WorldManager;

// Narrow reference profile: fresh level-one warrior, unchanged starting kit.
// Evidence: pinata-re 699c1b78754d0b0ae1bda39e8a902d7e6005edb3,
// capture scenario 52, server Zone stream beginning at frame 3022, X52Tut.
// Only initial 0x1047 item attributes observed on the wire, not a general item model.
// No runtime attributes, upgrades or other weapons inferred. The known bag item's
// attributes do not encode the cell location; that is in the outer 0x1047 envelope.
public static class Na2016CapturedStarterAttributes
{
    private const string ShortSword = "00000000000000ffff00000000ffff00000000ffff00000000ffff000000000000000000000000000000000000000000ffffffffffffffffff0000000000000000";

    public static bool Supports(CharacterStarterKit kit) =>
        kit.IsValid() && kit.Class == 1 && kit.WeaponId == 250 && kit.WeaponSlot == 12 &&
        kit.Items.Count == 2 && kit.Items.All(i => i.Lot == 1) &&
        kit.Items.Count(i => i.ItemId == 46003) == 1;

    // Pass this resolver only for the supported initial warrior profile.
    // Unknown cells fail closed in ZoneStarterInventoryCodec.
    public static byte[]? Resolve(InitialItemCell cell) => cell switch
    {
        { Box:8, Slot:12, ItemId:250, Lot:1 } => Convert.FromHexString(ShortSword),
        { Box:9, ItemId:46003, Lot:1 } => new byte[8],
        _ => null
    };
}
