using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;
using SoA.Content.Projectiles;

namespace SoA.Content.Items.Weapons
{
    // Поющая раковина — магический двойник раковины паладина: та же раковина, прошедшая мерцание
    // (и обратно тем же путём). Крабов не зовёт — звук сам бьёт.
    // ЛКМ — звуковая волна конусом (ConchSoundWave под серпами обычного гудка), 6 тиков урона, за ману.
    // ПКМ — «Ревущая волна»: вдох и удар боевого рога, широкая волна вдвое дальше: отброс и 12 тиков двойного урона.
    // Перезарядка общая с боевым рогом паладинов (HornWinded), поэтому сменой раковины её не обойти.
    // Анимация, звук, эффекты и спрайт в руке — от CrabPaladinConch
    public class SingingConch : CrabPaladinConch
    {
        private const int SongUseTicks = 30;
        private const float SongReach = 200f;
        private const float SongSpread = 0.5f;
        private const float RoarReach = 440f;
        private const float RoarSpread = 0.72f;
        private const float RoarDamage = 2f;
        private const float RoarKnockback = 12f;

        // Волна здесь бьёт — рисуем её в полную силу
        protected override bool SignalWave => false;

        public override void SetStaticDefaults()
        {
            ItemID.Sets.GamepadWholeScreenUseRange[Type] = true;
            ItemID.Sets.ShimmerTransformToItem[Type] = ModContent.ItemType<CrabPaladinConch>();
        }

        public override void SetDefaults()
        {
            Item.damage = 16;   // за тик: волна бьёт серией из 6 (ЛКМ) и 12 (ПКМ) тиков
            Item.DamageType = DamageClass.Magic;
            Item.mana = 8;
            Item.knockBack = 5f;
            Item.width = 32;
            Item.height = 32;
            Item.useTime = Item.useAnimation = SongUseTicks;
            Item.useStyle = ItemUseStyleID.HoldUp;
            Item.noUseGraphic = true;
            Item.noMelee = true;
            Item.autoReuse = true;
            Item.value = Item.sellPrice(gold: 1, silver: 50);
            Item.rare = ItemRarityID.Green;
            Item.UseSound = null;
            Item.shoot = ModContent.ProjectileType<ConchSoundWave>();
            Item.shootSpeed = 1f;
        }

        public override bool CanUseItem(Player player)
        {
            bool roar = player.altFunctionUse == 2;
            Item.useTime = Item.useAnimation = roar ? HornUseTicks : SongUseTicks;
            FaceCursor(player);
            return !roar || player.GetModPlayer<CrabPaladinPlayer>().HornReady;
        }

        // Прицел: раструб у рта смотрит на курсор, в этих пределах (вниз — положительный угол)
        private const float AimUp = -3f * MathHelper.Pi / 8f;
        private const float AimDown = MathHelper.Pi / 4f;

        // Курсор запоминается в начале использования в itemRotation (как у ванильного оружия —
        // относительно направления героя) и рассылается остальным: для HoldUp игра сама его не шлёт.
        // Волна уходит на ноте (OnBlowStart), а не в миг нажатия
        public override bool Shoot(Player player, EntitySource_ItemUse_WithAmmo source, Vector2 position, Vector2 velocity, int type, int damage, float knockback)
        {
            Vector2 to = Main.MouseWorld - player.MountedCenter;
            player.itemRotation = MathF.Atan2(to.Y * player.direction, to.X * player.direction);
            if (Main.netMode == NetmodeID.MultiplayerClient)
                NetMessage.SendData(MessageID.ShotAnimationAndSound, -1, -1, null, player.whoAmI);
            return false;
        }

        // Наклон к курсору: вниз — положительный, в пределах прицела
        private static float AimTilt(Player player) => MathHelper.Clamp(player.itemRotation * player.gravDir, AimUp, AimDown);

        public override float LiftedDown(Player player) => AimTilt(player) - CrabPaladinConchLayer.SpriteAxis;

        protected override void OnBlowStart(Player player, bool roar)
        {
            BellAt(player, UseProgress(player), out Vector2 bell, out _);
            // Урон — точно к курсору; нарисованные серпы — по оси раковины, она стоит ступенями
            float tilt = AimTilt(player);
            float aim = player.direction == 1 ? tilt : MathHelper.Pi - tilt;
            int damage = player.GetWeaponDamage(Item);
            float knockback = player.GetWeaponKnockback(Item);
            if (roar)
            {
                player.GetModPlayer<CrabPaladinPlayer>().StartHornCooldown();
                damage = (int)(damage * RoarDamage);
                knockback = RoarKnockback;
            }
            Projectile.NewProjectile(player.GetSource_ItemUse(Item), bell, Vector2.Zero, ModContent.ProjectileType<ConchSoundWave>(),
                damage, knockback, player.whoAmI, aim, roar ? RoarReach : SongReach, roar ? RoarSpread : SongSpread);
        }
    }
}
