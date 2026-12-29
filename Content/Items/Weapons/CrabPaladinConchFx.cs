using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Common.Graphics.Particles;
using SoADev.Common.Players;
using SoADev.Content.NPCs.Bosses.KingCrab;
using SoADev.Content.Projectiles;

namespace SoADev.Content.Items.Weapons
{
    // Эффекты раковины паладина. Звук рога видно: из раструба один за другим уходят звуковые серпы
    // (SoAImpactFx.Horn), воздух за ними преломляется конусом (HornWaveFx), летят брызги и пузыри.
    //   ЛКМ (призыв) — короткий гудок: три серпа, лёгкая рефракция, толчок экрана.
    //   ПКМ (боевой рог) — вдох (кольцо и брызги стягиваются к раструбу), потом удар звука: звезда,
    //   кольцо давления, пять широких серпов, сильная рефракция, гул экрана, порыв срывает песок
    //   и траву с земли по ходу волны; пока трубит — новые серпы и дрожь раковины.
    // Цвет — белая пена с бирюзой, как вода и прилив у короля (King_crab.FoamCore/FoamRim).
    // Всё косметика на клиенте; планировщик — своя очередь отложенных вызовов
    public class CrabPaladinConchFx : ModSystem
    {
        private static Color FoamCore => King_crab.FoamCore;
        private static Color FoamRim => King_crab.FoamRim;

        private struct Pending
        {
            public int Delay;
            public Action Run;
        }

        private static readonly List<Pending> _queue = new();

        public static void Schedule(int delay, Action run)
        {
            if (Main.dedServ)
                return;
            if (delay <= 0)
            {
                run();
                return;
            }
            _queue.Add(new Pending { Delay = delay, Run = run });
        }

        public override void PostUpdateEverything()
        {
            for (int i = _queue.Count - 1; i >= 0; i--)
            {
                Pending p = _queue[i];
                if (--p.Delay > 0)
                {
                    _queue[i] = p;
                    continue;
                }
                _queue.RemoveAt(i);
                p.Run();
            }
        }

        public override void OnWorldUnload() => _queue.Clear();
        public override void Unload() => _queue.Clear();

        // ---------- Дутьё ----------

        // Вдох перед боевым рогом: кольцо сжимается к будущему раструбу, брызги и пузыри тянутся к нему
        public static void Inhale(Player player, Vector2 bell, int ticks)
        {
            if (Main.dedServ)
                return;
            SoAImpactFx.Arc(bell, 300f, FoamCore, FoamRim, ticks, reverse: true);
            SoAImpactFx.Arc(bell, 170f, FoamCore, FoamRim, Math.Max(4, ticks - 4), delay: 4, reverse: true);
            for (int i = 0; i < 18; i++)
            {
                Vector2 from = bell + Main.rand.NextVector2CircularEdge(150f, 110f) * Main.rand.NextFloat(0.7f, 1f);
                int life = (int)Main.rand.NextFloat(ticks * 0.6f, ticks);
                Vector2 v = (bell - from) / life;
                if (i % 3 == 0)
                    SoAParticles.SpawnBubble(from, v, Main.rand.NextFloat(3f, 5f), FoamCore, life);
                else
                    SoAParticles.SpawnDroplet(from, v, FoamRim * 0.9f, 2f, life);
            }
            SoundEngine.PlaySound(CrabSounds.KingInhale with { Volume = 0.35f, Pitch = 0.55f }, bell);
        }

        // Вдох Поющей раковины, новая ступень: воздух рывком стягивается к раструбу, вдох слышно,
        // с каждой ступенью выше. Ступень 2 (с неё трубит рог) — вспышка поменьше и звон ниже,
        // полный вдох — большая вспышка и звон
        public static void ChargeStep(Player player, Vector2 bell, int stage, bool full)
        {
            if (Main.dedServ)
                return;
            SoAImpactFx.Arc(bell, 120f + 50f * stage, FoamCore, FoamRim, 16, reverse: true);
            for (int i = 0; i < 6 + 4 * stage; i++)
            {
                Vector2 from = bell + Main.rand.NextVector2CircularEdge(90f, 70f) * Main.rand.NextFloat(0.6f, 1f);
                int life = Main.rand.Next(12, 20);
                Vector2 v = (bell - from) / life;
                if (i % 3 == 0)
                    SoAParticles.SpawnBubble(from, v, Main.rand.NextFloat(2.5f, 4f), FoamCore, life);
                else
                    SoAParticles.SpawnDroplet(from, v, FoamRim * 0.9f, 2f, life);
            }
            SoundEngine.PlaySound(CrabSounds.KingInhale with { Volume = 0.3f, Pitch = 0.35f + 0.2f * stage, MaxInstances = 2 }, bell);

            if (stage == 2 && !full)
            {
                SoAImpactFx.Burst(bell, 30f, FoamCore, FoamRim, 7, delay: 12);
                SoAImpactFx.Arc(bell, 70f, FoamCore, FoamRim, 12, delay: 12);
                Schedule(12, () => SoundEngine.PlaySound(SoundID.MaxMana with { Volume = 0.45f, Pitch = -0.25f }, bell));
            }
            if (!full)
                return;
            SoAImpactFx.Burst(bell, 46f, FoamCore, FoamRim, 8, delay: 14);
            Schedule(14, () => SoundEngine.PlaySound(SoundID.MaxMana with { Volume = 0.6f, Pitch = 0.2f }, bell));
        }

        // Держит вдох: к раструбу тянутся редкие капли, на полном вдохе у раструба искрит пена.
        // Задыхаясь — изо рта срываются пузыри, как у тонущего
        public static void ChargeHold(Player player, Vector2 bell, int stage, bool suffocating)
        {
            if (Main.dedServ)
                return;
            if (suffocating)
            {
                if (Main.rand.NextBool(6))
                    SoAParticles.SpawnBubble(bell + Main.rand.NextVector2Circular(4f, 4f),
                        new Vector2(Main.rand.NextFloat(-0.4f, 0.4f), Main.rand.NextFloat(-1.4f, -0.8f)),
                        Main.rand.NextFloat(2f, 3.5f), FoamCore, 40);
                return;
            }
            if (stage >= SingingConchPlayer.MaxStage)
            {
                if (Main.rand.NextBool(10))
                    SoAParticles.SpawnGlow(bell + Main.rand.NextVector2Circular(8f, 8f), Vector2.Zero, FoamCore, 6f, 0f, 14);
                return;
            }
            // Ступень 2: рог готов — у раструба изредка вспыхивает пена, слабее полного вдоха
            if (stage == 2 && Main.rand.NextBool(18))
                SoAParticles.SpawnGlow(bell + Main.rand.NextVector2Circular(6f, 6f), Vector2.Zero, FoamCore * 0.8f, 4.5f, 0f, 12);
            if (Main.rand.NextBool(Math.Max(3, 9 - 2 * stage)))
            {
                Vector2 from = bell + Main.rand.NextVector2CircularEdge(70f, 55f);
                int life = Main.rand.Next(16, 26);
                SoAParticles.SpawnDroplet(from, (bell - from) / life, FoamRim * 0.8f, 2f, life);
            }
        }

        // Удар звука в первый тик дутья.
        // signal — сигнальный рог призывателя: волна не бьёт, поэтому и выглядит скромнее,
        // чем боевая у Поющей раковины (иначе игрок ждёт урона, которого нет)
        public static void Blast(Player player, Vector2 bell, Vector2 axis, bool horn, bool signal = false)
        {
            if (Main.dedServ)
                return;
            int who = player.whoAmI;
            float spread = (horn ? 0.72f : 0.5f) * (signal ? 0.8f : 1f);
            float k = signal ? 0.5f : 1f;
            // Заряд 2 Поющей раковины — тот же рог, но вполсилы: всё меньше, короче и реже полного
            bool mid = MidHorn(player, horn, signal);
            float p = mid ? 0.65f : 1f;

            // 1. Контакт: звезда из раструба; у рога ещё кольцо давления
            SoAImpactFx.Burst(bell + axis * 4f, (horn ? 124f * p : 66f) * (signal ? 0.7f : 1f), FoamCore, FoamRim, horn ? 10 : 7);
            if (horn)
                SoAImpactFx.Arc(bell, 210f * (signal ? 0.65f : 1f) * p, FoamCore, FoamRim, mid ? 11 : 14);

            // 2. Звуковые серпы друг за другом — каждый из того места, где раструб сейчас
            int fronts = signal ? (horn ? 3 : 2) : (horn ? (mid ? 3 : 5) : 3);
            for (int i = 0; i < fronts; i++)
            {
                float size = (horn ? (560f + i * 120f) * (mid ? 0.75f : 1f) : 300f + i * 50f) * k;
                int life = (horn ? 28 : 20) + i * 3;
                Schedule(i * (horn ? 4 : 5), () =>
                {
                    if (TryBell(who, out Vector2 b, out Vector2 a, bell, axis))
                        SoAImpactFx.Horn(b, size, a, spread, FoamCore, FoamRim, life);
                });
            }

            // 3. Воздух преломляется конусом, центр едет за раструбом
            HornWaveFx.Trigger(bell, axis, (horn ? 64f * (mid ? 0.75f : 1f) : 36f) * k, (horn ? (mid ? 0.7f : 1.0f) : 0.45f) * k, horn ? 4 : 2, horn ? 0.15f : 0.3f,
                spread + 0.05f, (horn ? (mid ? 540f : 760f) : 320f) * k, () => CrabPaladinConch.TryGetBell(Main.player[who], out Vector2 b, out Vector2 a) ? (b, a) : null);

            // 4. Брызги, пузыри и штрихи воздуха конусом
            int spray = (int)((horn ? 22 : 10) * k * p);
            for (int i = 0; i < spray; i++)
            {
                Vector2 dir = axis.RotatedBy(Main.rand.NextFloat(-spread, spread) * 0.8f);
                SoAParticles.SpawnDroplet(bell, dir * Main.rand.NextFloat(4f, horn ? 10f : 7f), FoamRim, 2f, Main.rand.Next(20, 36));
                if (i % 2 == 0)
                    SoAParticles.SpawnBubble(bell, dir * Main.rand.NextFloat(1.5f, 4f), Main.rand.NextFloat(3f, 6f), FoamCore, Main.rand.Next(40, 70));
            }
            int streaks = (int)((horn ? 12 : 5) * k * p);
            for (int i = 0; i < streaks; i++)
            {
                Vector2 dir = axis.RotatedBy(Main.rand.NextFloat(-spread, spread) * 0.6f);
                SoAParticles.SpawnStreak(bell + dir * 6f, dir * Main.rand.NextFloat(8f, 14f), FoamCore * 0.85f, 2f, 0f, 14, 2.6f);
            }

            // 5. Свет и толчок экрана
            SoAParticles.AddLight(bell, FoamRim, (horn ? 2.6f * p : 1.3f) * (signal ? 0.6f : 1f), horn ? (mid ? 18 : 26) : 14);
            if (who == Main.myPlayer)
                ScreenShake.Punch(player.Center, axis, (horn ? 4.5f * (mid ? 0.55f : 1f) : 1.6f) * k, 8f, horn ? (mid ? 14 : 20) : 10, uniqueIdentity: "SoA_ConchBlow");

            // 6. Звук: у ПКМ — ниже и с накатом прибоя
            // Сигнальный рог — мягкий гудок, Поющая раковина — тяжёлый звуковой удар
            // Рог: «Боевой рог» паладина и ступени 2–3 — полный, ступень 1 — слабый, щелчок (0) — старая волна
            int stage = signal ? SingingConchPlayer.MaxStage : player.GetModPlayer<SingingConchPlayer>().ReleasedStage;
            if (horn)
                SoundEngine.PlaySound(!mid ? CrabPaladinConch.HornFullSound with { Volume = 0.75f }
                    : CrabPaladinConch.HornFullSound with { Volume = 0.5f, Pitch = 0.08f }, bell);
            else if (!signal && stage >= 1)
                SoundEngine.PlaySound(CrabPaladinConch.HornWeakSound, bell);
            else
                SoundEngine.PlaySound(signal ? CrabPaladinConch.BlowSound : CrabPaladinConch.RoarSound, bell);
            if (horn)
            {
                SoundEngine.PlaySound(CrabSounds.KingWaveRush with { Volume = 0.4f * k * p, Pitch = 0.25f }, bell);
                // Порыв срывает грунт — это сила удара, у сигнального рога его нет
                if (!signal)
                    Gust(bell, axis, spread, mid ? 15 : 26);
                int rumbles = signal || mid ? 3 : 6;
                for (int i = 1; i <= rumbles; i++)
                {
                    float strength = 2.2f * k * p * (1f - i / (rumbles + 1f));
                    Schedule(i * 5, () =>
                    {
                        if (who == Main.myPlayer)
                            ScreenShake.Punch(Main.player[who].Center, Main.rand.NextVector2Unit(), strength, 8f, 9, uniqueIdentity: "SoA_ConchRumble");
                    });
                }
            }
        }

        // Пока трубит: новые серпы, пузыри, свет; раковина дрожит (CrabPaladinConchLayer)
        public static void Sustain(Player player, Vector2 bell, Vector2 axis, bool horn, float blow, bool signal = false)
        {
            if (Main.dedServ)
                return;
            bool mid = MidHorn(player, horn, signal);
            int every = (horn ? (mid ? 8 : 5) : 8) * (signal ? 2 : 1);
            if (blow < (mid ? 0.65f : 0.85f) && Main.GameUpdateCount % every == 0)
            {
                float size = (horn ? (mid ? 290f : 380f) : 210f) * (signal ? 0.5f : 1f) * Main.rand.NextFloat(0.9f, 1.1f);
                SoAImpactFx.Horn(bell, size, axis, (horn ? 0.6f : 0.42f) * (signal ? 0.8f : 1f), FoamCore, FoamRim, horn ? 18 : 14);
            }
            if (Main.rand.NextBool(horn ? 2 : 4))
            {
                Vector2 dir = axis.RotatedBy(Main.rand.NextFloat(-0.4f, 0.4f));
                SoAParticles.SpawnBubble(bell + Main.rand.NextVector2Circular(4f, 4f), dir * Main.rand.NextFloat(1.2f, 2.8f),
                    Main.rand.NextFloat(2.5f, 4.5f), FoamCore, Main.rand.Next(30, 60));
            }
            if (horn && Main.rand.NextBool(mid ? 4 : 2))
                SoAParticles.SpawnDroplet(bell, axis.RotatedBy(Main.rand.NextFloat(-0.5f, 0.5f)) * Main.rand.NextFloat(5f, 9f), FoamRim, 2f, 24);
            Lighting.AddLight(bell, FoamRim.ToVector3() * (horn ? (mid ? 0.65f : 0.9f) : 0.45f) * (1f - blow * 0.5f));
        }

        // Рог Поющей раковины с заряда 2 (не полного): у «Боевого рога» паладина такого нет
        public static bool MidHorn(Player player, bool horn, bool signal)
            => horn && !signal && player.HeldItem.ModItem is SingingConch
                && player.GetModPlayer<SingingConchPlayer>().ReleasedStage < SingingConchPlayer.MaxStage;

        // Порыв боевого рога: по ходу волны с земли срывает песок, траву и пыль. Каждая полоса
        // грунта отзывается, когда до неё дошёл фронт
        private static void Gust(Vector2 bell, Vector2 axis, float spread, int columns = 26)
        {
            int dir = axis.X >= 0f ? 1 : -1;
            const float FrontSpeed = 15f;   // px за тик — как бегут серпы
            for (int i = 1; i <= columns; i++)
            {
                float x = bell.X + dir * i * 16f;
                float groundY = CrabMage.GroundBelow(x, bell.Y - 48f);
                if (float.IsNaN(groundY) || groundY - bell.Y > 240f)
                    continue;
                Vector2 ground = new(x, groundY);
                Vector2 to = ground - bell;
                float dist = to.Length();
                float angle = MathF.Acos(MathHelper.Clamp(Vector2.Dot(to / Math.Max(dist, 1f), axis), -1f, 1f));
                if (dist > 80f && angle > spread + 0.25f)
                    continue;
                float power = 1f - i / 30f;
                Schedule((int)(dist / FrontSpeed), () =>
                {
                    Color dust = King_crab.DustTone(ground);
                    int dustType = King_crab.GroundDustType(ground);
                    for (int g = 0; g < 3; g++)
                    {
                        SoAParticles.SpawnGrain(ground + new Vector2(Main.rand.NextFloat(-8f, 8f), -2f),
                            new Vector2(dir * Main.rand.NextFloat(3f, 7f) * power, -Main.rand.NextFloat(1.5f, 4f)), dust, 40, 0.15f);
                    }
                    Dust d = Dust.NewDustDirect(ground - new Vector2(8f, 4f), 16, 4, dustType);
                    d.velocity = new Vector2(dir * Main.rand.NextFloat(2f, 5f) * power, -Main.rand.NextFloat(1f, 3f));
                    // Пыль светлая и редкая: тёмные клубы у земли читаются как потемневший грунт
                    if (Main.rand.NextBool(4))
                        SoAParticles.SpawnSmoke(ground - new Vector2(0f, 10f), new Vector2(dir * 2.4f * power, -0.6f),
                            Color.Lerp(dust, Color.White, 0.35f), 8f, 22f, 0.25f, 40);
                });
            }
        }

        // Где раструб сейчас; герой опустил раковину — там, где был
        private static bool TryBell(int who, out Vector2 bell, out Vector2 axis, Vector2 fallbackBell, Vector2 fallbackAxis)
        {
            if (CrabPaladinConch.TryGetBell(Main.player[who], out bell, out axis))
                return true;
            bell = fallbackBell;
            axis = fallbackAxis;
            return true;
        }

        // ---------- Мерцание ----------

        // Раковина лежит в мерцании: пузыри и капли стягиваются к ней всё гуще, она светится.
        // Превратилась (новый предмет с shimmered) — звук рога: пенная звезда, кольцо, серпы вверх,
        // блик и пузыри. Раковина паладина и Поющая — друг в друга, вспышка одна и та же
        public static void ShimmerUpdate(Item item, ref bool flashed)
        {
            if (Main.dedServ)
                return;
            Vector2 c = item.Center;
            if (item.shimmerWet && !item.shimmered && item.shimmerTime > 0f)
            {
                float charge = item.shimmerTime;
                if (Main.rand.NextFloat() < 0.25f + charge * 0.6f)
                {
                    Vector2 from = c + Main.rand.NextVector2CircularEdge(46f, 34f) * Main.rand.NextFloat(0.8f, 1f);
                    int life = Main.rand.Next(14, 22);
                    if (Main.rand.NextBool(3))
                        SoAParticles.SpawnDroplet(from, (c - from) / life, FoamRim, 2f, life);
                    else
                        SoAParticles.SpawnBubble(from, (c - from) / life, Main.rand.NextFloat(2.5f, 4.5f), FoamCore, life);
                }
                Lighting.AddLight(c, FoamRim.ToVector3() * (0.2f + 0.7f * charge));
            }

            if (!item.shimmered || flashed || item.shimmerTime < 0.5f)
                return;
            flashed = true;
            SoAImpactFx.Burst(c, 100f, FoamCore, FoamRim, 9);
            SoAImpactFx.Arc(c, 190f, FoamCore, FoamRim, 14, delay: 1);
            for (int i = 0; i < 3; i++)
                SoAImpactFx.Horn(c, 240f + i * 70f, -Vector2.UnitY, 0.95f, FoamCore, FoamRim, 20 + i * 3, delay: i * 5);
            SoAParticles.SpawnGlint(c + new Vector2(6f, -10f), Color.White, 24f, 18);
            SoAParticles.AddLight(c, FoamRim, 2f, 20);
            for (int i = 0; i < 16; i++)
            {
                SoAParticles.SpawnBubble(c + Main.rand.NextVector2Circular(12f, 8f),
                    new Vector2(Main.rand.NextFloatDirection() * 1.2f, -Main.rand.NextFloat(1.2f, 3.4f)),
                    Main.rand.NextFloat(3f, 6f), FoamCore, Main.rand.Next(40, 70));
            }
            SoundEngine.PlaySound(CrabPaladinConch.BlowSound with { Pitch = 0.35f, Volume = 0.75f }, c);
            SoundEngine.PlaySound(SoundID.Item85 with { Volume = 0.5f, Pitch = 0.3f }, c);
        }

        // ---------- Перезарядка ----------

        // Последние 40 тиков перезарядки: к герою стягиваются капли и пузыри
        public static void Recharging(Player player, int ticksLeft)
        {
            if (Main.dedServ || ticksLeft > 40 || Main.GameUpdateCount % 2 != 0)
                return;
            Vector2 c = player.MountedCenter;
            int life = Math.Max(6, ticksLeft);
            for (int i = 0; i < 2; i++)
            {
                Vector2 from = c + Main.rand.NextVector2CircularEdge(90f, 70f) * Main.rand.NextFloat(0.8f, 1f);
                if (i == 0)
                    SoAParticles.SpawnDroplet(from, (c - from) / life, FoamRim, 2f, life);
                else
                    SoAParticles.SpawnBubble(from, (c - from) / life, Main.rand.NextFloat(3f, 5f), FoamCore, life);
            }
        }

        // Рог готов: пенное кольцо сжимается к герою и лопается вспышкой, пузыри вверх, блик и звук
        public static void HornReady(Player player)
        {
            if (Main.dedServ)
                return;
            int who = player.whoAmI;
            SoAImpactFx.Arc(player.MountedCenter, 260f, FoamCore, FoamRim, 12, reverse: true);
            SoAImpactFx.Arc(player.MountedCenter, 160f, FoamCore, FoamRim, 8, delay: 4, reverse: true);
            Schedule(11, () =>
            {
                Player p = Main.player[who];
                if (!p.active || p.dead)
                    return;
                Vector2 at = p.MountedCenter - new Vector2(0f, 4f);
                p.GetModPlayer<CrabPaladinPlayer>().ReadyFlash = CrabPaladinPlayer.ReadyFlashTicks;
                SoAImpactFx.Burst(at, 110f, FoamCore, FoamRim, 9);
                SoAImpactFx.Arc(at, 200f, FoamCore, FoamRim, 14, delay: 1);
                SoAParticles.SpawnGlint(at + new Vector2(p.direction * 10f, -14f), Color.White, 22f, 16);
                SoAParticles.AddLight(at, FoamRim, 1.6f, 16);
                for (int i = 0; i < 14; i++)
                {
                    SoAParticles.SpawnBubble(at + Main.rand.NextVector2Circular(14f, 10f),
                        new Vector2(Main.rand.NextFloatDirection() * 0.6f, -Main.rand.NextFloat(1f, 2.6f)),
                        Main.rand.NextFloat(3f, 6f), FoamCore, Main.rand.Next(40, 70));
                }
                if (who == Main.myPlayer)
                {
                    SoundEngine.PlaySound(SoundID.MaxMana with { Pitch = -0.4f, Volume = 0.8f }, at);
                    SoundEngine.PlaySound(SoundID.Item85 with { Volume = 0.45f, Pitch = 0.2f }, at);
                }
            });
        }
    }
}
