using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;

namespace SoA.Content.Items.Materials.MonsterDrops
{
    // «Душа слияния» — одна штука со Стены плоти (в эксперте — в её мешке, см. FusionSoulDrop).
    // Нужна для объединения особо сильных аксессуаров (пока — только Золочёная эгида).
    // Висит в воздухе и анимируется как ванильные души: 4 кадра по вертикали
    public class FusionSoul : ModItem
    {
        public override void SetStaticDefaults()
        {
            Main.RegisterItemAnimation(Type, new DrawAnimationVertical(6, 4));
            ItemID.Sets.AnimatesAsSoul[Type] = true;
            ItemID.Sets.ItemNoGravity[Type] = true;
            ItemID.Sets.ItemIconPulse[Type] = true;
        }

        public override void SetDefaults()
        {
            Item.width = 22;
            Item.height = 22;
            Item.maxStack = 9999;
            Item.value = Item.sellPrice(gold: 2);
            Item.rare = ItemRarityID.LightRed;
        }

        public override void PostUpdate()
        {
            Lighting.AddLight(Item.Center, new Vector3(0.55f, 0.3f, 0.6f) * 0.6f);
        }

        public override Color? GetAlpha(Color lightColor) => new Color(255, 255, 255, 50);
    }
}
