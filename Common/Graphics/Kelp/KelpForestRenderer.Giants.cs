using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.ModLoader;
using SoADev.Common.Graphics.Atmosphere;
using SoADev.Common.Systems.BlackForest;
using SoADev.Common.Utils;

namespace SoADev.Common.Graphics.Kelp
{
    // Великаны на заднике леса; что и когда происходит, решает ForestGiants. Вдали кит идёт за рощами, вплотную — между ними,
    // ноги шагают на месте тёмных стволов у камеры. Лес чёрный, поэтому за тушей тлеет потревоженный планктон: по нему видно силуэт.
    // Листы ForestGiant_*.png и ForestGlow.png — giant.py из ~/.cache/soa-art/black_forest: кит нарисован под каждый размер,
    // один тексель — один пиксель цели. Прямоугольники — в базовых единицах, лист больше их в Pass.Size раз; тело на листе
    // начинается с TailRoom: левее — конец хвостовой лопасти
    public sealed partial class KelpForestRenderer
    {
        private const string AmbiencePath = "SoADev/Assets/Textures/Ambience/";

        // Часть кита: где лежит на листе, где стоит на теле и вокруг чего поворачивается
        private readonly record struct GiantPart(Rectangle Sheet, Vector2 On, Vector2 Pivot);
        private const float GiantRows = 340f;               // высота тела на листе
        private static readonly GiantPart NearFin = new(new Rectangle(0, 340, 196, 152), new Vector2(656f, 276f), new Vector2(806f, 312f));
        private static readonly GiantPart FarFin = new(new Rectangle(196, 340, 196, 136), new Vector2(512f, 292f), new Vector2(676f, 308f));
        private static readonly GiantPart LowerJaw = new(new Rectangle(392, 340, 372, 172), new Vector2(808f, 200f), new Vector2(884f, 300f));
        private static readonly GiantPart Baleen = new(new Rectangle(764, 340, 372, 172), new Vector2(808f, 200f), new Vector2(884f, 300f));
        private static readonly Vector2 GiantEye = new(872f, ForestGiants.EyeY), Snout = new(1158f, 232f), Palate = new(1010f, 225f), Cheek = new(912f, 252f), JawTip = new(1152f, 250f);
        private static readonly Color MouthDark = new(3, 6, 9);

        // Лист мелочей
        private static readonly Rectangle FishRect = new(0, 0, 128, 64), FootRect = new(0, 64, 128, 88), KneeRect = new(0, 160, 72, 84);
        private static readonly Rectangle EyeRect = new(128, 0, 52, 52), LidRect = new(128, 52, 52, 52), PupilRect = new(128, 104, 26, 16);

        private const int GiantStrip = 16;                  // тело гнётся полосами такой ширины, точки
        private const float TailSwing = 22f;                // размах хвоста, базовые единицы
        private const float TailRoom = 96f;                 // хвостовая лопасть заходит за начало тела на столько
        private static readonly Vector2 FlukeRoot = new(146f, 226f);    // отсюда она растёт; смотрят на неё чуть сверху и чуть сзади
        private const float FlukeSpan = 197f, FlukeRise = 0.36f, FlukeSkew = 0.26f;     // полуразмах; синусы этих двух углов
        private const float FlukeTop = 140f, FlukeBottom = 310f;
        private const float FlukeFlex = 17f, FlukePitch = 9f;    // на сколько отстают от взмаха края и задняя кромка
        private static readonly Vector2 LipCover = new(0f, 22f), CornerCover = new(-16f, 22f);
        private const float AnkleHeight = 96f;              // выше низа стопы на столько кончается ствол: из-под корней он не торчит
        private const float AnkleJoint = 124f;              // а сгибается она тут: посередине нахлёста ствола и стопы
        private const int LegSteps = 32;                    // отрезков в дуге ноги
        private const float LidRest = 0.36f;                // глаз полуприкрыт
        private const float PupilReach = 9f;
        private const float MouthDepth = 0.45f;             // докуда в пасти темно, доля её длины
        private const float LegShade = 0.62f;               // нога светлее ствола: ил с неё осыпается
        private const int SiltTicks = 110, SiltPuffs = 120;
        private const int Clods = 150, ClodEvery = 1, ClodTicks = 110;    // комья, что падают с поднятой стопы
        private static readonly Vector3 SiltTint = new(0.46f, 0.66f, 0.74f);

        private static Asset<Texture2D> _giantFar, _giantMid, _giantNear, _giantBits, _forestGlow;
        private static readonly Vector2[] _legCurve = new Vector2[LegSteps + 1];
        private static readonly float[] _legRun = new float[LegSteps + 1];
        private static readonly HashSet<int> _goneTrunks = new();   // ушедшие стволы: вернутся, когда скроются из вида

        #region Для ForestGiants

        // Листы грузятся, только когда игрок дошёл до леса. true — готовы
        internal static bool RequestGiants()
        {
            _giantFar ??= ModContent.Request<Texture2D>(AmbiencePath + "ForestGiant_Far");
            _giantMid ??= ModContent.Request<Texture2D>(AmbiencePath + "ForestGiant_Mid");
            _giantNear ??= ModContent.Request<Texture2D>(AmbiencePath + "ForestGiant_Near");
            _giantBits ??= ModContent.Request<Texture2D>(AmbiencePath + "ForestGiant_Bits");
            _forestGlow ??= ModContent.Request<Texture2D>(AmbiencePath + "ForestGlow");
            return _giantFar.IsLoaded && _giantMid.IsLoaded && _giantNear.IsLoaded && _giantBits.IsLoaded && _forestGlow.IsLoaded;
        }

        private static void ForgetGiants()
        {
            _giantFar = _giantMid = _giantNear = _giantBits = _forestGlow = null;
            _goneTrunks.Clear();
        }

        // Точка экрана в пространстве слоя (LayerShift) и обратно, px
        internal static Vector2 ToLayer(Vector2 screen, float parallax, float parallaxY)
            => screen + new Vector2(Main.screenPosition.X * parallax, (Main.screenPosition.Y + Main.screenHeight / 2f - ForestMiddleY) * parallaxY);

        internal static Vector2 FromLayer(Vector2 layer, float parallax, float parallaxY) => layer * 2f - ToLayer(layer, parallax, parallaxY);

        // Доля кадра, где виден дальний лес, и середина самой просторной полосы, px экрана
        internal static float WaterInView(out float middle)
        {
            middle = Main.screenHeight * 0.45f;
            if (!_hasBackdrop || _cellArea.Width == 0)
                return 0f;

            int left = Math.Max((int)(Main.screenPosition.X / 16f) - _cellArea.X, 0), top = Math.Max((int)(Main.screenPosition.Y / 16f) - _cellArea.Y, 0);
            int columns = Math.Min(Main.screenWidth / 16, _cellArea.Width - left), rows = Math.Min(Main.screenHeight / 16, _cellArea.Height - top);
            const int Band = 22;
            Span<int> sums = stackalloc int[Math.Max(rows, 0) + 1];     // открытых клеток в строках выше
            for (int y = 0; y < rows; y++)
            {
                int open = 0;
                for (int x = 0; x < columns; x++)
                    open += _cellCover[(top + y) * _cellArea.Width + left + x] > 0.5f ? 1 : 0;
                sums[y + 1] = sums[y] + open;
            }
            int best = int.MinValue;
            for (int y = 0; y + Band <= rows; y++)
            {
                // Простор важен, но чем ближе к середине кадра, тем лучше: там игрок
                int score = (sums[y + Band] - sums[y]) * 3 - Math.Abs(y + Band / 2 - rows / 2) * columns;
                if (score <= best)
                    continue;
                best = score;
                middle = (y + Band / 2f) * 16f;
            }
            return rows > 0 && columns > 0 ? sums[rows] / (float)(rows * columns) : 0f;
        }

        // Ствол в кадре, не у самого края: он и пойдёт. x — px слоя
        internal static bool TryFindTrunk(out int slot, out float x)
        {
            slot = 0;
            x = 0f;
            float best = float.MaxValue;
            float from = ToLayer(Vector2.Zero, NearParallax, NearParallaxY).X;
            for (int i = (int)MathF.Floor(from / NearSpacing) - 1; i <= (from + Main.screenWidth) / NearSpacing + 1; i++)
            {
                if (!HasTrunk(i))
                    continue;
                float at = TrunkPoint(i, NearSeed, TrunkX(i), Main.screenHeight * 0.6f).X;
                // В Большой воде таких стволов нет
                if (BlackForestSystem.GreatWaterShare((Main.screenPosition.X + at - from) / 16f, (Main.screenPosition.Y + Main.screenHeight * 0.6f) / 16f) > 0.2f)
                    continue;
                float share = 0.5f + ((at - from) / Main.screenWidth - 0.5f) * Main.GameViewMatrix.Zoom.X;     // доля видимой части кадра
                float off = Math.Abs(Math.Abs(share - 0.5f) - 0.22f);       // лучше всего — в стороне от игрока
                if (share is < 0.12f or > 0.88f || off >= best)
                    continue;
                (best, slot, x) = (off, i, at);
            }
            return best < float.MaxValue;
        }

        #endregion

        #region Кит

        // Просвет за ним, а вдали и сам кит: рощи стоят перед ними
        private static void DrawGiantsBehind(GraphicsDevice device)
        {
            if (ForestGiants.Glow > 0f && _forestGlow is { IsLoaded: true })
            {
                BeginScenery(_forestGlow.Value);
                Vector2 center = Snapped((Main.screenPosition + ForestGiants.GlowCenter - _origin) / Pixel), half = _forestGlow.Size() / 2f;
                AddSprite(center - half, center + new Vector2(half.X, -half.Y), center + half, center + new Vector2(-half.X, half.Y), _forestGlow.Value.Bounds,
                    Color.White * ForestGiants.Glow);
                FlushScenery(device);
            }
            if (ForestGiants.Current == ForestGiants.Scene.Far)
                DrawGiant(device, _giantFar.Value);
            else if (ForestGiants.Current == ForestGiants.Scene.Gulp)
                DrawGiant(device, _giantMid.Value);
        }

        // Вплотную — между рощами
        private static void DrawGiantsBetween(GraphicsDevice device)
        {
            if (ForestGiants.Current is not (ForestGiants.Scene.Near or ForestGiants.Scene.Above))
                return;
            DrawGiant(device, _giantNear.Value);
        }

        private static void DrawGiant(GraphicsDevice device, Texture2D sheet)
        {
            Color color = Color.White * ForestGiants.Fade;
            float swim = ForestGiants.Swimming;
            BeginScenery(sheet);
            AddGiantPart(FarFin, 0.14f * MathF.Sin(swim * 0.6f + 0.6f), color);
            if (ForestGiants.Current == ForestGiants.Scene.Gulp)
            {
                float jaw = ForestGiants.Jaw;
                if (jaw > 0f)
                    AddGiantPart(Baleen, 0f, color);
                FlushScenery(device);
                DrawMouth(device, jaw);
                BeginScenery(sheet);
                AddGiantJaw(jaw, ForestGiants.Swell, color);
            }
            else if (sheet == _giantNear.Value)
            {
                // Глаз лежит под шкурой: на листе вместо него сквозная щель между складками
                FlushScenery(device);
                BeginScenery(_giantBits.Value);
                AddGiantEye();
                FlushScenery(device);
                BeginScenery(sheet);
            }
            AddGiantBody(color);
            AddGiantPart(NearFin, 0.17f * MathF.Sin(swim * 0.6f), color);
            FlushScenery(device);
        }

        // Точка тела в пикселях цели: поворот вокруг опоры, волна хвоста, разворот
        private static Vector2 OnGiant(Vector2 at, float bendAt)
        {
            ForestGiants.Pass way = ForestGiants.Way;
            Vector2 corner = Snapped(LayerShift(way.Parallax, way.ParallaxY) + ForestGiants.Corner / Pixel);
            float tail = Math.Max(1f - bendAt / ForestGiants.BodyWidth, 0f);
            float bend = TailSwing * MathF.Pow(tail, 1.7f) * MathF.Sin(ForestGiants.Swimming - 2.6f * tail);
            float x = ForestGiants.Direction > 0f ? at.X : ForestGiants.BodyWidth - at.X;
            return corner + new Vector2(x, at.Y - ForestGiants.BodyTop + bend) * way.Size;
        }

        private static Vector2 Snapped(Vector2 at) => new(MathF.Round(at.X), MathF.Round(at.Y));

        private static Rectangle OnSheet(Rectangle rect)
        {
            float size = ForestGiants.Way.Size;
            return new Rectangle((int)(rect.X * size), (int)(rect.Y * size), (int)(rect.Width * size), (int)(rect.Height * size));
        }

        private static void AddGiantBody(Color color)
        {
            float size = ForestGiants.Way.Size;
            int room = (int)(TailRoom * size), width = room + (int)(ForestGiants.BodyWidth * size), rows = (int)(GiantRows * size);
            int fluke = room + (int)(FlukeRoot.X * size), top = (int)((FlukeTop - ForestGiants.BodyTop) * size), bottom = (int)((FlukeBottom - ForestGiants.BodyTop) * size);
            // Лопасть гнётся и поперёк, поэтому полосы там режутся на клетки: край, клетки от top до bottom, край
            const int Cell = GiantStrip * 2;
            int cuts = (bottom - top + Cell - 1) / Cell + 3;
            int Cut(int i) => i == 0 ? 0 : i == cuts - 1 ? rows : Math.Min(top + (i - 1) * Cell, bottom);
            Vector2 At(int x, int y)
            {
                var at = new Vector2((x - room) / size, ForestGiants.BodyTop + y / size);
                at.Y += x < fluke ? FlukeLag(at) : 0f;
                return OnGiant(at, at.X);
            }

            Span<Vector2> left = stackalloc Vector2[cuts], right = stackalloc Vector2[cuts];
            for (int i = 0; i < cuts; i++)
                right[i] = At(0, Cut(i));
            for (int x = 0; x < fluke; x += GiantStrip)
            {
                right.CopyTo(left);
                for (int i = 0; i < cuts; i++)
                {
                    right[i] = At(x + GiantStrip, Cut(i));
                    if (i > 0)
                        AddSprite(left[i - 1], right[i - 1], right[i], left[i], new Rectangle(x, Cut(i - 1), GiantStrip, Cut(i) - Cut(i - 1)), color);
                }
            }
            for (int x = (fluke + GiantStrip - 1) / GiantStrip * GiantStrip; x < width; x += GiantStrip)
            {
                int strip = Math.Min(GiantStrip, width - x);
                AddSprite(At(x, 0), At(x + strip, 0), At(x + strip, rows), At(x, rows), new Rectangle(x, 0, strip, rows), color);
            }
        }

        // Хвост у кита лежит плашмя и бьёт вверх-вниз: вода отгибает оба его края и заднюю кромку против взмаха.
        // Точка тела -> на сколько она отстаёт, базовые единицы
        private static float FlukeLag(Vector2 at)
        {
            float back = FlukeRoot.X - at.X;
            float across = Math.Clamp((at.Y - FlukeRoot.Y) / FlukeRise, -FlukeSpan, FlukeSpan);
            float edge = Math.Min(Math.Abs(across + back * FlukeSkew) / FlukeSpan, 1f), rear = Math.Clamp(back / (FlukeRoot.X + TailRoom), 0f, 1f);
            float tail = 1f - FlukeRoot.X / ForestGiants.BodyWidth;
            float beat = MathF.Cos(ForestGiants.Swimming - 2.6f * tail);
            return -beat * (FlukeFlex * edge * edge * SoAEasing.SmoothStep(Math.Min(rear * 2f, 1f)) + FlukePitch * rear * rear);
        }

        private static Vector2 Turned(Vector2 at, Vector2 pivot, float angle) => OnGiant(pivot + (at - pivot).RotatedBy(angle), pivot.X);

        private static void AddGiantPart(in GiantPart part, float angle, Color color)
        {
            Vector2 size = part.Sheet.Size();
            AddSprite(Turned(part.On, part.Pivot, angle), Turned(part.On + new Vector2(size.X, 0f), part.Pivot, angle), Turned(part.On + size, part.Pivot, angle),
                Turned(part.On + new Vector2(0f, size.Y), part.Pivot, angle), OnSheet(part.Sheet), color);
        }

        // Челюсть полосами: сомкнувшись, горло раздувается
        private static void AddGiantJaw(float angle, float swell, Color color)
        {
            const int Strips = 12;
            Vector2 size = LowerJaw.Sheet.Size();
            float hinge = LowerJaw.Pivot.X - LowerJaw.On.X;
            Vector2 At(float x, float y)
            {
                float along = Math.Clamp((x - hinge) / (size.X - hinge), 0f, 1f), below = Math.Max(LowerJaw.On.Y + y - LowerJaw.Pivot.Y + 60f, 0f);
                return Turned(LowerJaw.On + new Vector2(x, y + below * 0.38f * swell * MathF.Sin(along * MathF.PI)), LowerJaw.Pivot, angle);
            }
            Rectangle sheet = OnSheet(LowerJaw.Sheet);
            for (int i = 0; i < Strips; i++)
            {
                float from = size.X * i / Strips, to = size.X * (i + 1) / Strips;
                int left = sheet.Width * i / Strips, right = sheet.Width * (i + 1) / Strips;
                AddSprite(At(from, 0f), At(to, 0f), At(to, size.Y), At(from, size.Y), new Rectangle(sheet.X + left, sheet.Y, right - left, sheet.Height), color);
            }
        }

        // Темнота в открытой пасти, а в ней рыба
        private static void DrawMouth(GraphicsDevice device, float jaw)
        {
            if (jaw > 0f)
            {
                BeginScenery();
                // У горла черно, к краю пасти темнота тает: своего края у неё нет
                Color dark = MouthDark * ForestGiants.Fade, clear = Color.Transparent;
                Vector2 hinge = OnGiant(LowerJaw.Pivot, LowerJaw.Pivot.X), snout = OnGiant(Snout, Snout.X), tip = Turned(JawTip, LowerJaw.Pivot, jaw);
                Vector2 palate = OnGiant(Palate, Palate.X), under = Vector2.Lerp(hinge, tip, MouthDepth) + LipCover * ForestGiants.Way.Size;
                Vector2 corner = OnGiant(LowerJaw.Pivot + CornerCover, LowerJaw.Pivot.X);       // низ темноты прячется под губу: в углу рта не остаётся щели
                AddPlain(corner, OnGiant(Cheek, Cheek.X), palate, under, dark, dark, dark, dark);
                AddPlain(palate, snout, tip, under, dark, clear, clear, dark);
                FlushScenery(device);
            }
            if (!ForestGiants.TryFish(out Vector2 at, out bool panics))
                return;
            BeginScenery(_giantBits.Value);
            AddFish(LayerShift(ForestGiants.Way.Parallax, ForestGiants.Way.ParallaxY) + at / Pixel, panics);
            FlushScenery(device);
        }

        private static void AddFish(Vector2 center, bool panics)
        {
            const int Strip = 8;
            float direction = ForestGiants.Direction, beat = ForestGiants.Tick * (panics ? 0.42f : 0.13f);
            Vector2 corner = Snapped(center - new Vector2(direction * FishRect.Width, FishRect.Height) / 2f);
            Vector2 At(int x, int y)
            {
                float tail = 1f - x / (float)FishRect.Width;
                return corner + new Vector2(direction * x, y + 7f * tail * tail * MathF.Sin(beat - tail * 2.4f));
            }
            for (int x = 0; x < FishRect.Width; x += Strip)
                AddSprite(At(x, 0), At(x + Strip, 0), At(x + Strip, FishRect.Height), At(x, FishRect.Height), new Rectangle(FishRect.X + x, FishRect.Y, Strip, FishRect.Height),
                    Color.White * ForestGiants.Fade);
        }

        // Глаз косит на игрока и моргает
        private static void AddGiantEye()
        {
            Color color = Color.White * ForestGiants.Fade;
            Vector2 center = Snapped(OnGiant(GiantEye, GiantEye.X)), half = EyeRect.Size() / 2f;
            Vector2 look = (Main.LocalPlayer.Center - _origin) / Pixel - center;
            Vector2 pupil = Snapped(center + look.SafeNormalize(Vector2.Zero) * new Vector2(1f, 0.6f) * Math.Min(look.Length() * 0.03f, PupilReach));
            AddRect(center - half, EyeRect, color);
            AddRect(pupil - PupilRect.Size() / 2f, PupilRect, color);

            float blink = ForestGiants.Tick % 260 / 26f;        // первая десятая доля — взмах века
            float closed = blink < 1f ? MathHelper.Lerp(LidRest, 1f, MathF.Sin(blink * MathF.PI)) : LidRest;
            int rows = (int)(LidRect.Height * closed);
            AddRect(center - half, new Rectangle(LidRect.X, LidRect.Y, LidRect.Width, rows), color);
        }

        private static void AddRect(Vector2 corner, Rectangle rect, Color color)
            => AddSprite(corner, corner + new Vector2(rect.Width, 0f), corner + rect.Size(), corner + new Vector2(0f, rect.Height), rect, color);

        #endregion

        #region Ноги

        // Вместо ствола Trunk (его прячет AddNearTrunks) и рядом с ним. Рисуются тем же листом и так же освещены
        private static void DrawLegs(GraphicsDevice device, Vector3 tone)
        {
            if (ForestGiants.Current != ForestGiants.Scene.Step)
                return;
            Vector2 shift = LayerShift(NearParallax, NearParallaxY);
            ReadOnlySpan<ForestGiants.Leg> legs = ForestGiants.Legs;
            BeginScenery();
            for (int i = legs.Length - 1; i >= 0; i--)
            {
                if (legs[i].Shown)
                    AddLeg(ForestGiants.Trunk + i * 1000, legs[i], shift, tone);
            }
            for (int i = 0; i < legs.Length; i++)
                AddSilt(shift + ForestGiants.ThudPoint(i) / Pixel, ForestGiants.SinceThud(i), i);
            AddClods(shift);
            FlushScenery(device);

            BeginScenery(_giantBits.Value);
            foreach (ForestGiants.Leg leg in legs)
            {
                if (!leg.Shown)
                    continue;
                MeasureLeg(leg);
                AddKnee(leg, shift, tone);
                // Стопа поворачивается на щиколотке: стоит ровно, а на весу идёт за голенью
                Vector2 ankle = LegPoint(AnkleJoint), shin = (ankle - LegPoint(AnkleJoint + 60f)).SafeNormalize(Vector2.UnitY);
                Vector2 down = Vector2.Lerp(Vector2.UnitY, shin, Math.Clamp(0.5f + (1f - shin.Y) * 1.5f, 0f, 0.95f)).SafeNormalize(Vector2.UnitY);
                Vector2 foot = shift + (ankle + down * AnkleJoint) / Pixel, up = foot - down * FootRect.Height, across = new Vector2(down.Y, -down.X) * (FootRect.Width / 2f);
                AddSprite(up - across, up + across, foot + across, foot - across, FootRect, Lit(foot, LegColor(leg, tone)));
            }
            FlushScenery(device);
        }

        private static Color LegColor(in ForestGiants.Leg leg, Vector3 tone) => new Color(tone * MathHelper.Lerp(NearShade, LegShade, leg.Awake)) * ForestGiants.Fade;

        // Дуга стопа — колено — бедро. Поднятая нога сложена, и дуга много длиннее прямой от стопы до бедра, поэтому
        // высота на ноге меряется по самой дуге: иначе ствол растягивался и кончался далеко от стопы
        private static void MeasureLeg(in ForestGiants.Leg leg)
        {
            Vector2 knee = (leg.Foot + leg.Hip) / 2f + new Vector2(leg.Bow * 2f, 0f);
            for (int i = 0; i <= LegSteps; i++)
            {
                float u = i / (float)LegSteps;
                _legCurve[i] = Vector2.Lerp(Vector2.Lerp(leg.Foot, knee, u), Vector2.Lerp(knee, leg.Hip, u), u);
                _legRun[i] = i == 0 ? 0f : _legRun[i - 1] + Vector2.Distance(_legCurve[i - 1], _legCurve[i]);
            }
        }

        // Точка измеренной ноги в height px от стопы вверх. Выше бедра — прямо
        private static Vector2 LegPoint(float height)
        {
            int i = 1;
            while (i < LegSteps && _legRun[i] < height)
                i++;
            return Vector2.Lerp(_legCurve[i - 1], _legCurve[i], (height - _legRun[i - 1]) / Math.Max(_legRun[i] - _legRun[i - 1], 0.01f));
        }

        private static void AddLeg(int slot, in ForestGiants.Leg leg, Vector2 shift, Vector3 tone)
        {
            const int Points = 44;
            Rectangle strip = TrunkStripOf(ForestGiants.Trunk, NearSeed);
            Color color = LegColor(leg, tone);
            MeasureLeg(leg);
            float rest = ForestGiants.FootRest, trunkX = TrunkX(slot), top = rest - Main.screenHeight * 2.2f, step = (rest - AnkleHeight * leg.Awake - top) / (Points - 1);
            Vector2 At(in ForestGiants.Leg of, float y)
            {
                Vector2 walking = LegPoint(rest - y);
                return shift + (of.Awake >= 1f ? walking : Vector2.Lerp(TrunkPoint(slot, NearSeed, trunkX, y), walking, of.Awake)) / Pixel;
            }

            // Пучки листьев — те же, что были у ствола
            for (int i = (int)MathF.Ceiling(top / TrunkStep); i < rest / TrunkStep - 1f; i++)
            {
                int side = (i & 1) == 0 ? 1 : -1;
                Vector2 at = At(leg, (i + KelpLayout.Hash01(slot * 31 + i, NearSeed + 5)) * TrunkStep);
                if (KelpLayout.Hash01(slot * 17 + i, NearSeed + 7) < TrunkFronds)
                    AddFrond(at + new Vector2(side * strip.Width * 0.36f, 0f), side, slot * 7 + i, Lit(at, color));
            }
            for (int i = 0; i < Points; i++)
            {
                _path[i] = At(leg, top + i * step);
                _pathColors[i] = Lit(_path[i], color);
            }
            AddPath(Points, strip, strip.Width, strip.Width, KelpLayout.Hash01(slot, NearSeed + 6) * strip.Height + top / Pixel);
        }

        // Колено — узел перехлёстнутых жгутов коры. Пока нога притворяется стволом, его нет
        private static void AddKnee(in ForestGiants.Leg leg, Vector2 shift, Vector3 tone)
        {
            float middle = _legRun[LegSteps] / 2f;
            Vector2 center = shift + LegPoint(middle) / Pixel, down = (LegPoint(middle - 40f) - LegPoint(middle + 40f)).SafeNormalize(Vector2.UnitY);
            Vector2 across = new Vector2(down.Y, -down.X) * (KneeRect.Width / 2f), half = down * (KneeRect.Height / 2f);
            AddSprite(center - half - across, center - half + across, center + half + across, center + half - across, KneeRect, Lit(center, LegColor(leg, tone)) * (leg.Awake * leg.Awake));
        }

        // Комья ила падают со стопы, пока её несёт вода. Тёмные: светлые сливались с водой за ними
        private static void AddClods(Vector2 shift)
        {
            for (int i = 0; i < Clods; i++)
            {
                float age = ForestGiants.SinceLift - i * ClodEvery;
                if (age is < 0f or >= ClodTicks)
                    continue;
                float t = age / ClodTicks, size = MathF.Round(MathHelper.Lerp(2f, 13f, MathF.Pow(KelpLayout.Hash01(i, 71), 2.4f)) * (1f - 0.4f * t));
                Vector2 from = shift + ForestGiants.LiftedFoot(i * ClodEvery) / Pixel + new Vector2((KelpLayout.Hash01(i, 72) - 0.5f) * FootRect.Width * 0.9f, -8f);
                Vector2 corner = Snapped(from + new Vector2(6f * MathF.Sin(age * 0.09f + i), age * (0.45f + 1.1f * t)));
                AddClod(corner, size, i, Lit(corner, new Color(SiltTint * MathHelper.Lerp(0.05f, 0.14f, KelpLayout.Hash01(i, 73)))) * ((1f - t * t) * ForestGiants.Fade));
            }
        }

        // Ил из-под стопы: клубы в стороны, оседают
        private static void AddSilt(Vector2 at, float age, int seed)
        {
            if (age is < 0f or >= SiltTicks)
                return;
            float t = age / SiltTicks, spread = 1f - MathF.Pow(1f - t, 3f);
            for (int i = 0; i < SiltPuffs; i++)
            {
                float side = KelpLayout.Hash01(i, seed + 61) * 2f - 1f, height = KelpLayout.Hash01(i, seed + 62), size = MathF.Round(MathHelper.Lerp(2f, 16f, MathF.Pow(KelpLayout.Hash01(i, seed + 63), 2f)) * (0.6f + 0.4f * spread));
                Vector2 corner = Snapped(at + new Vector2(side * (30f + 130f * spread), -height * height * 120f * spread * (1.5f - Math.Abs(side)) + 14f * t));
                Color color = Lit(corner, new Color(SiltTint * MathHelper.Lerp(0.28f, 0.62f, KelpLayout.Hash01(i, seed + 64)))) * ((1f - t) * 0.6f * ForestGiants.Fade);
                AddPuff(corner, size, color);
            }
        }

        // Комок: приплюснутый, с одним бугром сверху и одним снизу, у каждого свои
        private static void AddClod(Vector2 corner, float size, int seed, Color color)
        {
            float height = Math.Max(MathF.Round(size * MathHelper.Lerp(0.5f, 0.9f, KelpLayout.Hash01(seed, 74))), 2f), bump = MathF.Floor(size * 0.55f), rise = MathF.Ceiling(size * 0.18f);
            AddBlock(corner, new Vector2(size, height), color);
            if (bump < 2f)
                return;
            AddBlock(corner + new Vector2(MathF.Round((size - bump) * KelpLayout.Hash01(seed, 75)), -rise), new Vector2(bump, rise), color);
            AddBlock(corner + new Vector2(MathF.Round((size - bump) * KelpLayout.Hash01(seed, 76)), height), new Vector2(bump, rise), color);
        }

        // Клуб со срезанными углами: три прямоугольника без нахлёста
        private static void AddPuff(Vector2 corner, float size, Color color)
        {
            float cut = MathF.Round(size * 0.28f);
            AddBlock(corner + new Vector2(cut, 0f), new Vector2(size - cut * 2f, size), color);
            if (cut <= 0f)
                return;
            AddBlock(corner + new Vector2(0f, cut), new Vector2(cut, size - cut * 2f), color);
            AddBlock(corner + new Vector2(size - cut, cut), new Vector2(cut, size - cut * 2f), color);
        }

        private static void AddBlock(Vector2 corner, Vector2 size, Color color)
            => AddPlain(corner, corner + new Vector2(size.X, 0f), corner + size, corner + new Vector2(0f, size.Y), color, color, color, color);

        #endregion
    }
}
