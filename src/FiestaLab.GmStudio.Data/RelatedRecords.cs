using System.Data;

namespace FiestaLab.GmStudio.Data;

public sealed record RelationRule(string Label, string Target, string[] From, string[] To, bool ExpectedSingle = false);
public sealed record RelatedSection(RelationRule Rule, TableRef Source, DataTable Rows, string Status);
public static class RelatedRecords
{
    // Exact equality only. These are catalogue references, not claims about
    // runtime drop probabilities or a merged client/server truth.
    private static RelationRule Pair(string label, string target, bool single = true) =>
        new(label, target, ["ID", "InxName"], ["ID", "InxName"], single);
    private static RelationRule Ref(string label, string target, string from, string to) =>
        new(label, target, [from], [to]);

    public static string LogicalName(TableRef source) => source.Imported
        ? source.Label.Split('|')[0].Trim() : source.Name;

    public static IReadOnlyList<RelationRule> Rules(string name) => name.ToUpperInvariant() switch
    {
        "ITEMINFO" => [Pair("Paramètres serveur", "ItemInfoServer"), Pair("Présentation client", "ItemViewInfo"),
            Ref("Boutiques PNJ (références)", "NPCShopSlot", "InxName", "ItemRef"),
            Ref("Boutique objets", "ItemShop", "InxName", "InxName"),
            Ref("Effets référencés", "StateItem", "InxName", "ItemIDX"),
            Ref("Groupes de butin (référence textuelle)", "ItemDropGroup", "InxName", "ItemID")],
        "ITEMINFOSERVER" => [Pair("Objet", "ItemInfo"), Pair("Présentation client", "ItemViewInfo"),
            Ref("Groupe A", "ItemDropGroup", "DropGroupA", "ItemGroupIdx"),
            Ref("Groupe B", "ItemDropGroup", "DropGroupB", "ItemGroupIdx")],
        "ITEMVIEWINFO" => [Pair("Objet", "ItemInfo"), Pair("Paramètres serveur", "ItemInfoServer")],
        "MOBINFO" => [Pair("Paramètres serveur", "MobInfoServer"), Pair("Présentation", "MobViewInfo"),
            Pair("Armes / attaques", "MobWeapon", false), Ref("Références de butin (taux bruts)", "MobDropSlot", "InxName", "MobId"),
            Ref("Références de réapparition (incl. inactives)", "MobRegen", "InxName", "MobIndex"),
            Ref("Placements PNJ", "ShineNPC", "InxName", "MobName"), Ref("Résistances", "MobResist", "InxName", "InxName")],
        "MOBINFOSERVER" or "MOBVIEWINFO" or "MOBWEAPON" => [Pair("Monstre / PNJ", "MobInfo")],
        "ACTIVESKILL" => [Pair("Paramètres serveur", "ActiveSkillInfoServer"), Pair("Présentation / description", "ActiveSkillView"),
            Ref("Zone d'effet", "AreaSkill", "InxName", "AS_SkillInx"), Ref("Groupe", "ActiveSkillGroup", "InxName", "InxName"),
            Ref("État A", "AbState", "StaNameA", "InxName"), Ref("État B", "AbState", "StaNameB", "InxName"),
            Ref("État C", "AbState", "StaNameC", "InxName"), Ref("État D", "AbState", "StaNameD", "InxName")],
        "ACTIVESKILLINFOSERVER" or "ACTIVESKILLVIEW" => [Pair("Compétence", "ActiveSkill")],
        "PASSIVESKILL" => [Pair("Présentation / description", "PassiveSkillView"), Ref("Effets référencés", "PSkillSetAbstate", "InxName", "PS_InxName")],
        "PASSIVESKILLVIEW" => [Pair("Compétence", "PassiveSkill")],
        "ABSTATE" => [Pair("Présentation / description", "AbStateView"), Ref("Sous-état", "SubAbState", "SubAbState", "InxName")],
        "ABSTATEVIEW" => [Pair("État", "AbState")],
        "MAPINFO" => [Ref("Placements PNJ", "ShineNPC", "MapName", "Map"), Ref("Effets de carte", "MapBuff", "MapName", "MapName")],
        "NPCSHOPSLOT" => [Ref("Objet référencé", "ItemInfo", "ItemRef", "InxName")],
        "MOBDROPSLOT" => [Ref("Monstre référencé", "MobInfo", "MobId", "InxName"),
            Ref("Groupe référencé", "ItemDropGroup", "GroupRef", "ItemGroupIdx"),
            Ref("Objet direct référencé", "ItemInfo", "GroupRef", "InxName")],
        "ITEMDROPGROUP" => [Ref("Objet référencé", "ItemInfo", "ItemID", "InxName"),
            Ref("Monstres référençant le groupe", "MobDropSlot", "ItemGroupIdx", "GroupRef")],
        "SHINENPC" => [Ref("PNJ", "MobInfo", "MobName", "InxName"), Ref("Carte", "MapInfo", "Map", "MapName")],
        _ => []
    };

    private static DataColumn? Unique(DataTable table, string name)
    {
        var cols = table.Columns.Cast<DataColumn>().Where(c => ExplorerData.OriginalName(c).Equals(name, StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
        return cols.Length == 1 ? cols[0] : null;
    }
    public static string? Field(DataRow row, string name)
    {
        var col = Unique(row.Table, name);
        return col is null || row[col] is DBNull ? null : ExplorerData.Display(row[col]);
    }

    public static RelatedSection Match(DataRow selected, RelationRule rule, TableRef target, DataTable data)
    {
        var output = data.Clone();
        var values = rule.From.Select(name => Field(selected, name)).ToArray();
        var cols = rule.To.Select(name => Unique(data, name)).ToArray();
        if (values.Any(v => string.IsNullOrWhiteSpace(v) || v == "-"))
            return new(rule, target, output, "Clé absente, vide ou ambiguë");
        if (cols.Any(c => c is null))
            return new(rule, target, output, "Colonne cible absente ou ambiguë");
        output.BeginLoadData();
        foreach (DataRow row in data.Rows)
            if (Enumerable.Range(0, cols.Length).All(i => row[cols[i]!] is not DBNull &&
                ExplorerData.Display(row[cols[i]!]).Equals(values[i], StringComparison.Ordinal)))
                output.ImportRow(row);
        output.EndLoadData();
        string status = output.Rows.Count == 0 ? "Aucune concordance exacte" :
            rule.ExpectedSingle && output.Rows.Count != 1 ? "Ambigu : plusieurs concordances exactes" :
            rule.From.Length == 1 ? "Référence exacte (pas une identité garantie)" : "ID + InxName concordants";
        return new(rule, target, output, status);
    }
}
