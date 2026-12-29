using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics.Particles;
using SoADev.Content.Buffs;
using SoADev.Content.Items.Materials.MonsterDrops;

namespace SoADev.Content.Items.Consumables.Potions
{
    // Пиявочная настойка: удары возвращают здоровье. Эффект — LeechTincturePlayer
    // Спрайт — шар крови на когтях, пиявка обвила горлышко и сцеживает в него: вздутие ползёт по телу, кровь вздрагивает
    public class LeechTincture : BuffPotion
    {
        protected override int BuffType => ModContent.BuffType<LeechTinctureBuff>();
        protected override int BuffMinutes => 4;
        protected override Color[] DrinkColors => [new(240, 28, 76), new(180, 14, 84), new(255, 84, 100)];
        protected override Color? Shine => new Color(255, 40, 80);
        protected override int FrameCount => 8;
        protected override float WorldScale => 0.75f;

        public override void SetDefaults()
        {
            base.SetDefaults();
            Item.width = 30;
            Item.height = 40;
        }

        // Кольцо не расходится, а втягивается в героя: настойка сосёт
        protected override void DrinkFx(Player player, Vector2 mouth, Color shine)
        {
            base.DrinkFx(player, mouth, shine);
            SoAImpactFx.Arc(player.Center, 110f, new Color(240, 28, 76), new Color(108, 10, 80), 20, reverse: true);
        }

        public override void AddRecipes()
        {
            CreateRecipe()
                .AddIngredient(ItemID.BottledWater)
                .AddIngredient<Leech>()
                .AddIngredient(ItemID.Deathweed)
                .AddTile(TileID.Bottles)
                .Register();
        }
    }
}
