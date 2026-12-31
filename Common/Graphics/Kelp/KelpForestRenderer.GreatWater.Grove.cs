using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using SoADev.Common.Graphics.Atmosphere;

namespace SoADev.Common.Graphics.Kelp
{
    // Роща Большой воды, ряд за рядом: витые великаны с листьями и полками грибов, стебли с горящими поплавками,
    // лианы между стволами, грибные башни и всё, что растёт на дне
    public sealed partial class KelpForestRenderer
    {
        // Расстояния по дну — в точках на плоскости мира
        private const float GladeHalf = 520f, GladeWidens = 42f;         // просека между великанами: к горизонту она шире, и даль видно
        private const float GiantSpacing = 640f, GiantDensity = 0.80f, GiantMin = 1500f, GiantMax = 3200f;
        private const float GiantLeafStep = 112f, GiantLeaves = 0.84f, GiantLeafReach = 430f, GiantBulbs = 0.14f;
        private const float GiantTaper = 0.4f, GiantCrown = 0.86f;       // доли роста: где ствол сужается и где макушка
        private const int GiantPiece = 32, GiantShelves = 4;
        private const float VineDensity = 0.55f;
        private const int VinePiece = 20;

        private const float BuoySpacing = 460f, BuoyDensity = 0.46f, BuoyClear = 340f, BuoyMin = 520f, BuoyMax = 1450f;
        private const float BuoyRise = 52f;                // от шляпки-воротника, под которую уходит стебель, до середины поплавка
        private const int BuoyRibbons = 9;

        private const float TowerSpacing = 900f, TowerDensity = 0.52f, TowerClear = 430f, TowerTo = 0.45f;                // у самой камеры башен нет: закрыли бы вид
        private const float MoundSpacing = 320f, MoundDensity = 0.6f, MoundClear = 330f;
        private const float CoverSpacing = 84f, CoverClear = 215f, CoverTall = 330f, CoverShowy = 0.5f;                   // яркие породы — не ближе этой глубины

        private const float RowScatter = 0.17f;            // стоят не по линейке: место по глубине — на столько в обе стороны
        private const float RowFarthest = 1f - 1.2f * RowScatter;         // самый дальний куст ряда, доля его глубины
        private const float RoadOverhang = 0.15f;          // какая доля куста может нависать над дорогой
        private const float RoadEye = 280f, RoadBehind = 0.62f, RoadDrift = 120f;             // обычная высота камеры над дном; до какой доли глубины смотрим за куст; запас на ход камеры
        private const int RoadLooks = 6;
        private const int GreatSeed = 5000;

        private static readonly Vector3 EmberLight = new(0.62f, 0.38f, 0.16f), BulbLight = new(0.12f, 0.42f, 0.42f);

        // Великан на своём месте. Высоты — в пикселях цели от подножия
        private readonly struct Giant
        {
            public readonly Vector2 Foot, Shift;           // Shift — _rowShift, когда его строили
            public readonly float P, Tall, Phase, Lean;
            public readonly int Slot;

            public Giant(int slot, int seed, float p, Vector2 foot)
            {
                (Slot, P, Foot, Shift) = (slot, p, foot, _rowShift);
                Tall = MathF.Floor(MathHelper.Lerp(GiantMin, GiantMax, KelpLayout.Hash01(slot, seed + 8)) * p);
                Phase = KelpLayout.Hash01(slot, seed + 9) * MathF.Tau;
                Lean = (KelpLayout.Hash01(slot, seed + 10) - 0.5f) * 0.09f + WakeLean * ForestGiants.WakeAt(_origin.X + (_rowAt.X + _rowShift.X + foot.X) * Pixel);
            }

            public float Axis(float up)
            {
                float world = up / P;
                return Foot.X + Lean * up + 38f * P * MathF.Sin(world * 0.0021f + Phase + _time * 0.2f) * Math.Min(world / 500f, 1f);
            }

            public float Taper(float up) => Math.Clamp((Tall - up) / (Tall * GiantTaper), 0.12f, 1f);
        }

        // Что стоит в ряду: глубина от ряда и его куски сетки
        private static readonly List<(float Depth, int From, int To)> _rowPieces = new();
        private static VertexPositionColorTexture[] _rowSorted = new VertexPositionColorTexture[1 << 12];

        #region Ряд

        // Ряд перерисовывается на свой холст по очереди с другими; между этим холст только едет за камерой
        private static void RefreshGreatRow(GraphicsDevice device, int plane)
        {
            Vector2 foot = GreatFoot(GreatDepths[plane]);
            _rowAt = Snapped(foot);
            _greatRows ??= new GreatRow[GreatDepths.Length];
            GreatRow row = _greatRows[plane] ??= new GreatRow();
            Vector2 moved = foot - row.BuiltAt;
            uint age = _frame - row.BuiltFrame;
            int width = TargetWidth + (int)GreatMargin * 2, height = TargetHeight + (int)GreatMargin * 2;
            bool ready = row.Canvas is { IsDisposed: false, IsContentLost: false } && row.Canvas.Width == width && row.Canvas.Height == height;
            // Если лес давно не рисовали или камера прыгнула — сразу
            if (!ready || age > GreatInterval || age > 0 && (_frame + plane) % GreatInterval == 0 || Math.Max(Math.Abs(moved.X), Math.Abs(moved.Y)) > GreatMargin - 8f)
            {
                BeginScenery(_great.Value);
                VertexPositionColorTexture[] shared = _sceneryVerts;
                _sceneryVerts = row.Vertices;
                AddGreatPlane(plane);
                (row.Vertices, row.Quads, row.BuiltAt, row.BuiltFrame) = (_sceneryVerts, _sceneryQuads, _rowAt, _frame);
                _sceneryVerts = shared;
                _uvScale = _strandUvScale;
            }
            // Сетка та же, а камера сдвинулась: ближние кусты ряда обгоняют дальние, холст нужен новый
            else if (row.DrawnFrom == new Vector2(_greatX, _eye))
                return;

            EnsureTarget(device, ref row.Canvas, width, height);
            device.SetRenderTarget(row.Canvas);
            device.Clear(Color.Transparent);
            (_canvasFrom, _canvasSize) = (new Vector2(-GreatMargin), new Vector2(width, height));
            ApplyEffect(device, _great.Value, BlendState.AlphaBlend, row.BuiltAt);
            // В Z вершины — глубина куста от ряда. Место на дне он получает здесь, каждый кадр: едет вместе с дном под собой,
            // а не с рядом, иначе сползал бы на дорогу. И не прыгает при перестройке
            Matrix world = _effect.World;
            (world.M31, world.M32, world.M33) = (-_greatX, _eye, 0f);
            _effect.World = world;
            _effect.CurrentTechnique.Passes[0].Apply();
            DrawVertices(device, row.Vertices, row.Quads);
            row.DrawnFrom = new Vector2(_greatX, _eye);
            (_canvasFrom, _canvasSize) = (Vector2.Zero, Vector2.Zero);
        }

        private static void AddGreatPlane(int plane)
        {
            float p = GreatDepths[plane], widens = GladeWidens / p;
            int seed = GreatSeed + 100 + plane * 32;

            (int First, int Last) Slots(float spacing, float margin) => ((int)MathF.Floor((_greatX + ((-GreatMargin - _greatMiddle) / p - margin) / RowFarthest) / spacing),
                (int)MathF.Ceiling((_greatX + ((TargetWidth + GreatMargin - _greatMiddle) / p + margin) / RowFarthest) / spacing));

            // Сетка куста строится на линии ряда, его глубина пишется в Z вершин: от прошлого куста до этого — прошлая
            float depth = 0f;
            int held = 0;
            _rowPieces.Clear();
            void Keep(float at)
            {
                if (_sceneryQuads > held)
                    _rowPieces.Add((at, held, _sceneryQuads));
                held = _sceneryQuads;
            }
            void Hold(float next)
            {
                for (int v = held * 4; v < _sceneryQuads * 4; v++)
                    _sceneryVerts[v].Position.Z = depth;
                Keep(depth);
                depth = next;
                _rowShift = new Vector2(-_greatX, _eye) * next;
            }

            // Место куска в ряду: точка дна x на глубине own, off — от середины просеки. Нет места — просека, пусто или за кадром
            bool Stands(int slot, int salt, int depthSalt, float spacing, float spread, float density, float clear, float reach, out Vector2 at, out float x, out float own, out float off, float share = 1f)
            {
                float next = (KelpLayout.Hash01(slot, seed + depthSalt) - 0.6f) * RowScatter * 2f * share * p;
                own = p + next;
                x = (slot + spread * KelpLayout.Hash01(slot, seed + salt)) * spacing;
                off = x - GladeAt(own);
                at = new Vector2(MathF.Round(x * own), 0f);
                float shown = _greatMiddle + (x - _greatX) * own, room = GreatMargin + reach * p;
                if (Math.Abs(off) < clear || KelpLayout.Hash01(slot, seed + salt + 1) > density || shown < -room || shown > TargetWidth + room)
                    return false;
                Hold(next);
                return true;
            }

            // Не заходит ли кусок на дорогу. Она петляет, поэтому смотрим и туда, где за куском видно дно:
            // иначе макушка закроет дальний изгиб, и куст будто стоит посреди дороги
            bool OffRoad(int piece, float x, float own, bool mirrored)
            {
                float width = GreatRect(plane, piece).Width, pivot = GreatSheet[plane][piece * 6 + 4];
                float inner = (mirrored ? pivot : width - pivot) * (1f - RoadOverhang) / p, outer = (mirrored ? width - pivot : pivot) * (1f - RoadOverhang) / p;
                float behind = Math.Max(1f - GreatSheet[plane][piece * 6 + 5] / (p * RoadEye), RoadBehind);
                bool leftOf = x < GladeAt(own);
                for (int look = 0; look < RoadLooks; look++)
                {
                    float share = MathHelper.Lerp(1f, behind, look / (RoadLooks - 1f)), drift = RoadDrift * (1f / share - 1f);
                    (float left, float right) = SandAt(own * share);
                    if (leftOf ? x + inner + drift > left : x - outer - drift < right)
                        return false;
                }
                return true;
            }

            if (p < TowerTo)
            {
                (int from, int to) = Slots(TowerSpacing, 300f);
                for (int slot = from; slot <= to; slot++)
                {
                    int piece = GreatTower + (KelpLayout.Hash01(slot, seed + 203) < 0.5f ? 0 : 1);
                    if (Stands(slot, 200, 202, TowerSpacing, 0.8f, TowerDensity, TowerClear + widens * 0.6f, 300f, out Vector2 at, out float x, out float own, out float off) && OffRoad(piece, x, own, off < 0f))
                        AddGreatPiece(plane, piece, at, 0f, off < 0f, GreatLit(at, p, 1f), 26f * p * MathF.Sin(_time * 0.25f + slot));
                }
            }

            (int first, int last) = Slots(MoundSpacing, MoundSpacing);
            for (int slot = first; slot <= last; slot++)
            {
                int piece = GreatMound + (KelpLayout.Hash01(slot, seed + 2) < 0.5f ? 0 : 1);
                if (Stands(slot, 0, 20, MoundSpacing, 0.8f, MoundDensity, MoundClear + widens * 0.6f, MoundSpacing, out Vector2 at, out float x, out float own, out float off) && OffRoad(piece, x, own, off < 0f))
                    AddGreatPiece(plane, piece, at + new Vector2(0f, 2f), 0f, off < 0f, GreatLit(at, p, 1f));
            }

            // Соседа за кадром ищем с запасом: от него может тянуться лиана
            const float VineReach = GiantSpacing * 2.7f;
            (first, last) = Slots(GiantSpacing, VineReach);
            Giant? before = null;
            float beforeDepth = 0f;
            for (int slot = first; slot <= last; slot++)
            {
                if (!Stands(slot, 6, 22, GiantSpacing, 0.7f, GiantDensity, GladeHalf + widens, VineReach, out Vector2 at, out float x, out float own, out float off, 0.6f))
                    continue;
                var giant = new Giant(slot, seed, p, at);
                if (before is { } left && slot - left.Slot <= 2 && KelpLayout.Hash01(slot, seed + 23) < VineDensity)
                {
                    // Лиана построена там, где её видно. Концы держатся каждый за свой ствол, поэтому и глубина у них своя
                    Vector2 shift = _rowShift;
                    _rowShift = Vector2.Zero;
                    AddGreatVine(plane, left, giant, seed);
                    _rowShift = shift;
                    float leftX = left.Foot.X + left.Shift.X, rightX = giant.Foot.X + giant.Shift.X;
                    for (int v = held * 4; v < _sceneryQuads * 4; v++)
                    {
                        Vector3 spot = _sceneryVerts[v].Position;
                        float t = MathHelper.Lerp(beforeDepth, depth, Math.Clamp((spot.X - leftX) / Math.Max(rightX - leftX, 1f), 0f, 1f));
                        _sceneryVerts[v].Position = new Vector3(spot.X + _greatX * t, spot.Y - _eye * t, t);
                    }
                    // Ложится под тот из двух стволов, что ближе
                    Keep(Math.Min(beforeDepth, depth));
                }
                if (Math.Abs(_greatMiddle + (x - _greatX) * own - TargetWidth / 2f) < TargetWidth / 2f + GreatMargin + GiantLeafReach * p)
                    AddGreatGiant(plane, giant, seed, off < 0f);
                before = giant;
                beforeDepth = depth;
            }

            (first, last) = Slots(BuoySpacing, GiantLeafReach);
            for (int slot = first; slot <= last; slot++)
                if (Stands(slot, 24, 26, BuoySpacing, 0.9f, BuoyDensity, BuoyClear + widens * 0.75f, GiantLeafReach, out Vector2 at, out float x, out float own, out float off) && OffRoad(GreatStalk, x, own, off < 0f))
                    AddGreatBuoy(plane, slot, seed, at);

            (first, last) = Slots(CoverSpacing, 230f);
            for (int slot = first; slot <= last; slot++)
            {
                if (!Stands(slot, 210, 212, CoverSpacing, 0.9f, 0.86f, CoverClear + widens * 0.5f, 230f, out Vector2 at, out float x, out float own, out float off))
                    continue;
                int piece = CoverPiece(p, slot, seed, Math.Abs(off) > CoverTall + widens * 0.6f);
                if (OffRoad(piece, x, own, off < 0f))
                    AddGreatCover(plane, piece, slot, at, off < 0f);
            }
            Hold(0f);
            SortRow();
        }

        // Дальние кусты ряда рисуются первыми: собраны они по породам и слева направо, и валун дальней гряды лёг бы поверх ближней
        private static void SortRow()
        {
            _rowPieces.Sort(static (a, b) => a.Depth != b.Depth ? a.Depth.CompareTo(b.Depth) : a.From.CompareTo(b.From));
            if (_rowSorted.Length < _sceneryVerts.Length)
                _rowSorted = new VertexPositionColorTexture[_sceneryVerts.Length];
            int quads = 0;
            foreach ((_, int from, int to) in _rowPieces)
            {
                Array.Copy(_sceneryVerts, from * 4, _rowSorted, quads * 4, (to - from) * 4);
                quads += to - from;
            }
            (_sceneryVerts, _rowSorted) = (_rowSorted, _sceneryVerts);
        }

        // Поросль дна. Растёт куртинами: соседние места чаще одной породы
        private static int CoverPiece(float p, int slot, int seed, bool tall)
        {
            float patch = KelpLayout.Hash01((int)MathF.Floor(slot / 5f), seed + 213), own = KelpLayout.Hash01(slot, seed + 214), pick = KelpLayout.Hash01(slot, seed + 215);
            float kind = own < 0.62f ? patch : pick;
            int variant = KelpLayout.Hash01(slot, seed + 216) < 0.6f ? 0 : 1;
            if (!tall || kind < 0.36f)
                return GreatGrass + variant;
            if (kind < 0.52f)
                return GreatSprig + (int)(pick * 2.99f);
            if (kind < 0.68f)
                return GreatRosette + variant;
            if (p > CoverShowy)
                return GreatGrass + variant;
            if (kind < 0.80f)
                return GreatFan + variant;
            return (kind < 0.88f ? GreatTubes : GreatTable) + variant;
        }

        private static void AddGreatCover(int plane, int piece, int slot, Vector2 at, bool mirrored)
        {
            float p = GreatDepths[plane];
            // Ламинария гнётся сильно, травы и кораллы — чуть-чуть, губки и грибы стоят
            float sway = piece < GreatRosette ? 70f : piece < GreatTubes || piece is GreatGrass or GreatGrass + 1 ? 16f : 0f;
            AddGreatPiece(plane, piece, at, 0f, mirrored, GreatLit(at, p, 1f), sway * p * MathF.Sin(_time * 0.5f + slot * 1.7f));
        }

        // Свет мира на ближних рядах, поверх собственного. at — от середины ряда
        private static Color GreatLit(Vector2 at, float p, float shade)
        {
            var color = new Vector3(shade);
            if (p < GreatLightFrom)
                return new Color(color);
            Vector2 world = _origin + (_rowAt + _rowShift + at) * Pixel;
            Vector3 light = Lighting.GetColor((int)(world.X / 16f), (int)(world.Y / 16f)).ToVector3() - new Vector3(BackdropLightFloor);
            return new Color(Vector3.Min(color + Vector3.Max(light, Vector3.Zero) * (p * shade), Vector3.One));
        }

        private static Rectangle GreatRect(int plane, int piece)
        {
            short[] sheet = GreatSheet[plane];
            return new Rectangle(sheet[piece * 6], sheet[piece * 6 + 1], sheet[piece * 6 + 2], sheet[piece * 6 + 3]);
        }

        // Кусок листа точкой крепления в at. bend — на сколько уводит его верх
        private static void AddGreatPiece(int plane, int piece, Vector2 at, float angle, bool mirrored, Color color, float bend = 0f)
        {
            Rectangle rect = GreatRect(plane, piece);
            float left = -GreatSheet[plane][piece * 6 + 4], top = -GreatSheet[plane][piece * 6 + 5];
            (float sin, float cos) = angle == 0f ? (0f, 1f) : MathF.SinCos(angle);
            Vector2 Corner(float x, float y, float lean)
            {
                float across = x * cos - y * sin;
                return at + new Vector2((mirrored ? -across : across) + lean, x * sin + y * cos);
            }
            AddSprite(Corner(left, top, bend), Corner(left + rect.Width, top, bend), Corner(left + rect.Width, top + rect.Height, 0f), Corner(left, top + rect.Height, 0f), rect, color);
        }

        #endregion

        #region Великан

        // Ствол от дна до макушки, листья по обе стороны, на коре полки грибов, у части листьев — светящиеся пузыри
        private static void AddGreatGiant(int plane, in Giant giant, int seed, bool mirrored)
        {
            float p = giant.P, step = GiantLeafStep * p, reach = GiantLeafReach * p, ground = _rowAt.Y + _rowShift.Y;
            // Только то, что в кадре
            float low = Math.Max(ground - TargetHeight - GreatMargin, 0f), high = Math.Min(ground + GreatMargin, giant.Tall);
            int first = Math.Max((int)((low - reach) / step) - 1, 3), last = (int)((Math.Min(high + reach, giant.Tall) + step) / step) + 1;
            Rectangle strip = GreatRect(plane, GreatTrunk + (KelpLayout.Hash01(giant.Slot, seed + 11) < 0.5f ? 0 : 1));

            AddGiantLeaves(plane, giant, seed, strip.Width, first, last, behind: true);
            // Полки за стволом: их ровный срез закрыт корой
            if (p < CoverShowy)
            {
                for (int i = 0; i < GiantShelves; i++)
                {
                    float up = giant.Tall * (0.05f + 0.62f * KelpLayout.Hash01(giant.Slot * 7 + i, seed + 220));
                    if (up < low - reach || up > high + reach)
                        continue;
                    int side = KelpLayout.Hash01(giant.Slot * 7 + i, seed + 221) < 0.5f ? -1 : 1;
                    var at = new Vector2(giant.Axis(up) + side * strip.Width * 0.3f * giant.Taper(up), giant.Foot.Y - up);
                    AddGreatPiece(plane, GreatShelf + (KelpLayout.Hash01(giant.Slot, seed + 222) < 0.5f ? 0 : 1), at, 0f, side < 0, GreatLit(at, p, 1f));
                }
            }
            AddGreatTrunk(strip, giant, low, high, KelpLayout.Hash01(giant.Slot, seed + 16), mirrored);
            if (low <= strip.Width * 3f)
                AddGreatPiece(plane, GreatRoot + (giant.Slot & 1), giant.Foot, 0f, mirrored, GreatLit(giant.Foot, p, 1f));

            AddGiantLeaves(plane, giant, seed, strip.Width, first, last, behind: false);

            float glow = 1f - ForestGiants.ShadeAt(_origin.X + (_rowAt.X + _rowShift.X + giant.Foot.X) * Pixel);
            for (int i = first; i <= last; i++)
            {
                float up = (i + 0.6f * KelpLayout.Hash01(giant.Slot * 97 + i, seed + 12)) * step;
                if (KelpLayout.Hash01(giant.Slot * 97 + i, seed + 17) > GiantBulbs || up > giant.Tall * GiantCrown)
                    continue;
                int side = ((i + giant.Slot) & 1) == 0 ? -1 : 1;
                float pulse = glow * (0.85f + 0.15f * MathF.Sin(_time * 0.8f + giant.Slot + i * 2.1f));
                var at = new Vector2(MathF.Round(giant.Axis(up) + side * strip.Width * 0.42f * giant.Taper(up)), MathF.Round(giant.Foot.Y - up));
                AddHalo(at, 46f * p + 3f, GreatLight(BulbLight, 0.7f * pulse));
                AddGreatPiece(plane, GreatBulb, at, 0f, false, new Color(new Vector3((0.45f + 0.2f * p) * pulse)));
            }
        }

        private static void AddGiantLeaves(int plane, in Giant giant, int seed, float thick, int first, int last, bool behind)
        {
            float step = GiantLeafStep * giant.P;
            for (int i = first; i <= last; i++)
            {
                if ((i % 3 == 0) != behind)
                    continue;
                int leaf = giant.Slot * 97 + i;
                float up = Math.Min((i + 0.6f * KelpLayout.Hash01(leaf, seed + 12)) * step, giant.Tall - 2f * giant.P);
                bool crown = up > giant.Tall * GiantCrown;
                if (!crown && KelpLayout.Hash01(leaf, seed + 13) > GiantLeaves)
                    continue;
                int side = ((i + giant.Slot) & 1) == 0 ? -1 : 1, kind = crown ? 2 : (int)(KelpLayout.Hash01(leaf, seed + 14) * 5.99f);
                float angle = (KelpLayout.Hash01(leaf, seed + 15) - 0.5f) * 0.45f + 0.05f * MathF.Sin(_time * 0.45f + giant.Phase + i * 0.7f);
                var at = new Vector2(giant.Axis(up) + side * thick * 0.36f * giant.Taper(up), giant.Foot.Y - up);
                AddGreatPiece(plane, GreatBlade + kind, at, angle, side < 0, GreatLit(at, giant.P, behind ? 0.62f : 1f));
            }
        }

        // Полоса коры повторяется вдоль ствола; строки рисунка ложатся ровно на строки цели
        private static void AddGreatTrunk(Rectangle strip, in Giant giant, float low, float high, float phase, bool mirrored)
        {
            float offset = MathF.Floor(phase * strip.Height), at = MathF.Floor(low), floor = giant.Foot.Y;
            (float texLeft, float texRight) = mirrored ? (strip.Right, strip.Left) : (strip.Left, strip.Right);
            while (at < high)
            {
                float along = Wrapped(at + offset, strip.Height), next = Math.Min(at + Math.Min(GiantPiece, strip.Height - along), high);
                float below = giant.Axis(at), above = giant.Axis(next), halfBelow = strip.Width * giant.Taper(at) / 2f, halfAbove = strip.Width * giant.Taper(next) / 2f;
                float texBottom = strip.Bottom - along, texTop = texBottom - (next - at);
                Color colorBelow = GreatLit(new Vector2(below, floor - at), giant.P, 1f), colorAbove = GreatLit(new Vector2(above, floor - next), giant.P, 1f);
                AddQuad(ref _sceneryVerts, ref _sceneryQuads, new Vector2(above - halfAbove, floor - next), new Vector2(above + halfAbove, floor - next), new Vector2(below + halfBelow, floor - at),
                    new Vector2(below - halfBelow, floor - at), new Vector2(texLeft, texTop), new Vector2(texRight, texTop), new Vector2(texRight, texBottom), new Vector2(texLeft, texBottom),
                    colorAbove, colorAbove, colorBelow, colorBelow);
                at = next;
            }
        }

        // Лиана провисает от ствола к стволу, листья свисают прямо вниз
        private static void AddGreatVine(int plane, in Giant left, in Giant right, int seed)
        {
            float p = left.P, most = Math.Min(left.Tall, right.Tall) * 0.8f;
            Rectangle strip = GreatRect(plane, GreatVine);
            for (int i = 0; i < 2; i++)
            {
                float from = most * (0.25f + 0.7f * KelpLayout.Hash01(right.Slot * 3 + i, seed + 230)), to = most * (0.25f + 0.7f * KelpLayout.Hash01(right.Slot * 3 + i, seed + 231));
                // Левый ствол уже нарисован: лиана выходит из-за его края
                var start = left.Shift + new Vector2(left.Axis(from) + GreatRect(plane, GreatTrunk).Width * 0.4f * left.Taper(from), left.Foot.Y - from);
                var end = right.Shift + new Vector2(right.Axis(to), right.Foot.Y - to);
                float sag = (0.16f + 0.16f * KelpLayout.Hash01(right.Slot * 3 + i, seed + 232)) * (end.X - start.X) * (1f + 0.05f * MathF.Sin(_time * 0.4f + right.Slot + i));
                int pieces = Math.Max((int)MathF.Ceiling((end - start).Length() * 1.08f / VinePiece), 2);

                Vector2 At(int n)
                {
                    float t = n / (float)pieces;
                    Vector2 at = Vector2.Lerp(start, end, t) + new Vector2(0f, 4f * t * (1f - t) * sag);
                    return new Vector2(MathF.Round(at.X), MathF.Round(at.Y) - 1f);
                }
                Vector2 last = At(0), hang = new(0f, strip.Height);
                for (int n = 1; n <= pieces; n++)
                {
                    Vector2 next = At(n);
                    if (next.X > last.X)
                    {
                        var piece = new Rectangle(strip.X + (n - 1) % (strip.Width / VinePiece) * VinePiece, strip.Y, VinePiece, strip.Height);
                        AddSprite(last, next, next + hang, last + hang, piece, GreatLit(last, p, 0.9f));
                    }
                    last = next;
                }
            }
        }

        // Тонкий стебель с горящим поплавком, от поплавка по течению расходятся ленты
        private static void AddGreatBuoy(int plane, int slot, int seed, Vector2 foot)
        {
            float p = GreatDepths[plane], tall = MathF.Round(MathHelper.Lerp(BuoyMin, BuoyMax, KelpLayout.Hash01(slot, seed + 27)) * p), phase = KelpLayout.Hash01(slot, seed + 28) * MathF.Tau;
            float shownX = _origin.X + (_rowAt.X + _rowShift.X + foot.X) * Pixel, wake = WakeLean * 1.6f * ForestGiants.WakeAt(shownX);
            Rectangle strip = GreatRect(plane, GreatStalk);

            float Axis(float up) => foot.X + (0.10f * MathF.Sin(phase) + wake) * up + 60f * p * MathF.Sin(up / p * 0.0034f + phase + _time * 0.3f) * Math.Min(up / p / 400f, 1f);

            for (float at = 0f; at < tall;)
            {
                float next = Math.Min(at + Math.Min(GiantPiece, strip.Height - at % strip.Height), tall), below = Axis(at), above = Axis(next), half = strip.Width / 2f;
                float texBottom = strip.Bottom - at % strip.Height, texTop = texBottom - (next - at);
                Color light = GreatLit(new Vector2(below, foot.Y - at), p, 1f);
                AddQuad(ref _sceneryVerts, ref _sceneryQuads, new Vector2(above - half, foot.Y - next), new Vector2(above + half, foot.Y - next), new Vector2(below + half, foot.Y - at), new Vector2(below - half, foot.Y - at),
                    new Vector2(strip.Left, texTop), new Vector2(strip.Right, texTop), new Vector2(strip.Right, texBottom), new Vector2(strip.Left, texBottom), light, light, light, light);
                at = next;
            }

            var top = new Vector2(MathF.Round(Axis(tall)), foot.Y - tall);
            Color lit = GreatLit(top, p, 1f), shaded = GreatLit(top, p, 0.7f);
            float pulse = (0.8f + 0.2f * MathF.Sin(_time * 0.6f + phase * 3f)) * (1f - ForestGiants.ShadeAt(shownX));
            Vector2 crown = top - new Vector2(0f, BuoyRise * p);
            for (int i = 0; i < BuoyRibbons; i++)
            {
                // Сперва дальние, потом ближние: веером от вертикали к бокам
                float spread = (i + 0.5f) / BuoyRibbons;
                int side = (i & 1) == 0 ? -1 : 1, kind = spread < 0.35f ? 0 : spread < 0.7f ? 1 : 2;
                float angle = (KelpLayout.Hash01(slot * 11 + i, seed + 29) - 0.5f) * 0.7f + 0.10f * MathF.Sin(_time * 0.5f + phase + i * 1.3f);
                AddGreatPiece(plane, GreatRibbon + kind, crown + new Vector2(side * 16f * p * spread, 14f * p * spread), angle, side < 0, i < 4 ? shaded : lit);
            }
            AddHalo(top - new Vector2(0f, BuoyRise * p), 150f * p + 4f, GreatLight(EmberLight, 0.42f * pulse));
            AddGreatPiece(plane, GreatBuoy, top, 0f, false, lit);
        }

        #endregion
    }
}
