using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;
using SoA.Common.Players;
using SoA.Common.Weapons;
using SoA.Content.Projectiles;

namespace SoA.Content.Items.Weapons
{
    // Причальная свая: то, чем бил староста (DrownedElder). Цикл удара и волны — MooringPostClub.
    // ПКМ вбивает сваю в землю, вторая ПКМ выдёргивает (MooringPostPlanted)
    public class MooringPost : ClubItem
    {
        private const int StrikeUseTime = 12;
        private const int PlantUseTime = 20;

        // Свая без кольца: в руке и в земле кольцо болтается само (MooringPostTackle)
        public const string HeldTexturePath = "SoA/Content/Projectiles/MooringPost/MooringPostHeld";

        public override void SetDefaults()
        {
            DefaultToClub(ModContent.ProjectileType<MooringPostClub>(), damage: 44, knockback: 8f);
            Item.width = 56;
            Item.height = 56;
            Item.value = Item.sellPrice(gold: 1);
            Item.rare = ItemRarityID.Blue;
        }

        public override bool AltFunctionUse(Player player) => true;

        public override bool CanUseItem(Player player)
        {
            if (!base.CanUseItem(player))
                return false;

            bool alt = player.altFunctionUse == 2;
            Item.useTime = Item.useAnimation = alt ? PlantUseTime : StrikeUseTime;
            // Землю и перезарядку знает только сам игрок
            if (!alt || player.whoAmI != Main.myPlayer)
                return true;
            if (MooringPostPlanted.FindOwned(player) is MooringPostPlanted post)
                return post.CanPull;
            return player.GetModPlayer<MooringPostPlayer>().CanPlant
                && MooringPostPlanted.TryFindGround(player, AimDirection(player), out _);
        }

        public override bool Shoot(Player player, EntitySource_ItemUse_WithAmmo source,
            Vector2 position, Vector2 velocity, int type, int damage, float knockback)
        {
            if (player.altFunctionUse != 2)
                return base.Shoot(player, source, position, velocity, type, damage, knockback);

            if (MooringPostPlanted.FindOwned(player) is MooringPostPlanted post)
            {
                post.Pull();
                return false;
            }
            if (!MooringPostPlanted.TryFindGround(player, AimDirection(player), out Vector2 ground))
                return false;

            player.GetModPlayer<MooringPostPlayer>().StartCooldown();
            // NewProjectile ставит по центру, а свая стоит низом на земле
            int planted = ModContent.ProjectileType<MooringPostPlanted>();
            float half = ContentSamples.ProjectilesByType[planted].height * 0.5f;
            Projectile.NewProjectile(source, ground - new Vector2(0f, half), Vector2.Zero, planted, damage, knockback, player.whoAmI);
            return false;
        }

        private static int AimDirection(Player player) => Main.MouseWorld.X >= player.Center.X ? 1 : -1;
    }
}
