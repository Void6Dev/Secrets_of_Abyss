using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using SoADev.Common.Graphics;

namespace SoADev.Content.NPCs.Bosses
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
                    else if (Heard(Timer - jump + SlamLock))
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
                    if ((since - CrumbleRaise - CrumbleShake - CrumbleFall + SafeAhead) % CrumbleWave == 0f && since < CrumbleRaise + CrumbleWave * (CrumbleWaves(n) - 1))
                        SoundEngine.PlaySound(SoundID.Item25 with { Pitch = 0.6f, Volume = 0.8f, MaxInstances = 3 }, SceneAt);        // загорелись проходы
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
                        SoundEngine.PlaySound(WandererSounds.SunBeams with { Pitch = 0.3f, Volume = 0.8f }, GateAt);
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
                    for (int w = 0; w < CrumbleWaves(n); w++)
                    {
                        if (SafeGlow(w, since) > 0.5f && Main.rand.NextBool(3))
                            Spark(SceneAt + new Vector2(SafeX(Main.rand.Next(SafeCount), w, n) + Main.rand.NextFloat(-SafeHalf, SafeHalf), -4f), new Vector2(0f, -Main.rand.NextFloat(2f, 5f)), 1.1f);
                    }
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
            Shown(out LadderStop kind, out float since, out int n);
            switch (kind)
            {
                case LadderStop.Chime:
                    Shaded(sb, () => DrawKeys(sb, n, since));
                    break;
                case LadderStop.Ballast:
                    DrawBallast(sb, n, since);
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
                AscensionSky.DrawPillar(sb, new Vector2(SceneAt.X - DiscHalf + (key + 0.5f) * wide, SceneAt.Y), wide, ChimeHigh, Cooled(KeyHeat(key, n, since, seen: true)), key * 0.37f);
        }

        // Жар столба, когда атака оборвана: горящий опадает до нитки, разгорающийся гаснет
        private float Cooled(float heat) => heat > 1f ? 1f + (heat - 1f) * Kept : heat * Kept;

        // Метка на круге: свет встаёт над ней и сжимается, пока удар летит. near — 0..1, сколько осталось до удара
        internal static void DrawMark(SpriteBatch sb, Vector2 at, float wide, float near, float power, float high = 210f)
            => AscentBlaze.Fire(sb, () => AscentBlaze.Mark(sb, at, wide, near, power, high));

        // --- Лучи врат: позади него ---

        private void DrawGateRays(SpriteBatch sb, int n, float since)
        {
            float first = RayAngle(0, n, since), end = RaysWarn + RaysBurn(n);
            float burn = since < RaysWarn ? 0f : Ramp(since, RaysWarn - 1, RaysWarn + 6) * (1f - Ramp(since, end, end + 14));
            float warn = since < RaysWarn ? Ramp(since, 0f, RaysWarn) : 0f;
            AscentBlaze.Fire(sb, () => AscentBlaze.Rays(sb, GateAt, SceneAt, first, RaySpread, warn * Kept, burn * Kept));
        }

        // --- Соскок ---

        private void DrawSlam(SpriteBatch sb, int n, float since)
        {
            float t = SlamClock(since, n, out int now);
            if (now < 0 || now >= SlamCount(n) || t >= SlamHit)
                return;
            // куда прыгнет: свет идёт за игроком, выбрано — замирает, встаёт до самого него и сжимается
            Vector2 spot = SceneAt + new Vector2(_slamAt[now], 0f);
            float show = Ramp(t, SlamUp, SlamUp + 8) * (t < SlamLock ? 0.6f : 1f) * Kept, dive = Ramp(t, SlamHang - 3, SlamHit - 3);
            AscentBlaze.Fire(sb, () =>
            {
                AscentBlaze.Mark(sb, spot, 92f, Ramp(t, SlamLock, SlamHit), show, 150f + 330f * Ramp(t, SlamLock, SlamHang));
                AscentBlaze.Tail(sb, NPC.Center + new Vector2(0f, 26f), Vector2.UnitY, 240f + 260f * dive, 112f, dive > 0f ? (0.35f + 0.65f * dive) * Kept : 0f, 0.3f + now * 0.2f, shock: 1f);
            });
        }

        // Звёздный след за ним: и вверх, и вниз
        private void DrawSlamTrail(SpriteBatch sb, int n, float since)
        {
            float t = SlamClock(since, n, out int now);
            if (now < 0 || now > SlamCount(n))
                return;
            Vector2 speed = NPC.velocity + new Vector2(0f, _lift);
            float fast = speed.Length(), heat = Ramp(fast, 5f, 20f) * (now < SlamCount(n) && t >= SlamHit ? 1f - Ramp(t, SlamHit, SlamHit + 5) : 1f) * Kept;
            if (heat > 0f)
                AscentBlaze.Fire(sb, () => AscentBlaze.Tail(sb, NPC.Center, speed / fast, 150f + MathF.Min(fast, 60f) * 7f, 74f, heat, 0.6f, cool: 1f));
        }

        // --- Осыпь ---

        private const int StepBurst = 30;

        private void DrawFalling(SpriteBatch sb, int n, float since)
        {
            int step = (int)MathF.Round(StairStep), last = step + 1 + CrumbleSteps * CrumbleWaves(n);
            const int hit = CrumbleShake + CrumbleFall;
            // холодный свет проходов, жар там, куда упадёт, и хвост за тем, что уже летит
            AscentBlaze.Fire(sb, () =>
            {
                for (int wave = 0; wave < CrumbleWaves(n); wave++)
                {
                    float glow = SafeGlow(wave, since) * Kept;
                    for (int i = 0; i < SafeCount; i++)
                        AscentBlaze.Mark(sb, SceneAt + new Vector2(SafeX(i, wave, n), 0f), SafeHalf + 14f, 1f - Ease(glow), glow, 330f, cool: 1f);
                }
                for (int k = last; k >= step + 2; k--)
                {
                    if (!StepShakes(k, step, n, since, out float ticks) || ticks > hit + 8)
                        continue;
                    float near = Ramp(ticks, 0f, hit), t = (ticks - CrumbleShake) / CrumbleFall;
                    AscentBlaze.Mark(sb, FallSpot(k), 52f, near, Ramp(ticks, 6f, 18f) * (0.45f + 0.55f * near) * (1f - Ramp(ticks, hit, hit + 8)) * Kept, 90f + 90f * near);
                    if (t is <= 0.02f or >= 1f)
                        continue;
                    Vector2 at = FallPoint(k, k - step, t, out float scale), way = at - FallPoint(k, k - step, t - 0.02f, out _);
                    if (way != Vector2.Zero)
                        AscentBlaze.Tail(sb, at + new Vector2(0f, 8f), Vector2.Normalize(way), 50f + 190f * t, 48f * scale, (0.55f + 0.45f * t) * Kept, Hash(k));
                }
            });
            for (int k = last; k >= step + 2; k--)
            {
                if (!StepShakes(k, step, n, since, out float ticks) || ticks >= hit)
                    continue;
                float t = (ticks - CrumbleShake) / CrumbleFall;
                if (t >= 0f)
                {
                    DrawStep(sb, k, Snap(FallPoint(k, k - step, t, out float scale)), scale, 0f, 1f, Kept);
                    continue;
                }
                // сыплется пыль — туда же, куда потом ступень
                for (int i = 0; i < 5; i++)
                {
                    float way = (Hash(i + k * 5) + ticks * 0.045f) % 1f;
                    if (way * 22f <= ticks)
                        Pixels(sb, Snap(FallPoint(k, k - step, way, out _) + new Vector2((Hash(i * 3 + k) - 0.5f) * 34f, 12f)), 2, 4 + (int)(way * 8f) / 2 * 2, WarmRay * (0.8f * (1f - way * 0.6f) * Kept));
                }
            }
            AscentBlaze.Fire(sb, () =>
            {
                for (int k = last; k >= step + 2; k--)
                {
                    if (StepShakes(k, step, n, since, out float ticks) && ticks >= hit)
                        AscentBlaze.Burst(sb, FallSpot(k), 1f - (1f - (ticks - hit) / StepBurst) * Kept, 92f, Hash(k + 11));
                }
            });
        }
    }
}
