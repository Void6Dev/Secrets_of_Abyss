using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using SoA.Common.Graphics;

namespace SoA.Content.NPCs.Bosses
{
    // Рисунок и звук атак вознесения (что и когда — .LadderStops.cs). Тёплое — бьёт или вот-вот ударит. Звери, балласт
    // и валы рисуют себя сами: .BeastsVisuals.cs, .Ballast.cs, .Blows.cs
    public partial class VoidWanderer
    {
        // ---------- ЗВУК ----------

        private void StopSounds(LadderStop kind, int n, float since)
        {
            switch (kind)
            {
                case LadderStop.Chime:
                    float t = since - ChimeFirst;
                    int gap = ChimeGap(n);
                    if (t < 0f || t >= gap * ChimeStrikes(n))
                        return;
                    if (t % gap == 0f)
                    {
                        SoundEngine.PlaySound(SoundID.Item35 with { Pitch = -0.5f + t / gap * 0.25f, Volume = 1f, MaxInstances = 4 }, NPC.Center);
                        SoundEngine.PlaySound(SoundID.Item37 with { Pitch = -0.6f, Volume = 0.8f, MaxInstances = 3 }, NPC.Center);
                        Shake(NPC.Center, 3f);
                    }
                    else if (t % gap == gap - ChimeBurn - ChimeRest)
                    {
                        SoundEngine.PlaySound(SoundID.Item122 with { Pitch = 0.2f, Volume = 0.8f, MaxInstances = 3 }, SceneAt);
                        Shake(SceneAt, 6f);
                    }
                    break;
                case LadderStop.Ballast:
                    BallastSounds(n, since);
                    break;
                case LadderStop.Slam:
                    float jump = SlamClock(since, n, out int which);
                    if (which < 0 || which >= SlamCount(n))
                        return;
                    if (jump == SlamUp)
                        SoundEngine.PlaySound(SoundID.DD2_BetsyWindAttack with { Pitch = 0.4f, Volume = 0.8f, MaxInstances = 2 }, NPC.Center);
                    else if (jump == SlamLock)
                        SoundEngine.PlaySound(SoundID.Item29 with { Pitch = 0.4f, Volume = 0.8f, MaxInstances = 2 }, NPC.Center);
                    else if (jump == SlamHit)
                    {
                        SoundEngine.PlaySound(SoundID.Item35 with { Pitch = -0.7f, Volume = 1f, MaxInstances = 3 }, NPC.Center);
                        SoundEngine.PlaySound(SoundID.DD2_ExplosiveTrapExplode with { Pitch = -0.2f, Volume = 0.9f, MaxInstances = 3 }, NPC.Center);
                        Shake(NPC.Center, 10f);
                    }
                    break;
                case LadderStop.Crumble:
                    float wave = CrumbleClock(since, n, out int strike);
                    if (strike >= 0 && wave == 0f)
                    {
                        SoundEngine.PlaySound(SoundID.Item37 with { Pitch = -0.5f, Volume = 1f, MaxInstances = 3 }, NPC.Center);
                        SoundEngine.PlaySound(SoundID.DD2_SkeletonHurt with { Pitch = -0.6f, Volume = 0.5f, MaxInstances = 2 }, NPC.Center);
                        Shake(NPC.Center, 5f);
                    }
                    int step = (int)MathF.Round(StairStep);
                    for (int k = step + 2; k < step + 2 + CrumbleSteps * CrumbleWaves(n); k++)
                    {
                        if (!StepShakes(k, step, n, since, out float ticks))
                            continue;
                        if (ticks == CrumbleShake)
                            Note(k, 0.45f);         // сорвалась — прозвучала своей нотой
                        else if (ticks == CrumbleShake + CrumbleFall)
                            SoundEngine.PlaySound(SoundID.Item27 with { Pitch = -0.2f + 0.3f * Hash(k), Volume = 0.6f, MaxInstances = 4 }, FallSpot(k));
                    }
                    break;
                case LadderStop.Beasts:
                    BeastSounds(n, since);
                    break;
                default:
                    if (since == 4f)
                        SoundEngine.PlaySound(SoundID.Item29 with { Pitch = 0.1f, Volume = 0.8f }, GateAt);
                    else if (since == RaysWarn)
                    {
                        SoundEngine.PlaySound(SoundID.Item122 with { Pitch = -0.3f, Volume = 0.9f }, GateAt);
                        Shake(SceneAt, 5f);
                    }
                    break;
            }
        }

        // ---------- ИСКРЫ ----------

        private static void Ember(Vector2 at, Vector2 velocity, float scale)
        {
            Dust dust = Dust.NewDustPerfect(at, DustID.GoldCoin, velocity, 0, default, scale);
            dust.noGravity = true;
        }

        private void StopDust(LadderStop kind, int n, float since)
        {
            switch (kind)
            {
                case LadderStop.Chime:
                    for (int key = 0; key < Keys; key++)
                    {
                        if (KeyHeat(key, n, since) > 1.3f && Main.rand.NextBool(2))
                            Ember(SceneAt + new Vector2(-DiscHalf + (key + Main.rand.NextFloat()) * DiscHalf * 2f / Keys, -Main.rand.NextFloat(30f)), new Vector2(0f, -Main.rand.NextFloat(5f, 13f)), 1.4f);
                    }
                    break;
                case LadderStop.Slam:
                    float t = SlamClock(since, n, out int jump);
                    if (jump < 0 || jump >= SlamCount(n))
                        break;
                    if (t is > SlamHang and < SlamHit)
                        Spark(NPC.Center + Main.rand.NextVector2Circular(50f, 60f), new Vector2(0f, -4f), 1.4f);
                    else if (t == SlamHit)
                    {
                        for (int i = 0; i < 34; i++)
                            Ember(SceneAt + new Vector2(_slamAt[jump] + Main.rand.NextFloat(-50f, 50f), -4f), new Vector2(Main.rand.NextFloat(-9f, 9f), -Main.rand.NextFloat(1f, 8f)), Main.rand.NextFloat(1.1f, 1.8f));
                    }
                    break;
                case LadderStop.Crumble:
                    int step = (int)MathF.Round(StairStep);
                    for (int k = step + 2; k < step + 2 + CrumbleSteps * CrumbleWaves(n); k++)
                    {
                        if (!StepShakes(k, step, n, since, out float ticks) || ticks > CrumbleShake + CrumbleFall)
                            continue;
                        if (ticks < CrumbleShake)
                        {
                            if (Main.rand.NextBool(4))
                                Ember(StairPoint(k, k - step, out _, out _) + new Vector2(Main.rand.NextFloat(-30f, 30f), 14f), new Vector2(0f, 2f), 0.9f);
                        }
                        else if (ticks == CrumbleShake + CrumbleFall)
                        {
                            for (int i = 0; i < 12; i++)
                            {
                                Vector2 at = FallSpot(k) + new Vector2(Main.rand.NextFloat(-48f, 48f), -4f);
                                var way = new Vector2(Main.rand.NextFloat(-5f, 5f), -Main.rand.NextFloat(1f, 6f));
                                if (i % 3 == 0)
                                    Spark(at, way, 1.2f);
                                else
                                    Ember(at, way, 1.3f);
                            }
                        }
                    }
                    break;
            }
        }

        // ---------- НАД НИМ ----------

        // Батч — пиксельный; сам открывает и закрывает его вокруг шейдерных рисунков
        private void DrawLadderOver(SpriteBatch sb)
        {
            DrawWind(sb, 1);
            DrawBlows(sb);
            Climbed(out LadderStop kind, out float since, out int n);
            switch (kind)
            {
                case LadderStop.Chime:
                    Shaded(sb, () => DrawKeys(sb, n, since));
                    break;
                case LadderStop.Ballast:
                    DrawBallast(sb, n, since);
                    break;
                case LadderStop.Rays:
                    float first = RayAngle(0, n, since), end = RaysWarn + RaysBurn(n);
                    Shaded(sb, () => AscensionSky.DrawRays(sb, GateAt, first, RaySpread, Ramp(since, 0f, RaysWarn),
                        since < RaysWarn ? 0f : Ramp(since, RaysWarn - 1, RaysWarn + 6) * (1f - Ramp(since, end, end + 14))));
                    break;
                case LadderStop.Slam:
                    DrawSlam(sb, n, since);
                    break;
                case LadderStop.Crumble:
                    DrawFalling(sb, n, since);
                    break;
                case LadderStop.Beasts:
                    DrawBeasts(sb, n, since);
                    break;
            }
        }

        internal static void Shaded(SpriteBatch sb, Action draw)
        {
            SoAVfx.EndPixelBatch(sb);
            sb.End();
            draw();
            sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, Main.DefaultSamplerState, DepthStencilState.None, Main.Rasterizer, null, Main.Transform);
            SoAVfx.BeginPixelDeferred(sb);
        }

        private void DrawKeys(SpriteBatch sb, int n, float since)
        {
            const float wide = DiscHalf * 2f / Keys;
            for (int key = 0; key < Keys; key++)
                AscensionSky.DrawPillar(sb, new Vector2(SceneAt.X - DiscHalf + (key + 0.5f) * wide, SceneAt.Y), wide, ChimeHigh, KeyHeat(key, n, since), key * 0.37f);
        }

        // Метка на круге: кольцо сжимается к середине, пока удар летит
        // near — 0..1, сколько осталось до удара
        internal static void DrawMark(SpriteBatch sb, Vector2 at, float wide, float near, float power)
        {
            float high = wide * 0.24f;
            Ellipse(sb, at, wide, high, WarmTip * power);
            Ellipse(sb, at, wide * (1f - near) + 8f, high * (1f - near) + 2f, Color.Lerp(WarmRay, Color.White, near) * power);
        }

        private static void Ellipse(SpriteBatch sb, Vector2 at, float wide, float high, Color color)
        {
            var pen = new Pen(sb, color, 0);
            for (float a = 0f; a <= MathHelper.TwoPi; a += 1.5f / wide)
                pen.Put((int)MathF.Round((at.X + MathF.Cos(a) * wide) / 2f), (int)MathF.Round((at.Y + MathF.Sin(a) * high) / 2f));
            pen.Lift();
        }

        // --- Соскок ---

        private void DrawSlam(SpriteBatch sb, int n, float since)
        {
            float t = SlamClock(since, n, out int now);
            if (now >= 0 && now < SlamCount(n) && t < SlamHit)
            {
                // куда прыгнет: кольцо идёт за игроком, выбрано — замирает и сжимается; сверху — нить, по которой он упадёт
                Vector2 spot = SceneAt + new Vector2(_slamAt[now], 0f);
                float show = Ramp(t, SlamUp, SlamUp + 8);
                DrawMark(sb, spot, 92f, Ramp(t, SlamLock, SlamHit), show * (t < SlamLock ? 0.6f : 1f));
                if (t >= SlamLock)
                    DrawLink(sb, Snap(spot), Snap(new Vector2(spot.X, NPC.Center.Y + 60f)), 1f, WarmRay * (0.35f + 0.5f * Ramp(t, SlamLock, SlamHang)), 0);
                if (t > SlamHang)
                {
                    // хвост падения
                    for (int i = 0; i < 9; i++)
                    {
                        int high = 60 + (int)(170f * Hash(i * 3 + now)) / 2 * 2;
                        Vector2 at = Snap(NPC.Center + new Vector2((i - 4) * 14f, -70f - high + 30f * Hash(i)));
                        Pixels(sb, at, 2, high, IrisColor(i * 0.12f) * 0.55f);
                    }
                }
            }
        }

        // --- Осыпь ---

        private void DrawFalling(SpriteBatch sb, int n, float since)
        {
            int step = (int)MathF.Round(StairStep);
            for (int k = step + 1 + CrumbleSteps * CrumbleWaves(n); k >= step + 2; k--)
            {
                if (!StepShakes(k, step, n, since, out float ticks) || ticks > CrumbleShake + CrumbleFall + 10)
                    continue;
                Vector2 spot = FallSpot(k);
                float t = (ticks - CrumbleShake) / CrumbleFall, power = Ramp(ticks, 6f, 18f) * (1f - Ramp(ticks, CrumbleShake + CrumbleFall, CrumbleShake + CrumbleFall + 10));
                DrawMark(sb, spot, 50f, Ramp(ticks, 0f, CrumbleShake + CrumbleFall), power);
                if (t < 0f)
                {
                    // сыплется пыль — туда же, куда потом ступень
                    for (int i = 0; i < 5; i++)
                    {
                        float way = (Hash(i + k * 5) + ticks * 0.045f) % 1f;
                        if (way * 22f > ticks)
                            continue;
                        Pixels(sb, Snap(FallPoint(k, k - step, way, out _) + new Vector2((Hash(i * 3 + k) - 0.5f) * 34f, 12f)), 2, 4 + (int)(way * 8f) / 2 * 2, WarmRay * (0.8f * (1f - way * 0.6f)));
                    }
                    continue;
                }
                if (t >= 1f)
                    continue;
                for (int i = 3; i > 0; i--)
                {
                    if (t - i * 0.07f <= 0f)
                        continue;
                    Vector2 was = Snap(FallPoint(k, k - step, t - i * 0.07f, out float size));
                    DrawStep(sb, k, was, size, 0f, 1f, 0.26f - 0.06f * i);
                }
                DrawStep(sb, k, Snap(FallPoint(k, k - step, t, out float scale)), scale, 0f, 1f, 1f);
            }
        }
    }
}
