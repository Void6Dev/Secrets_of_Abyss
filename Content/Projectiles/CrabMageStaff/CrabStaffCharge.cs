using System;
using ReLogic.Utilities;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Common.Graphics.Particles;
using SoADev.Common.Players;
using SoADev.Content.Items.Weapons;
using SoADev.Content.NPCs.Bosses.KingCrab;

namespace SoADev.Content.Projectiles
{
    // Заряд столба воды посоха краба-мага: живёт, пока зажата ПКМ.
    // Снаряд стоит на грунте под курсором и ходит за ним: там кипит лужа (CrabStaffFx.DrawPool),
    // ровно в ширину будущего столба, и чем дольше заряд, тем выше и злее она бурлит. Вокруг лужи
    // на грунте прочерчивается круг рун — руны загораются с зарядом, на полном горит звезда.
    // Из сферы навершия в лужу дугой летят капли. Посох в руках (поднят над головой, водоворот
    // у сферы) ведёт CrabStaffHoldout: он узнаёт заряд по этому снаряду.
    // Заряд идёт ступенями (звон, кольцо, всплеск), подпитывается маной; мана кончилась — посох
    // фыркает паром, а лужа стоит на достигнутом.
    // Отпустил — на месте лужи бьёт столб (CrabStaffGeyser): шире, дольше и больнее с зарядом.
    //
    // Сеть: курсор есть только у владельца — он двигает снаряд и решает, когда отпущено.
    // Счётчик заряда ai[0] крутят все стороны; ai[1] = 1 — мана кончилась, заряд встал.
    public class CrabStaffCharge : ModProjectile
    {
        public override string Texture => "SoADev/Content/Projectiles/KingCrab/KingCrabBubble";

        private const int MaxChargeTicks = 75;
        internal const int ChargeSteps = 3;
        private const int ManaDrainInterval = 12;
        private const int ManaDrainAmount = 3;
        private const float MinDamageMult = 0.8f;     // за каждый удар столба
        private const float MaxDamageMult = 1.6f;
        private const int MinColumnTicks = 30;
        private const int MaxColumnTicks = 80;
        private const int EruptWarnTicks = 4;         // лужа уже кипела весь заряд
        private const int BreakTicks = 14;            // заряд сорван: лужа сливается, круг рассыпается
        private const float ResyncDistance = 8f;
        private const float SigilAppearTicks = 14f;
        private const float SigilRadiusMult = 1.9f;     // радиус круга на грунте от полуширины столба
        internal const float GroundSigilSquash = 0.42f;
        private static readonly Color Water = CrabStaffFx.Water;

        private ref float ChargeTicks => ref Projectile.ai[0];
        internal bool Starved => Projectile.ai[1] > 0f;
        internal float Power => MathHelper.Clamp(ChargeTicks / MaxChargeTicks, 0f, 1f);
        internal int Step => (int)(Power * ChargeSteps + 0.001f);

        private int _announcedStep;
        private bool _announcedStarved;
        private float _spin;
        private int _age;
        private int _breakAge;
        private SlotId _loop;

        // Круг рун на грунте: общий с CrabStaffGeyser (там он вспыхивает на ударе)
        internal static float GroundSigilRadius(float power) => CrabStaffGeyser.ColumnHalfWidth(power) * SigilRadiusMult;
        internal float Spin => _spin;
        internal bool Breaking => _breakAge > 0;

        public override void SetDefaults()
        {
            Projectile.width = 16;
            Projectile.height = 16;
            Projectile.friendly = false;
            Projectile.hostile = false;
            Projectile.DamageType = DamageClass.Magic;
            Projectile.penetrate = -1;
            Projectile.tileCollide = false;
            Projectile.ignoreWater = true;
            Projectile.netImportant = true;
            Projectile.timeLeft = 60;
        }

        public override bool? CanDamage() => false;

        public override void AI()
        {
            Player owner = Main.player[Projectile.owner];
            if (!owner.active)
            {
                Projectile.Kill();
                return;
            }
            // Заряд сорван (оглушение, смерть, посох убрали): столба не будет, лужа опадает
            if (Breaking || owner.dead || owner.noItems || owner.CCed || owner.HeldItem.ModItem is not CrabMageStaff)
            {
                if (_breakAge++ == 0)
                    StopLoop();
                if (_breakAge > BreakTicks)
                    Projectile.Kill();
                return;
            }

            Projectile.timeLeft = 60;
            owner.SetDummyItemTime(2);
            _age++;

            if (Projectile.owner == Main.myPlayer)
            {
                // Лужа ходит за курсором по грунту
                Vector2 ground = CrabMageStaff.FindGeyserSpot(owner, Main.MouseWorld);
                if (Vector2.Distance(ground, Projectile.Center) > ResyncDistance)
                    Projectile.netUpdate = true;
                Projectile.Center = ground;

                if (!RoyalRegaliaPlayer.HoldingAltFire(owner))
                {
                    Release(owner);
                    Projectile.Kill();
                    return;
                }

                // Подпитка заряда маной: кончилась — заряд стоит на достигнутом
                if (!Starved && Power < 1f && ChargeTicks > 0f && (int)ChargeTicks % ManaDrainInterval == 0
                    && !owner.CheckMana(owner.HeldItem, ManaDrainAmount, pay: true))
                {
                    Projectile.ai[1] = 1f;
                    Projectile.netUpdate = true;
                }
            }

            if (!Starved && ChargeTicks < MaxChargeTicks)
                ChargeTicks++;

            if (!Main.dedServ)
            {
                owner.GetModPlayer<CrabMageStaffPlayer>().ReportCharge(Starved ? Power * 0.6f : Power);
                _spin += (0.12f + 0.4f * Power) * (Starved ? 0.3f : 1f) / 60f;
                ChargeFx(owner);
                KeepLoop();
            }
        }

        // Гул заряда: петля живёт, пока жив заряд, и стоит у лужи; с зарядом громче,
        // без маны стихает
        private void KeepLoop()
        {
            if (!SoundEngine.TryGetActiveSound(_loop, out ActiveSound sound))
            {
                _loop = SoundEngine.PlaySound(CrabStaffSounds.ChargeLoop, Projectile.Center);
                return;
            }
            sound.Position = Projectile.Center;
            sound.Volume = Starved ? 0.4f : 0.6f + 0.4f * Power;   // множитель к громкости стиля
        }

        public override void OnKill(int timeLeft) => StopLoop();

        private void StopLoop()
        {
            if (SoundEngine.TryGetActiveSound(_loop, out ActiveSound sound))
                sound.Stop();
        }

        private void Release(Player owner)
        {
            float power = Power;
            int damage = (int)(Projectile.damage * MathHelper.Lerp(MinDamageMult, MaxDamageMult, power));
            int columnTicks = (int)MathHelper.Lerp(MinColumnTicks, MaxColumnTicks, power);
            owner.GetModPlayer<CrabMageStaffPlayer>().GeyserCooldown = CrabMageStaffPlayer.GeyserCooldownTicks;
            Projectile.NewProjectile(Projectile.GetSource_FromThis(), Projectile.Center - new Vector2(0f, KingCrabGeyser.HitHeight / 2f),
                Vector2.Zero, ModContent.ProjectileType<CrabStaffGeyser>(), damage, Projectile.knockBack, owner.whoAmI,
                EruptWarnTicks, columnTicks, power);
        }

        // Лужу рисует шейдер; частицы — крупные капли кипения над ней, дуга воды из навершия,
        // свечение. Ступень заряда — звон, кольцо и всплеск, как у замаха Регалии
        private void ChargeFx(Player owner)
        {
            float power = Power;
            Vector2 ground = Projectile.Center;
            float spread = CrabStaffGeyser.ColumnHalfWidth(power) * 0.8f;
            Lighting.AddLight(ground - new Vector2(0f, 8f), 0.08f + 0.2f * power, 0.2f + 0.35f * power, 0.35f + 0.5f * power);

            if (Main.rand.NextFloat() < 0.12f + 0.35f * power)
                SoAParticles.SpawnDroplet(ground + new Vector2(Main.rand.NextFloatDirection() * spread, -4f - 8f * power),
                    new Vector2(Main.rand.NextFloatDirection() * 0.8f, -Main.rand.NextFloat(2f, 3f + 6f * power)),
                    Main.rand.NextBool(3) ? TideSpearFx.Foam : Water, Main.rand.NextBool(3) ? 4f : 2f, Main.rand.Next(18, 30));
            if ((int)ChargeTicks % 5 == 0)
                SoAParticles.SpawnGlow(ground - new Vector2(0f, 6f), Vector2.Zero, Water * (0.06f + 0.1f * power), 24f + 20f * power, 50f + 40f * power, 12);

            // Вода идёт из сферы в лужу: чем больше заряд, тем гуще дуга. Без маны — не идёт
            Vector2 orb = CrabStaffFx.OrbWorld(owner);
            int interval = power >= 1f ? 2 : 4 - (int)(power * 2.5f);
            if (!Starved && (int)ChargeTicks % Math.Max(interval, 1) == 0)
                CrabStaffFx.ArcDroplet(orb, ground, power);

            if (Starved && !_announcedStarved)
            {
                _announcedStarved = true;
                for (int i = 0; i < 4; i++)
                    SoAParticles.SpawnPuff(orb + Main.rand.NextVector2Circular(6f, 6f), new Vector2(Main.rand.NextFloatDirection() * 0.6f, -0.8f),
                        new Color(170, 195, 215), 2, 0.7f, 30, drag: 0.93f);
            }

            if (Step > _announcedStep)
            {
                _announcedStep = Step;
                bool full = Step >= ChargeSteps;
                var staff = owner.GetModPlayer<CrabMageStaffPlayer>();
                staff.OrbFlash = full ? 1f : 0.6f;
                if (!full)
                    SoundEngine.PlaySound(CrabStaffSounds.ChargeStep with { Pitch = -0.15f + 0.25f * Step }, orb);
                SoAImpactFx.Arc(ground - new Vector2(0f, 4f), 50f + 25f * Step, King_crab.FoamCore, King_crab.FoamRim, 14, half: true);
                TideSpearFx.RingBurst(orb, 6 + 3 * Step, 2.5f + Step, 5f);
                for (int i = 0; i < 6 + 4 * Step; i++)
                    SoAParticles.SpawnDroplet(ground + new Vector2(Main.rand.NextFloatDirection() * spread, -2f),
                        new Vector2(Main.rand.NextFloatDirection() * 2.5f, -Main.rand.NextFloat(3f, 7f + 2f * Step)),
                        TideSpearFx.SprayColor(), 2f, Main.rand.Next(20, 32));
                if (full)
                {
                    // Набит: посох вспыхивает белым, на сфере блик, лужа плещет выше
                    staff.ReadyFlash = CrabMageStaffPlayer.ReadyFlashTicks;
                    SoundEngine.PlaySound(CrabStaffSounds.ChargeFull, orb);
                    SoAParticles.SpawnGlint(orb, TideSpearFx.Foam, 30f, 14);
                    SoAParticles.AddLight(orb, TideSpearFx.Crest, 1.2f, 14);
                    SoAImpactFx.Burst(ground, 70f, King_crab.FoamCore, King_crab.FoamRim, 10, half: true);
                }
            }
        }

        // Лужа под курсором и круг рун вокруг неё: дальняя половина круга — за горбом воды,
        // ближняя — поверх. Рисуется в обычном проходе снарядов
        public override bool PreDraw(ref Color lightColor)
        {
            float power = Power;
            Vector2 ground = Projectile.Center;
            float radius = GroundSigilRadius(power);
            float appear = Math.Min(1f, _age / SigilAppearTicks);
            float lit = Starved ? power * 0.7f : power;
            float fall = Math.Min(1f, _breakAge / (float)BreakTicks);
            SpriteBatch sb = Main.spriteBatch;

            SoAVfx.BeginPixelImmediate(sb);
            CrabStaffFx.DrawSigil(ground, MathHelper.PiOver2, radius, GroundSigilSquash, _spin, lit, appear, fall, half: 1, star: true, opacity: 1f);
            SoAVfx.EndPixelBatch(sb);

            SoAVfx.BeginAlphaImmediate(sb);
            CrabStaffFx.DrawPool(ground, CrabStaffGeyser.ColumnHalfWidth(power), power, fall);
            SoAVfx.EndAdditive(sb);

            SoAVfx.BeginPixelImmediate(sb);
            CrabStaffFx.DrawSigil(ground, MathHelper.PiOver2, radius, GroundSigilSquash, _spin, lit, appear, fall, half: 2, star: true, opacity: 1f);
            SoAVfx.EndPixelBatch(sb);
            return false;
        }
    }
}
