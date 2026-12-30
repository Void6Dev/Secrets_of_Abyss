using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ModLoader;
using SoADev.Common.Systems.Verses;
using SoADev.Common.Utils;
using SoADev.Content.Tiles.Nature;

namespace SoADev.Common.Systems.TideOcean
{
    // Воздух Чёрного леса: пузырницы (AirBubbles). Их на весь лес считаные, и стоят они врозь — привалы, между
    // которыми рассчитывают вдох. Сперва места, без которых не обойтись: карниз под входом, логово, раковины,
    // алтарь; остальные — туда, откуда до воздуха дальше всего. Колокола с воздухом тоже считаются привалом:
    // вплотную к ним пузырницу не ставим
    public partial class TideOceanPass
    {
        private const int MaxBubbleShells = 8;
        private const int BubbleSpacing = 30;          // тайлов между любыми двумя
        private const int BubbleSearch = 12;
        private const int BubbleCandidateStep = 6;
        private const int LedgeBubbleOffset = -10;
        private const int NestBubbleOffset = -10;      // между двумя кораллами
        private const float LairBubbleShare = 0.55f;   // от торца логова до зева: мимо спящего плывут медленно
        private const int BubbleFromEnds = 14;
        private const int BubbleReach = 2;             // настолько близко к горлу должен доставать путь пловца

        private List<Rectangle> _bellAir = [];
        private bool[] _swimmable;                     // куда доплывают от входа (FloodPaths)

        private readonly record struct BubbleSpot(int Gx, int FloorGy, int StepLimit);

        private int PlaceBubbleShells()
        {
            var placed = new List<Point>();
            MapPathRoom(PathHalf, null);
            _swimmable = FloodPaths(ForestEntry);
            if (HasEntryLedge)
                TryPlaceBubble(LedgeSpot(), placed);
            else
                TryPlaceBubbleNear(_forestEntryGx + EntryClear, 0, placed);

            ForestSite altar = _forestSites.Find(site => site.Altar);
            TryPlaceBubbleAt(SiteOf(VerseTrial.Silence), placed);
            TryPlaceBubbleNear((int)TideNoise.Lerp(ShellThickness, _lairMouthGx, LairBubbleShare), BottomLevel, placed);
            TryPlaceBubbleAt(altar, placed);
            TryPlaceBubbleAt(SiteOf(VerseTrial.Echo), placed);
            TryPlaceBubbleAt(SiteOf(VerseTrial.Knots), placed);

            List<BubbleSpot> candidates = BubbleCandidates();
            while (placed.Count < MaxBubbleShells && TryTakeFarthest(candidates, placed))
            {
            }
            return placed.Count;
        }

        private BubbleSpot LedgeSpot()
        {
            int gx = _forestEntryGx + LedgeBubbleOffset, gy = DeepRoofGyAt(_forestEntryGx) + LedgeDrop - 3;
            while (gy < LevelFloorGyAt(gx, 0) && !TideGrid.IsSolid(_grid.Get(gx, gy)))
                gy++;
            return new BubbleSpot(gx, gy, 1);
        }

        private void TryPlaceBubbleAt(ForestSite site, List<Point> placed)
        {
            if (site.Trial == VerseTrial.Echo)
                TryPlaceBubble(new BubbleSpot(site.Gx + NestBubbleOffset, site.Gy, 0), placed);
            else
                TryPlaceBubbleNear(site.Gx + site.HalfWidth - 1, site.Level, placed);
        }

        private bool TryPlaceBubbleNear(int gx, int level, List<Point> placed)
        {
            for (int step = 0; step <= BubbleSearch * 2; step++)
            {
                int column = gx + (step % 2 == 0 ? step / 2 : -(step + 1) / 2);
                if (level < BottomLevel && NearDeckGap(column, level, 2))
                    continue;
                if (TryPlaceBubble(new BubbleSpot(column, GroundGyAt(column, level), 1), placed))
                    return true;
            }
            return false;
        }

        private List<BubbleSpot> BubbleCandidates()
        {
            var spots = new List<BubbleSpot>();
            for (int level = FirstLevel; level < _levels; level++)
            {
                for (int gx = Math.Max(LevelStartGx(level), ShellThickness) + BubbleFromEnds; gx < LevelEndGx(level) - BubbleFromEnds; gx += BubbleCandidateStep)
                {
                    if (NearForestSite(gx, level, 1) || level < BottomLevel && NearDeckGap(gx, level, 2))
                        continue;
                    var spot = new BubbleSpot(gx, GroundGyAt(gx, level), 1);
                    if (BubbleFits(spot))
                        spots.Add(spot);
                }
            }
            return spots;
        }

        private bool TryTakeFarthest(List<BubbleSpot> candidates, List<Point> placed)
        {
            int best = -1;
            float farthest = BubbleSpacing;
            for (int i = 0; i < candidates.Count; i++)
            {
                float distance = DistanceToAir(candidates[i], placed);
                if (distance <= farthest)
                    continue;
                farthest = distance;
                best = i;
            }
            return best >= 0 && TryPlaceBubble(candidates[best], placed);
        }

        private float DistanceToAir(BubbleSpot spot, List<Point> placed)
        {
            var at = new Vector2(_grid.ToWorldX(spot.Gx), _grid.ToWorldY(spot.FloorGy));
            float nearest = float.MaxValue;
            foreach (Point bubble in placed)
                nearest = Math.Min(nearest, Vector2.Distance(at, bubble.ToVector2()));
            foreach (Rectangle bell in _bellAir)
                nearest = Math.Min(nearest, Vector2.Distance(at, bell.Center.ToVector2()));
            return nearest;
        }

        private bool BubbleFits(BubbleSpot spot)
        {
            const int Size = BubbleShell_tile.Size, Headroom = 5;
            if (spot.Gx <= ShellThickness + 2 || spot.Gx >= _forestLimit - 2)
                return false;
            // Не в глухом кармане между плитами
            if (!ReachedNear(_swimmable, new Point(spot.Gx, spot.FloorGy - PathHalf - 1 - BubbleReach), BubbleReach))
                return false;

            int left = _grid.ToWorldX(spot.Gx) - Size / 2;
            int top = _grid.ToWorldY(spot.FloorGy) - Size;
            for (int x = left; x < left + Size; x++)
            {
                int supported = 0;
                for (int dy = 0; dy <= spot.StepLimit; dy++)
                    supported += WorldGen.SolidTile(x, top + Size + dy) ? 1 : 0;
                if (supported == 0)
                    return false;
                // Над горлом пусто: пузырю надо куда-то всплывать
                for (int y = top - Headroom; y < top + Size; y++)
                {
                    Tile tile = Main.tile[x, y];
                    if (tile.HasTile || tile.LiquidAmount < 200)
                        return false;
                }
            }
            return true;
        }

        private bool TryPlaceBubble(BubbleSpot spot, List<Point> placed)
        {
            if (placed.Count >= MaxBubbleShells || !BubbleFits(spot))
                return false;
            var at = new Vector2(_grid.ToWorldX(spot.Gx), _grid.ToWorldY(spot.FloorGy));
            if (placed.Exists(other => Vector2.Distance(at, other.ToVector2()) < BubbleSpacing))
                return false;
            PlaceProp((ushort)ModContent.TileType<BubbleShell_tile>(), spot.Gx, spot.FloorGy, BubbleShell_tile.Size, BubbleShell_tile.Size);
            placed.Add(at.ToPoint());
            return true;
        }
    }
}
