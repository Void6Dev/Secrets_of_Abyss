using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.GameContent;
using Terraria.ID;
using SoADev.Common.Graphics;
using SoADev.Common.Graphics.Particles;
using SoADev.Content.Projectiles;

namespace SoADev.Content.NPCs.Bosses.KingCrab
{
    // ШАР НАД КОРОНОЙ — атака, которую король не успел бросить (стейт CrownCall, часы — CallAge).
    // Молния бьёт в него не сама по себе: он держит над металлической короной ком морской воды с током.
    //   44   море двумя струями поднимается по бокам в шар над короной; из клешней в него бежит ток;
    //   118, 146, 168  молнии ищут дорогу: бьют в песок, каждый раз ближе к нему;
    //   174  шар переполнен и дрожит, король отводит его назад для броска, с верхушки к тучам растёт разряд;
    //   207  бросок начался — и молния приходит по этому разряду: шар лопается у него в клешнях,
    //        ток бьёт в короля (ShockClock, King_crab.DeathFx.cs), корона слетает.
    // Только картинка: удар по щиту и корону решает сервер в конце стейта.
    public partial class King_crab
    {
        private const float OrbRadius = 88f;
        private const float OrbSink = 0.62f;           // зубцы короны утоплены в шар на столько
        private const float OrbQuadPad = 130f;         // запас квада на волны по краю и брызги разрыва
        private const float OrbBurstGrow = 1.5f;       // лопаясь, шар раздаётся
        private const int OrbThrowTick = 198;          // отвёл до упора, дальше бросок
        private const float OrbWindup = 30f;
        private const float StreamFoot = 205f;         // откуда струи поднимаются, px от короля
        private const float StreamBulge = 285f;        // и как далеко обходят клешни
        private const int StreamRiseTicks = 46;
        private const int StreamSteps = 110;
        // Молнии подступают: тик, расстояние до короля, сила
        private static readonly (int Tick, float Distance, float Size)[] CallProbes = { (118, 640f, 1f), (146, 410f, 1.1f), (168, 240f, 1.25f) };

        private int _callProbe;
        private Vector2 _callOrbAt;                    // после разрыва — где лопнул

        private float OrbGrow => MathHelper.SmoothStep(0f, 1f, CallGather);

        // Сила тока в шаре: копится вместе с водой, под конец через край
        private float OrbCharge => 0.75f * CallGather + 0.25f * CallHush;

        private float OrbSize()
        {
            float shake = CallHush * 0.05f * MathF.Sin(CallAge * 2.3f);
            return OrbRadius * OrbGrow * (1f + 0.12f * _callPulseGlow + 0.07f * CallHush + shake);
        }

        private Vector2 OrbCenter()
        {
            float back = MathHelper.SmoothStep(0f, 1f, MathHelper.Clamp((CallAge - CallHushTick) / (OrbThrowTick - CallHushTick), 0f, 1f));
            float thrown = MathHelper.Clamp((CallAge - OrbThrowTick) / (WarCallTicks - OrbThrowTick), 0f, 1f);
            float lean = -OrbWindup * back + 1.6f * OrbWindup * thrown * thrown;
            Vector2 at = RodTip() + new Vector2(VisualDir * lean, -OrbSize() * OrbSink);
            return at + new Vector2(MathF.Sin(CallAge * 1.9f), MathF.Cos(CallAge * 2.7f)) * 2.5f * CallHush;
        }

        // Каждый тик зарядки
        private void UpdateCallOrb()
        {
            _callOrbAt = OrbCenter();
            float grow = OrbGrow;
            if (grow <= 0f)
                return;
            float charge = OrbCharge;
            float radius = OrbSize();
            SoAParticles.AddLight(_callOrbAt, RodEdge, 0.5f + 1.5f * charge, 2);

            // Брызги срываются с шара, под конец — искры
            if (Main.rand.NextFloat() < 0.3f + 0.4f * charge)
            {
                Vector2 out_ = Main.rand.NextVector2Unit();
                SoAParticles.SpawnDroplet(_callOrbAt + out_ * radius, out_ * Main.rand.NextFloat(1f, 3f), WaterSprayColor,
                    Main.rand.NextBool(3) ? 4f : 2f, Main.rand.Next(20, 36));
            }
            if (Main.rand.NextFloat() < 0.8f * charge)
            {
                Vector2 out_ = Main.rand.NextVector2Unit();
                Dust d = Dust.NewDustPerfect(_callOrbAt + out_ * radius, DustID.Electric, out_ * Main.rand.NextFloat(0.5f, 1.5f + 3f * CallHush));
                d.noGravity = true;
                d.scale = Main.rand.NextFloat(0.5f, 0.6f + 0.5f * charge);
            }
            if (EveryTicks(CallHush > 0f ? 5 : 10))
                SoundEngine.PlaySound(SoundID.Item93 with { Pitch = -0.5f + 0.9f * charge, Volume = 0.12f + 0.3f * charge, MaxInstances = 4 }, _callOrbAt);
            // Клешни дрожат от того, что держат
            if (CallHush > 0f && EveryTicks(3))
                ShockBody(new Vector2(Main.rand.NextFloatDirection() * 1.4f, 0f), 0.5f);

            ProbeWithLightning();
        }

        // Молния ищет дорогу к шару: удары в песок идут к королю с одной стороны — от игрока, а не по нему
        private void ProbeWithLightning()
        {
            if (_callProbe >= CallProbes.Length || CallAge < CallProbes[_callProbe].Tick)
                return;
            (int tick, float distance, float size) = CallProbes[_callProbe++];
            if (RodStorm < RodStormMin || CallAge > tick + 8)
                return;
            float side = Main.LocalPlayer.Center.X < NPC.Center.X ? 1f : -1f;
            float x = NPC.Center.X + side * distance;
            float ground = KingCrabTidalWall.GroundBelow(x, NPC.Bottom.Y - 200f, 500f);
            Vector2 at = new(x, float.IsNaN(ground) ? NPC.Bottom.Y : ground);
            KingCrabStorm.StrikeAt(at, size);
            ScheduleFx(RodStrikeLead, () =>
            {
                SandImpact(at, Tier.Medium, hot: false);
                for (int i = 0; i < 3; i++)
                    GroundDischarge(at, 1f);
            });
        }

        // Шар лопнул у него в клешнях
        private void BurstCallOrb()
        {
            SoAImpactFx.Burst(_callOrbAt, 460f, RodCore, RodEdge, 12);
            SpawnWaterSpray(_callOrbAt, 46, 15f, -Vector2.UnitY, MathHelper.Pi);
            for (int i = 0; i < 44; i++)
            {
                Vector2 out_ = Main.rand.NextVector2Unit();
                SoAParticles.SpawnDroplet(_callOrbAt + out_ * OrbRadius * 0.7f, out_ * Main.rand.NextFloat(3f, 11f) - new Vector2(0f, 2f), WaterSprayColor,
                    Main.rand.NextBool(3) ? 4f : 2f, Main.rand.Next(40, 70));
            }
            for (int i = 0; i < 26; i++)
            {
                Dust d = Dust.NewDustPerfect(_callOrbAt, DustID.Electric, Main.rand.NextVector2Unit() * Main.rand.NextFloat(4f, 13f));
                d.noGravity = true;
                d.scale = Main.rand.NextFloat(0.8f, 1.4f);
            }
            ImpactLight(_callOrbAt, RodEdge, 3f, 24);
            SoundEngine.PlaySound(SoundID.Item94 with { Pitch = -0.4f, Volume = 0.9f }, _callOrbAt);
            for (int i = 0; i < ShockLegCount; i += 2)
                GroundDischarge(ShockFoot(i), 1f);
        }

        // Ударило: короля трясёт током, потом он дымится
        private void UpdateCallShock()
        {
            UpdateShockBody();
            if (DeathShock() < 0.4f && EveryTicks(4))
            {
                Vector2 at = BodyAnchorToWorld(new Vector2(Main.rand.NextFloat(-80f, 80f), Main.rand.NextFloat(-50f, -20f)));
                SoAParticles.SpawnSmoke(at, new Vector2(Main.rand.NextFloatDirection() * 0.3f, -Main.rand.NextFloat(0.6f, 1.1f)),
                    new Color(70, 66, 72), 14f, 44f, 0.28f, 60);
            }
        }

        // Море поднимается в шар двумя струями. За тушей
        private void DrawCallStreams(SpriteBatch sb)
        {
            if (State != CrabState.CrownCall || _callBurst >= 0 || CallAge <= CallRiseTick)
                return;
            float head = MathHelper.Clamp((CallAge - CallRiseTick) / StreamRiseTicks, 0f, 1f);
            float tail = MathHelper.Clamp((CallAge - CallFullTick) / (CallHushTick - CallFullTick), 0f, 1f);
            if (tail >= 1f)
                return;
            // Слой всей струи раньше следующего: пена по краю, тело, светлая жила. Иначе ложатся штрихами поперёк
            for (int layer = 0; layer < 3; layer++)
                for (int side = -1; side <= 1; side += 2)
                    DrawCallStream(sb, side, tail, head, layer);
        }

        private void DrawCallStream(SpriteBatch sb, int side, float tail, float head, int layer)
        {
            Vector2 from = new(NPC.Center.X + side * StreamFoot, NPC.Bottom.Y - 4f);
            Vector2 to = _callOrbAt + new Vector2(side * OrbSize() * 0.95f, 0f);
            Vector2 bend = new(NPC.Center.X + side * StreamBulge, to.Y - 10f);
            Texture2D pixel = TextureAssets.MagicPixel.Value;
            Rectangle source = new(0, 0, 1, 1);
            float thick = 8f + 6f * CallGather;
            for (int i = 0; i <= StreamSteps; i++)
            {
                float t = i / (float)StreamSteps;
                if (t < tail || t > head)
                    continue;
                Vector2 at = Vector2.Lerp(Vector2.Lerp(from, bend, t), Vector2.Lerp(bend, to, t), t);
                at.X += MathF.Sin(t * 11f - CallAge * 0.31f + side) * 5f * MathF.Sin(t * MathHelper.Pi);
                // Вода идёт толчками вверх; к концам струя сходится, у песка расходится
                float bulge = MathF.Max(0f, MathF.Sin(t * 17f - CallAge * 0.42f + side * 1.3f));
                float width = (thick + 5f * bulge) * MathHelper.Clamp((head - t) * 9f, 0.35f, 1f)
                    * (tail > 0f ? MathHelper.Clamp((t - tail) * 9f, 0.35f, 1f) : 1f) + 10f * MathHelper.Clamp(1f - t * 9f, 0f, 1f);
                if (layer == 2)
                    width *= 0.25f + 0.25f * bulge;
                int size = (int)(width / 2f) * 2 + (layer == 0 ? 4 : 0);
                Vector2 corner = ((at - new Vector2(size / 2f)) / 2f).Floor() * 2f;
                int height = Math.Min(size, (int)(NPC.Bottom.Y - corner.Y)); // под песок не уходит
                if (size < 2 || height <= 0)
                    continue;
                corner -= Main.screenPosition;
                sb.Draw(pixel, new Rectangle((int)corner.X, (int)corner.Y, size, height), source,
                    layer == 0 ? FoamCore : layer == 1 ? CallSheetBody : CallSheetLit);
            }
        }

        // Шар, ток в нём и ток из клешней. Поверх туши
        private void DrawCallOrb(SpriteBatch sb)
        {
            bool bursting = _callBurst >= 0;
            float burst = bursting ? (_callBurst + 1f) / CallBurstTicks : 0f;
            float grow = bursting ? 1f : OrbGrow;
            if (burst >= 1f || grow <= 0.02f)
                return;
            float radius = bursting ? OrbRadius * MathHelper.Lerp(1f, OrbBurstGrow, burst) : OrbSize();
            float charge = bursting ? 1f - burst : OrbCharge;

            // Свет изнутри: вода просвечивает
            SoAVfx.BeginAdditive(sb);
            Color glow = RodEdge * (0.35f + 0.45f * charge);
            glow.A = 0;
            Color heart = RodCore * (0.55f * charge * charge);
            heart.A = 0;
            SoAVfx.DrawTintedGlow(sb, _callOrbAt, new Vector2(radius * 3.4f), glow);
            SoAVfx.DrawTintedGlow(sb, _callOrbAt, new Vector2(radius * 1.5f), heart);
            SoAVfx.EndAdditive(sb);

            SoAVfx.BeginPixelImmediate(sb);
            new WaterDome
            {
                Center = _callOrbAt,
                Axes = new Vector2(radius),
                Quad = new Vector2(MathF.Ceiling(radius / 2f) * 4f + OrbQuadPad),
                Ground = float.NaN,
                Flow = _callFlow,
                Hurt = CallHush * (bursting ? 0f : 1f),
                Flash = MathHelper.Clamp(_callPulseGlow, 0f, 1f),
                Grow = 1f,
                Burst = burst,
                Swell = 1f + CallHush,
                Light = 1f,
                Break = WaterDome.PointOn(new Vector2(0f, -0.8f)),   // рвётся сверху, где ударила молния
                Hits = CallHits,
            }.Draw();
            SoAVfx.EndPixelBatch(sb);

            if (bursting)
                return;
            SoAVfx.BeginPixelDeferred(sb);
            DrawOrbCurrent(radius, charge);
            SoAVfx.EndPixelBatch(sb);
        }

        private void DrawOrbCurrent(float radius, float charge)
        {
            int step = (int)(CallAge / RodReseed);
            // Внутри: от зубцов короны к стенке, всё гуще
            int arcs = 1 + (int)(4f * charge);
            for (int i = 0; i < arcs; i++)
            {
                if (StepHash(step, 41 + i) > 0.45f + 0.5f * charge)
                    continue;
                Vector2 wall = _callOrbAt + (StepHash(step, 61 + i) * MathHelper.TwoPi).ToRotationVector2() * radius * 0.9f;
                PixelLightning.Draw(RodTip(i % RodTips.Length), wall, step * 31 + i * 7, RodCore, RodEdge, segment: 15f, jag: 11f,
                    forkChance: 0.35f, width: charge > 0.7f && i == 0 ? 2 : 1, halo: RodHalo);
            }
            // Из клешней: ток в шар гонит он сам
            if (charge < 0.2f)
                return;
            for (int i = 0; i < 2; i++)
            {
                if (StepHash(step, 81 + i) > 0.5f + 0.5f * charge)
                    continue;
                Vector2 claw = _clawFrame[i].Tip;
                Vector2 wall = _callOrbAt + (claw - _callOrbAt).SafeNormalize(Vector2.UnitX) * radius * 0.85f;
                PixelLightning.Draw(claw, wall, step * 53 + i * 19, RodCore, RodEdge, segment: 15f, jag: 11f, forkChance: 0.25f,
                    width: charge > 0.6f ? 2 : 1, halo: RodHalo);
            }
        }
    }
}
