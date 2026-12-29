using System;
using System.Reflection;
using Microsoft.Xna.Framework;
using SoADev.Content.Tiles.Nature;
using Terraria;
using Terraria.Graphics.Light;
using Terraria.ModLoader;

namespace SoADev.Common.Graphics.Atmosphere
{
    // Печатный камень мягко освещает блок вокруг себя, на втором свет сходит на нет. Обычный свет блока так
    // не умеет: в воде он расходится на десяток клеток. Поэтому клетки подсвечиваются в уже готовой карте света.
    // Светит только поверхность, вглубь камня свет гаснет: иначе стена в 10 блоков была бы видна сквозь землю
    public class SealstoneLight : ModSystem
    {
        private static readonly Vector3 StoneLight = new(0.09f, 0.33f, 0.42f);
        private const int Reach = 2;                // дальше стольких клеток от камня света нет
        private const float RockShare = 0.55f;      // чужая порода светлеет слабее воды, иначе в ней виден яркий квадрат
        private const float DepthFade = 0.56f;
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
            int type = ModContent.TileType<Sealstone_tile>();
            var world = new Rectangle(Reach, Reach, Main.maxTilesX - Reach * 2, Main.maxTilesY - Reach * 2);
            Rectangle inner = area;
            inner.Inflate(-HiddenMargin, -HiddenMargin);
            inner = Rectangle.Intersect(inner, world);

            for (int x = inner.Left; x < inner.Right; x++)
                for (int y = inner.Top; y < inner.Bottom; y++)
                {
                    if (!IsStone(x, y, type))
                        continue;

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
                            if (!inner.Contains(inX, inY) || !IsStone(inX, inY, type))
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
                            if (WorldGen.SolidTile(x + dx, y + dy) && !IsStone(x + dx, y + dy, type))
                                share *= RockShare;
                            Raise(map, area, x + dx, y + dy, StoneLight * share);
                        }
                }
        }

        private static bool IsStone(int x, int y, int type)
        {
            Tile tile = Main.tile[x, y];
            return tile.TileType == type && tile.HasTile;
        }

        private static void Raise(LightMap map, Rectangle area, int x, int y, Vector3 light)
            => map[x - area.X, y - area.Y] = Vector3.Max(map[x - area.X, y - area.Y], light);
    }
}
