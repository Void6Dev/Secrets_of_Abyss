using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Common.Graphics.Particles;
using SoADev.Common.Players;
using SoADev.Common.Utils;
using SoADev.Content.NPCs.Bosses.KingCrab;

namespace SoADev.Content.Projectiles
{
    // Столб воды из посоха краба-мага: тот же гейзер, что у мага из свиты (KingCrabGeyser),
    // только бьёт врагов — и бьёт, пока стоит, каждые HitCooldownTicks. Без зоны опасности:
    // это заклинание игрока, а не угроза ему. Тряска — лёгкая и только от полного заряда
    // (выключается общей настройкой тряски).
    // Его выпускает заряд (CrabStaffCharge): ai[0] — сколько тиков кипит лужица перед ударом,
    // ai[1] — сколько стоит столб, ai[2] — заряд 0..1 (ширина). Урон за удар заряд уже учёл.
    // Под столбом остаётся лужа заряда: пока вода бьёт, она низкая и гонит рябь, на спаде сливается.
    // Круг рун заряда вспыхивает и рассыпается на ударе. Появление столба — сигнал посоху
    // в руках рубануть по луже (CrabMageStaffPlayer.StartSlam): так удар видят все клиенты
    public class CrabStaffGeyser : KingCrabGeyser
    {
        private const int HitCooldownTicks = 10;
        private const float MinWidthScale = 0.85f;
        private const float MaxWidthScale = 1.35f;
        private const float PoolDrainWhileUp = 0.45f;   // столб забрал воду: горб ниже
        private const float SigilFlareTicks = 16f;

        private bool _sized;

        private float Power => MathHelper.Clamp(Projectile.ai[2], 0f, 1f);

        protected override float EruptShake => 0f;
        protected override float WidthScale => WidthFor(Power);
        protected override bool HostileWarning => false; // свой столб игрока: предупреждать некого

        private static float WidthFor(float power) => MathHelper.Lerp(MinWidthScale, MaxWidthScale, power);

        // Полуширина столба при заряде power: по ней лужа заряда заранее показывает ширину удара
        internal static float ColumnHalfWidth(float power) => HitWidth * WidthFor(power) / 2f;

        public override void SetDefaults()
        {
            base.SetDefaults();
            Projectile.hostile = false;
            Projectile.friendly = true;
            Projectile.DamageType = DamageClass.Magic;
            Projectile.usesLocalNPCImmunity = true;
            Projectile.localNPCHitCooldown = HitCooldownTicks;
        }

        public override void AI()
        {
            // Хитбокс по ширине заряда. ai приходят с созданием снаряда, так что у всех одинаково;
            // низ остаётся на грунте: Resize держит центр, а высота не меняется
            if (!_sized)
            {
                _sized = true;
                Projectile.Resize((int)(HitWidth * WidthScale), HitHeight);
                Main.player[Projectile.owner].GetModPlayer<CrabMageStaffPlayer>().StartSlam(Projectile.Bottom, Power);
            }
            Projectile.localAI[1]++;
            base.AI();
            if (Projectile.active && !Main.dedServ && ColumnAge == 0)
                EruptFx();
        }

        // Поверх общего извержения: кольцо по грунту, брызги в стороны; чем больше заряд,
        // тем шире и громче. Полный — короткий толчок экрана и блик на гребне
        private void EruptFx()
        {
            float power = Power;
            Vector2 ground = Projectile.Bottom;
            float half = ColumnHalfWidth(power);
            SoAImpactFx.Arc(ground - new Vector2(0f, 2f), 90f + 70f * power, King_crab.FoamCore, King_crab.FoamRim, 18, half: true);
            SoAImpactFx.Burst(ground, 60f + 50f * power, King_crab.FoamCore, King_crab.FoamRim, 9, half: true);
            for (int side = -1; side <= 1; side += 2)
                TideSpearFx.SpraySplash(ground + new Vector2(side * half, -4f), new Vector2(side, -0.35f), 3 + (int)(4 * power), 3 + (int)(3 * power), 6f + 4f * power, 0.35f);
            if (power >= 1f)
            {
                ScreenShake.Punch(ground, -Vector2.UnitY, 2.5f, 9f, 10, 900f);
                RoarShockwaveFx.Trigger(ground - new Vector2(0f, 20f), 26f, 0.3f);
                SoundEngine.PlaySound(SoundID.Item21 with { Pitch = -0.2f, Volume = 0.4f }, ground);
                SoAParticles.SpawnGlint(ground - new Vector2(0f, 18f), TideSpearFx.Foam, 44f, 16);
                SoAParticles.AddLight(ground - new Vector2(0f, 40f), TideSpearFx.Crest, 1.4f, 18);
            }
        }

        public override bool CanHitPlayer(Player target) => false;

        // Ранит, пока вода стоит: со спадом урон гаснет
        public override bool? CanHitNPC(NPC target) => ColumnAge >= 0 && FallAmount < 0.5f ? null : false;

        public override void ModifyHitNPC(NPC target, ref NPC.HitModifiers modifiers) => SoACombat.ApplySoakBonus(target, ref modifiers);

        // Враг в столбе: всплеск вверх у его ног — видно, что бьёт вода, а не воздух
        public override void OnHitNPC(NPC target, NPC.HitInfo hit, int damageDone)
        {
            SoACombat.Soak(target);
            Vector2 at = new(MathHelper.Clamp(target.Center.X, Projectile.Left.X + 6f, Projectile.Right.X - 6f), target.Center.Y);
            CrabStaffFx.HitSplash(at, -Vector2.UnitY.RotatedByRandom(0.3f), 26f + 14f * Power, Power >= 1f);
        }

        // Лужа под столбом, затем сам столб (KingCrabGeyser.PreDraw)
        public override bool PreDraw(ref Color lightColor)
        {
            float drain = ColumnAge < 0 ? 0f : MathHelper.Lerp(PoolDrainWhileUp * RiseAmount, 1f, FallAmount);
            SpriteBatch sb = Main.spriteBatch;
            Vector2 ground = Projectile.Bottom;
            float flare = Projectile.localAI[1] / SigilFlareTicks;
            float radius = CrabStaffCharge.GroundSigilRadius(Power);
            float spin = (float)Main.timeForVisualEffects * 0.006f;

            if (flare < 1f)
            {
                SoAVfx.BeginPixelImmediate(sb);
                CrabStaffFx.DrawSigil(ground, MathHelper.PiOver2, radius, CrabStaffCharge.GroundSigilSquash, spin, 1f, 1f, flare, half: 1, star: true, opacity: 1f);
                SoAVfx.EndPixelBatch(sb);
            }
            SoAVfx.BeginAlphaImmediate(sb);
            CrabStaffFx.DrawPool(ground, ColumnHalfWidth(Power), Power, drain);
            SoAVfx.EndAdditive(sb);
            bool result = base.PreDraw(ref lightColor);
            if (flare < 1f)
            {
                SoAVfx.BeginPixelImmediate(sb);
                CrabStaffFx.DrawSigil(ground, MathHelper.PiOver2, radius, CrabStaffCharge.GroundSigilSquash, spin, 1f, 1f, flare, half: 2, star: true, opacity: 1f);
                SoAVfx.EndPixelBatch(sb);
            }
            return result;
        }
    }
}
