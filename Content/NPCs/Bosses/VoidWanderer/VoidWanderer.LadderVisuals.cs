using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Content.NPCs.Bosses.KingCrab;

namespace SoADev.Content.NPCs.Bosses
{
    // Вознесение: винтовая лестница, камера и звук (ход — .Ladder.cs, рисунок атак — .LadderStopsVisuals.cs, небо и
    // круг — AscensionSky). Ступень — плита, вырезанная из ночи и подшитая золотой ниткой (AscentStep.png: восемь
    // размеров вдаль, столбцы — спит, горит, раскалена). Загорается под его ногой и звучит — вся дорога
    // складывается в гамму; пройденные тают в искрах, не долетая до круга. Срыв от врат — .Fall.cs
    public partial class VoidWanderer
    {
        private const int StepsAhead = 78, StepsBehind = 4;
        private static readonly int[] Scale = { 0, 3, 5, 7, 10 };       // минорная пентатоника, полутоны

        private const int StepCellW = 62, StepCellH = 26;
        private static readonly int[] StepSizes = { 56, 48, 40, 32, 25, 19, 14, 10 };

        private static Asset<Texture2D> _stepSheet, _sackSheet, _anchorSheet, _chainSheet;

        private static void LoadAscent()
        {
            const string folder = "SoADev/Content/NPCs/Bosses/VoidWanderer/";
            _stepSheet = ModContent.Request<Texture2D>(folder + "AscentStep");
            _sackSheet = ModContent.Request<Texture2D>(folder + "AscentSack");
            _anchorSheet = ModContent.Request<Texture2D>(folder + "AscentAnchor");
            _chainSheet = ModContent.Request<Texture2D>(folder + "AscentChain");
        }

        // --- Каждый тик ---

        private void LadderFx()
        {
            Player me = Main.LocalPlayer;
            if (Breaching)
                BreachFx();
            if (!OnLadder(me))
                return;
            float rush = Ramp(_slip, SlipRush, SlipRush + 30) * (1f - Ramp(_slip, SlipReach - 40, SlipReach));
            float climbed = SkyWay * 0.86f, shut = Ramp(_slip, SlipShut - 5, SlipShut + 1);
            bool down = _slip >= SlipDisc;
            Climbed(out LadderStop kind, out float since, out int n);
            AscensionSky.Show(new AscensionSky.View
            {
                Center = SceneAt,
                Gate = GateAt,
                Rise = MathHelper.Lerp(climbed, 1f, Ease(Ramp(_slip, SlipRush, SlipReach - 30))) - 0.25f * Ramp(_slip, SlipDisc, SlipDisc + 80),
                Open = 0.34f * climbed + (1f - 0.34f * climbed) * Ease(Ramp(_slip, SlipRush + 40, SlipReach + 8)),
                Flash = MathF.Max(0.6f * Pulse(Ramp(Timer, LadderCall, LadderCall + 26)), MathF.Max(Pulse(Ramp(_slip, 1, 22)), 0.9f * (1f - Ramp(_slip, SlipShut, SlipShut + 22)) * Ramp(_slip, SlipShut - 2, SlipShut))),
                Shut = shut * shut,
                Seam = 1f - Ramp(_slip, SlipShut + 14, SlipDisc),
                Rush = rush,
                Disc = down ? 0f : Ease(Ramp(Timer, LadderUnroll + 14, LadderStart - 24)),
                Speed = Timer < LadderStart - 20 ? 0.6f : down ? _riseSpeed * 1.6f : 3.2f + _riseSpeed * (Timer < LaunchFrom + LaunchTicks ? 1.15f : 1.6f) + rush * 26f,
                RippleA = BlowRipple(0),
                RippleB = BlowRipple(1),
                Hidden = Breaching && Timer < BreachOpen,
            });
            for (int i = 0; i < Keys; i++)
                AscensionSky.Heat[i] = kind == LadderStop.Chime ? KeyHeat(i, n, since, seen: true) : MathF.Max(0f, AscensionSky.Heat[i] - 0.1f);

            if (me.dead)
                return;
            if (Timer < LadderStart + 10 || _slip > 0)
                CrabSummonFx.RequestLetterbox();
            // Сначала взгляд уходит в небо, откуда падает лестница; дальше в кадре круг, он и врата над ними
            float up = Timer < LadderStart ? MathHelper.Lerp(330f, 250f, Ease(Ramp(Timer, LadderUnroll + 20, LadderStart))) : 250f;
            CameraFocusFx.Frame(SceneAt - new Vector2(0f, up), 0.75f * Ramp(Timer, 20f, 50f), 0.27f);

            for (int i = 0; i < 5 && !down; i++)
                Lighting.AddLight(SceneAt + new Vector2((i - 2) * 240f, -10f), 0.28f, 0.36f, 0.62f);
            if (_slip > SlipReach - 40 && _slip < SlipShut)
                Lighting.AddLight(SceneAt - new Vector2(0f, 60f), 0.9f, 0.7f, 0.5f);
            BlowLight();
            LaunchDust();
            if (Timer > LadderStart - 20 && !down && Main.rand.NextBool(3))
                Spark(SceneAt + new Vector2(Main.rand.NextFloat(-DiscHalf, DiscHalf), 20f), new Vector2(0f, 3f + _riseSpeed), 1f);
            // врата вливают в него свет
            if (Timer > LadderCall && Timer < LadderStart - 10)
            {
                Vector2 from = Vector2.Lerp(GateAt, NPC.Center, Main.rand.NextFloat(0.5f)) + Main.rand.NextVector2Circular(40f, 30f);
                Spark(from, (NPC.Center - from) * 0.06f, 1.3f);
            }
            if (_slip > 0)
                SlipDust();
            else if (kind != LadderStop.None)
                StopDust(kind, n, since);
        }

        // Насколько сильно несёт: до 1 — вверх, до -1 — вниз
        private float Gale => State == EState.Pole ? -Ramp(HubStep.Y, 3f, 12f)
            : _slip >= SlipDisc ? -Ramp(-_riseSpeed, 3f, 12f)
            : Running < LaunchFrom + LaunchTicks ? Ramp(_riseSpeed, 3f, 12f) * Kept : 0f;

        // Полосы ветра летят навстречу: depth 0 — за кругом, 1 — перед всеми
        private void DrawWind(SpriteBatch sb, int depth)
        {
            float gale = Gale;
            if (gale == 0f)
                return;
            bool down = gale < 0f;
            gale = MathF.Abs(gale);
            int count = depth == 0 ? 34 : 9, long_ = depth == 0 ? 90 : 230;
            float high = Main.screenHeight + 2f * long_ + 200f, speed = depth == 0 ? 30f : 62f;
            for (int i = 0; i < count; i++)
            {
                int id = i + depth * 100;
                float x = Hash(id * 3) * Main.screenWidth, y = (Hash(id * 5 + 1) * high + Running * speed * (0.7f + 0.6f * Hash(id))) % high;
                y = (down ? high - y : y) - long_ * 1.6f;
                int tall = (int)(long_ * (0.6f + 0.8f * Hash(id + 7)) * gale) / 2 * 2, wide = depth == 0 || i % 3 > 0 ? 2 : 4;
                Vector2 at = Snap(Main.screenPosition + new Vector2(x, y));
                for (int k = 0; k < 4; k++)
                    Pixels(sb, at + new Vector2(0f, tall / 8 * 2 * k), wide, tall / 8 * 2, RayColor * (gale * (depth == 0 ? 0.21f : 0.14f) * (down ? 4 - k : k + 1)));
            }
        }

        // Круг рвётся с места: из-под него во все стороны бьёт свет и летит сорванная листва
        private void LaunchDust()
        {
            float t = Timer - LaunchFrom;
            if (t == 0f)
            {
                for (int i = 0; i < 90; i++)
                {
                    float side = Main.rand.NextBool() ? 1f : -1f;
                    Spark(SceneAt + new Vector2(side * Main.rand.NextFloat(DiscHalf), 30f), new Vector2(side * Main.rand.NextFloat(2f, 14f), -Main.rand.NextFloat(0f, 3f)), Main.rand.NextFloat(1.2f, 2f));
                }
                CameraFocusFx.ZoomPunch(0.05f);
            }
            else if (t is > 0f and < LaunchTicks && Main.rand.NextFloat() < Gale)
            {
                for (int i = 0; i < 3; i++)
                    Spark(SceneAt + new Vector2(Main.rand.NextFloat(-DiscHalf, DiscHalf), 40f), new Vector2(Main.rand.NextFloat(-1f, 1f), 6f), 1.5f);
            }
        }

        // Удар увяз: искры от звёзд, а не от тела
        private void DragSparks()
        {
            if (PaceDrag < 0.35f)
                return;
            for (int i = 0; i < 3; i++)
            {
                Vector2 star = StarWorld((Star)Main.rand.Next(StarCount));
                Spark(star, Vector2.Normalize(star - NPC.Center + new Vector2(0.1f, 0f)) * 3f, 1.2f);
            }
            SoundEngine.PlaySound(SoundID.Item25 with { Pitch = 0.5f, Volume = 0.25f, MaxInstances = 2 }, NPC.Center);
        }

        private void LadderSounds()
        {
            if (Breaching)
                BreachSounds();
            if (InCloak)
                return;
            if (Timer == 22f)
                SoundEngine.PlaySound(SoundID.Item29 with { Pitch = -0.5f, Volume = 0.9f }, NPC.Center);
            else if (Timer == LadderCall)
            {
                SoundEngine.PlaySound(SoundID.Item4 with { Pitch = -0.3f, Volume = 1f }, NPC.Center);
                Shake(NPC.Center, 5f);
            }
            else if (Timer > LadderUnroll && Timer < LadderStart - 20 && Timer % 4f == 0f)
                Note((int)(LadderStart - Timer) / 4, 0.5f);         // ступени падают сверху: гамма вниз
            else if (Timer == LadderStart - 20)
            {
                SoundEngine.PlaySound(SoundID.DD2_EtherianPortalOpen with { Pitch = -0.4f, Volume = 1f }, SceneAt);
                SoundEngine.PlaySound(SoundID.DD2_BetsyWindAttack with { Pitch = -0.5f, Volume = 0.8f }, SceneAt);
                SoundEngine.PlaySound(SoundID.DD2_ExplosiveTrapExplode with { Pitch = -0.5f, Volume = 1f }, SceneAt);
                Shake(SceneAt, 14f);
            }
            else if (Timer == LadderStart + 8)
                SoundEngine.PlaySound(SoundID.DD2_BookStaffCast with { Pitch = -0.8f, Volume = 0.9f }, SceneAt);
            if (_slip > 0)
            {
                SlipSounds();
                return;
            }
            _slipHeard = 0f;
            if (Timer < LadderStart)
                return;

            float walked = Climbed(out LadderStop kind, out float since, out int n);
            if (kind != LadderStop.None)
            {
                StopSounds(kind, n, since);
                return;
            }
            int step = (int)(walked / StepTicks);
            if (step != (int)((walked - 1f) / StepTicks))
                Note(step, 0.5f);
        }

        private void Note(int step, float volume)
        {
            int tone = Scale[step % Scale.Length] + step / Scale.Length % 2 * 12;
            SoundEngine.PlaySound(SoundID.Item25 with { Pitch = MathHelper.Clamp(-0.9f + tone / 12f, -1f, 1f), Volume = volume, MaxInstances = 4 }, NPC.Center);
        }

        // Вспышка звезды на посохе
        private float LadderFlare
        {
            get
            {
                Climbed(out LadderStop kind, out float since, out int n);
                switch (kind)
                {
                    case LadderStop.Chime:
                        int gap = ChimeGap(n);
                        return Pulse(Ramp((since + gap - ChimeFirst) % gap, gap - 16, gap + 4));
                    case LadderStop.Rays:
                        return 0.8f * Ramp(since, 0f, RaysWarn) * (1f - Ramp(since, StopTicks(kind, n) - 30, StopTicks(kind, n)));
                    case LadderStop.Slam:
                        float t = SlamClock(since, n, out int jump);
                        return jump < 0 || jump >= SlamCount(n) ? 0f : MathF.Max(Ramp(t, SlamLock, SlamHang) * (t < SlamHit ? 1f : 0f), 1f - Ramp(t, SlamHit, SlamHit + 16)) * (t >= SlamLock ? 1f : 0f);
                    case LadderStop.Ballast:
                        return 0f;
                    case LadderStop.Crumble:
                        float wave = CrumbleClock(since, n, out int strike);
                        return strike < 0 ? Ramp(wave, 8f, CrumbleRaise) : 1f - Ramp(wave, 0f, 20f);
                    case LadderStop.Beasts:
                        float call = 0.35f + 0.35f * Ramp(since, 0f, 20f) * (1f - Ramp(since, BeastCall, BeastCall + 20));
                        for (int i = 0; i < BeastCount; i++)
                            call = MathF.Max(call, BeastClock(i, n, since) is var t0 && t0 >= 0f ? 1f - Ramp(t0, 0f, 22f) : 0f);
                        return call * (1f - Ramp(since, StopTicks(kind, n) - 20, StopTicks(kind, n)));
                    default:
                        return Pulse(Ramp(Timer, LadderCall - 14, LadderCall + 20));
                }
            }
        }

        // --- Под ним ---

        private void DrawLadder(SpriteBatch sb)
        {
            if (InCloak)
            {
                DrawBreach(sb);
                return;
            }
            float call = Ramp(Running, LadderCall, LadderCall + 10) * (1f - Ramp(Running, LadderStart - 40, LadderStart - 14)) * Kept;
            if (call > 0f)
            {
                // луч от посоха к вратам; по нему вниз бежит свет
                Vector2 tip = Snap(StarWorld(Star.StaffTop)), gate = Snap(GateAt);
                DrawLink(sb, tip, gate, call, RayTip * (0.6f * call), 2);
                DrawLink(sb, tip, gate, call, Color.White * call, 0);
                for (int i = 0; i < 5; i++)
                    DrawStar(sb, Snap(Vector2.Lerp(gate, tip, (Running * 0.024f + i / 5f) % 1f)), 2, true, 1f, 0.2f, call);
            }
            Shown(out LadderStop kind, out float since, out int n);
            if (kind == LadderStop.Beasts)
            {
                DrawSleepers(sb, n, since);
                DrawBeastsBehind(sb, n, since);
            }
            DrawWind(sb, 0);
            float step = StairStep;
            DrawStairs(sb, step, far: true);
            if (State == EState.Ladder)         // ушёл — круг дотаивает сам
                Shaded(sb, () => AscensionSky.DrawDisc(sb));
            DrawScars(sb);
            DrawStairs(sb, step, far: false);
            if (kind == LadderStop.Rays)
                DrawGateRays(sb, n, since);
            else if (kind == LadderStop.Slam)
                DrawSlamTrail(sb, n, since);
            DrawDiscShards(sb);
        }

        // far — дальняя половина витка (за кругом) или ближняя. От врат к нему: ближние ложатся поверх
        private void DrawStairs(SpriteBatch sb, float step, bool far)
        {
            int at = (int)MathF.Floor(step);
            float drop = Ramp(Running, LadderUnroll, LadderStart - 30), gone = State == EState.Leave ? Ramp(Timer, 0f, 36f) : 0f;
            if (gone >= 1f)
                return;
            Shown(out LadderStop kind, out float since, out int n);
            float grown = kind == LadderStop.Crumble ? MathF.Max(Ramp(since, StopTicks(kind, n) - CrumbleGrow, StopTicks(kind, n)), 1f - Kept) : 0f;
            Vector2 last = Vector2.Zero;
            for (int k = at + StepsAhead; k >= at - StepsBehind; k--)
            {
                float ahead = k - step, age = -ahead;
                if (k < 0 || ahead < StepsAhead * (1f - drop) - 1f)
                    break;
                Vector2 spot = StairPoint(k, ahead, out float scale, out float depth);
                float distance = MathF.Max(0f, ahead) / StepsAhead;
                float alpha = Ramp(StepsAhead - ahead, 0f, 12f) * (1f - Ramp(gone, 0.5f * (1f - distance), 0.5f + 0.5f * (1f - distance)));      // у врат тает раньше
                if (age > 1.5f)
                {
                    // пройденная повисает и тает: до круга не долетает
                    alpha *= 1f - Ramp(age, 1.6f, StepsBehind - 0.2f);
                }
                // разматываясь, ступень прилетает снизу вверх на своё место
                float land = Ramp(StepsAhead * drop - (StepsAhead - ahead), 0f, 5f);
                if (drop < 1f && land < 1f)
                    spot.Y -= (1f - land) * (1f - land) * 60f * scale;
                float hot = 0f, loose = _slip - SlipBreak - ahead * 0.12f;
                if (loose > 0f)
                {
                    // врата закрылись: сыплется вся, от него и до самого верха
                    alpha *= 1f - Ramp(loose, 16f, 40f);
                    spot += new Vector2((Hash(k + 3) - 0.5f) * 3f * loose, 0.4f * loose * loose) * scale;
                }
                else if (_slip > SlipShut)
                {
                    hot = Ramp(_slip, SlipShut, SlipShut + 14);
                    spot.X += (_slip + k) / 2 % 2 * 4f - 2f;
                }
                if (kind == LadderStop.Crumble && StepShakes(k, at, n, since, out float ticks))
                {
                    if (ticks >= CrumbleShake)
                    {
                        // сорвалась; к концу атаки на её месте прорастает новая
                        if (grown <= 0f)
                        {
                            last = Vector2.Zero;
                            continue;
                        }
                        alpha *= grown;
                        spot.Y += (1f - Ease(grown)) * 26f * scale;
                    }
                    else
                    {
                        hot = Ramp(ticks, 0f, 12f) * Kept;
                        spot.X += (int)ticks / 2 % 2 * 4f - 2f;
                    }
                }
                Vector2 before = last;
                last = spot;
                if (depth < 0f != far || alpha <= 0f)
                    continue;
                float lit = Ramp(age, -0.6f, 0f) * (1f - Ramp(age, 0.4f, 3.5f));
                if (drop < 1f)
                    lit = MathF.Max(lit, 1f - Ramp(StepsAhead * drop - (StepsAhead - ahead), 2f, 16f));
                if (kind == LadderStop.Crumble && StepHolds(k, at, n, out int held))
                    lit = MathF.Max(lit, SafeGlow(held, since) * Kept);     // под этой проход
                if (before != Vector2.Zero && age < 1.5f && loose <= 0f)
                    DrawLink(sb, Snap(spot), Snap(before), 1f, Thread * (0.34f * alpha * (0.55f + 0.45f * scale)), 0);
                DrawStep(sb, k, Snap(spot), scale * (0.86f + 0.14f * depth), lit, hot, alpha * (far ? 0.72f : 1f));
            }
        }

        // at — кромка плиты; мельче самой мелкой — просто черта
        private static void DrawStep(SpriteBatch sb, int k, Vector2 at, float scale, float lit, float hot, float alpha)
        {
            float wide = 56f * scale;
            int size = 0;
            while (size < StepSizes.Length - 1 && (StepSizes[size] + StepSizes[size + 1]) / 2f > wide)
                size++;
            if (wide < 8f || _stepSheet is not { IsLoaded: true })
            {
                int half = Math.Max(2, (int)wide / 2 * 2);
                Pixels(sb, at - new Vector2(half, 0f), half * 2 + 2, 2, Color.Lerp(LineColor, Color.White, lit) * alpha);
                return;
            }
            int deck = Math.Max(2, (int)MathF.Round(7f * StepSizes[size] / 56f));
            Vector2 corner = at - new Vector2(StepCellW, (3 + deck) * 2f) - Main.screenPosition;
            Cell(0, Color.White * alpha);
            if (lit > 0f)
                Cell(1, Color.White * (alpha * lit));
            if (hot > 0f)
                Cell(2, Color.White * (alpha * hot));
            if (size < 5)
            {
                float twinkle = 0.5f + 0.5f * MathF.Sin(Main.GlobalTimeWrappedHourly * 3f + k * 1.7f);
                DrawStar(sb, at + new Vector2(StepSizes[size], 0f), 2, hot > 0f || k % 6 == 0, twinkle, lit * 0.6f, alpha);
                DrawStar(sb, at - new Vector2(StepSizes[size], 0f), 2, hot > 0f || k % 6 == 3, 1f - twinkle, lit * 0.6f, alpha);
            }

            void Cell(int column, Color color)
                => sb.Draw(_stepSheet.Value, corner, new Rectangle(column * StepCellW, size * StepCellH, StepCellW, StepCellH), color, 0f, Vector2.Zero, 2f, SpriteEffects.None, 0f);
        }
    }
}
