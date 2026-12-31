using System.Linq;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.Localization;

public class SoARecipeGroups : ModSystem
{
    public static RecipeGroup CopperBar;
    public static RecipeGroup SilverBar;
    public static RecipeGroup GoldBar;
    public static RecipeGroup AdamantiteBar;
    public static RecipeGroup AnyWings;
    public static RecipeGroup AnyLamp;

    public override void AddRecipeGroups()
    {
        // Название группы в тултипе рецепта: «Any Silver Bar»
        CopperBar = new RecipeGroup(
            () => $"{Language.GetTextValue("LegacyMisc.37")} {Lang.GetItemNameValue(ItemID.CopperBar)}",
            ItemID.CopperBar, ItemID.TinBar);
        RecipeGroup.RegisterGroup("SoADev:CopperBar", CopperBar);

        SilverBar = new RecipeGroup(
            () => $"{Language.GetTextValue("LegacyMisc.37")} {Lang.GetItemNameValue(ItemID.SilverBar)}",
            ItemID.SilverBar, ItemID.TungstenBar);
        RecipeGroup.RegisterGroup("SoADev:SilverBar", SilverBar);

        GoldBar = new RecipeGroup(
            () => $"{Language.GetTextValue("LegacyMisc.37")} {Lang.GetItemNameValue(ItemID.GoldBar)}",
            ItemID.GoldBar, ItemID.PlatinumBar);
        RecipeGroup.RegisterGroup("SoADev:GoldBar", GoldBar);

        AdamantiteBar = new RecipeGroup(
            () => $"{Language.GetTextValue("LegacyMisc.37")} {Lang.GetItemNameValue(ItemID.AdamantiteBar)}",
            ItemID.AdamantiteBar, ItemID.TitaniumBar);
        RecipeGroup.RegisterGroup("SoADev:AdamantiteBar", AdamantiteBar);

        // Любые крылья, ванильные и модовые (кроме самих Крыльев на шариках) — для BalloonWings
        int own = ModContent.ItemType<SoADev.Content.Items.Accessories.BalloonWings>();
        var wings = new System.Collections.Generic.List<int>();
        for (int type = 1; type < ItemLoader.ItemCount; type++)
        {
            if (type != own && ContentSamples.ItemsByType.TryGetValue(type, out Item sample) && sample.wingSlot > 0)
                wings.Add(type);
        }
        AnyWings = new RecipeGroup(() => Language.GetTextValue("Mods.SoADev.Misc.AnyWings"), wings.ToArray())
        {
            IconicItemId = ItemID.AngelWings
        };
        RecipeGroup.RegisterGroup("SoADev:AnyWings", AnyWings);

        // Любая напольная лампа, ванильная или модовая: модовые узнаются по AdjTiles
        var lamps = new System.Collections.Generic.List<int>();
        for (int type = 1; type < ItemLoader.ItemCount; type++)
        {
            if (ContentSamples.ItemsByType.TryGetValue(type, out Item sample) && IsLamp(sample.createTile))
                lamps.Add(type);
        }
        AnyLamp = new RecipeGroup(() => Language.GetTextValue("Mods.SoADev.Misc.AnyLamp"), lamps.ToArray())
        {
            IconicItemId = ItemID.GlassLamp
        };
        RecipeGroup.RegisterGroup("SoADev:AnyLamp", AnyLamp);
    }

    private static bool IsLamp(int tile)
        => tile == TileID.Lamps || TileLoader.GetTile(tile)?.AdjTiles.Contains(TileID.Lamps) == true;
}