using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.IO;
using Terraria.ModLoader;
using Terraria.Utilities;
using Terraria.WorldBuilding;

namespace SoADev.Common.Systems
{
    // Большое лавовое озеро в Преисподней — место боя с лавовым червём, есть в каждом мире.
    //
    //     берег \      / остров \      / большой остров \      / остров \      / берег
    //            \ лава /          \ лава /                \ лава /          \ лава /
    //
    // Острова — вершины скал, что книзу расширяются; между ними глубокие клинья лавы без дна и камней.
    // Размеры подогнаны под бой: с любого острова лава есть с обеих сторон на расстоянии броска и
    // прыжка червя, клин глубже его самого, а над озером открытое небо.
    //
    // Строится сразу после ванильной Преисподней, чтобы горшки, горны и прочее легли уже на острова;
    // LavaLairFillPass в конце доливает лаву до ровного зеркала
    public class LavaLairPass : GenPass
    {
        private const int ShoreFlat = 9, Rim = 9;           // ровный берег и край, что держит соседнюю лаву
        private const int Shore = ShoreFlat + Rim;
        private const int MinChasm = 21, MaxChasm = 25;     // ширина клина лавы у поверхности
        private const int ChasmCount = 4;
        private const int MinDepth = 46, MaxDepth = 70;
        private const int BottomMargin = 26;                // клин не достаёт до дна мира
        private const float ChasmCurve = 1.7f;              // у поверхности стены почти отвесные, сходятся ниже
        private const int TipSway = 5;
        private const int MinIsland = 14, MaxIsland = 18, MainIsland = 23;
        private const int MaxWidth = Shore * 2 + MaxChasm * ChasmCount + MaxIsland * 2 + MainIsland;
        private const int Air = 44;
        private const int GroundAbove = 3;                  // берега и острова над лавой
        private const int BedThickness = 5, BedWobble = 7;
        private const int LowestSurface = 100, HighestSurface = 124;  // от дна мира
        private const int WallWobble = 4;

        private const int EdgeMargin = 120;
        private const int SiteStep = 6;
        private const int CrowdCost = 400;                  // чужой блок важнее расстояния до выбранного места
        private const int HellstoneVeins = 4;
        private const int PocketTries = 60;                 // пузыри лавы в толще скал
        private const int PocketFrom = 14, PocketWall = 3;

        private const int RimLook = 24;                     // так далеко за валом ищем лаву выше берега
        private const int RimLookUp = 16;
        private const int RimAbove = 2;
        private const int SkirtWidth = 24;

        // Клин лавы: границы на каждой глубине, от левого края озера
        private sealed class Chasm
        {
            public int[] Left, Right;
            public int Depth => Left.Length;

            public bool Holds(int across, int depth)
                => depth >= 0 && depth < Depth && across >= Left[depth] && across < Right[depth];
        }

        private readonly record struct Island(int From, int Width);

        public LavaLairPass(string name, float loadWeight) : base(name, loadWeight)
        {
        }

        private static int LayOut(UnifiedRandom rand, int deepest, List<Chasm> chasms, List<Island> islands)
        {
            int[] sizes = [rand.Next(MinIsland, MaxIsland + 1), MainIsland, rand.Next(MinIsland, MaxIsland + 1)];
            int x = Shore;
            for (int i = 0; i < ChasmCount; i++)
            {
                int width = rand.Next(MinChasm, MaxChasm + 1);
                chasms.Add(Cleave(rand, x, width, Math.Min(rand.Next(MinDepth, MaxDepth + 1), deepest)));
                x += width;
                if (i >= sizes.Length)
                    continue;
                islands.Add(new Island(x, sizes[i]));
                x += sizes[i];
            }
            return x + Shore;
        }

        private static Chasm Cleave(UnifiedRandom rand, int from, int width, int depth)
        {
            var chasm = new Chasm { Left = new int[depth], Right = new int[depth] };
            float tip = from + width / 2f + rand.NextFloat(-TipSway, TipSway);
            float leftRagged = 0f, rightRagged = 0f;
            for (int d = 0; d < depth; d++)
            {
                float closed = MathF.Pow(d / (float)depth, ChasmCurve);
                leftRagged = MathHelper.Clamp(leftRagged + rand.NextFloat(-0.6f, 0.6f), -1.2f, 1.2f);
                rightRagged = MathHelper.Clamp(rightRagged + rand.NextFloat(-0.6f, 0.6f), -1.2f, 1.2f);
                float ragged = Math.Min(d / 6f, 1f);
                chasm.Left[d] = (int)MathF.Round(MathHelper.Lerp(from, tip, closed) + leftRagged * ragged);
                chasm.Right[d] = Math.Max(chasm.Left[d] + 1, (int)MathF.Round(MathHelper.Lerp(from + width, tip, closed) + rightRagged * ragged));
            }
            return chasm;
        }

        protected override void ApplyPass(GenerationProgress progress, GameConfiguration configuration)
        {
            progress.Message = Terraria.Localization.Language.GetTextValue("Mods.SoADev.WorldGen.LavaLake");
            int left = FindSite();
            int surface = NaturalLevel(left, MaxWidth);
            var chasms = new List<Chasm>();
            var islands = new List<Island>();
            int width = LayOut(WorldGen.genRand, Main.maxTilesY - BottomMargin - surface, chasms, islands);
            int depth = 0;
            foreach (Chasm chasm in chasms)
                depth = Math.Max(depth, chasm.Depth);

            int leftRim = RimTop(left, -1, surface), rightRim = RimTop(left + width - 1, 1, surface);
            Carve(left, width, surface, Math.Min(leftRim, rightRim));
            Build(left, width, surface, depth, chasms, islands, leftRim, rightRim);
            Pockets(left, width, surface, depth);
            Veins(left, surface, islands);
            Skirt(left - 1, -1, leftRim, surface + depth);
            Skirt(left + width, 1, rightRim, surface + depth);

            LavaLairSystem.Lair = new Rectangle(left, surface - GroundAbove - 1, width, depth + GroundAbove + 1);
            GenVars.structures?.AddProtectedStructure(new Rectangle(left, surface - 12, width, depth + BedThickness + 12));
        }

        // Место без крепостей и пепельного леса; если такого нет — где их меньше всего
        private static int FindSite()
        {
            int from = EdgeMargin, to = Main.maxTilesX - EdgeMargin - MaxWidth;
            int wanted = WorldGen.genRand.Next(from, to);
            var crowd = new int[Main.maxTilesX + 1];
            for (int x = 0; x < Main.maxTilesX; x++)
                crowd[x + 1] = crowd[x] + ForeignIn(x);

            int best = wanted;
            long least = long.MaxValue;
            for (int x = from; x < to; x += SiteStep)
            {
                if (UnderCrag(x))
                    continue;
                long cost = (long)(crowd[x + MaxWidth + WallWobble] - crowd[x - WallWobble]) * CrowdCost + Math.Abs(x - wanted);
                if (cost >= least)
                    continue;
                least = cost;
                best = x;
            }
            return best;
        }

        // Серные утёсы Calamity встают после нас и стирают пятую часть Преисподней со стороны данжа
        private static bool UnderCrag(int left)
        {
            if (!ModLoader.HasMod("CalamityMod"))
                return false;
            int taken = Main.maxTilesX / 5 + 25 + SkirtWidth;
            return GenVars.dungeonSide < 0 ? left < taken : left + MaxWidth > Main.maxTilesX - taken;
        }

        // Озеро стоит вровень с тем, что вокруг: ни ямы, ни холма
        private static int NaturalLevel(int left, int width)
        {
            var tops = new List<int>();
            for (int x = left; x < left + width; x += 2)
            {
                int y = Main.maxTilesY - HighestSurface - 26;
                while (y < Main.maxTilesY - LowestSurface && !Main.tile[x, y].HasTile && Main.tile[x, y].LiquidAmount == 0)
                    y++;
                tops.Add(y);
            }
            tops.Sort();
            return Math.Clamp(tops[tops.Count / 2] + GroundAbove, Main.maxTilesY - HighestSurface, Main.maxTilesY - LowestSurface);
        }

        private static int ForeignIn(int x)
        {
            int count = 0;
            for (int y = Main.maxTilesY - 200; y < Main.maxTilesY - 20; y++)
            {
                Tile tile = Main.tile[x, y];
                if (tile.HasTile && tile.TileType is not (TileID.Ash or TileID.Hellstone or TileID.Stone or TileID.Obsidian or TileID.Dirt or TileID.Silt)
                    || tile.WallType is WallID.HellstoneBrickUnsafe or WallID.ObsidianBrickUnsafe)
                    count++;
            }
            return count;
        }

        private static void Carve(int left, int width, int surface, int rimTop)
        {
            int leftWobble = 0, rightWobble = 0, roof = 0;
            for (int y = surface - Air; y < surface; y++)
            {
                leftWobble = Math.Clamp(leftWobble + WorldGen.genRand.Next(-1, 2), 0, WallWobble);
                rightWobble = Math.Clamp(rightWobble + WorldGen.genRand.Next(-1, 2), 0, WallWobble);
                bool overRim = y < rimTop;      // ниже вала соседнюю лаву не трогаем
                int from = overRim ? left - leftWobble : left;
                int to = overRim ? left + width + rightWobble : left + width;
                for (int x = from; x < to; x++)
                    if (y >= surface - Air + 8 || y >= RoofAt(Math.Min(x - left, left + width - x), surface, ref roof))
                        Clear(x, y);
            }
        }

        // Свод к краям ниже: пещера, а не коробка
        private static int RoofAt(int fromEdge, int surface, ref int roof)
        {
            roof = Math.Clamp(roof + WorldGen.genRand.Next(-1, 2), 0, 3);
            return surface - Air + roof + Math.Max(0, 6 - fromEdge / 3);
        }

        private static void Clear(int x, int y)
        {
            if (!WorldGen.InWorld(x, y, 5))
                return;
            Tile tile = Main.tile[x, y];
            tile.ClearEverything();
        }

        private static void Build(int left, int width, int surface, int depth, List<Chasm> chasms, List<Island> islands, int leftRim, int rightRim)
        {
            int bump = 0, bed = 0;
            for (int across = 0; across < width; across++)
            {
                int x = left + across;
                if (across % 3 == 0)
                    bump = Math.Clamp(bump + WorldGen.genRand.Next(-1, 2), 0, 1);
                bed = Math.Clamp(bed + WorldGen.genRand.Next(-1, 2), 0, BedWobble);

                int inland = Math.Min(across, width - 1 - across);
                if (inland < Shore)
                {
                    // Берег: у лавы ровно, дальше поднимается, если снаружи лава выше
                    float climb = MathHelper.Clamp((Rim - inland) / (Rim - 3f), 0f, 1f);
                    float shore = surface - Top(Shore - 1 - inland, bump);
                    Column(x, (int)MathHelper.Lerp(shore, across < Shore ? leftRim : rightRim, climb), surface);
                }
                foreach (Island island in islands)
                    if (across >= island.From && across < island.From + island.Width)
                        Column(x, surface - Top(Math.Min(across - island.From, island.From + island.Width - 1 - across), bump), surface);

                for (int d = 0; d < depth + BedThickness + bed; d++)
                {
                    bool lava = false;
                    foreach (Chasm chasm in chasms)
                        lava |= chasm.Holds(across, d);
                    Tile tile = Main.tile[x, surface + d];
                    if (lava)
                    {
                        tile.ClearEverything();
                        Pour(x, surface + d);
                    }
                    else if (!tile.HasTile || tile.TileType is not (TileID.Ash or TileID.Hellstone))
                        Fill(x, surface + d, TileID.Ash);
                }
            }
        }

        private static void Column(int x, int top, int bottom)
        {
            for (int y = top; y < bottom; y++)
                Fill(x, y, TileID.Ash);
        }

        // Высота суши над лавой; к краям острова ниже
        private static int Top(int fromEdge, int bump)
            => fromEdge < 1 ? 1 : fromEdge < 3 ? GroundAbove - 1 : GroundAbove + bump;

        // Как везде в Преисподней, в толще скал попадается лава. До клиньев ей не дотянуться
        private static void Pockets(int left, int width, int surface, int depth)
        {
            for (int i = 0; i < PocketTries; i++)
            {
                int halfWidth = WorldGen.genRand.Next(1, 4), halfHeight = WorldGen.genRand.Next(1, 5);
                int x = left + WorldGen.genRand.Next(0, width), y = surface + WorldGen.genRand.Next(PocketFrom, depth);
                bool solid = true;
                for (int dx = -halfWidth - PocketWall; dx <= halfWidth + PocketWall && solid; dx++)
                    for (int dy = -halfHeight - PocketWall; dy <= halfHeight + PocketWall && solid; dy++)
                        solid = WorldGen.InWorld(x + dx, y + dy, 5) && Main.tile[x + dx, y + dy].HasTile;
                if (!solid)
                    continue;
                for (int dx = -halfWidth; dx <= halfWidth; dx++)
                    for (int dy = -halfHeight; dy <= halfHeight; dy++)
                    {
                        float away = new Vector2(dx / (halfWidth + 0.5f), dy / (halfHeight + 0.5f)).Length();
                        if (away > WorldGen.genRand.NextFloat(0.75f, 1.05f))
                            continue;
                        Clear(x + dx, y + dy);
                        Pour(x + dx, y + dy);
                    }
            }
        }

        // Снаружи скала берега книзу тоже расширяется
        private static void Skirt(int from, int side, int rimTop, int bottom)
        {
            float top = rimTop + 1;
            for (int i = 0; i < SkirtWidth && top < bottom; i++)
            {
                int x = from + side * i;
                for (int y = (int)top; y < bottom && WorldGen.InWorld(x, y, 5); y++)
                    if (!Main.tile[x, y].HasTile)
                        Fill(x, y, TileID.Ash);
                top += WorldGen.genRand.NextFloat(1f, 3f) + i * 0.25f;
            }
        }

        // Верх вала: чуть выше лавы, что стоит снаружи
        private static int RimTop(int edge, int side, int surface)
        {
            int level = surface - GroundAbove, top = level;
            for (int i = 1; i <= RimLook; i++)
                for (int y = surface - RimLookUp; y < top; y++)
                    if (WorldGen.InWorld(edge + side * i, y, 5) && Main.tile[edge + side * i, y].LiquidAmount > 0)
                        top = y;
            return top < level ? top - RimAbove : level;
        }

        // Лава за валом после генерации могла подняться — вал досыпается
        internal static void RaiseRims(Rectangle lair)
        {
            int surface = Basin(lair).Top;
            foreach (int side in (int[])[-1, 1])
            {
                int edge = side < 0 ? lair.Left : lair.Right - 1;
                int top = RimTop(edge, side, surface) + 1;
                for (int i = 0; i < 3; i++)
                    for (int y = top; y < surface && !Main.tile[edge - side * i, y].HasTile; y++)
                        Fill(edge - side * i, y, TileID.Ash);
            }
        }

        private static void Veins(int left, int surface, List<Island> islands)
        {
            foreach (Island island in islands)
                for (int i = 0; i < HellstoneVeins; i++)
                {
                    int x = left + island.From + WorldGen.genRand.Next(2, island.Width - 2);
                    int y = surface + WorldGen.genRand.Next(1, MinDepth);
                    WorldGen.OreRunner(x, y, WorldGen.genRand.Next(3, 5), WorldGen.genRand.Next(3, 6), TileID.Hellstone);
                }
        }

        private static void Fill(int x, int y, ushort type)
        {
            Tile tile = Main.tile[x, y];
            tile.ClearEverything();
            tile.HasTile = true;
            tile.TileType = type;
        }

        internal static void Pour(int x, int y)
        {
            Tile tile = Main.tile[x, y];
            tile.LiquidType = LiquidID.Lava;
            tile.LiquidAmount = byte.MaxValue;
        }

        // Столбцы лавы вместе с сушей посередине
        internal static Rectangle Basin(Rectangle lair)
            => new(lair.X + Shore, lair.Y + GroundAbove + 1, lair.Width - Shore * 2, lair.Height - GroundAbove - 1);

        // Над зеркалом столько блоков без капель лавы
        internal const int OpenAbove = 30;
    }

    // Ванильные проходы после озера могли его осушить, залить выше берегов или закрыть сверху
    public class LavaLairFillPass : GenPass
    {
        public LavaLairFillPass(string name, float loadWeight) : base(name, loadWeight)
        {
        }

        protected override void ApplyPass(GenerationProgress progress, GameConfiguration configuration)
        {
            Rectangle lair = LavaLairSystem.Lair;
            if (lair == Rectangle.Empty)
                return;
            Rectangle basin = LavaLairPass.Basin(lair);
            LavaLairPass.RaiseRims(lair);
            for (int x = lair.Left; x < lair.Right; x++)
            {
                for (int y = basin.Top - LavaLairPass.OpenAbove; y < basin.Top; y++)
                {
                    Tile tile = Main.tile[x, y];
                    tile.LiquidAmount = 0;
                }
                if (x < basin.Left || x >= basin.Right)
                    continue;
                for (int y = basin.Top; y < basin.Bottom; y++)
                    if (!Main.tile[x, y].HasTile)
                        LavaLairPass.Pour(x, y);
            }
        }
    }
}
