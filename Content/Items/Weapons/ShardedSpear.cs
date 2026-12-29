using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.DataStructures;
using SoADev.Content.Items.Materials.MonsterDrops;
using SoADev.Content.Projectiles;
using SoADev.Common.Utils;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria.GameContent;

namespace SoADev.Content.Items.Weapons
{
    // Клинок из шести осколков, которые держит вода. Клик — осколок повисает под курсором,
    // зажатие — струя воды проходит через все осколки, отпускание или ПКМ — клинок собирается обратно.
    // Всё поведение — в Content/Projectiles/ShardedSpear
    public class ShardedSpear : ModItem
    {
        public override void SetStaticDefaults()
        {
            ItemAnimations.Register(Type, frameCount: 8, ticksPerFrame: 6);
        }

        public override void SetDefaults()
        {
            Item.damage = 180;
            Item.width = 30;
            Item.height = 30;
            Item.useTime = 20;
            Item.useAnimation = 20;
            Item.noMelee = true;
            Item.noUseGraphic = true;
            Item.DamageType = DamageClass.Magic;
            Item.useStyle = ItemUseStyleID.HoldUp;
            Item.UseSound = null; // бросок, заряд и луч звучат сами
            Item.mana = 8;
            Item.autoReuse = false;
            Item.channel = true;
            Item.shoot = ModContent.ProjectileType<ShardedSpearHoldout>();
            Item.shootSpeed = 1f;
            Item.value = Item.sellPrice(gold: 20);
            Item.rare = ItemRarityID.Red;
        }

        // Финальное оружие: вершина линии копий (Королевское копьё → Осколочное),
        // крафт после Лунного лорда у Древнего манипулятора
        public override void AddRecipes()
        {
            CreateRecipe()
                .AddIngredient(ModContent.ItemType<RoyalRegalia>())
                .AddIngredient(ItemID.LunarBar, 12)
                .AddIngredient(ItemID.FragmentNebula, 18)
                .AddIngredient(ModContent.ItemType<DarkLumen>(), 20)
                .AddTile(TileID.LunarCraftingStation)
                .Register();
        }

        private bool _recallHeld;

        // ПКМ зовёт осколки назад, чем бы руки ни были заняты: и на струе, и с опущенным копьём
        public override void HoldItem(Player player)
        {
            if (player.whoAmI != Main.myPlayer)
                return;
            bool pressed = player.controlUseTile && !player.mouseInterface && !player.CCed;
            if (pressed && !_recallHeld)
                ShardedSpearShard.RecallAll(player);
            _recallHeld = pressed;
        }

        public override bool CanUseItem(Player player)
        {
            return player.ownedProjectileCounts[Item.shoot] == 0;
        }

        public override bool Shoot(Player player, EntitySource_ItemUse_WithAmmo source,
            Vector2 position, Vector2 velocity, int type, int damage, float knockback)
        {
            Projectile.NewProjectile(source, player.MountedCenter, Vector2.Zero,
                type, damage, knockback, player.whoAmI);
            return false;
        }

        public override bool PreDrawInInventory(SpriteBatch spriteBatch, Vector2 position, Rectangle frame,
            Color drawColor, Color itemColor, Vector2 origin, float scale)
        {
            Texture2D tex = TextureAssets.Item[Type].Value;
            Rectangle src = ItemAnimations.Frame(Type, tex);
            Vector2 drawOrigin = ItemAnimations.Origin(Type, tex);

            spriteBatch.Draw(tex, position, src, drawColor, 0f, drawOrigin, scale * 1.3f, SpriteEffects.None, 0f);
            return false;
        }
    }
}
