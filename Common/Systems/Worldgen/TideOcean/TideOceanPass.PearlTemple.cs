using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ModLoader;
using SoADev.Common.Players;
using SoADev.Common.Utils;
using SoADev.Content.Tiles.Shrines;

namespace SoADev.Common.Systems.TideOcean
{
    // Храм первой жемчужины: врублен в торец дальнего балкона, где свод сходится с настилом, фасадом к морю.
    // Вход вровень с балконом, выход над ним, до раковины эха оттуда полсотни столбцов. За конец зала храм уходит
    // под сушу, поэтому стенка биома в его строках отодвинута (PearlTempleEdgeAt).
    //
    // Постройка — черновик Assets/Structures/pearl_temple: его можно переделать жезлом. Код узнаёт из файла размер,
    // святилище, клапан, затвор и дно колодца, больше ни к чему в нём не привязан. Метку затвора ставит по давлению на дне.
    // Не встал (Храм Джунглей рядом, мало глубины) — жемчужина, как раньше, ждёт в шахте под печатью
    public partial class TideOceanPass
    {
        private const string PearlTempleStructure = "pearl_temple";
        private const int TempleIntoHall = 16;         // столбцов храма до конца зала
        private const int TempleRock = 8;              // породы за дальней стеной, до оболочки
        private const float TempleCrust = 5f;          // и вокруг остальных стен, с рваным краем
        private const int TempleYard = 9;              // столько столбцов перед фасадом ровные и пустые
        private const int TempleApproach = 26;         // дальше от проёма зал не ищем
        private const float DeckAtEnd = 94f;           // строк под дном порта: пол балкона у торца (DeckShape)
        private const float TempleEdgeSlope = 1.3f, TempleEdgeBulge = 8f;
        private const int MinTempleLimit = ShellThickness + LairWidth + MinLowerGallery + MinWaterWidth + EastWingWidth;

        private StructureData _pearlTemple;            // null — храма в этом мире не будет
        private Rectangle _pearlTempleAt;              // место в сетке
        private (int Top, int Bottom) _pearlEntry, _pearlExit;     // строки постройки: проёмы и нижняя строка колодца
        private int _pearlWellBottom;

        private int PearlTempleBehind => _pearlTemple.Width - TempleIntoHall + TempleRock;

        #region Чертёж

        private void ReadPearlTemple()
        {
            _pearlTempleAt = Rectangle.Empty;
            _pearlTemple = StructureIO.Load(ModContent.GetInstance<SoADev>(), PearlTempleStructure);
            if (_pearlTemple == null)
                return;
            Point valve = FindInTemple(ModContent.TileType<CheckValve_tile>()), gate = FindInTemple(ModContent.TileType<PressureGate_tile>());
            bool pearl = FindInTemple(ModContent.TileType<DepthPearlShrine_tile>()).X >= 0;
            if (!pearl || valve.X < 0 || gate.X < 0 || !TryFindExit(gate, out _pearlExit))
            {
                Log("храм жемчужины: в постройке нет святилища, клапана, затвора или выхода над ним — не ставим");
                _pearlTemple = null;
                return;
            }
            _pearlEntry = (valve.Y, valve.Y + CheckValve_tile.Height - 1);
            _pearlWellBottom = LowestReached(new Point(gate.X + 1, gate.Y + PressureGateEntity.SizeInTiles));
        }

        // Левая верхняя клетка многотайла
        private Point FindInTemple(int type)
        {
            for (int dy = 0; dy < _pearlTemple.Height; dy++)
                for (int dx = 0; dx < _pearlTemple.Width; dx++)
                    if (_pearlTemple.TileTypes[_pearlTemple.Index(dx, dy)] == type)
                        return new Point(dx, dy);
            return new Point(-1, -1);
        }

        private bool OpenInTemple(int dx, int dy)
        {
            int type = _pearlTemple.TileTypes[_pearlTemple.Index(dx, dy)];
            return type == StructureData.NoType || !Main.tileSolid[type];
        }

        // Строки над затвором, по которым до моря нет ни одного блока
        private bool TryFindExit(Point gate, out (int Top, int Bottom) exit)
        {
            exit = (-1, -1);
            for (int dy = gate.Y - 1; dy >= 0; dy--)
            {
                bool clear = true;
                for (int dx = gate.X; dx >= 0 && clear; dx--)
                    clear = OpenInTemple(dx, dy);
                if (clear)
                    exit = (dy, exit.Bottom < 0 ? dy : exit.Bottom);
                else if (exit.Bottom >= 0)
                    break;
            }
            return exit.Bottom - exit.Top >= 2;        // игрок ростом в три клетки
        }

        private int LowestReached(Point from)
        {
            var seen = new HashSet<Point> { from };
            var queue = new Queue<Point>(seen);
            int lowest = from.Y;
            while (queue.TryDequeue(out Point at))
            {
                lowest = Math.Max(lowest, at.Y);
                foreach (Point next in new[] { new Point(at.X, at.Y + 1), new Point(at.X - 1, at.Y), new Point(at.X + 1, at.Y), new Point(at.X, at.Y - 1) })
                {
                    if (next.X >= 0 && next.Y >= 0 && next.X < _pearlTemple.Width && next.Y < _pearlTemple.Height
                        && _pearlTemple.InStructure(_pearlTemple.Index(next.X, next.Y)) && OpenInTemple(next.X, next.Y) && seen.Add(next))
                        queue.Enqueue(next);
                }
            }
            return lowest;
        }

        #endregion

        #region Место

        // Ближе этого к морю стенка биома в строке подойти не может: за храмом нужна порода и оболочка
        private float PearlTempleEdgeAt(int gy)
        {
            if (_pearlTemple == null)
                return 0f;
            float top = _gPortBottom + DeckAtEnd * (_gForestBottom - _gPortBottom) / ForestHeight - _pearlEntry.Bottom - 1;
            float half = _pearlTemple.Height * 0.5f, away = Math.Abs(gy - top - half);
            float bulge = away < half ? TempleEdgeBulge * (1f - away * away / (half * half)) : 0f;
            return ForestReach + PearlTempleBehind + ShellThickness + bulge - Math.Max(0f, away - half) * TempleEdgeSlope;
        }

        // Храм Джунглей отодвигает зал к морю: этот должен уместиться перед ним
        private void YieldToJungleTemple()
        {
            if (_pearlTemple == null)
                return;
            int limit = _templeOuter.X - PearlTempleBehind;
            if (limit < MinTempleLimit)
            {
                Log("храм жемчужины: между лесом и Храмом Джунглей места нет");
                _pearlTemple = null;
                return;
            }
            _forestLimit = Math.Min(_forestLimit, limit);
        }

        private void PlanPearlTemple()
        {
            if (_pearlTemple == null)
                return;
            int left = _forestLimit - TempleIntoHall, top = DeckTopGyAt(left - TempleYard) - _pearlEntry.Bottom - 1;
            var at = new Rectangle(left, top, _pearlTemple.Width, _pearlTemple.Height);
            bool fits = at.Top > _gPortBottom + RoofFromPort && at.Bottom < _gForestBottom - ForestFloorMargin;
            for (int gy = at.Top; gy < at.Bottom && fits; gy++)
                fits = CanCarve(at.Right + 1, gy);
            if (!fits)
            {
                Log($"храм жемчужины: {at} не влезает в породу");
                _pearlTemple = null;
                return;
            }
            _pearlTempleAt = at;
        }

        private bool NearPearlTemple(int gx, int margin)
            => _pearlTemple != null && gx + margin >= _pearlTempleAt.Left - TempleYard;

        private bool InPearlTempleYard(int gx, int gy)
            => NearPearlTemple(gx, 0) && gy >= _pearlTempleAt.Top && gy < _pearlTempleAt.Bottom;

        // После сглаживания: храму — цельная порода, проёмам — вода до самого зала, входу — ровный порог
        private void OpenPearlTemple()
        {
            if (_pearlTemple == null)
                return;
            for (int dx = 0; dx < _pearlTemple.Width; dx++)
                for (int dy = 0; dy < _pearlTemple.Height; dy++)
                    if (OnTempleEdge(dx, dy))
                        _grid.Disc(_pearlTempleAt.Left + dx, _pearlTempleAt.Top + dy, TempleCrust, TideGrid.Stone, ChDetail + 307, 0.7f, footprintOnly: true);

            int left = _pearlTempleAt.Left, floorGy = _pearlTempleAt.Top + _pearlEntry.Bottom + 1;
            OpenDoor(_pearlExit);
            OpenDoor(_pearlEntry);
            for (int gx = left - TempleYard - PadRamp; gx <= left + 2; gx++)
            {
                int groundGy = GroundGyAt(gx, 0);
                float flat = TideNoise.SmoothStep(left - TempleYard - PadRamp, left - TempleYard, gx);
                int shapedGy = (int)MathF.Round(TideNoise.Lerp(groundGy, floorGy, flat));
                for (int gy = shapedGy; gy < Math.Max(shapedGy, groundGy) + PadDepth; gy++)
                    CarveIfAllowed(gx, gy, TideGrid.Stone);
                for (int gy = Math.Min(shapedGy, groundGy); gy < shapedGy; gy++)
                    CarveIfAllowed(gx, gy, TideGrid.Water);
            }
        }

        private bool OnTempleEdge(int dx, int dy)
        {
            bool Inside(int x, int y) => x >= 0 && y >= 0 && x < _pearlTemple.Width && y < _pearlTemple.Height && _pearlTemple.InStructure(_pearlTemple.Index(x, y));
            return Inside(dx, dy) && !(Inside(dx - 1, dy) && Inside(dx + 1, dy) && Inside(dx, dy - 1) && Inside(dx, dy + 1));
        }

        private void OpenDoor((int Top, int Bottom) door)
        {
            float gy = _pearlTempleAt.Top + (door.Top + door.Bottom) * 0.5f, radius = (door.Bottom - door.Top + 1) * 0.5f + 1.5f;
            int reach = 1;
            while (reach < TempleApproach && !HallAt(_pearlTempleAt.Left - reach, (int)gy))
                reach++;
            _grid.Capsule(_pearlTempleAt.Left + 1, gy, _pearlTempleAt.Left - reach, gy, radius, TideGrid.Water, ChDetail + 301, 0.2f, footprintOnly: true);
        }

        private bool HallAt(int gx, int gy)
        {
            const int Room = 5;
            for (int dx = 0; dx < Room; dx++)
                for (int dy = -Room / 2; dy <= Room / 2; dy++)
                    if (TideGrid.IsSolid(_grid.Get(gx - dx, gy + dy)))
                        return false;
            return true;
        }

        #endregion

        #region Постановка

        private Rectangle PearlTempleInWorld => new(_grid.ToWorldX(_dir > 0 ? _pearlTempleAt.Left : _pearlTempleAt.Right - 1),
            _grid.ToWorldY(_pearlTempleAt.Top), _pearlTempleAt.Width, _pearlTempleAt.Height);

        private void PlacePearlTemple()
        {
            if (_pearlTemple != null)
                PlaceSunken(_pearlTemple, PearlTempleInWorld.X, PearlTempleInWorld.Y, mirror: _dir < 0, keepsAir: false);
        }

        // Когда зоны и печати уже записаны: метку считает та же формула, что и давление на игрока
        private void MarkPearlGate()
        {
            if (_pearlTemple == null)
                return;
            Rectangle area = PearlTempleInWorld;
            float PressureAt(int row) => TidePressurePlayer.RawPressureAt(area.Center.X, area.Y + row);
            float gathered = PressureAt(_pearlWellBottom - 1), mark = PressureGateEntity.MarkFor(gathered);
            int gates = 0;
            for (int x = area.Left; x < area.Right; x++)
            {
                for (int y = area.Top; y < area.Bottom; y++)
                {
                    if (!ModContent.GetInstance<PressureGateEntity>().IsTileValidForEntity(x, y))
                        continue;
                    PressureGateEntity.Raise(x, y, mark);
                    gates++;
                }
            }
            TideSealSystem.KeepShrineOf(1);
            Log($"храм жемчужины: {area.Left}..{area.Right - 1}, {area.Top}..{area.Bottom - 1}, вход {area.Y + _pearlEntry.Top}..{area.Y + _pearlEntry.Bottom}, "
                + $"выход {area.Y + _pearlExit.Top}..{area.Y + _pearlExit.Bottom}, давление в комнате {PressureAt(_pearlEntry.Bottom - 1):0.000}, на дне {gathered:0.000}, затворов {gates}, метка {mark:0.000}");
        }

        #endregion
    }
}
