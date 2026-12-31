using System;
using Microsoft.Xna.Framework;
using ReLogic.Utilities;
using Terraria;
using Terraria.ID;
using Terraria.IO;
using Terraria.ModLoader;
using Terraria.WorldBuilding;
using SoADev.Common.Utils;
using SoADev.Content.Items.Consumables.Keys;
using SoADev.Content.Tiles.Furniture.Sets;

namespace SoADev.Common.Systems
{
    // Эфириевый грот: полость из эфириевых блоков в пещерах между Ничьим берегом и серединой
    // мира. Посередине святилище, в его сундуке ключ от Врат камеры с мерцанием (ShimmerVaultPass).
    //
    // Два пасса. Первый выбирает место и бронирует его. Он стоит после храма ящеров, ульев
    // и святилищ джунглей: храм чужих броней не проверяет, и место, занятое до него,
    // оказывалось у него внутри. Второй вырезает грот в самом конце: ванильная чистка Эфира
    // (внутри Final Cleanup) сносит эфириевые блоки в 120 тайлах от GenVars.shimmerPosition,
    // и построенное раньше не дожило бы
    public class AetherGrottoSitePass : GenPass
    {
        private const float MinShoreShare = 0.19f;   // ближе к краю мира лежит Ничей берег
        private const float MaxShoreShare = 0.45f;
        private const float DepthShare = 0.5f;       // верхняя половина пещерного слоя
        private const float WideMaxShoreShare = 0.6f;   // запасная зона, если в обычной тесно
        private const int BelowRockLayer = 60;
        private const int AboveUnderworld = 400;
        private const int Tries = 6000;
        private const int EnoughSites = 150;
        private const int SitePadding = 14;

        public static Point Center { get; private set; }

        // Место от прошлой генерации не должно достаться новому миру
        internal static void Reset() => Center = Point.Zero;

        public AetherGrottoSitePass(string name, float loadWeight) : base(name, loadWeight)
        {
        }

        protected override void ApplyPass(GenerationProgress progress, GameConfiguration configuration)
        {
            if (!TryFindSite(MaxShoreShare, DepthShare, out Rectangle site)
                && !TryFindSite(WideMaxShoreShare, 1f, out site))
            {
                // Ключ останется в рецепте и у Скитальца: лучше так, чем грот поверх чужого
                SoALog.Info("AetherGrotto", "свободного места нет, грота в этом мире не будет");
                GenVars.shimmerPosition = SolidPoint();
                return;
            }

            Center = site.Center;
            GenVars.structures.AddProtectedStructure(site, SitePadding);
            // Ванильная чистка идёт от этой точки вниз по пустоте и заливает её мерцанием,
            // поэтому точка обязана лежать в сплошной породе
            GenVars.shimmerPosition = new Vector2D(Center.X, Center.Y);
            for (int x = site.Left; x < site.Right; x++)
            {
                for (int y = site.Top; y < site.Bottom; y++)
                {
                    // Меньше будущего грота: иначе вокруг эфирия виден ровный каменный овал
                    if (AetherGrottoPass.Ellipse(x - Center.X, y - Center.Y, AetherGrottoPass.HalfWidth, AetherGrottoPass.HalfHeight) < 1f)
                        GenTiles.PlaceSolid(x, y, TileID.Stone);
                }
            }
        }

        // Из свободных мест берём то, где меньше всего пустоты: грот не должен
        // перегораживать пещеры. CanPlace отсеивает храм, данж, ульи и сундуки
        private static bool TryFindSite(float maxShoreShare, float depthShare, out Rectangle best)
        {
            best = default;
            int leastOpen = int.MaxValue;
            for (int attempt = 0, found = 0; attempt < Tries && found < EnoughSites; attempt++)
            {
                Rectangle site = RandomSite(maxShoreShare, depthShare);
                if (site.Intersects(GenVars.UndergroundDesertLocation) || !GenVars.structures.CanPlace(site, SitePadding))
                    continue;

                found++;
                int open = OpenTiles(site);
                if (open >= leastOpen)
                    continue;
                leastOpen = open;
                best = site;
            }
            return leastOpen != int.MaxValue;
        }

        private static int OpenTiles(Rectangle site)
        {
            int open = 0;
            for (int x = site.Left; x < site.Right; x++)
            {
                for (int y = site.Top; y < site.Bottom; y++)
                {
                    if (!GenTiles.IsSolid(x, y))
                        open++;
                }
            }
            return open;
        }

        // Чистка Эфира идёт в любом случае, и ей нужна сплошная порода
        private static Vector2D SolidPoint()
        {
            int x = Main.maxTilesX / 2, y = (int)Main.rockLayer + BelowRockLayer;
            while (y < Main.maxTilesY - AboveUnderworld && !(GenTiles.IsSolid(x, y) && GenTiles.IsSolid(x, y + 1)))
                y++;
            return new Vector2D(x, y);
        }

        private static Rectangle RandomSite(float maxShoreShare, float depthShare)
        {
            int halfWidth = AetherGrottoPass.OuterHalfWidth, halfHeight = AetherGrottoPass.OuterHalfHeight;
            int fromShore = WorldGen.genRand.Next((int)(Main.maxTilesX * MinShoreShare), (int)(Main.maxTilesX * maxShoreShare));
            bool shoreOnLeft = GenVars.dungeonSide > 0;   // Ничей берег всегда напротив данжа
            int x = shoreOnLeft ? fromShore : Main.maxTilesX - fromShore;

            int top = (int)Main.rockLayer + BelowRockLayer + halfHeight;
            int bottom = Main.maxTilesY - AboveUnderworld;
            int limit = Math.Max(top + 1, top + (int)((bottom - top) * depthShare));
            int y = WorldGen.genRand.Next(top, limit);
            return new Rectangle(x - halfWidth, y - halfHeight, halfWidth * 2 + 1, halfHeight * 2 + 1);
        }
    }

    public class AetherGrottoPass : GenPass
    {
        internal const int HalfWidth = 44;
        internal const int HalfHeight = 24;
        private const int CrustThickness = 8;
        private const int NoiseMargin = 9;
        public const int OuterHalfWidth = HalfWidth + CrustThickness + NoiseMargin;
        public const int OuterHalfHeight = HalfHeight + CrustThickness + NoiseMargin;

        private const float EdgeNoise = 0.45f;
        private const float FloorShare = 0.55f;       // пол выше, чем низ эллипса: чаша пологая
        private const float FloorWave = 4f;            // неровность пола, у святилища гаснет
        private const float SpikeThreshold = 0.56f;
        private const float SpikeHeight = 45f;
        private const int MaxSpike = 9;
        private const float WallPatchThreshold = 0.42f;

        private const int ShrineHalfWidth = 7;
        private const int ShrineClearance = 11;       // вокруг святилища нет шипов
        private const int ShrineHeight = 7;           // от пола до крыши
        private const int PillarOffset = 5;

        private const int TunnelMaxLength = 110;
        private const int TunnelHalfHeight = 2;
        private const int LiquidMargin = 5;

        private const int ChNoise = 961;
        private const int ChSpikes = 967;
        private const int ChWalls = 971;
        private const int ChTunnel = 977;

        private const int AetherTorchStyle = 23;

        public AetherGrottoPass(string name, float loadWeight) : base(name, loadWeight)
        {
        }

        protected override void ApplyPass(GenerationProgress progress, GameConfiguration configuration)
        {
            progress.Message = Terraria.Localization.Language.GetTextValue("Mods.SoADev.WorldGen.Aetherium");
            Point center = AetherGrottoSitePass.Center;
            if (center == Point.Zero)
            {
                SoALog.Info("AetherGrotto", "места нет, пропускаем");
                return;
            }

            CarveCave(center);
            int floorY = center.Y + (int)(HalfHeight * FloorShare) - 1;
            DigTunnel(center, floorY, -1);
            DigTunnel(center, floorY, 1);
            bool chest = BuildShrine(center.X, floorY);

            int reach = TunnelMaxLength + OuterHalfWidth;
            DrainShimmer(center, reach);
            WorldGen.RangeFrame(center.X - reach, center.Y - OuterHalfHeight * 2, center.X + reach, center.Y + OuterHalfHeight * 2);
            SoALog.Info("AetherGrotto", $"грот: {center.X},{center.Y}, сундук с ключом {(chest ? "стоит" : "НЕ ВСТАЛ")}");
        }

        // Ванильная чистка Эфира льёт мерцание из центра места, если там оказалась пустота.
        // Мерцание бывает только в камере под Ничьим берегом
        private static void DrainShimmer(Point center, int reach)
        {
            for (int x = center.X - reach; x <= center.X + reach; x++)
            {
                for (int y = center.Y - OuterHalfHeight * 2; y <= center.Y + OuterHalfHeight * 2; y++)
                {
                    if (!GenTiles.InBounds(x, y))
                        continue;
                    Tile tile = Main.tile[x, y];
                    if (tile.LiquidAmount == 0 || tile.LiquidType != LiquidID.Shimmer)
                        continue;
                    tile.LiquidAmount = 0;
                    tile.LiquidType = LiquidID.Water;
                }
            }
        }

        // Меньше 1 — внутри
        internal static float Ellipse(float dx, float dy, float halfWidth, float halfHeight)
            => MathF.Sqrt(dx * dx / (halfWidth * halfWidth) + dy * dy / (halfHeight * halfHeight));

        private static void CarveCave(Point center)
        {
            for (int dx = -OuterHalfWidth; dx <= OuterHalfWidth; dx++)
            {
                int x = center.X + dx;
                // Свод — эллипс, пол — та же чаша, срезанная почти ровно
                bool nearShrine = Math.Abs(dx) <= ShrineClearance;
                int stalactite = nearShrine ? 0 : SpikeAt(x, ChSpikes);
                float wave = TideNoise.SmoothStep(ShrineClearance, ShrineClearance + 8, Math.Abs(dx));
                int floorRise = nearShrine ? 0
                    : SpikeAt(x, ChSpikes + 3) / 2 + (int)(TideNoise.Signed(x * 0.09f, ChSpikes + 5, 2) * FloorWave * wave);

                for (int dy = -OuterHalfHeight; dy <= OuterHalfHeight; dy++)
                {
                    int y = center.Y + dy;
                    if (!GenTiles.InBounds(x, y))
                        continue;

                    float noise = (TideNoise.Fbm(x * 0.07f, y * 0.07f, ChNoise, 3) - 0.5f) * EdgeNoise;
                    if (Ellipse(dx, dy, HalfWidth + CrustThickness, HalfHeight + CrustThickness) + noise >= 1f)
                        continue;

                    bool hollow = dy + floorRise < HalfHeight * FloorShare
                        && Ellipse(dx, dy, HalfWidth, HalfHeight) + noise < 1f
                        && Ellipse(dx, dy - stalactite, HalfWidth, HalfHeight) + noise < 1f;
                    Tile tile = Main.tile[x, y];
                    if (hollow)
                    {
                        tile.ClearEverything();
                        if (TideNoise.Fbm(x * 0.09f, y * 0.09f, ChWalls, 2) > WallPatchThreshold)
                            tile.WallType = WallID.ShimmerBlockWall;
                    }
                    else
                    {
                        tile.ResetToType(TileID.ShimmerBlock);
                        tile.LiquidAmount = 0;
                    }
                }
            }
        }

        private static int SpikeAt(int x, int channel)
            => (int)Math.Clamp((TideNoise.Fbm(x * 0.23f, channel, 2) - SpikeThreshold) * SpikeHeight, 0f, MaxSpike);

        // Ход от стенки грота до ближайшей пещеры. Не нашлась — остаётся тупик,
        // и эфирий в нём виден тому, кто копает рядом
        private static void DigTunnel(Point center, int floorY, int side)
        {
            int startX = center.X + side * (HalfWidth - 8);
            for (int step = 0; step < TunnelMaxLength; step++)
            {
                int x = startX + side * step;
                int y = floorY - TunnelHalfHeight - (int)(TideNoise.Signed(step * 0.045f, ChTunnel + side, 2) * Math.Min(step, 30) * 0.5f);
                bool outside = step > OuterHalfWidth - HalfWidth + 10;
                if (outside && (ObstacleNear(x + side * LiquidMargin, y) || !Main.tile[x + side, y].HasTile))
                    return;

                for (int dy = -TunnelHalfHeight; dy <= TunnelHalfHeight; dy++)
                    DigTile(x, y + dy);
            }
        }

        // Жидкость или чужая постройка: храм, данж, улей
        private static bool ObstacleNear(int x, int y)
        {
            for (int dx = -LiquidMargin; dx <= LiquidMargin; dx++)
            {
                for (int dy = -LiquidMargin - TunnelHalfHeight; dy <= LiquidMargin + TunnelHalfHeight; dy++)
                {
                    if (!GenTiles.InBounds(x + dx, y + dy))
                        continue;
                    Tile tile = Main.tile[x + dx, y + dy];
                    if (tile.LiquidAmount > 0 || tile.HasTile && !Main.tileFrameImportant[tile.TileType]
                        && !TileID.Sets.GeneralPlacementTiles[tile.TileType])
                        return true;
                }
            }
            return false;
        }

        // Мебель, сундуки и то, на чём они стоят, не трогаем
        private static void DigTile(int x, int y)
        {
            if (!GenTiles.InBounds(x, y) || !GenTiles.InBounds(x, y - 1))
                return;
            Tile tile = Main.tile[x, y];
            Tile above = Main.tile[x, y - 1];
            if (!tile.HasTile || Main.tileFrameImportant[tile.TileType] || !TileID.Sets.GeneralPlacementTiles[tile.TileType]
                || above.HasTile && Main.tileFrameImportant[above.TileType])
                return;
            tile.ClearTile();
        }

        // Открытая беседка из эфириевого кирпича: помост, две колонны, крыша, сундук и факелы.
        // floorY — нижний пустой ряд грота
        private static bool BuildShrine(int centerX, int floorY)
        {
            int roofY = floorY - ShrineHeight;
            for (int dx = -ShrineHalfWidth; dx <= ShrineHalfWidth; dx++)
            {
                int x = centerX + dx;
                for (int y = roofY - 2; y <= floorY; y++)
                    GenTiles.Clear(x, y);
                for (int y = floorY + 1; y <= floorY + 2; y++)
                    GenTiles.PlaceSolid(x, y, TileID.ShimmerBrick);

                int offset = Math.Abs(dx);
                if (offset <= ShrineHalfWidth - 1)
                    GenTiles.PlaceSolid(x, roofY, TileID.ShimmerBrick);
                if (offset <= PillarOffset - 1)
                    GenTiles.PlaceSolid(x, roofY - 1, TileID.ShimmerBrick);

                for (int y = roofY + 1; y <= floorY; y++)
                {
                    if (offset == PillarOffset)
                        GenTiles.PlaceSolid(x, y, TileID.ShimmerBrick);
                    else if (offset < PillarOffset)
                        GenTiles.SetWall(x, y, WallID.ShimmerBrickWall);
                }
            }

            // Проходы сквозь колонны: иначе беседка — закрытая коробка
            for (int y = floorY - 2; y <= floorY; y++)
            {
                GenTiles.Clear(centerX - PillarOffset, y, WallID.ShimmerBrickWall);
                GenTiles.Clear(centerX + PillarOffset, y, WallID.ShimmerBrickWall);
            }

            foreach (int dx in new[] { -3, 3 })
                WorldGen.PlaceTile(centerX + dx, roofY + 3, TileID.Torches, true, true, -1, AetherTorchStyle);

            int index = WorldGen.PlaceChest(centerX, floorY, (ushort)FurnitureSets.Aetherium.TileType(FurnitureKind.Chest));
            if (index < 0)
                return false;
            FillChest(Main.chest[index]);
            return true;
        }

        private static void FillChest(Chest chest)
        {
            var fill = new ChestFill(chest);
            fill.Add(ModContent.ItemType<AetherKey>());
            fill.Add(ItemID.ShimmerTorch, WorldGen.genRand.Next(15, 31));
            fill.Add(ItemID.HealingPotion, WorldGen.genRand.Next(3, 6));
            fill.Add(ItemID.SpelunkerPotion, WorldGen.genRand.Next(1, 3));
            fill.Add(ItemID.GoldCoin, WorldGen.genRand.Next(2, 5));
        }
    }
}
