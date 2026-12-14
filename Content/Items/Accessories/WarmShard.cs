using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using SoA.Common.Players;

namespace SoA.Content.Items.Accessories
{
    // Тёплый осколок: то, что светилось в груди старосты (DrownedElder). Механика — в WarmShardPlayer,
    // вид героя — в WarmShardLayer, экран — в DrownedScreenFx
    public class WarmShard : ModItem
    {
        public override void SetStaticDefaults() => Item.ResearchUnlockCount = 1;

        public override void SetDefaults()
        {
            Item.width = 32;
            Item.height = 36;
            Item.accessory = true;
            Item.value = Item.sellPrice(gold: 2);
            Item.rare = ItemRarityID.Green;
        }

        public override void UpdateAccessory(Player player, bool hideVisual)
            => player.GetModPlayer<WarmShardPlayer>().Equip(Item, hideVisual);

        public override void PostUpdate()
        {
            float pulse = 0.8f + 0.2f * System.MathF.Sin(Main.GameUpdateCount * 0.06f);
            Lighting.AddLight(Item.Center, WarmShardPlayer.ShardLight.ToVector3() * 0.6f * pulse);
        }
    }
}
