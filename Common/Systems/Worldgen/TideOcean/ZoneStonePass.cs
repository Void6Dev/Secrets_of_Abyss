using System;
using SoADev.Common.Utils;
using SoADev.Content.Biomes;
using SoADev.Content.Tiles.Nature;
using SoADev.Content.Walls;
using Terraria;
using Terraria.IO;
using Terraria.ModLoader;
using Terraria.WorldBuilding;

namespace SoADev.Common.Systems.TideOcean
{
    // Раскладывает по зонам их породу. Идёт последним по морю: все пассы до него строят из одного
    // Tidestone, здесь он по глубине меняется на камень зоны. В городе меняется и стена за ним. Форма пещер прежняя
    public class ZoneStonePass : GenPass
    {
        private const int OutsideReach = 80;       // языки породы заходят за след биома в чужую землю
        private const float BorderWave = 9f;       // на столько тайлов граница гуляет по высоте крупной волной
        private const float BorderPatches = 14f;   // и пятнами: у границы породы входят друг в друга
        private const int CityZone = 3;
        private const int WaveChannel = 1201, PatchChannel = 1301;

        public ZoneStonePass(string name, float loadWeight) : base(name, loadWeight)
        {
        }

        protected override void ApplyPass(GenerationProgress progress, GameConfiguration configuration)
        {
            progress.Message = Terraria.Localization.Language.GetTextValue("Mods.SoADev.WorldGen.SeaBed");
            int replaced = Apply();
            ModContent.GetInstance<SoADev>().Logger.Info($"[ZoneStones] заменено тайлов: {replaced}");
        }

        public static int Apply()
        {
            if (NobodysShoreWorldData.OceanSide == 0)
                return 0;

            ushort tidestone = (ushort)ModContent.TileType<Tidestone_tile>();
            ushort deepWall = (ushort)ModContent.WallType<Tidestone_wall>();
            ushort cityWall = (ushort)ModContent.WallType<Shellstone_wall>();
            var stones = new ushort[NobodysShoreWorldData.ZoneCount];
            int reach = 0;
            for (int zone = 0; zone < stones.Length; zone++)
            {
                stones[zone] = ZoneStones.Of(zone + 1);
                reach = Math.Max(reach, NobodysShoreWorldData.ZoneWidth[zone]);
            }

            // Мир не знает направления сетки: сторона моря задаёт, куда от края идёт суша
            int inland = -NobodysShoreWorldData.OceanSide;
            int near = NobodysShoreWorldData.EdgeX, far = near + inland * (reach + OutsideReach);
            int left = Math.Max(12, Math.Min(near, far)), right = Math.Min(Main.maxTilesX - 12, Math.Max(near, far));
            int margin = (int)(BorderWave + BorderPatches) + 1;
            int top = NobodysShoreWorldData.ZoneBottomY[0] - margin;
            int bottom = Math.Min(Main.maxTilesY - 20, NobodysShoreWorldData.ZoneBottomY[^1] + OutsideReach);

            int replaced = 0;
            for (int x = left; x <= right; x++)
            {
                float wave = TideNoise.Signed(x * 0.025f, WaveChannel, 2) * BorderWave;
                for (int y = top; y < bottom; y++)
                {
                    Tile tile = Main.tile[x, y];
                    bool rock = tile.HasTile && tile.TileType == tidestone;
                    bool wall = tile.WallType == deepWall;
                    if (!rock && !wall)
                        continue;

                    float patches = (TideNoise.Fbm(x * 0.07f, y * 0.07f, PatchChannel, 3) - 0.5f) * 2f * BorderPatches;
                    int zone = ZoneIndex(y + wave + patches);
                    if (wall && zone == CityZone - 1)
                        tile.WallType = cityWall;
                    if (!rock || stones[zone] == tidestone)
                        continue;

                    tile.TileType = stones[zone];
                    replaced++;
                }
            }

            if (replaced > 0)
                WorldGen.RangeFrame(left, top, right, bottom);
            return replaced;
        }

        private static int ZoneIndex(float y)
        {
            int zone = 0;
            while (zone < NobodysShoreWorldData.ZoneCount - 1 && y > NobodysShoreWorldData.ZoneBottomY[zone])
                zone++;
            return zone;
        }
    }
}
