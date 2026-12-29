using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Common.Graphics.Particles;
using SoADev.Common.Players;
using SoADev.Common.Utils;

namespace SoADev.Content.Projectiles
{
    // Замах броска: копьё в руке, пока зажат ПКМ. Игрок отводит его назад, копит силу,
    // и на отпускании оно уходит в RoyalRegaliaThrown — чем дольше держал, тем быстрее
    // летит и тем больнее бьёт. За порогом скорости у брошенного копья включается
    // шлейф разгона, так что заряд читается прямо в полёте.
    // На полной шкале прилива замах ведёт прицел приливного рывка (см. LaunchSlam).
    //
    // Живёт только пока игрок канальит: снаряд каждый тик продлевает себе timeLeft и
    // держит анимацию использования предмета.
    public class RoyalRegaliaCharge : ModProjectile
    {
        public const int ChargeTicks = 48;

        // Скорость броска: без заряда медленнее прежнего фиксированного, на полном —
        // заметно быстрее. Порог шлейфа (RoyalRegaliaThrown.SpeedFxThreshold) лежит между
        private const float MinThrowSpeed = 11f;
        private const float MaxThrowSpeed = 27f;
        private const float MaxDamageBonus = 1.6f;

        // Приливный рывок (полная шкала): урон выше обычного броска — это добивающий
        // приём, ради которого копилась шкала. Скорость удара — RoyalRegaliaPlayer.DiveSpeed
        private const float SlamDamageMultiplier = 2.5f;

        // Откуда бросок уходит: копьё занесено над плечом, но вылетает от груди, по линии прицела
        private const float ReleaseDistance = 24f;
        private const float ReleasePullback = 18f;

        // Водяной бур вокруг наконечника (TideSpear.fx, SheathPass): оборотов в секунду
        private const float SheathSpinSpeed = 1f;
        private const float SheathSpinSpeedFull = 2.5f;

        // Копьё «выпрыгивает» в руку, набитый замах вспыхивает силуэтом (общее со шквалом ЛКМ)
        public const int PopTicks = 6;
        public const int FlashTicks = 12;

        private bool fullChargeAnnounced;
        private int _flash;
        private float _spin;

        public override string Texture => "SoADev/Content/Projectiles/RoyalRegalia/RoyalRegaliaProjectile";

        private float Power => MathHelper.Clamp(Projectile.ai[0] / ChargeTicks, 0f, 1f);

        private Vector2 Aim => Projectile.velocity.SafeNormalize(Vector2.UnitX);

        public override void SetDefaults()
        {
            Projectile.width = 20;
            Projectile.height = 20;
            Projectile.aiStyle = -1;
            Projectile.friendly = false;
            Projectile.DamageType = DamageClass.Melee;
            Projectile.penetrate = -1;
            Projectile.tileCollide = false;
            Projectile.ignoreWater = true;
            Projectile.scale = 1.2f;
            Projectile.netImportant = true;
            Projectile.timeLeft = 60;
        }

        public override void AI()
        {
            Player owner = Main.player[Projectile.owner];

            // Оглушили, разоружили, умер — замах просто пропадает, бросок не уходит
            if (!owner.active || owner.dead || owner.noItems || owner.CCed)
            {
                Projectile.Kill();
                return;
            }

            // Не heldProj: копьё лежит за головой, поверх него — только рука
            Projectile.timeLeft = 60;
            owner.SetDummyItemTime(2);

            if (Projectile.owner == Main.myPlayer)
            {
                RoyalRegaliaPlayer.AimAtMouse(owner, Projectile);

                // Полная шкала — прицел рывка: курсор подменяет RoyalRegaliaReticle
                var spearPlayer = owner.GetModPlayer<RoyalRegaliaPlayer>();
                if (spearPlayer.SlamReady)
                    spearPlayer.KeepTeleportAim(Main.MouseWorld);

                if (!RoyalRegaliaPlayer.HoldingAltFire(owner))
                {
                    Launch(owner);
                    Projectile.Kill();
                    return;
                }
            }

            // Счётчик крутят все стороны: иначе на чужих экранах копьё копило бы силу
            // только в тики, когда владелец повернул прицел и прислал пакет
            Projectile.ai[0]++;
            if (_flash > 0)
                _flash--;

            Projectile.Center = RoyalRegaliaPlayer.CockSpear(owner, Projectile, Aim, Power,
                RoyalRegaliaPlayer.StrainShake(Power, (int)Projectile.ai[0]));
            _spin = AdvanceSpin(_spin, Power);
            if (!fullChargeAnnounced && Power >= 1f)
            {
                fullChargeAnnounced = true;
                _flash = FlashTicks;
                EmitReadyBurst(Tip, Aim);
            }
            EmitGatherDust(Tip, Aim, Power);

            Lighting.AddLight(Projectile.Center, 0.14f * Power, 0.26f * Power, 0.38f * Power);
        }

        private Vector2 Tip => Projectile.Center + Aim * (RoyalRegaliaProjectile.SpriteLength * 0.5f * Projectile.scale);

        // Эффекты замаха общие для броска ПКМ и шквала ЛКМ (RoyalRegaliaFlurry): игрок
        // должен узнавать «копьё копит силу» одинаково, какой кнопкой он его ни держит

        // Вращение копится по тикам, а не считается от времени: скорость растёт с силой, и
        // произведение на время дёргало бы фазу
        public static float AdvanceSpin(float spin, float power)
            => spin + MathHelper.Lerp(SheathSpinSpeed, SheathSpinSpeedFull, power) / 60f;

        // Замах набит до предела: бур смыкается, с острия срываются брызги, звонкий плеск
        public static void EmitReadyBurst(Vector2 tip, Vector2 aim)
        {
            if (Main.dedServ)
                return;

            SoundEngine.PlaySound(SoundID.Item21 with { Pitch = 0.5f, Volume = 0.7f }, tip);
            for (int side = -1; side <= 1; side += 2)
                TideSpearFx.SpraySplash(tip, aim.RotatedBy(side * 2.1f), 5, 5, 5.5f, 0.5f);
            SoAParticles.SpawnGlint(tip + aim * 14f, TideSpearFx.Foam, 26f, 12);
            SoAParticles.AddLight(tip, TideSpearFx.Crest, 1.2f, 12);
        }

        // Вода стягивается к острию по спирали: видно, что оружие набирает, а не просто висит
        public static void EmitGatherDust(Vector2 tip, Vector2 aim, float power)
        {
            if (Main.dedServ || power <= 0.05f)
                return;
            if (!Main.rand.NextBool(power >= 1f ? 2 : 3))
                return;

            // Струйка летит мимо острия под углом и гаснет, не долетев насквозь
            Vector2 away = aim.RotatedByRandom(2.4f) * Main.rand.NextFloat(40f, 58f);
            int life = Main.rand.Next(9, 13);
            SoAParticles.SpawnStreak(tip + away, -away.RotatedBy(0.3f) / (life + 2f),
                Color.Lerp(TideSpearFx.Lite, TideSpearFx.Foam, Main.rand.NextFloat(power)), 2f + 2f * power,
                gravity: 0f, life: life, lengthPerSpeed: 2.2f);
        }

        private void Launch(Player owner)
        {
            float power = Power;
            var spearPlayer = owner.GetModPlayer<RoyalRegaliaPlayer>();
            int damage = (int)(Projectile.damage * MathHelper.Lerp(1f, MaxDamageBonus, power));

            if (spearPlayer.SlamReady)
            {
                LaunchSlam(owner, spearPlayer, damage);
                return;
            }

            // Точка вылета в стене — бросаем из центра
            float speed = MathHelper.Lerp(MinThrowSpeed, MaxThrowSpeed, power);
            Vector2 release = owner.MountedCenter
                + Aim * RoyalRegaliaPlayer.PulledReach(ReleaseDistance, ReleasePullback, power);
            Vector2 from = Collision.CanHitLine(owner.MountedCenter, 1, 1, release, 1, 1)
                ? release
                : owner.MountedCenter;
            Projectile.NewProjectile(Projectile.GetSource_FromThis(),
                from, Aim * speed, ModContent.ProjectileType<RoyalRegaliaThrown>(),
                damage, Projectile.knockBack, Projectile.owner);

            SoundEngine.PlaySound(SoundID.Item1 with { Pitch = -0.2f + 0.4f * power }, owner.Center);
        }

        // Приливный рывок: игрок проносится к точке над курсором, копьё бьёт оттуда
        // вниз в цель и оглушает её, игрок пикирует следом (RoyalRegaliaPlayer.StartDash).
        // Точка недостижима (стена на пути, нет места для персонажа) — рывок не
        // срабатывает, шкала остаётся полной, копьё в руке
        private void LaunchSlam(Player owner, RoyalRegaliaPlayer spearPlayer, int damage)
        {
            Vector2 target = Main.MouseWorld;
            if (!RoyalRegaliaPlayer.TryFindTeleport(owner, target, out Vector2 destination))
            {
                SoundEngine.PlaySound(SoundID.MenuClose with { Pitch = -0.3f }, owner.Center);
                return;
            }

            spearPlayer.ConsumeSlam();
            spearPlayer.StartDash(destination, target, (int)(damage * SlamDamageMultiplier), Projectile.knockBack);
        }

        public override Color? GetAlpha(Color lightColor)
        {
            return Color.Lerp(lightColor, new Color(200, 235, 255), 0.35f * Power);
        }

        public override bool PreDraw(ref Color lightColor)
        {
            Texture2D tex = TextureAssets.Projectile[Type].Value;
            Vector2 origin = tex.Size() / 2f;
            Vector2 gfx = new(0f, Main.player[Projectile.owner].gfxOffY);
            Vector2 drawPos = Projectile.Center + gfx - Main.screenPosition;
            float scale = Projectile.scale * PopScale(Projectile.ai[0]);

            DrawChargeSheath(Projectile, Tip + gfx, Aim, Power, _spin, front: false);
            Main.EntitySpriteDraw(tex, drawPos, null, Projectile.GetAlpha(lightColor),
                Projectile.rotation, origin, scale, SpriteEffects.None, 0);
            DrawFlash(Projectile, tex, drawPos, origin, scale, _flash / (float)FlashTicks);
            DrawChargeSheath(Projectile, Tip + gfx, Aim, Power, _spin, front: true);
            return false;
        }

        // Копьё «выпрыгивает» в руку в первые тики замаха
        public static float PopScale(float heldTicks) => SoAEasing.BackOut(Math.Min(heldTicks / PopTicks, 1f));

        // Белая вспышка силуэта: замах набит (или прибавил ступень шквала). strength 0..1
        public static void DrawFlash(Projectile spear, Texture2D tex, Vector2 drawPos, Vector2 origin, float scale, float strength)
        {
            if (strength <= 0f)
                return;
            float flash = SoAEasing.QuadIn(strength);
            Main.EntitySpriteDraw(SilhouetteCache.Get(tex), drawPos, null, SoAVfx.Additive(Color.White) * (flash * 1.3f),
                spear.rotation, origin, scale, SpriteEffects.None, 0);
        }

        // Бур вокруг наконечника: дальняя половина витков — до спрайта, ближняя — после. Шейдер —
        // смена батча; копьё шквала рисуется посреди прохода игрока (heldProj), ему возвращаем
        // тот батч, который ждёт его рендер
        public static void DrawChargeSheath(Projectile spear, Vector2 tip, Vector2 aim, float power, float spin, bool front)
        {
            if (power <= 0.05f)
                return;

            bool held = Main.player[spear.owner].heldProj == spear.whoAmI;
            SpriteBatch sb = Main.spriteBatch;
            SoAVfx.BeginPixelImmediate(sb);
            TideSpearFx.DrawSheath(tip, aim.ToRotation(), power, spin, power >= 1f, front, spear.identity * 0.6180339f % 1f);
            SoAVfx.EndPixelBatch(sb, held);
        }
    }
}
