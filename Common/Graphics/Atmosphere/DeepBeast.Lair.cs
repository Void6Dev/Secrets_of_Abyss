using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using SoADev.Common.Players;
using SoADev.Common.Systems.BlackForest;
using SoADev.Common.Systems.Verses;
using SoADev.Content.Items.Weapons;

namespace SoADev.Common.Graphics.Atmosphere
{
    // Чудовище у себя в логове (BlackForestSystem, TideOceanPass.Lair). Спит, лёжа вдоль всей пещеры, головой
    // на остове добычи, и слышит то же, что раковина тишины: быстрое движение (SilenceTrial.Loudness).
    // Проснулось — та же охота, что в порту, но в стенах логова и без проходов за край кадра: кругами, пока
    // не найдёт. Затаился надолго или ушёл незамеченным — плывёт обратно и ложится той же петлёй. А если оно тебя уже
    // заметило, стены логова не спасут: выплывет следом в лес (DeepBeast.Woods, погоня).
    // В счёт встреч это не идёт. Глаз уже вырван (DeepBeastPlayer.TookEye) — логово пустое
    public sealed partial class DeepBeast
    {
        private const float LairSeenX = 78f * 16f, LairSeenY = 60f * 16f;    // с такого расстояния до логова оно уже лежит на месте
        private const float LairSlackPx = 5f * 16f;     // игрок ещё в логове, если вышел за стену не дальше
        private const int LairOutTicks = 40;
        private const float TracedExposure = 0.35f;     // столько в свету — уже след, а не мелькнувший рукав
        private const float LairRoofGap = 80f, LairFloorGap = 86f, LieFloorGap = 34f, LairWallGap = 150f;

        // Во сне слышит вполуха: от ребра до ребра можно проплыть и в полную силу, но потом надо замереть,
        // пока шум не уляжется. Телом чует только то, что совсем рядом
        private const float SleepHearing = 0.45f;       // доля от чуткости раковины тишины
        private const float SleepEarPx = 34f * 16f, SleepFarHearing = 0.35f;     // от головы
        private const float SkinPx = 8f * 16f, SkinHearing = 0.5f;               // от любой части тела
        private const float StirDecay = 0.007f;
        // Оружие и инструмент слышит куда дальше, чем пловца, и не вполуха: у головы будит пара взмахов
        private const float ClatterPx = 90f * 16f;
        private const float ClatterNear = 1f / 34f, ClatterFar = 1f / 110f;      // за тик, пока предмет в деле
        private const float StirMurmur = 0.45f;         // заворочалось: предупреждение
        private const int WakeTicks = 74;
        private const int BoredTicks = 18 * 60;         // столько ни шума, ни следа — ложится, даже если игрок ещё здесь: дольше не высидеть без воздуха
        private const int BlindRounds = 2;              // или столько кругов впустую
        private const float SleepDread = 0.45f;
        private const float SleepEmber = 0.30f;         // щель глаза, когда ворочается

        private const float ReturnSpeed = 6.4f, ReturnTurn = 0.05f, ReturnAhead = 150f, LiePx = 46f;
        private const int SettleTicks = 90;
        private const float BreathRate = 0.021f, BreathPx = 5f;

        // Лёжка: доля пути от дальнего торца к зеву, высота над дном (px мира), глубина. Хвост ближе к зеву, тело
        // петлёй ложится в торце, голова — перед ней, на остове добычи. В старых мирах внутри петли стояла раковина
        // тишины: там доли растянуты так, чтобы петля осталась вокруг неё (на ShellShare)
        private static readonly Vector3[] BedShape =
        [
            new(0.70f, 84f, 340f), new(0.57f, 58f, 300f), new(0.44f, 118f, 360f), new(0.31f, 74f, 430f),
            new(0.20f, 150f, 540f), new(0.125f, 196f, 460f), new(0.14f, 110f, 270f), new(0.24f, 66f, 180f),
            new(0.35f, 62f, 150f),
        ];
        private static readonly Vector3 BedTail = new(0.80f, 52f, 430f);
        private const float BedTailFarthest = 0.98f, BedTailStep = 0.03f;
        private const float SkyPx = 4000f;              // «поверхность» моря в логове и в лесу — заведомо выше сводов
        private const float LairNearest = 120f;         // глубина; лежащая голова — на 150
        private const float ShellShare = 0.21f;
        private const int PillowKnots = 2, PillowTiles = 9, PillowHalf = 5;    // шея и голова лежат на том, что под ними
        private const float PillowShare = 0.7f;

        // Рисунок: тело лежит поверх дальнего леса, утонувшего в темноте логова (KelpForestRenderer)
        private static readonly Vector3 LairMurk = new(0.16f, 0.42f, 0.50f);
        private const float LairVeil = 0.6f;            // клубы мути реже, чем в открытом море: до него близко
        private const float LairHeadGain = 1.6f;
        private const float SleepGlow = 0.35f;          // огни вдоль тела: во сне еле тлеют
        private const float ShutEyeGlow = 0.10f, ShutEase = 0.04f;

        private static bool _lair;                      // это охота в логове, а не в порту
        private static Vector3[] _bed = [];             // точки лёжки через TrailStep, от хвоста к голове
        private static Vector3[] _lying = [];           // где тело было, когда легло
        private static int _bedAt;
        private static float _settled;
        private static float _stir;                     // 0..1, на единице просыпается
        private static bool _murmured;
        private static int _outside, _bored, _rounds;
        private static float _shut;                     // 1 — глаз закрыт
        private static bool _inForest;                  // в этом кадре его уже нарисовал дальний лес

        private static bool Asleep => _active && _stage is Stage.Sleep;

        private static float LairGlow => MathHelper.Lerp(1f, SleepGlow, _shut);

        #region Сон

        // Лежит ли сейчас в логове кто-то, кого этому игроку видно. Зовётся каждый тик, пока охоты нет
        private static void CheckLair(Player player)
        {
            if (!player.active || player.dead || !BlackForestSystem.HasLair || !TideFishSchools.Enabled || !NearLair(player.Center)
                || Main.CurrentFrameFlags.AnyActiveBossNPC || _homeIn > 0 || player.GetModPlayer<DeepBeastPlayer>().TookEye)
                return;

            (float dread, float hush) = (Dread, Hush);
            Reset();
            (Dread, Hush) = (dread, hush);
            _lair = true;
            _refugeTop = [];
            _refugeBottom = [];
            MeasureLair();
            _age = Main.rand.Next(1000);
            _jaw = 0.05f;
            _speed = 0f;
            _pass = TaughtPass;
            _spotsLeft = 0;
            MakeBed();
            _lying = [];
            if (_out)
                SwimHome(player);
            else
                LieDown();
            _out = false;
            _active = true;
        }

        private static bool NearLair(Vector2 at)
        {
            float left = BlackForestSystem.LairLeft * 16f, right = BlackForestSystem.LairRight * 16f;
            if (at.X < left - LairSeenX || at.X > right + LairSeenX)
                return false;
            BlackForestSystem.LairSpan(at.X, out float roof, out float floor);
            return at.Y > roof - LairSeenY && at.Y < floor + LairSeenY;
        }

        // Поверхность и дно охоты: своды логова ниже, их держит ClampHeight
        private static void MeasureLair()
        {
            float highest = float.MaxValue, lowest = 0f;
            for (float x = BlackForestSystem.LairLeft * 16f; x <= BlackForestSystem.LairRight * 16f; x += BlackForestSystem.ProfileStep * 16f)
            {
                BlackForestSystem.LairSpan(x, out float roof, out float floor);
                highest = Math.Min(highest, roof);
                lowest = Math.Max(lowest, floor);
            }
            _surfaceY = highest - SkyPx;
            _lowestY = lowest;
            _anchor = new Vector2((BlackForestSystem.MouthX + BlackForestSystem.DeepEndX) * 0.5f, (highest + lowest) * 0.5f);
        }

        // Хвост отводим к зеву, пока тело не уляжется целиком: логово в разных мирах разной длины
        private static void MakeBed()
        {
            for (float tail = BedTail.X; ; tail += BedTailStep)
            {
                var knots = new Vector3[BedShape.Length + 1];
                knots[0] = BedPlace(BedTail with { X = tail });
                for (int i = 0; i < BedShape.Length; i++)
                    knots[i + 1] = BedPlace(BedShape[i], pillow: i >= BedShape.Length - PillowKnots);
                _bed = Resample(knots, TrailStep);
                if (_bed.Length * TrailStep >= BodyLength || tail >= BedTailFarthest)
                    return;
            }
        }

        private static Vector3 BedPlace(Vector3 shape, bool pillow = false)
        {
            float shell = BedShellShare();
            float share = shape.X < ShellShare ? shape.X / ShellShare * shell
                : MathHelper.Lerp(shell, 1f, (shape.X - ShellShare) / (1f - ShellShare));
            float x = MathHelper.Lerp(BlackForestSystem.DeepEndX, BlackForestSystem.MouthX, share);
            BlackForestSystem.LairSpan(x, out _, out float floor);
            float lift = pillow ? PillowHeight(x, floor) * PillowShare : 0f;
            return Place(new Vector2(x, floor - shape.Y - lift), shape.Z);
        }

        private static float BedShellShare()
        {
            foreach (VerseShell shell in VerseSystem.Shells)
            {
                if (shell.Trial == VerseTrial.Silence && BlackForestSystem.InLair(shell.Center))
                    return Math.Clamp((shell.Center.X - BlackForestSystem.DeepEndX) / (BlackForestSystem.MouthX - BlackForestSystem.DeepEndX), 0.05f, 0.5f);
            }
            return ShellShare;
        }

        // Высота того, что лежит на дне в этом месте: остов добычи или голый песок
        private static float PillowHeight(float x, float floor)
        {
            Point foot = new Vector2(x, floor).ToTileCoordinates();
            for (int up = PillowTiles; up > 0; up--)
            {
                for (int side = -PillowHalf; side <= PillowHalf; side++)
                {
                    if (SightVision.BlocksSight(foot.X + side, foot.Y - up))
                        return up * 16f;
                }
            }
            return 0f;
        }

        // Гладкая кривая через точки, шагом ровно step
        private static Vector3[] Resample(Vector3[] knots, float step)
        {
            const int Fine = 60;
            var points = new List<Vector3> { knots[0] };
            Vector3 previous = knots[0];
            float left = step;
            for (int i = 0; i < knots.Length - 1; i++)
            {
                Vector3 a = knots[Math.Max(i - 1, 0)], b = knots[i], c = knots[i + 1], d = knots[Math.Min(i + 2, knots.Length - 1)];
                for (int k = 1; k <= Fine; k++)
                {
                    Vector3 at = Vector3.CatmullRom(a, b, c, d, k / (float)Fine);
                    float length = Vector3.Distance(previous, at);
                    while (length >= left)
                    {
                        previous = Vector3.Lerp(previous, at, left / length);
                        points.Add(previous);
                        length -= left;
                        left = step;
                    }
                    left -= length;
                    previous = at;
                }
            }
            int extra = Math.Max(points.Count - TrailSize + 8, 0);
            return points.GetRange(extra, points.Count - extra).ToArray();
        }

        private static void LieDown()
        {
            Enter(Stage.Sleep);
            _shut = _lying.Length > 0 ? _shut : 1f;
            _stir = 0f;
            _murmured = false;
            _exposure = 0f;
            _spat = false;
            _settled = _lying.Length > 0 ? 0f : 1f;
            _spotted = false;
        }

        private static void UpdateSleep(Player player)
        {
            if (!NearLair(player.Center))
            {
                _active = false;
                return;
            }
            _settled = Math.Min(_settled + 1f / SettleTicks, 1f);
            _emerge = Math.Max(_emerge - 0.05f, 0f);
            _speed = 0f;
            _wave += WaveSpeed * 0.12f;
            _jaw = MathHelper.Lerp(_jaw, 0.05f + 0.03f * MathF.Sin(_age * BreathRate) + 0.08f * _stir, 0.05f);
            Pose();

            float loudness = player.dead ? 0f : SilenceTrial.Loudness(player) * SleepHearing * HearingAt(player.Center) + Clatter(player);
            _stir = loudness > 0f ? _stir + loudness : Math.Max(0f, _stir - StirDecay);
            if (_stir > StirMurmur && !_murmured)
            {
                _murmured = true;
                SoundEngine.PlaySound(DistantRoar with { Volume = 0.55f, Pitch = -1f }, Apparent(_head));
            }
            else if (_stir <= 0f)
                _murmured = false;
            if (_stir >= 1f)
                Rouse(player);
        }

        // Дышит: вдоль тела идёт медленная волна
        private static void Pose()
        {
            float settled = MathHelper.SmoothStep(0f, 1f, _settled);
            int count = _bed.Length;
            for (int i = 0; i < count; i++)
            {
                Vector3 at = _bed[i];
                at.Y -= BreathPx * (0.5f + 0.5f * MathF.Sin(_age * BreathRate - (count - i) * 0.012f));
                _trail[i] = settled < 1f && i < _lying.Length ? Vector3.Lerp(_lying[i], at, settled) : at;
                _trailAt[i] = i * TrailStep;
            }
            _trailCount = count;
            _traveled = (count - 1) * TrailStep;
            _head = _trail[count - 1];
            _heading = SafeUnit(_head - _trail[count - 9], _heading);
            _dir = _heading.X >= 0f ? 1f : -1f;
        }

        // 1 — у самой головы, 0 — так далеко, что уже не слышит
        private static float HearingAt(Vector2 at)
        {
            float head = Vector2.Distance(Apparent(_head), at);
            float hearing = head > SleepEarPx ? 0f : MathHelper.Lerp(1f, SleepFarHearing, head / SleepEarPx);
            for (int i = 0; i < _bed.Length && hearing < SkinHearing; i += 8)
            {
                if (Vector2.DistanceSquared(Apparent(_trail[i]), at) < SkinPx * SkinPx)
                    hearing = SkinHearing;
            }
            return hearing;
        }

        private static float Clatter(Player player)
        {
            if (player.itemAnimation <= 0 || player.HeldItem.damage <= 0 || player.HeldItem.ModItem is Slingshot || !InsideLair(player))
                return 0f;
            float away = Vector2.Distance(Apparent(_head), player.Center) / ClatterPx;
            return away >= 1f ? 0f : MathHelper.Lerp(ClatterNear, ClatterFar, away);
        }

        // Взрыв в логове будит сразу
        private static void HearBlast(Vector2 at)
        {
            if (BlackForestSystem.InLair(at, LairSlackPx))
                _stir = 1f;
        }

        private static float SleepDanger => 0.10f + 0.45f * _stir;

        private static float SleepHeart => MathHelper.Lerp(HeartCalm, HeartFar * 0.6f, _stir);

        // Тусклая щель приоткрытого глаза
        private static float SleepGlint => SleepEmber * MathHelper.Clamp((_stir - StirMurmur) / (1f - StirMurmur), 0f, 1f);

        #endregion

        #region Охота в логове

        private static void Rouse(Player player)
        {
            Enter(Stage.Wake);
            _suspect = player.Center;
            _lookAt = player.Center;
            ResetLight();
            ResetMood();
            _gaze = HeadingAngle;
            SoundEngine.PlaySound(HuntRoar with { Volume = 0.75f, Pitch = -0.35f }, Vector2.Lerp(player.Center, Apparent(_head), 0.5f));
            ScreenShake.Punch(Apparent(_head), Vector2.UnitY, 6f, 6f, 40, 2400f, "SoADeepBeast");
        }

        // Поднимает голову. Секунда, чтобы доплыть до ближайшего ребра
        private static void UpdateWake(Player player)
        {
            float t = _stageAge / (float)WakeTicks;
            Vector2 at = Apparent(_head);
            Steer(Place(at + new Vector2(_dir * 300f, -170f), PassDepth[1]), 5f * t, 0.03f, 0.06f);
            _jaw = MathHelper.Lerp(_jaw, 0.35f * MathF.Sin(t * MathHelper.Pi), 0.12f);
            if (_stageAge < WakeTicks)
                return;
            _pass = TaughtPass;
            _bored = 0;
            _rounds = 0;
            _outside = 0;
            _noise = HeardNoise;
            Enter(Stage.Search);
            StartRound(player);
        }

        // В порту на этом месте уплыло бы за кадр. Здесь ищет снова, и с каждым кругом — ближе
        private static void StartRound(Player player)
        {
            if (_rounds++ > BlindRounds)
            {
                GoToBed();
                return;
            }
            _spotsLeft = PassSpots[_pass];
            _listened = false;
            NextSpot(player);
            _pass = LastPass;
        }

        // Каждый тик, пока не спит. Ушёл, умер, затих — пора обратно
        private static void WatchLair(Player player)
        {
            _shut = MathHelper.Lerp(_shut, _stage == Stage.Sleep ? 1f : 0f, ShutEase);
            _outside = InsideLair(player) ? 0 : _outside + 1;
            bool traced = _noise >= HeardNoise || _exposure > TracedExposure;
            _bored = traced ? 0 : _bored + 1;
            _rounds = traced ? 0 : _rounds;
            if (_outside > LairOutTicks && Chases(player))
            {
                GiveChase(player);
                return;
            }
            if (_stage != Stage.Search && _stage != Stage.Wake)
                return;
            if (player.dead || _outside > LairOutTicks || _bored > BoredTicks || Main.CurrentFrameFlags.AnyActiveBossNPC)
                GoToBed();
        }

        private static bool InsideLair(Player player) => BlackForestSystem.InLair(player.Center, LairSlackPx);

        // Уплыл туда, куда погони нет (в порт или в город), — отстаёт у зева
        private static bool OutOfReach(Player player) => _lair && _outside > LairOutTicks;

        private static void GoToBed()
        {
            _bedAt = 0;
            Enter(Stage.Return);
        }

        private static void UpdateReturn(Player player)
        {
            if (_gone && _stageAge > 8 || !NearLair(player.Center) && !OnScreen())
            {
                _active = false;
                return;
            }
            _emerge = Math.Max(_emerge - 0.03f, 0f);
            _jaw = MathHelper.Lerp(_jaw, 0.08f, _blackHold > 0 ? 0f : 0.05f);
            int last = _bed.Length - 1;
            while (_bedAt < last && Vector3.DistanceSquared(_head, _bed[_bedAt]) < ReturnAhead * ReturnAhead)
                _bedAt++;
            bool there = _bedAt == last;
            Steer(_bed[_bedAt], there ? ReturnSpeed * 0.45f : ReturnSpeed, _spat && _stageAge < SpitTurnTicks ? SpitTurn : ReturnTurn, 0.05f);

            if (!player.dead && InsideLair(player) && _noise >= HeardNoise && _calm == 0 && !_blind)
            {
                _suspect = player.Center;
                _pass = LastPass;
                _bored = 0;
                _rounds = 0;
                Enter(Stage.Search);
                StartRound(player);
                return;
            }
            Vector3 left = _bed[last] - _head;
            if (!there || left.LengthSquared() > LiePx * LiePx && Vector3.Dot(left, _heading) > 0f)
                return;
            _lying = new Vector3[_bed.Length];
            for (int i = 0; i < _lying.Length; i++)
                _lying[i] = PathPoint(_traveled - (last - i) * TrailStep);
            LieDown();
        }

        // Своды и дно логова или лесного яруса на всём отрезке, с запасом на толщину тела
        private static void RoomBounds(float fromX, float toX, float floorGap, out float top, out float bottom)
        {
            top = float.MinValue;
            bottom = float.MaxValue;
            float left = Math.Min(fromX, toX), right = Math.Max(fromX, toX);
            for (float x = left; ; x += BlackForestSystem.ProfileStep * 16f)
            {
                float at = Math.Min(x, right), roof, floor;
                if (_woods)
                    WoodsSpan(at, out roof, out floor);
                else
                    BlackForestSystem.LairSpan(ClampToLair(at), out roof, out floor);
                top = Math.Max(top, roof + LairRoofGap);
                bottom = Math.Min(bottom, floor - floorGap);
                if (x >= right)
                    break;
            }
            if (top > bottom)
                top = bottom = (top + bottom) * 0.5f;
        }

        private static float ClampToLair(float x) => MathHelper.Clamp(x, BlackForestSystem.LairLeft * 16f + LairWallGap, BlackForestSystem.LairRight * 16f - LairWallGap);

        #endregion

        #region Рисунок

        // Дальний лес зовёт посреди своего кадра (KelpForestRenderer.RenderBackdrop), между дальней и ближней рощей,
        // и ещё раз в конце: блоки и чужие стены поверх змея он сотрёт сам. Цель выбрана, targetOrigin — её угол, px мира
        internal static void DrawInForest(Vector2 targetOrigin, bool behindKelp)
        {
            RenderFrame();
            if (!_drawn || !BelowPort || behindKelp != BehindKelp)
                return;
            _inForest = true;
            DrawBody(Main.spriteBatch, (_origin - targetOrigin) / Pixel, 1f, Matrix.Identity,
                Matrix.CreateTranslation(new Vector3(Main.screenPosition - targetOrigin, 0f)) * Matrix.CreateScale(1f / Pixel));
        }

        // «Фон: выкл.» убирает дальний лес, но не змея: тогда он ложится прямо на стены. Батч открыт
        private static void DrawOverWalls(On_Main.orig_DoDraw_WallsAndBlacks orig, Main self)
        {
            orig(self);
            if (!_drawn || !BelowPort || _inForest)
                return;
            SpriteBatch sb = Main.spriteBatch;
            sb.End();
            DrawBody(sb, _origin - Main.screenPosition, Pixel, Main.Transform, Main.Transform);
            sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, Main.DefaultSamplerState, DepthStencilState.None,
                Main.Rasterizer, null, Main.Transform);
        }

        // screen — из экранных координат в цель: ими рисуются горящие вдали глаза
        private static void DrawBody(SpriteBatch sb, Vector2 at, float scale, Matrix transform, Matrix screen)
        {
            Effect effect = SetComposite(_target, BehindKelp ? WoodsFarVeil : LairVeil, headVis: MathHelper.Lerp(VisAt(_head), 1f, 0.6f * _light), near: FrontWeight(_head), MurkLight(Apparent(_head).Y));
            var murk = new Color(LairMurk * (BehindKelp ? WoodsFarGain : 1f));
            sb.Begin(SpriteSortMode.Immediate, BlendState.AlphaBlend, SamplerState.PointClamp, DepthStencilState.None,
                RasterizerState.CullNone, null, transform);
            effect.CurrentTechnique.Passes["CompositePass"].Apply();
            sb.Draw(_target, at, null, murk, 0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
            effect.CurrentTechnique.Passes["HeadPass"].Apply();
            sb.Draw(_headTarget, at, null, murk, 0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
            sb.End();
            if (_lair)
                return;
            sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp, DepthStencilState.None,
                RasterizerState.CullNone, null, screen);
            DrawFarEye(sb);
            sb.End();
        }

        #endregion
    }
}
