using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using SoADev.Common.Graphics;
using SoADev.Common.Graphics.Particles;

namespace SoADev.Content.NPCs.Enemies
{
    // Показ угря. Всё здесь — косметика клиента, на бой не влияет; точки берутся с позвоночника,
    // который строит отрисовка, так что эффекты сидят ровно на изогнутом теле.
    //   • Засада: тлеет один фонарь на хвосте; проснулся — свет пробегает от хвоста к голове (fxAlert).
    //   • Плавание: струйка пузырей с кончика хвоста (чаще на скорости), редкий выдох из жабры,
    //     светлые штрихи кильватера за хвостом. Разгон — хвост бьёт чаще (FindFrame) и след гуще.
    //   • Резкий поворот: на изгибе тела вихрь пузырей и брызги, выброшенные наружу поворота.
    //   • Замах: заряд бежит от хвоста к голове (маска свечения), за фронтом вода «кипит» мелкими
    //     пузырьками, на фронте проскакивают короткие дуги; пасть втягивает воду. Прицел заперт —
    //     блик в глазу и щелчок: дальше угорь уже не доворачивает.
    //   • Рывок: кольцо-хлопок у головы и конус пузырей назад, по телу бегут дуги тока,
    //     за телом — пузырьковый след и штрихи скорости, а в воде ещё миг дрожит пробитый током канал.
    //     Вылет из воды — брызги по ходу. Удар о стену — кольцо, крошка, трещина и фонтан искр.
    //   • Разряд (после рывка): вспышка и искры со всего тела, потом тело вяло потрескивает,
    //     из жабры идут пузыри. Снова заряжен — искра в глазу.
    //   • Удар по игроку: дуга тока от пасти к игроку и искры на нём.
    //   • Ранение: пузыри и кровь, заряженный — ещё и искры. Смерть — последний разряд.
    internal partial class Eel
    {
        private static readonly Color WakeColor = new(150, 210, 255);
        private static readonly Color BubbleColor = new(170, 215, 255);
        private static readonly Color ArcCore = new(235, 255, 255);
        private static readonly Color ArcEdge = new(90, 205, 255);
        private static readonly Color ArcHalo = new(40, 120, 220, 110);

        // Точки тела в px кадра (лицом влево, от кончика морды)
        private const float MouthFrameX = 8f;
        private const float GillFrameX = 32f;
        private const float TailFrameX = 184f;   // фонарь на кончике хвоста

        private const float WakeMinSpeed = 2.5f;
        private const float TurnMinSpeed = 3.5f;
        private const float TurnThreshold = 0.09f;   // рад за тик
        private const int TurnCooldown = 18;
        private const float AccelThreshold = 0.25f;
        private const int ShockArcTicks = 12;
        private const float WakeGlowTicks = 24f;
        private const int ChannelTicks = 16;        // столько канал рывка дотлевает в воде
        private static readonly Color GritColor = new(176, 160, 132);

        private Vector2 fxPrevVelocity;
        private EelState fxPrevState;
        private bool fxPrevWet;
        private bool fxStarted;
        private int fxTurnCooldown;
        private int fxBreathTimer = 90;
        private int fxSputterTimer;

        // Дуги рисуются в PreDraw: короткая дуга по телу и дуга удара до игрока
        private int crackleTicks;
        private float crackleFrom, crackleTo, crackleSide, crackleStrength;
        private int crackleSeed;
        private int shockTicks;
        private int shockTarget = -1;

        private float fxAlert;          // 0 — огни погашены, 1 — горит весь
        private bool fxLocked;
        private bool channelLive;       // рывок ещё идёт, конец канала едет за телом
        private Vector2 channelFrom, channelTo;
        private int channelTicks, channelSeed;

        private void UpdateFx()
        {
            float speed = NPC.velocity.Length();
            float prevSpeed = fxPrevVelocity.Length();
            bool wet = NPC.wet;
            Vector2 forward = NPC.velocity.SafeNormalize(new Vector2(bodyFacing, 0f));

            if (fxStarted)
            {
                if (State != fxPrevState)
                    OnStateChanged(fxPrevState, State, forward);
                if (wet != fxPrevWet && speed > 3f)
                    SurfaceSplash(wet, forward, speed);
            }
            else
            {
                fxAlert = State == EelState.Lurk ? 0f : 1f;
            }
            fxAlert = MathHelper.Clamp(fxAlert + (State == EelState.Lurk ? -1f : 1f) / WakeGlowTicks, 0f, 1f);

            if (wet)
            {
                SwimFx(speed, prevSpeed, forward);
                if (State == EelState.Swim)
                    TurnFx(speed, prevSpeed);
            }

            switch (State)
            {
                case EelState.Windup:
                    ChargeFx(wet);
                    break;
                case EelState.Dash:
                    DashFx(wet, forward, speed);
                    break;
                case EelState.Recover:
                    SputterFx(wet);
                    break;
            }
            UpdateChannel(wet);

            if (fxTurnCooldown > 0)
                fxTurnCooldown--;
            if (crackleTicks > 0)
                crackleTicks--;
            if (shockTicks > 0)
                shockTicks--;

            fxPrevVelocity = NPC.velocity;
            fxPrevState = State;
            fxPrevWet = wet;
            fxStarted = true;
        }

        // --- Плавание ---

        private void SwimFx(float speed, float prevSpeed, Vector2 forward)
        {
            Vector2 tail = FramePoint(TailFrameX);

            // Струйка с хвоста: хвост толкает воду, на скорости пузырей больше
            if (Main.rand.NextFloat() < 0.03f + speed * 0.022f)
            {
                SoAParticles.SpawnBubble(tail + Main.rand.NextVector2Circular(3f, 3f),
                    -forward * Main.rand.NextFloat(0.2f, 0.6f) + Main.rand.NextVector2Circular(0.3f, 0.3f),
                    Main.rand.NextFloat(2f, 3.5f), BubbleColor, Main.rand.Next(50, 85));
            }

            // Кильватер: светлые штрихи остаются позади хвоста и медленно гаснут
            if (speed > WakeMinSpeed && Main.GameUpdateCount % 2 == 0)
            {
                float k = MathHelper.Clamp((speed - WakeMinSpeed) / 5f, 0f, 1f);
                SoAParticles.SpawnStreak(tail + Main.rand.NextVector2Circular(4f, 4f), -forward * 1.2f,
                    WakeColor * (0.15f + 0.25f * k), 2f, gravity: 0f, life: 22, lengthPerSpeed: 6f);
            }

            // Разгон: хвост рвёт воду — гуще след и пузыри вдоль задней половины тела
            if (speed - prevSpeed > AccelThreshold)
            {
                for (int i = 0; i < 2; i++)
                {
                    Vector2 at = FramePoint(Main.rand.NextFloat(110f, TailFrameX));
                    SoAParticles.SpawnBubble(at, -forward * Main.rand.NextFloat(0.6f, 1.4f),
                        Main.rand.NextFloat(2f, 4f), BubbleColor, 60);
                    SoAParticles.SpawnStreak(tail, -forward.RotatedByRandom(0.3f) * 2f, WakeColor * 0.4f, 2f,
                        gravity: 0f, life: 18, lengthPerSpeed: 6f);
                }
            }

            // Выдох жабрами — пара пузырей раз в полторы-две секунды, на рывке не до того
            if (State != EelState.Dash && --fxBreathTimer <= 0)
            {
                fxBreathTimer = Main.rand.Next(80, 130);
                Vector2 gill = FramePoint(GillFrameX);
                int count = Main.rand.Next(2, 4);
                for (int i = 0; i < count; i++)
                {
                    SoAParticles.SpawnBubble(gill + Main.rand.NextVector2Circular(2f, 3f),
                        new Vector2(Main.rand.NextFloat(-0.3f, 0.3f), -Main.rand.NextFloat(0.3f, 0.8f)),
                        Main.rand.NextFloat(2f, 3f), BubbleColor, Main.rand.Next(60, 90));
                }
            }
        }

        // Резкий поворот: вода срывается с изгиба тела наружу поворота
        private void TurnFx(float speed, float prevSpeed)
        {
            if (fxTurnCooldown > 0 || speed < TurnMinSpeed || prevSpeed < TurnMinSpeed)
                return;

            float cross = fxPrevVelocity.X * NPC.velocity.Y - fxPrevVelocity.Y * NPC.velocity.X;
            float turn = (float)Math.Asin(MathHelper.Clamp(cross / (speed * prevSpeed), -1f, 1f));
            if (Math.Abs(turn) < TurnThreshold)
                return;

            fxTurnCooldown = TurnCooldown;
            Vector2 forward = NPC.velocity / speed;
            // Наружу поворота — против направления, куда поворачивает скорость
            Vector2 outward = new Vector2(-forward.Y, forward.X) * -Math.Sign(turn);
            Vector2 bend = FramePoint(96f);
            for (int i = 0; i < 7; i++)
            {
                Vector2 at = FramePoint(Main.rand.NextFloat(60f, 150f));
                SoAParticles.SpawnBubble(at + Main.rand.NextVector2Circular(4f, 4f),
                    (outward * Main.rand.NextFloat(0.8f, 2.2f)).RotatedByRandom(0.5f),
                    Main.rand.NextFloat(2f, 4.5f), BubbleColor, Main.rand.Next(50, 80));
            }
            for (int i = 0; i < 4; i++)
            {
                SoAParticles.SpawnStreak(bend + Main.rand.NextVector2Circular(8f, 8f),
                    (outward * Main.rand.NextFloat(1.5f, 3f)).RotatedByRandom(0.6f), WakeColor * 0.5f, 2f,
                    gravity: 0f, life: 16, lengthPerSpeed: 4f);
            }
        }

        // Вылет из воды и возвращение: брызги по ходу, на входе — облако пузырей
        private void SurfaceSplash(bool entering, Vector2 forward, float speed)
        {
            Vector2 head = FramePoint(MouthFrameX);
            for (int i = 0; i < 12; i++)
            {
                Vector2 velocity = (entering ? new Vector2(forward.X, -1f) : forward).RotatedByRandom(0.7f)
                    * speed * Main.rand.NextFloat(0.25f, 0.6f);
                if (velocity.Y > 0f)
                    velocity.Y = -velocity.Y;
                SoAParticles.SpawnDroplet(head + Main.rand.NextVector2Circular(8f, 4f), velocity, WakeColor);
            }
            if (!entering)
                return;
            for (int i = 0; i < 10; i++)
            {
                SoAParticles.SpawnBubble(head + Main.rand.NextVector2Circular(10f, 8f) + forward * 12f,
                    -forward * Main.rand.NextFloat(0.5f, 2f) + Main.rand.NextVector2Circular(0.6f, 0.6f),
                    Main.rand.NextFloat(2f, 5f), BubbleColor, Main.rand.Next(50, 90));
            }
        }

        // --- Атака ---

        private void OnStateChanged(EelState from, EelState to, Vector2 forward)
        {
            Vector2 head = FramePoint(MouthFrameX);
            switch (to)
            {
                case EelState.Windup:
                    // Заряд зарождается в хвосте. Второй замах злее: вспышка по всему телу
                    fxLocked = false;
                    bool second = Attack == Strike.Second;
                    SoundEngine.PlaySound(SoundID.DD2_LightningBugZap with { Volume = 0.7f, Pitch = second ? 0.2f : -0.3f }, NPC.Center);
                    SoAParticles.SpawnGlint(FramePoint(TailFrameX), ArcEdge, second ? 18f : 12f, 14);
                    if (second)
                    {
                        SoAParticles.SpawnGlow(FramePoint(90f), Vector2.Zero, GlowColor * 0.4f, 120f, 50f, 14);
                        SetCrackle(0f, 1f, 1f, 6);
                    }
                    break;

                case EelState.Dash:
                    SoundEngine.PlaySound(SoundID.Item96 with { Volume = 0.6f, Pitch = 0.4f }, NPC.Center);
                    // Хлопок: кольцо у головы, вспышка, конус пузырей назад, разлёт искр
                    SoAImpactFx.Arc(head, 70f, ArcCore * 0.9f, ArcEdge * 0.7f, 14);
                    SoAParticles.SpawnGlow(head, Vector2.Zero, GlowColor * 0.6f, 30f, 100f, 14);
                    SoAParticles.AddLight(head, GlowColor, 1.2f, 14);
                    if (NPC.wet)
                    {
                        for (int i = 0; i < 18; i++)
                        {
                            Vector2 velocity = (-forward).RotatedByRandom(0.7f) * Main.rand.NextFloat(1.5f, 5f);
                            SoAParticles.SpawnBubble(FramePoint(Main.rand.NextFloat(0f, 60f)) + Main.rand.NextVector2Circular(6f, 6f),
                                velocity, Main.rand.NextFloat(2f, 5f), BubbleColor, Main.rand.Next(40, 70));
                        }
                    }
                    for (int i = 0; i < 8; i++)
                    {
                        Dust spark = Dust.NewDustPerfect(head, DustID.Electric, Main.rand.NextVector2Circular(4f, 4f), 0, default, 0.8f);
                        spark.noGravity = true;
                    }
                    SetCrackle(0f, 0.4f, 1f, 8);
                    channelLive = NPC.wet;
                    channelFrom = channelTo = head;
                    channelSeed = Main.rand.Next(10000);
                    break;

                case EelState.Recover when Attack == Strike.Slammed:
                    SlamFx(fxPrevVelocity.SafeNormalize(forward));
                    break;

                case EelState.Recover when from == EelState.Dash:
                    // Разряд: искры со всего тела, вспышка в середине
                    for (int i = 0; i < 6; i++)
                    {
                        Vector2 at = FramePoint(16f + i * 30f);
                        Vector2 normal = BodyNormal(16f + i * 30f) * (i % 2 == 0 ? 1f : -1f);
                        for (int j = 0; j < 2; j++)
                        {
                            SoAParticles.SpawnStreak(at, (normal * Main.rand.NextFloat(2f, 4f)).RotatedByRandom(0.6f),
                                ArcEdge, 2f, gravity: 0.05f, life: Main.rand.Next(10, 18), lengthPerSpeed: 2.5f);
                        }
                        Dust spark = Dust.NewDustPerfect(at, DustID.Electric, normal * 2f, 0, default, 0.7f);
                        spark.noGravity = true;
                    }
                    SoAParticles.SpawnGlow(FramePoint(90f), Vector2.Zero, GlowColor * 0.45f, 60f, 140f, 12);
                    SoAParticles.AddLight(FramePoint(90f), GlowColor, 0.9f, 10);
                    fxSputterTimer = 10;
                    break;

                case EelState.Swim when from == EelState.Lurk:
                    // Проснулся: распрямляется, стряхивая пузыри, глаз вспыхивает последним
                    SoundEngine.PlaySound(SoundID.DD2_LightningBugZap with { Volume = 0.45f, Pitch = -0.7f }, NPC.Center);
                    SoAParticles.SpawnGlint(FramePoint(TailFrameX), ArcEdge, 14f, 14);
                    for (int i = 0; i < 12; i++)
                    {
                        SoAParticles.SpawnBubble(BodyPoint(Main.rand.NextFloat()) + Main.rand.NextVector2Circular(6f, 6f),
                            Main.rand.NextVector2Circular(1.2f, 1.2f), Main.rand.NextFloat(2f, 4f), BubbleColor, Main.rand.Next(50, 90));
                    }
                    break;

                case EelState.Swim when from == EelState.Recover:
                    // Снова заряжен — искра в глазу
                    SoAParticles.SpawnGlint(FramePoint(12f), new Color(255, 140, 110), 10f, 12);
                    break;
            }
        }

        // Замах: за фронтом заряда вода кипит мелкими пузырьками, на фронте проскакивают дуги
        private void ChargeFx(bool wet)
        {
            float front = 1f - WindupProgress;   // 1 — хвост, 0 — голова
            float frontX = MathHelper.Lerp(HeadCenterFrameX, TailFrameX, front);

            if (wet && Main.rand.NextBool(2))
            {
                float x = Main.rand.NextFloat(frontX, TailFrameX);
                SoAParticles.SpawnBubble(FramePoint(x) + Main.rand.NextVector2Circular(5f, 5f),
                    new Vector2(Main.rand.NextFloat(-0.2f, 0.2f), -Main.rand.NextFloat(0.4f, 1f)),
                    Main.rand.NextFloat(1.5f, 2.5f), BubbleColor, Main.rand.Next(30, 55));
            }

            // Пасть втягивает воду: штрихи сбегаются к ней спереди
            Vector2 mouth = FramePoint(MouthFrameX);
            if (wet && WindupProgress > 0.35f && Main.rand.NextBool(2))
            {
                Vector2 ahead = (mouth - NPC.Center).SafeNormalize(new Vector2(bodyFacing, 0f)).RotatedByRandom(0.9f);
                float reach = Main.rand.NextFloat(30f, 54f);
                SoAParticles.SpawnStreak(mouth + ahead * reach, -ahead * (reach / 13f), WakeColor * (0.25f + 0.35f * WindupProgress), 2f,
                    gravity: 0f, life: 13, lengthPerSpeed: 3f);
            }

            if (!fxLocked && Timer <= AimLockTicks)
            {
                fxLocked = true;
                SoundEngine.PlaySound(SoundID.Item93 with { Volume = 0.35f, Pitch = 0.6f, MaxInstances = 2 }, NPC.Center);
                SoAParticles.SpawnGlint(FramePoint(12f), new Color(255, 140, 110), 16f, AimLockTicks + 4, () => FramePoint(12f));
                SoAParticles.AddLight(mouth, GlowColor, 0.7f, AimLockTicks);
            }

            if (Main.GameUpdateCount % 4 == 0)
            {
                float span = 20f / 192f;
                SetCrackle(front - span, front + span, 0.6f + 0.4f * WindupProgress, 3);
            }

            // Конец замаха: в раскрытой пасти искрит
            if (WindupProgress > 0.75f && Main.rand.NextBool(3))
            {
                Dust spark = Dust.NewDustPerfect(FramePoint(MouthFrameX) + Main.rand.NextVector2Circular(4f, 4f),
                    DustID.Electric, Main.rand.NextVector2Circular(1.5f, 1.5f), 0, default, 0.6f);
                spark.noGravity = true;
            }
        }

        // Рывок: ток бежит по телу, за телом пузырьковый след и штрихи скорости
        private void DashFx(bool wet, Vector2 forward, float speed)
        {
            if (Main.GameUpdateCount % 3 == 0)
            {
                float a = Main.rand.NextFloat(0f, 0.75f);
                SetCrackle(a, a + Main.rand.NextFloat(0.12f, 0.25f), DashStrength, 3);
            }

            Vector2 side = new(-forward.Y, forward.X);
            Vector2 at = FramePoint(Main.rand.NextFloat(20f, TailFrameX));
            SoAParticles.SpawnStreak(at + side * Main.rand.NextFloat(-14f, 14f), -forward * 1.5f,
                WakeColor * (0.2f + 0.3f * DashStrength), 2f, gravity: 0f, life: 14, lengthPerSpeed: 10f);

            if (!wet)
                return;
            for (int i = 0; i < 2; i++)
            {
                SoAParticles.SpawnBubble(FramePoint(Main.rand.NextFloat(70f, TailFrameX)) + Main.rand.NextVector2Circular(5f, 5f),
                    -forward * Main.rand.NextFloat(0.3f, 1.2f) + Main.rand.NextVector2Circular(0.4f, 0.4f),
                    Main.rand.NextFloat(2f, 4f), BubbleColor, Main.rand.Next(40, 70));
            }
        }

        // Канал рывка: от точки броска до хвоста. Рывок кончился — конец стоит, канал гаснет
        private void UpdateChannel(bool wet)
        {
            if (channelLive)
            {
                channelTicks = ChannelTicks;
                channelTo = FramePoint(TailFrameX - 30f);
                channelLive = State == EelState.Dash && wet;
            }
            else if (channelTicks > 0)
            {
                channelTicks--;
            }
        }

        private void DrawDashChannel()
        {
            if (channelTicks <= 0 || Vector2.Distance(channelFrom, channelTo) < 24f)
                return;
            // Дотлевая, мигает через раз и рвётся с начала
            float fade = channelTicks / (float)ChannelTicks;
            if (!channelLive && channelTicks / 2 % 2 == 0)
                return;
            Vector2 from = Vector2.Lerp(channelTo, channelFrom, fade);
            int seed = channelSeed + (int)(Main.GameUpdateCount / 3);
            PixelLightning.Draw(from, channelTo, seed, ArcCore * (0.7f * fade), ArcEdge * (0.6f * fade),
                segment: 18f, jag: 9f, forkChance: 0.3f, width: 1, halo: ArcHalo * (0.6f * fade));
        }

        // Врезался: вся сила рывка уходит в стену
        private void SlamFx(Vector2 into)
        {
            Vector2 at = NPC.Center + into * (HitboxSize / 2f + 4f);
            SoundEngine.PlaySound(SoundID.Item14 with { Volume = 0.35f, Pitch = 0.5f }, at);
            SoundEngine.PlaySound(SoundID.DD2_LightningBugZap with { Volume = 0.6f, Pitch = -0.6f }, at);
            SoAImpactFx.Shock(at, 90f, ArcCore * 0.9f, ArcEdge * 0.7f, 14);
            SoAParticles.SpawnGlow(at, Vector2.Zero, GlowColor * 0.6f, 40f, 130f, 14);
            SoAParticles.AddLight(at, GlowColor, 1.2f, 14);
            ScreenShake.Punch(at, into, 3f, 6f, 10, 700f);

            Point tile = (at + into * 8f).ToTileCoordinates();
            SoAParticles.SpawnTileCrack(tile.X, tile.Y, 1);
            for (int i = 0; i < 12; i++)
            {
                Vector2 back = (-into).RotatedByRandom(1.1f);
                SoAParticles.SpawnStreak(at, back * Main.rand.NextFloat(2f, 6f), i % 3 == 0 ? ArcCore : ArcEdge, 2f,
                    gravity: 0.05f, life: Main.rand.Next(12, 22), lengthPerSpeed: 2.5f);
                if (i % 2 == 0)
                    SoAParticles.SpawnClod(at, back * Main.rand.NextFloat(1f, 3.5f), GritColor, Main.rand.NextBool(3) ? 4f : 2f);
                if (NPC.wet)
                    SoAParticles.SpawnBubble(at + Main.rand.NextVector2Circular(8f, 8f), back * Main.rand.NextFloat(0.8f, 3f),
                        Main.rand.NextFloat(2f, 6f), BubbleColor, Main.rand.Next(50, 90));
            }
            SoAParticles.SpawnPuff(at, -into * 0.6f, GritColor, opacity: 0.6f, life: 34);
            SetCrackle(0f, 0.6f, 1f, 8);
            fxSputterTimer = 8;
        }

        // После разряда тело вяло потрескивает, жабры гонят пузыри
        private void SputterFx(bool wet)
        {
            if (--fxSputterTimer > 0)
                return;
            fxSputterTimer = Main.rand.Next(7, 15);

            float a = Main.rand.NextFloat(0.1f, 0.9f);
            SetCrackle(a, a + 0.08f, 0.35f, 2);
            Dust spark = Dust.NewDustPerfect(BodyPoint(a), DustID.Electric, Main.rand.NextVector2Circular(1f, 1f), 0, default, 0.5f);
            spark.noGravity = true;

            if (wet && Main.rand.NextBool(2))
            {
                SoAParticles.SpawnBubble(FramePoint(GillFrameX), new Vector2(0f, -0.5f),
                    Main.rand.NextFloat(2f, 3f), BubbleColor, 70);
            }
        }

        // --- Попадания ---

        private void StartShockArc(Player target)
        {
            if (Main.dedServ)
                return;
            shockTarget = target.whoAmI;
            shockTicks = ShockArcTicks;
            for (int i = 0; i < 8; i++)
            {
                Dust spark = Dust.NewDustDirect(target.position, target.width, target.height, DustID.Electric,
                    0f, 0f, 0, default, 0.8f);
                spark.velocity = Main.rand.NextVector2Circular(3f, 3f);
                spark.noGravity = true;
            }
            SoAParticles.AddLight(target.Center, GlowColor, 0.9f, 10);
        }

        private void SpawnHurtFx(NPC.HitInfo hit)
        {
            for (int i = 0; i < 3; i++)
                Dust.NewDust(NPC.position, NPC.width, NPC.height, DustID.Blood, hit.HitDirection * 1.5f, -1f);
            if (NPC.wet)
            {
                for (int i = 0; i < 3; i++)
                {
                    SoAParticles.SpawnBubble(NPC.Center + Main.rand.NextVector2Circular(10f, 10f),
                        new Vector2(hit.HitDirection * Main.rand.NextFloat(0.5f, 1.5f), -Main.rand.NextFloat(0.5f, 1f)),
                        Main.rand.NextFloat(2f, 4f), BubbleColor, 60);
                }
            }
            // Заряженный угорь от удара искрит
            if (State == EelState.Windup || State == EelState.Dash)
            {
                for (int i = 0; i < 4; i++)
                {
                    SoAParticles.SpawnStreak(NPC.Center, Main.rand.NextVector2Unit() * Main.rand.NextFloat(2f, 4f),
                        ArcEdge, 2f, gravity: 0.05f, life: 14, lengthPerSpeed: 2.5f);
                }
            }
        }

        // Последний разряд: вспышка, свет, облако пузырей с тела
        private void SpawnDeathFx()
        {
            Vector2 mid = BodyPoint(0.4f);
            SoAImpactFx.Arc(mid, 130f, ArcCore * 0.8f, ArcEdge * 0.6f, 16);
            for (int i = 0; i < 16; i++)
            {
                float x = MathHelper.Lerp(HeadCenterFrameX, TailFrameX, i / 15f);
                Vector2 outward = BodyNormal(x) * (i % 2 == 0 ? 1f : -1f);
                SoAParticles.SpawnStreak(FramePoint(x), outward.RotatedByRandom(0.5f) * Main.rand.NextFloat(2f, 5f),
                    i % 3 == 0 ? ArcCore : ArcEdge, 2f, gravity: 0.05f, life: Main.rand.Next(12, 24), lengthPerSpeed: 2.5f);
            }
            SoAParticles.SpawnGlow(mid, Vector2.Zero, GlowColor * 0.6f, 80f, 180f, 16);
            SoAParticles.AddLight(mid, GlowColor, 1.3f, 16);
            if (!NPC.wet)
                return;
            for (int i = 0; i < 14; i++)
            {
                SoAParticles.SpawnBubble(BodyPoint(Main.rand.NextFloat()) + Main.rand.NextVector2Circular(6f, 6f),
                    new Vector2(Main.rand.NextFloat(-0.6f, 0.6f), -Main.rand.NextFloat(0.4f, 1.4f)),
                    Main.rand.NextFloat(2f, 5f), BubbleColor, Main.rand.Next(60, 100));
            }
        }

        // --- Дуги ---

        // Короткая дуга вдоль участка тела from..to (доли длины 0 — голова, 1 — хвост)
        private void SetCrackle(float from, float to, float strength, int ticks)
        {
            crackleFrom = MathHelper.Clamp(from, 0f, 1f);
            crackleTo = MathHelper.Clamp(to, 0f, 1f);
            crackleSide = Main.rand.NextBool() ? 1f : -1f;
            crackleStrength = strength;
            crackleSeed = Main.rand.Next(10000);
            crackleTicks = ticks;
        }

        private void DrawArcs(SpriteBatch spriteBatch)
        {
            bool crackle = crackleTicks > 0 && spineReady && crackleTo > crackleFrom;
            Player target = shockTarget >= 0 ? Main.player[shockTarget] : null;
            bool shock = shockTicks > 0 && target != null && target.active && !target.dead;
            if (!crackle && !shock)
                return;

            SoAVfx.BeginPixelDeferred(spriteBatch);
            if (crackle)
            {
                // Дуга отходит от тела на полтора-два пикселя арта наружу — видно поверх кожи
                float fromX = MathHelper.Lerp(HeadCenterFrameX, TailFrameX, crackleFrom);
                float toX = MathHelper.Lerp(HeadCenterFrameX, TailFrameX, crackleTo);
                Vector2 a = FramePoint(fromX) + BodyNormal(fromX) * (crackleSide * 7f);
                Vector2 b = FramePoint(toX) + BodyNormal(toX) * (crackleSide * 7f);
                float s = MathHelper.Clamp(crackleStrength, 0f, 1f);
                PixelLightning.Draw(a, b, crackleSeed, ArcCore * s, ArcEdge * s, segment: 10f, jag: 6f,
                    forkChance: 0.25f, width: 1, halo: ArcHalo * s);
            }
            if (shock)
            {
                float fade = shockTicks / (float)ShockArcTicks;
                int seed = NPC.whoAmI * 97 + shockTicks / 2;   // перескакивает каждые 2 тика
                PixelLightning.Draw(FramePoint(MouthFrameX), target.Center, seed, ArcCore * fade, ArcEdge * fade,
                    segment: 14f, jag: 10f, forkChance: 0.3f, width: 1, halo: ArcHalo * fade);
            }
            SoAVfx.EndPixelBatch(spriteBatch);
        }

        // --- Точки на теле ---

        // Мировая точка тела по координате кадра (px от кончика морды). Перед головой —
        // продолжение по направлению морды
        private Vector2 FramePoint(float frameX)
        {
            if (!spineReady)
                return NPC.Center;
            float index = (frameX - HeadCenterFrameX) / SpineSpacing;
            if (index <= 0f)
            {
                Vector2 headDirection = (spine[0] - spine[1]).SafeNormalize(new Vector2(bodyFacing, 0f));
                return spine[0] - headDirection * (index * SpineSpacing);
            }
            int i = Math.Min((int)index, SpinePoints - 2);
            return Vector2.Lerp(spine[i], spine[i + 1], MathHelper.Clamp(index - i, 0f, 1f));
        }

        // Нормаль к телу в точке кадра (в сторону спины, если голова слева)
        private Vector2 BodyNormal(float frameX)
        {
            if (!spineReady)
                return -Vector2.UnitY;
            int i = (int)MathHelper.Clamp((frameX - HeadCenterFrameX) / SpineSpacing, 0f, SpinePoints - 2);
            Vector2 towardTail = (spine[i + 1] - spine[i]).SafeNormalize(Vector2.UnitX);
            return new Vector2(towardTail.Y, -towardTail.X);
        }
    }
}
