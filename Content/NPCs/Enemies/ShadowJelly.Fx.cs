using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using SoADev.Common.Graphics;
using SoADev.Common.Graphics.Particles;
using SoADev.Common.Utils;

namespace SoADev.Content.NPCs.Enemies
{
    // Показ медузы-тени, только косметика клиента.
    //   • Толчок колокола: струя пузырей из-под юбки, на рывке — тень тела позади.
    //   • Отступает — выпускает чернильное облако, за ним её хуже видно.
    //   • Гаснет перед строем: свет и вода стягиваются в точку, на новом месте выплёскиваются обратно.
    //   • Заряд: мятные искры сбегаются из воды к колоколу, между лентами трещат короткие дуги.
    //   • Разряд: рваная волна во весь радиус, брызги тока, лёгкий толчок экрана рядом.
    //   • Пустая: еле тлеет, изредка сыплет искрой — в чёрной воде видно, кого добивать.
    //   • Ранение: вспышка пятен и густые капли. Смерть: последняя вспышка, чернила, куски купола и ленты.
    internal partial class ShadowJelly
    {
        private enum PulseKind { Drift, Hunt, Retreat }

        private static readonly Color SparkColor = new(146, 220, 186);
        private static readonly Color SparkCore = new(225, 255, 240);
        private static readonly Color BubbleColor = new(190, 170, 240);
        private static readonly Color InkColor = new(74, 40, 112);
        private static readonly Color JellyBlood = new(186, 74, 168);
        private static readonly Color ArcHalo = new(120, 50, 200, 90);

        private const int GhostCount = 3;
        private const int GhostStep = 4;
        private const float GhostMinSpeed = 3f;
        private const float SpentGlow = 0.2f;
        private const int HurtFlashTicks = 9;
        private const float SkirtOffset = 14f;     // от центра колокола до юбки
        private const float RibbonLength = 56f;

        private JellyState _shownState;
        private bool _shown;
        private int _hurtFlash;
        private int _sputter;

        private float HurtFlash => _hurtFlash / (float)HurtFlashTicks;

        // Ось тела: от купола к лентам
        private Vector2 Down => (NPC.rotation + MathHelper.PiOver2).ToRotationVector2();

        public override void PostAI()
        {
            if (Main.dedServ)
                return;

            if (_hurtFlash > 0)
                _hurtFlash--;
            // Смена состояния, а не такт таймера: в мультиплеере таймер приходит уже сдвинутым
            if (_shown && State != _shownState)
                OnStateShown(_shownState, State);
            _shownState = State;
            _shown = true;

            if (State == JellyState.Spent)
                SputterFx();
        }

        private void OnStateShown(JellyState from, JellyState to)
        {
            switch (to)
            {
                case JellyState.Charge:
                    SoundEngine.PlaySound(SoundID.DD2_LightningBugZap with { Volume = 0.6f, Pitch = -0.5f }, NPC.Center);
                    break;
                case JellyState.Discharge:
                    DischargeFx();
                    break;
                case JellyState.Spent when from == JellyState.Discharge:
                    // Выдохлась: остатки света осыпаются с лент
                    for (int i = 0; i < 8; i++)
                    {
                        Vector2 at = NPC.Center + Down * Main.rand.NextFloat(SkirtOffset, RibbonLength) + Main.rand.NextVector2Circular(14f, 4f);
                        SoAParticles.SpawnDroplet(at, new Vector2(Main.rand.NextFloat(-0.4f, 0.4f), Main.rand.NextFloat(0.1f, 0.6f)),
                            Main.rand.NextBool() ? SparkColor : GlowColor, life: Main.rand.Next(30, 60), gravity: 0.015f, drag: 0.97f);
                    }
                    _sputter = 20;
                    break;
                case JellyState.Drift when from == JellyState.Spent:
                    SoAParticles.SpawnGlow(NPC.Center, Vector2.Zero, GlowColor * 0.45f, 20f, 80f, 18);
                    break;
            }
        }

        private void PlayPulseEffects(PulseKind kind)
        {
            if (Main.netMode == NetmodeID.Server)
                return;

            bool strong = kind != PulseKind.Drift;
            if (strong)
                SoundEngine.PlaySound(SoundID.SplashWeak with { Volume = 0.6f, Pitch = kind == PulseKind.Retreat ? 0.1f : 0.4f }, NPC.Center);

            Vector2 back = Down;
            if (kind == PulseKind.Retreat)
                back = -NPC.velocity.SafeNormalize(-back);
            Vector2 side = new(-back.Y, back.X);
            Vector2 skirt = NPC.Center + back * SkirtOffset;
            for (int i = 0; i < (strong ? 9 : 3); i++)
            {
                SoAParticles.SpawnBubble(skirt + side * Main.rand.NextFloat(-14f, 14f),
                    back * Main.rand.NextFloat(0.4f, strong ? 3f : 1.2f) + side * Main.rand.NextFloat(-0.4f, 0.4f),
                    Main.rand.NextFloat(2f, strong ? 4.5f : 3f), BubbleColor, Main.rand.Next(40, 80));
            }
            if (!strong)
                return;

            // Струя бьёт двумя завитками по краям юбки
            for (int i = 0; i < 6; i++)
            {
                float edge = i % 2 == 0 ? 1f : -1f;
                SoAParticles.SpawnStreak(skirt + side * (edge * Main.rand.NextFloat(6f, 14f)),
                    (back * Main.rand.NextFloat(1.5f, 3.2f)).RotatedBy(-edge * Main.rand.NextFloat(0.1f, 0.5f)), GlowColor * 0.45f, 2f,
                    gravity: 0f, life: Main.rand.Next(12, 20), lengthPerSpeed: 4f);
            }
            if (kind == PulseKind.Retreat)
                InkFx(NPC.Center + back * 8f, back * 0.8f, 4);
        }

        private static void InkFx(Vector2 at, Vector2 velocity, int count)
        {
            for (int i = 0; i < count; i++)
            {
                SoAParticles.SpawnCloud(at + Main.rand.NextVector2Circular(12f, 10f), velocity + Main.rand.NextVector2Circular(0.6f, 0.6f),
                    InkColor, i == 0 ? 4 : 2, 0.8f, Main.rand.Next(50, 80), 0.95f, 0.004f);
            }
        }

        // --- Строй ---

        private void FadeOutFx()
        {
            if (!Main.rand.NextBool(2))
                return;
            Vector2 from = Main.rand.NextVector2CircularEdge(34f, 34f);
            SoAParticles.SpawnStreak(NPC.Center + from, from * -0.09f, GlowColor * 0.7f, 2f, gravity: 0f, life: 11, lengthPerSpeed: 3f);
        }

        private void BlinkFx(Vector2 from, Vector2 to)
        {
            SoundEngine.PlaySound(BlinkSound, to);
            InkFx(from, Vector2.Zero, 3);
            SoAParticles.SpawnGlow(to, Vector2.Zero, GlowColor * 0.5f, 14f, 76f, 16);
            SoAParticles.SpawnGlint(to, SparkColor, 14f, 12);
            for (int i = 0; i < 12; i++)
            {
                Vector2 direction = Main.rand.NextVector2Unit();
                SoAParticles.SpawnStreak(to + direction * 8f, direction * Main.rand.NextFloat(1.5f, 4f), i % 3 == 0 ? SparkColor : GlowColor, 2f,
                    gravity: 0f, life: Main.rand.Next(10, 18), lengthPerSpeed: 3f);
            }
        }

        // --- Заряд и разряд ---

        private void ChargeFx()
        {
            float elapsed = ChargeTicks - Timer;
            if (elapsed <= DimTicks || Main.rand.NextFloat() > 0.35f + 0.5f * ChargeProgress)
                return;

            // Искра доходит до колокола ровно к концу своей жизни
            Vector2 from = Main.rand.NextVector2CircularEdge(DischargeRadius * 0.8f, DischargeRadius * 0.8f) * Main.rand.NextFloat(0.7f, 1f);
            const int Travel = 18;
            SoAParticles.SpawnStreak(NPC.Center + from, -from / Travel * 1.25f, SparkColor * (0.5f + 0.5f * ChargeProgress), 2f,
                gravity: 0f, life: Travel, lengthPerSpeed: 1.6f);
        }

        // Ток перескакивает между лентами, а перед самым разрядом бьёт в воду наружу
        private void DrawCharge(SpriteBatch spriteBatch)
        {
            bool charging = State == JellyState.Charge && ChargeProgress > 0.5f;
            if (!charging && State != JellyState.Discharge)
                return;

            int step = (int)(Main.GameUpdateCount / 3);
            int seed = NPC.whoAmI * 811 + step;
            var rand = new Terraria.Utilities.UnifiedRandom(seed);
            if (rand.NextBool(3))
                return;

            float strength = charging ? ChargeProgress : 0.9f;
            Vector2 down = Down, side = new(-down.Y, down.X);
            Vector2 a = NPC.Center + down * rand.NextFloat(SkirtOffset, RibbonLength) - side * 12f;
            Vector2 b = NPC.Center + down * rand.NextFloat(SkirtOffset, RibbonLength) + side * 12f;
            SoAVfx.BeginPixelDeferred(spriteBatch);
            PixelLightning.Draw(a, b, seed, SparkCore * strength, SparkColor * strength, segment: 8f, jag: 5f, forkChance: 0.2f,
                width: 1, halo: ArcHalo * strength);
            if (charging && ChargeProgress > 0.75f)
            {
                Vector2 outward = rand.NextFloat(MathHelper.TwoPi).ToRotationVector2();
                PixelLightning.Draw(NPC.Center + outward * 20f, NPC.Center + outward * rand.NextFloat(46f, 78f), seed + 1, SparkCore * strength,
                    ArcColor * strength, segment: 12f, jag: 7f, forkChance: 0.35f, width: 1, halo: ArcHalo * strength);
            }
            SoAVfx.EndPixelBatch(spriteBatch);
        }

        private void DischargeFx()
        {
            Vector2 at = NPC.Center;
            SoundEngine.PlaySound(DischargeSound, at);
            SoAImpactFx.Shock(at, DischargeRadius * 2.15f, ArcColor, GlowColor * 0.8f, 18);
            SoAParticles.AddLight(at, GlowColor, 1.5f, 18);
            if (Main.LocalPlayer.Distance(at) < DischargeRadius * 3f)
                ScreenShake.Punch(at, Main.rand.NextVector2Unit(), 2.5f, 7f, 10, DischargeRadius * 4f, nameof(ShadowJelly));
            for (int i = 0; i < 22; i++)
            {
                Vector2 direction = (MathHelper.TwoPi * (i + Main.rand.NextFloat(0.7f)) / 22f).ToRotationVector2();
                SoAParticles.SpawnStreak(at + direction * 16f, direction * Main.rand.NextFloat(5f, 9f), i % 3 == 0 ? SparkColor : ArcColor, 2f,
                    gravity: 0f, life: Main.rand.Next(12, 20), lengthPerSpeed: 2.6f);
                if (i % 2 == 0)
                    SoAParticles.SpawnBubble(at + direction * 20f, direction * Main.rand.NextFloat(1.5f, 4f), Main.rand.NextFloat(2f, 5f), BubbleColor, 60);
            }
        }

        private void SputterFx()
        {
            if (--_sputter > 0)
                return;
            _sputter = Main.rand.Next(14, 28);
            Vector2 at = NPC.Center + Down * Main.rand.NextFloat(-6f, 34f) + Main.rand.NextVector2Circular(14f, 4f);
            SoAParticles.SpawnGlint(at, SparkColor * 0.8f, 7f, 9);
            SoAParticles.SpawnDroplet(at, new Vector2(Main.rand.NextFloat(-0.3f, 0.3f), 0.3f), SparkColor * 0.7f, life: 34, gravity: 0.015f, drag: 0.97f);
            SoAParticles.AddLight(at, GlowColor, 0.3f, 9);
        }

        // --- Тень позади на рывке ---

        private void DrawGhosts(SpriteBatch spriteBatch, Texture2D texture, Vector2 screenPos, Vector2 origin, float glow)
        {
            float speed = NPC.velocity.Length();
            if (speed < GhostMinSpeed || InFormation && Timer < GatherTick)
                return;
            float strength = MathHelper.Clamp((speed - GhostMinSpeed) / 4f, 0f, 1f) * Math.Min(glow, 1f);
            for (int i = GhostCount; i >= 1; i--)
            {
                int index = i * GhostStep - 1;
                if (NPC.oldPos[index] == Vector2.Zero)
                    continue;
                Vector2 at = NPC.oldPos[index] + NPC.Size / 2f - screenPos;
                float fade = strength * (0.34f - 0.08f * i);
                spriteBatch.Draw(_glowMask?.Value ?? texture, at, NPC.frame, SoAVfx.Additive(GlowColor * (fade * 1.6f)), NPC.rotation, origin,
                    NPC.scale * (1f - 0.05f * i), SpriteEffects.None, 0f);
                spriteBatch.Draw(texture, at, NPC.frame, SoAVfx.Additive(GlowColor * fade), NPC.rotation, origin,
                    NPC.scale * (1f - 0.05f * i), SpriteEffects.None, 0f);
            }
        }

        // --- Урон ---

        public override void HitEffect(NPC.HitInfo hit)
        {
            if (Main.netMode == NetmodeID.Server)
                return;

            bool dead = NPC.life <= 0;
            _hurtFlash = HurtFlashTicks;
            for (int i = 0; i < (dead ? 16 : 5); i++)
            {
                SoAParticles.SpawnBloodDrop(NPC.Center + Main.rand.NextVector2Circular(14f, 10f),
                    new Vector2(hit.HitDirection * Main.rand.NextFloat(0.4f, 2.4f), Main.rand.NextFloat(-2f, 0.8f)) * (dead ? 1.6f : 1f),
                    Color.Lerp(JellyBlood, GlowColor, Main.rand.NextFloat(0.6f)), Main.rand.NextBool(3) ? 4f : 2f, Main.rand.Next(40, 70),
                    gravity: 0.03f, drag: 0.95f);
            }
            for (int i = 0; i < (dead ? 10 : 2); i++)
            {
                SoAParticles.SpawnBubble(NPC.Center + Main.rand.NextVector2Circular(16f, 12f), Main.rand.NextVector2Circular(1.5f, 1.5f),
                    Main.rand.NextFloat(2f, 4.5f), BubbleColor, Main.rand.Next(50, 90));
            }
            if (State != JellyState.Spent)
            {
                for (int i = 0; i < (dead ? 14 : 3); i++)
                {
                    SoAParticles.SpawnStreak(NPC.Center, Main.rand.NextVector2Unit() * Main.rand.NextFloat(2f, dead ? 6f : 4f),
                        Main.rand.NextBool(3) ? GlowColor : SparkColor, 2f, gravity: 0.02f, life: Main.rand.Next(12, 22), lengthPerSpeed: 2.5f);
                }
            }
            if (dead)
                DeathFx(hit);
        }

        private void DeathFx(NPC.HitInfo hit)
        {
            SoAImpactFx.Arc(NPC.Center, 96f, ArcColor * 0.8f, GlowColor * 0.6f, 16);
            SoAParticles.SpawnGlow(NPC.Center, Vector2.Zero, GlowColor * 0.7f, 110f, 30f, 18);
            SoAParticles.AddLight(NPC.Center, GlowColor, 1.2f, 20);
            InkFx(NPC.Center, new Vector2(hit.HitDirection * 0.4f, 0f), 6);
            BodyGores.Burst(NPC, "ShadowJelly", BodyGores.ShadowJelly, NPC.Center, new Vector2(NPC.frame.Width / 2f, BellCenterFrameY),
                NPC.frame.Width, false, hit, NPC.rotation, 0.8f);
        }
    }
}
