using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ModLoader;
using SoADev.Common.Systems.Verses;
using SoADev.Content.Tiles.Nature;

namespace SoADev.Common.Systems.TideOcean
{
    // Корни, что держат раковину чащи (VerseTrial.Knots): по одному в разных концах Чёрного леса, на разных ярусах.
    // Место каждого размечается, как у раковин, — с ровной площадкой: на голом уступе корень висел бы в воде
    public partial class TideOceanPass
    {
        private const int RootHalfWidth = 3, RootHeadroom = 7;
        private const int RootFromSites = 16, RootFromGaps = 8, RootFromEnds = 18;
        private const int RootStep = 5;
        private const int RootPicks = 14;              // из стольких случайных мест берётся самое дальнее от остальных
        private const float RootSpacing = 45f, RootSpacingEase = 0.75f;    // в тесном лесу просвет ужимается: корней всегда поровну
        private const float RootMinSpacing = 12f;
        private const float RootDellMask = 0.1f;       // на арене корней нет

        private void PlanRoots()
        {
            List<Point> places = RootPlaces();
            ForestSite shell = SiteOf(VerseTrial.Knots);
            var taken = new List<Point> { new(shell.Gx, LevelFloorGyAt(shell.Gx, shell.Level)) };
            float spacing = RootSpacing;
            for (int left = VerseMelody.Line(VerseTrial.Knots).Length; left > 0 && spacing > RootMinSpacing && places.Count > 0;)
            {
                int best = -1;
                float farthest = spacing;
                for (int pick = 0; pick < RootPicks; pick++)
                {
                    int index = WorldGen.genRand.Next(places.Count);
                    float distance = NearestDistance(places[index], taken);
                    if (distance < farthest)
                        continue;
                    farthest = distance;
                    best = index;
                }
                if (best < 0)
                {
                    spacing *= RootSpacingEase;
                    continue;
                }
                left--;
                taken.Add(new Point(places[best].X, LevelFloorGyAt(places[best].X, places[best].Y)));
                _forestSites.Add(new ForestSite { Root = true, Level = places[best].Y, Gx = places[best].X, HalfWidth = RootHalfWidth, Headroom = RootHeadroom });
            }
        }

        // Все места, где корень может стоять: X — столбец, Y — ярус
        private List<Point> RootPlaces()
        {
            var places = new List<Point>();
            for (int level = FirstLevel; level < _levels; level++)
            {
                for (int gx = LevelStartGx(level) + RootFromEnds; gx < LevelEndGx(level) - RootFromEnds; gx += RootStep)
                {
                    bool taken = NearForestSite(gx, level, RootFromSites) || level < BottomLevel && NearDeckGap(gx, level, RootFromGaps)
                        || level == 0 && Math.Abs(gx - _forestEntryGx) < EntryClear + RootHalfWidth
                        || level == BottomLevel && DellMask(gx) > RootDellMask
                        || LevelFloorGyAt(gx, level) - LevelRoofGyAt(gx, level) < RootHeadroom * 2;
                    if (!taken)
                        places.Add(new Point(gx, level));
                }
            }
            return places;
        }

        private float NearestDistance(Point place, List<Point> taken)
        {
            var at = new Vector2(place.X, LevelFloorGyAt(place.X, place.Y));
            float nearest = float.MaxValue;
            foreach (Point other in taken)
                nearest = Math.Min(nearest, Vector2.Distance(at, other.ToVector2()));
            return nearest;
        }

        private Point PlaceRoot(ForestSite site)
            => PlaceProp((ushort)ModContent.TileType<RootKnot_tile>(), site.Gx, site.Gy, RootKnot_tile.Size, RootKnot_tile.Size);
    }
}
