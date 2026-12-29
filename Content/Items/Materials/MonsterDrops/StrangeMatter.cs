using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Utils;

namespace SoADev.Content.Items.Materials.MonsterDrops
{
    // Странная материя: куб, из которого вышли из строя кубики, материал для Чужой молитвы. Откуда падает — Common/Systems/Loot/StrangeMatterDrop.cs
    public class StrangeMatter : ModItem
    {
        private const int FrameCount = 6; // нутро разгорается и гаснет, осколки парят
        private const int FrameTicks = 8;
        private static readonly Vector3 LightRgb = new(0.22f, 0.4f, 0.08f);

        public override void SetStaticDefaults()
        {
            ItemAnimations.Register(Type, FrameCount, FrameTicks);
            ItemID.Sets.AnimatesAsSoul[Type] = true;
        }

        public override void SetDefaults()
        {
            Item.width = 38;
            Item.height = 48;
            Item.maxStack = Item.CommonMaxStack;
            Item.rare = ItemRarityID.Yellow; // как эктоплазма
            Item.value = Item.sellPrice(gold: 1);
        }

        public override void PostUpdate() => Lighting.AddLight(Item.Center, LightRgb);
    }
}
