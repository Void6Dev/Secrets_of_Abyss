using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Content.Projectiles;

namespace SoADev.Content.Items.Weapons
{
    // Брызгун: рыба из Разлома (зона IV, после Плантеры), которая сбивает добычу струёй.
    // На глубине струя бьёт под таким давлением, что проходит сквозь врагов и броню.
    // Оружие стрелка без патронов (как ванильный Пираньемёт): рыба плюёт своей водой.
    // Своё: сбивает добычу — враг в воздухе получает KnockedDownDebuff, падает и бьётся о землю.
    // В руках рыбу рисует и водит ArcherfishHoldout (сжатие на выстреле, удар хвостом, капли).
    public class Archerfish : ModItem
    {
        private const int JetDamage = 50;
        private const int ShotTicks = 10;
        private const float JetSpeed = 12f;

        // Плевок: короткий водяной «чпок», 6 выстрелов в секунду — не больше трёх сразу
        private static readonly SoundStyle SpitSound = new("SoADev/Assets/Sounds/Weapons/ArcherfishSpit")
        {
            Volume = 0.525f,
            PitchVariance = 0.15f,
            MaxInstances = 3,
            SoundLimitBehavior = SoundLimitBehavior.ReplaceOldest
        };

        public override void SetDefaults()
        {
            Item.DefaultToRangedWeapon(ModContent.ProjectileType<ArcherfishJet>(), AmmoID.None, ShotTicks, JetSpeed, hasAutoReuse: true);
            Item.width = 34;
            Item.height = 22;
            Item.damage = JetDamage;
            Item.knockBack = 2.5f;
            Item.UseSound = SpitSound;
            Item.noUseGraphic = true;   // рыбу рисует ArcherfishHoldout
            Item.rare = ItemRarityID.Lime;
            Item.value = Item.sellPrice(gold: 8);
        }

        // Рыба в руках — снаряд-держатель: появляется, как только Брызгун выбран
        public override void HoldItem(Player player)
        {
            if (player.whoAmI == Main.myPlayer && FindHoldout(player) == null)
                Projectile.NewProjectile(player.GetSource_ItemUse(Item), player.MountedCenter, new Vector2(player.direction, 0f),
                    ModContent.ProjectileType<ArcherfishHoldout>(), 0, 0f, player.whoAmI);
        }

        private static ArcherfishHoldout FindHoldout(Player player)
        {
            int type = ModContent.ProjectileType<ArcherfishHoldout>();
            foreach (Projectile p in Main.ActiveProjectiles)
            {
                if (p.type == type && p.owner == player.whoAmI && p.ModProjectile is ArcherfishHoldout holdout)
                    return holdout;
            }
            return null;
        }

        // Струя выходит изо рта рыбы в руках, а не из груди персонажа, если рот не в стене
        public override void ModifyShootStats(Player player, ref Vector2 position, ref Vector2 velocity,
            ref int type, ref int damage, ref float knockback)
        {
            ArcherfishHoldout holdout = FindHoldout(player);
            if (holdout == null || !holdout.Ready)
                return;
            Vector2 mouth = holdout.MouthToward(velocity.SafeNormalize(Vector2.UnitX * player.direction));
            if (Collision.CanHitLine(player.MountedCenter, 0, 0, mouth, 0, 0))
                position = mouth;
        }
    }
}
