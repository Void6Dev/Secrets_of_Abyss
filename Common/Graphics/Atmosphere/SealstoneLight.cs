using System;
using System.Reflection;
using Microsoft.Xna.Framework;
using SoADev.Common.Systems.BlackForest;
using SoADev.Content.Biomes;
using SoADev.Content.Tiles.Nature;
using SoADev.Content.Tiles.Shrines;
using Terraria;
using Terraria.Graphics.Light;
using Terraria.ModLoader;

namespace SoADev.Common.Graphics.Atmosphere
{
    // Печатный камень мягко освещает блок вокруг себя, на втором свет сходит на нет. Обычный свет блока так
    // не умеет: в воде он расходится на десяток клеток. Поэтому клетки подсвечиваются в уже готовой карте света.
    // Светит только поверхность, вглубь камня свет гаснет: иначе стена в 10 блоков была бы видна сквозь землю.
    // Закрытый затвор с манометром из той же породы и светит так же: иначе в тёмной стене он — чёрная дыра.
    //
    // Там же чуть светлеет камень Чёрного леса — свод, дно и настилы с той стороны, где вода. Сам лес остаётся
    // тёмным: свет не выходит дальше соседней клетки, но видно, где кончается зал и куда плыть.
    // В Большой воде светится вся толща: задник там светлый, и чёрные камень с пловцом на нём чужие
    public class SealstoneLight : ModSystem
    {
        private static readonly Vector3 StoneLight = new(0.09f, 0.33f, 0.42f);
        private const int Reach = 2;                // дальше стольких клеток от камня света нет
        private const float RockShare = 0.55f;      // чужая порода светлеет слабее воды, иначе в ней виден яркий квадрат
        private const float DepthFade = 0.56f;
        private static readonly Vector3 ForestLight = new(0.11f, 0.157f, 0.171f);
        private const float ForestDepthFade = 0.72f, ForestWaterShare = 0.4f;
        private static readonly Vector3 GreatLight = new(0.34f, 0.47f, 0.38f), GreatRockLight = new(0.42f, 0.56f, 0.52f);
        private const float GreatDepthFade = 0.42f;             // видны два блока от воды, дальше земля тёмная
        private const int FadeDepth = 5;
        private const int HiddenMargin = LightingEngine.AREA_PADDING - FadeDepth - 1;    // запас карты за экраном, который можно не обходить

        private static readonly Point[] Sides = { new(-1, 0), new(1, 0), new(0, -1), new(0, 1) };
        private static readonly float[,] Falloff = BuildFalloff();
        private static FieldInfo _mapField, _areaField;

        public override void Load()
        {
            if (Main.dedServ)
                return;

            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            _mapField = typeof(LightingEngine).GetField("_activeLightMap", flags);
            _areaField = typeof(LightingEngine).GetField("_activeProcessedArea", flags);
            if (_mapField != null && _areaField != null)
                On_LightingEngine.ProcessArea += AddStoneLight;
        }

        public override void Unload() => _mapField = _areaField = null;

        // Доля света по расстоянию: у камня вся, на соседней клетке около половины, к краю плавно в ноль
        private static float[,] BuildFalloff()
        {
            var table = new float[Reach + 1, Reach + 1];
            for (int dx = 0; dx <= Reach; dx++)
                for (int dy = 0; dy <= Reach; dy++)
                {
                    float left = Math.Max(0f, 1f - MathF.Sqrt(dx * dx + dy * dy) / (Reach + 0.5f));
                    table[dx, dy] = MathF.Pow(left, 1.5f);
                }
            return table;
        }

        // Движок считает свет в четыре захода и в последнем меняет карту на новую — тогда её и подсвечиваем
        private static void AddStoneLight(On_LightingEngine.orig_ProcessArea orig, LightingEngine self, Rectangle area)
        {
            object previous = _mapField.GetValue(self);
            orig(self, area);
            if (_mapField.GetValue(self) is LightMap map && map != previous)
                LightStones(map, (Rectangle)_areaField.GetValue(self));
        }

        private static void LightStones(LightMap map, Rectangle area)
        {
            int type = ModContent.TileType<Sealstone_tile>(), gate = ModContent.TileType<PressureGate_tile>();
            var world = new Rectangle(Reach, Reach, Main.maxTilesX - Reach * 2, Main.maxTilesY - Reach * 2);
            Rectangle inner = area;
            inner.Inflate(-HiddenMargin, -HiddenMargin);
            inner = Rectangle.Intersect(inner, world);
            int forestTop = NobodysShoreWorldData.HasBounds ? NobodysShoreWorldData.ZoneBottomY[0] : int.MaxValue;
            int forestBottom = NobodysShoreWorldData.HasBounds ? NobodysShoreWorldData.ZoneBottomY[1] : int.MinValue;
            float ambient = ForestGloom.Light;

            for (int x = inner.Left; x < inner.Right; x++)
                for (int y = inner.Top; y < inner.Bottom; y++)
                {
                    if (!IsStone(x, y, type, gate))
                    {
                        if (y >= forestTop && y <= forestBottom)
                            LightForestRock(map, area, inner, x, y, ambient);
                        continue;
                    }

                    bool surface = false;
                    foreach (Point side in Sides)
                    {
                        if (WorldGen.SolidTile(x + side.X, y + side.Y))
                            continue;

                        surface = true;
                        Vector3 light = StoneLight;
                        for (int depth = 1; depth <= FadeDepth; depth++)
                        {
                            int inX = x - side.X * depth, inY = y - side.Y * depth;
                            if (!inner.Contains(inX, inY) || !IsStone(inX, inY, type, gate))
                                break;
                            light *= DepthFade;
                            Raise(map, area, inX, inY, light);
                        }
                    }

                    if (!surface)
                        continue;

                    for (int dx = -Reach; dx <= Reach; dx++)
                        for (int dy = -Reach; dy <= Reach; dy++)
                        {
                            float share = Falloff[Math.Abs(dx), Math.Abs(dy)];
                            if (share <= 0f)
                                continue;
                            if (WorldGen.SolidTile(x + dx, y + dy) && !IsStone(x + dx, y + dy, type, gate))
                                share *= RockShare;
                            Raise(map, area, x + dx, y + dy, StoneLight * share);
                        }
                }
        }

        // Клетка камня у самой воды; за ней свет затухает на несколько клеток вглубь
        private static void LightForestRock(LightMap map, Rectangle area, Rectangle inner, int x, int y, float ambient)
        {
            if (!NobodysShoreWorldData.InsideFootprint(x, y))
                return;
            if (!WorldGen.SolidTile(x, y))
            {
                float share = BlackForestSystem.GreatWaterShare(x + 0.5f, y + 0.5f);
                if (share > 0f)
                    Raise(map, area, x, y, GreatLight * (share * ambient));
                return;
            }
            foreach (Point side in Sides)
            {
                Tile open = Main.tile[x + side.X, y + side.Y];
                if (open.LiquidAmount == 0 || WorldGen.SolidTile(x + side.X, y + side.Y))
                    continue;
                Raise(map, area, x + side.X, y + side.Y, ForestLight * (ForestWaterShare * ambient));
                float great = BlackForestSystem.GreatWaterShare(x + side.X + 0.5f, y + side.Y + 0.5f), fade = MathHelper.Lerp(ForestDepthFade, GreatDepthFade, great);
                Vector3 light = Vector3.Lerp(ForestLight, GreatRockLight, great) * ambient;
                for (int depth = 0; depth <= FadeDepth; depth++, light *= fade)
                {
                    int inX = x - side.X * depth, inY = y - side.Y * depth;
                    if (!inner.Contains(inX, inY) || !WorldGen.SolidTile(inX, inY))
                        break;
                    Raise(map, area, inX, inY, light);
                }
            }
        }

        private static bool IsStone(int x, int y, int type, int gate)
        {
            Tile tile = Main.tile[x, y];
            return tile.HasTile && (tile.TileType == type || tile.TileType == gate && !tile.IsActuated);
        }

        private static void Raise(LightMap map, Rectangle area, int x, int y, Vector3 light)
            => map[x - area.X, y - area.Y] = Vector3.Max(map[x - area.X, y - area.Y], light);
    }
}
