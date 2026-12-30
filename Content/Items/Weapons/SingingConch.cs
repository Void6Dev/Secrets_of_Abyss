using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Players;
using SoADev.Content.Projectiles;

namespace SoADev.Content.Items.Weapons
{
    // Поющая раковина — магический двойник раковины паладина: та же раковина, прошедшая мерцание
    // (и обратно тем же путём). Крабов не зовёт — звук сам бьёт.
    // ЛКМ — звуковая волна конусом (ConchSoundWave под серпами обычного гудка), за ману.
    // Зажатая ЛКМ — вдох: раковина замирает у губ, пока кнопка зажата. Три ступени за 2,75 секунды,
    // каждая — дальше, шире и больнее; полная — бывшая «Ревущая волна». Пока держишь, тратится воздух
    // (SingingConchPlayer): через 35 секунд герой задыхается.
    // Анимация, звук, эффекты и спрайт в руке — от CrabPaladinConch
    public class SingingConch : CrabPaladinConch
    {
        private const int SongUseTicks = 30;
        private const int ChargedUseTicks = HornUseTicks;   // заряженная волна трубит дольше

        // По ступеням вдоха: 0 — щелчок, 3 — полный вдох
        private static readonly float[] StageReach = { 200f, 280f, 360f, 440f };
        private static readonly float[] StageSpread = { 0.5f, 0.58f, 0.65f, 0.72f };
        private static readonly float[] StageDamage = { 1f, 1.35f, 1.7f, 2f };
        private static readonly float[] StageKnockback = { 5f, 7f, 9.5f, 12f };

        // С этой ступени волна большая: серия из 12 ударов (ConchSoundWave.BigReach) и тяжёлый звук рога
        private const int BigStage = 2;

        // Пока держит вдох, прицел идёт за курсором; остальным рассылаем не чаще, чем раз в столько тиков
        private const int AimSyncTicks = 6;
        private const float AimSyncStep = 0.05f;

        // Волна здесь бьёт — рисуем её в полную силу
        protected override bool SignalWave => false;

        public override void SetStaticDefaults()
        {
            ItemID.Sets.GamepadWholeScreenUseRange[Type] = true;
            ItemID.Sets.ShimmerTransformToItem[Type] = ModContent.ItemType<CrabPaladinConch>();
        }

        public override void SetDefaults()
        {
            Item.damage = 16;   // за тик: волна бьёт серией из 6 или 12 тиков
            Item.DamageType = DamageClass.Magic;
            Item.mana = 8;
            Item.knockBack = StageKnockback[0];
            Item.width = 32;
            Item.height = 32;
            Item.useTime = Item.useAnimation = SongUseTicks;
            Item.useStyle = ItemUseStyleID.HoldUp;
            Item.noUseGraphic = true;
            Item.noMelee = true;
            Item.autoReuse = false;   // зажатая кнопка — это вдох, а не очередь
            Item.value = Item.sellPrice(gold: 1, silver: 50);
            Item.rare = ItemRarityID.Green;
            Item.UseSound = null;
            Item.shoot = ModContent.ProjectileType<ConchSoundWave>();
            Item.shootSpeed = 1f;
        }

        public override bool AltFunctionUse(Player player) => false;

        public override bool CanUseItem(Player player)
        {
            Item.useTime = Item.useAnimation = SongUseTicks;
            FaceCursor(player);
            return true;
        }

        // Прицел: раструб у рта смотрит на курсор, в этих пределах (вниз — положительный угол)
        private const float AimUp = -3f * MathHelper.Pi / 8f;
        private const float AimDown = MathHelper.Pi / 4f;

        // Угол к курсору без зеркала: X берётся в сторону взгляда, Y как есть — вниз всегда положительный
        private static float AimAtCursor(Player player)
        {
            Vector2 to = Main.MouseWorld - player.MountedCenter;
            return MathF.Atan2(to.Y, to.X * player.direction);
        }

        // Курсор запоминается в начале использования и рассылается остальным через itemRotation:
        // для HoldUp игра сама его не шлёт. Волна уходит на ноте (OnBlowStart), а не в миг нажатия
        public override bool Shoot(Player player, EntitySource_ItemUse_WithAmmo source, Vector2 position, Vector2 velocity, int type, int damage, float knockback)
        {
            SetAim(player, AimAtCursor(player), sync: true);
            return false;
        }

        private static void SetAim(Player player, float aim, bool sync)
        {
            SingingConchPlayer song = player.GetModPlayer<SingingConchPlayer>();
            song.Aim = aim;
            player.itemRotation = aim;
            if (!sync)
                return;
            song.SentAim = aim;
            if (Main.netMode == NetmodeID.MultiplayerClient)
                NetMessage.SendData(MessageID.ShotAnimationAndSound, -1, -1, null, player.whoAmI);
        }

        // Тик, на котором раковина у губ и начинается дутьё: тут и держим вдох
        private static int BlowTick(Player player) => player.itemAnimationMax - BlowDelay(player);

        public override void UseStyle(Player player, Rectangle heldItemFrame)
        {
            SingingConchPlayer song = player.GetModPlayer<SingingConchPlayer>();
            if (player.ItemAnimationJustStarted)
                song.BeginUse();

            // Игра только что обнулила itemRotation (HoldUp) — возвращаем прицел до отрисовки и до волны
            player.itemRotation = song.Aim;

            if (player.itemAnimation == BlowTick(player))
            {
                if (player.controlUseItem)
                {
                    HoldBreath(player, song);
                    return;
                }
                if (song.Charging && song.Release() > 0)
                    StretchForChargedBlow(player);
            }

            base.UseStyle(player, heldItemFrame);
        }

        // Раковина у губ, кнопка зажата: анимация стоит (игра уже убавила таймеры — возвращаем),
        // копится вдох, прицел идёт за курсором
        private static void HoldBreath(Player player, SingingConchPlayer song)
        {
            player.itemAnimation++;
            player.itemTime++;

            bool newStage = song.Hold();

            if (player.whoAmI == Main.myPlayer)
            {
                FaceCursor(player);
                float aim = AimAtCursor(player);
                bool sync = song.HoldTicks % AimSyncTicks == 0 && Math.Abs(aim - song.SentAim) > AimSyncStep;
                SetAim(player, aim, sync);
            }

            if (Main.dedServ)
                return;
            BellAt(player, Lift(player), out Vector2 bell, out _);
            if (newStage)
                CrabPaladinConchFx.ChargeStep(player, bell, song.Stage, song.Stage == SingingConchPlayer.MaxStage);
            else
                CrabPaladinConchFx.ChargeHold(player, bell, song.Stage, song.Suffocating);
        }

        // Заряженная волна трубит дольше: растягиваем использование так, чтобы раковина осталась у губ
        // и дутьё началось прямо сейчас
        private static void StretchForChargedBlow(Player player)
        {
            player.itemAnimationMax = ChargedUseTicks;
            player.itemAnimation = BlowTick(player);
            player.itemTime = player.itemAnimation;
        }

        protected override bool BigBlow(Player player) => player.GetModPlayer<SingingConchPlayer>().ReleasedStage >= BigStage;

        // Наклон к курсору: вниз — положительный, в пределах прицела
        private static float AimTilt(Player player) => MathHelper.Clamp(player.itemRotation * player.gravDir, AimUp, AimDown);

        public override float LiftedDown(Player player) => AimTilt(player) - CrabPaladinConchLayer.SpriteAxis;

        protected override void OnBlowStart(Player player, bool big)
        {
            int stage = player.GetModPlayer<SingingConchPlayer>().ReleasedStage;
            BellAt(player, Lift(player), out Vector2 bell, out _);
            // Урон — к курсору; нарисованные серпы — по оси раковины
            // Наклон — в системе героя (он может висеть вниз головой), волне нужен мировой угол
            float tilt = AimTilt(player) * player.gravDir;
            float aim = player.direction == 1 ? tilt : MathHelper.Pi - tilt;
            int damage = (int)(player.GetWeaponDamage(Item) * StageDamage[stage]);
            float knockback = player.GetWeaponKnockback(Item, StageKnockback[stage]);
            Projectile.NewProjectile(player.GetSource_ItemUse(Item), bell, Vector2.Zero, ModContent.ProjectileType<ConchSoundWave>(),
                damage, knockback, player.whoAmI, aim, StageReach[stage], StageSpread[stage]);
        }
    }
}
