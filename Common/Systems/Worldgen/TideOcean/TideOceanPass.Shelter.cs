using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ModLoader;
using SoADev.Common.Systems.BlackForest;
using SoADev.Common.Systems.Verses;
using SoADev.Common.Utils;
using SoADev.Content.Walls;

namespace SoADev.Common.Systems.TideOcean
{
    // Каменный навес над раковиной-молчуньей: под ним пересиживают змея (DeepBeast.Siege). Это просевшая плита, лопнувшая
    // над самой раковиной: одно крыло лежит почти ровно, второе накренилось. Входы по бокам, пролом сверху, под каждым
    // крылом торчит по зубцу. Откуда бы ни светили, за зубцом или под крылом остаётся тень, но каждый раз другая.
    // Плита тоньше DeepBeast.RockTiles: за свод она не считается, и змей заходит сверху. Держат её корни на задней стене
    public partial class TideOceanPass
    {
        private const int ShelterHalf = 17;
        private const int ShelterGap = 4;              // пролом, в обе стороны от середины
        private const float FlatInner = 8.4f, FlatOuter = 6.8f;       // от дна до плиты: у пролома и у входа
        private const float TiltedInner = 9.6f, TiltedOuter = 5.4f;
        private const float SlabMin = 2f, SlabMax = 4f;
        private const int SlabTaper = 3;               // за столько тайлов от входа плита набирает толщину
        private const int ShelterHeadroom = 18;        // над плитой чисто: сверху светят
        private const int ToothAt = 9, ToothHeight = 4;
        private const float ToothHalf = 2.6f, ToothShift = 1.4f;
        private const int PropMinAt = 6, PropMaxAt = 15, PropsPerWing = 2, PropTop = 11;

        private Rectangle _shelter;                    // в мире; низ — первая строка грунта

        // После LevelForestSites: площадка под ним уже ровная
        private void RaiseShelter()
        {
            ForestSite site = SiteOf(VerseTrial.Silence);
            int highest = 0, gap = WorldGen.genRand.Next(-1, 2), tilted = WorldGen.genRand.NextBool() ? 1 : -1;
            for (int dx = -ShelterHalf; dx <= ShelterHalf; dx++)
            {
                int gx = site.Gx + dx, side = dx > gap ? 1 : -1, fromGap = Math.Abs(dx - gap) - ShelterGap;
                if (fromGap <= 0)
                    continue;
                float along = fromGap / (float)(ShelterHalf - ShelterGap);
                float under = side == tilted ? TideNoise.Lerp(TiltedInner, TiltedOuter, along) : TideNoise.Lerp(FlatInner, FlatOuter, along);
                float thickness = TideNoise.Lerp(SlabMin, SlabMax, Math.Min(1f, (ShelterHalf - Math.Abs(dx)) / (float)SlabTaper));
                int bottom = (int)MathF.Round(under);
                int top = bottom + (int)MathF.Round(Math.Clamp(thickness + TideNoise.Signed(gx * 0.45f, ChRoof + 61, 2) * 1.4f, SlabMin, SlabMax));
                for (int up = bottom + 1; up <= top; up++)
                    CarveIfAllowed(gx, site.Gy - up, TideGrid.Stone);
                highest = Math.Max(highest, top);
            }

            for (int side = -1; side <= 1; side += 2)
            {
                float at = site.Gx + side * ToothAt + WorldGen.genRand.NextFloat(-ToothShift, ToothShift);
                for (int gx = (int)(at - ToothHalf); gx <= at + ToothHalf + 1f; gx++)
                {
                    int height = (int)MathF.Round((ToothHeight + 0.4f) * (1f - MathF.Pow(Math.Abs(gx - at) / ToothHalf, 1.4f)));
                    for (int up = 1; up <= height; up++)
                        CarveIfAllowed(gx, site.Gy - up, TideGrid.Stone);
                }
            }

            int left = Math.Min(_grid.ToWorldX(site.Gx - ShelterHalf), _grid.ToWorldX(site.Gx + ShelterHalf));
            _shelter = new Rectangle(left, _grid.ToWorldY(site.Gy - highest), ShelterHalf * 2 + 1, highest);
        }

        // Корни за крыльями, от грунта до плиты. Стены ставятся уже в мир: в сетке их нет
        private void PublishShelter()
        {
            ForestSite site = SiteOf(VerseTrial.Silence);
            for (int side = -1; side <= 1; side += 2)
            {
                for (int i = 0; i < PropsPerWing; i++)
                {
                    int from = PropMinAt + (PropMaxAt - PropMinAt) * i / PropsPerWing, to = PropMinAt + (PropMaxAt - PropMinAt) * (i + 1) / PropsPerWing;
                    RaiseProp(site, site.Gx + side * WorldGen.genRand.Next(from, to), WorldGen.genRand.Next(0, 2), WorldGen.genRand.NextFloat(-0.35f, 0.35f));
                }
            }
            BlackForestSystem.Shelter = _shelter;
        }

        private void RaiseProp(ForestSite site, int footGx, int girth, float lean)
        {
            ushort wood = (ushort)ModContent.WallType<Kelpwood_wall>();
            for (int up = -1; up <= PropTop; up++)
            {
                float at = footGx + lean * up + TideNoise.Signed(up * 0.23f, ChColumn + 131 + footGx, 2) * 1.5f;
                int left = (int)MathF.Round(at), width = 1 + girth + (up <= 1 ? 1 : 0);
                // Выше плиты корень не торчит; зубец внизу — ещё не плита
                if (up > ToothHeight + 1 && !WorldGen.SolidTile(_grid.ToWorldX(left), _grid.ToWorldY(site.Gy - up)) && WorldGen.SolidTile(_grid.ToWorldX(left), _grid.ToWorldY(site.Gy - up + 1)))
                    return;
                for (int gx = left; gx < left + width; gx++)
                    GenTiles.SetWall(_grid.ToWorldX(gx), _grid.ToWorldY(site.Gy - up), wood);
            }
        }
    }
}
