using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.IO;
using Terraria.ModLoader;
using Terraria.WorldBuilding;
using SoADev.Common.Utils;

namespace SoADev.Common.Systems.JungleLake
{
    // Озеро в джунглях вместе с деревней: авторская постройка (VillageBlueprint) ставится целиком,
    // а проход ищет ей ровный участок, расчищает небо над ним и сводит рельеф за краями к её берегам.
    // Без сведения озеро стояло бы в прямоугольной траншее с отвесными стенками. Дома, сундуки
    // и замки — дело следующего прохода (FishingVillagePass).
    //
    // Вода здесь обычная джунглевая, к Ничьему берегу озеро не относится — это отдельная локация.
    // В дне бьёт родник — по лору это отросток Разлома, через который озеро «дышит»
    // (Docs/JungleVillageConcept.md). В постройке его нет: жерло роет код под самым глубоким местом
    public class JungleLakePass : GenPass
    {
        // Сколько столбцов за краем озера уходит на сведение рельефа к уровню берега: не меньше и не больше
        private const int BankBlendColumns = 30;
        private const int MaxBankBlend = 110;
        private const int BankCalm = 4;            // столько столбцов вокруг конца склона смотрим, ровно ли там
        private const int BankCrust = 3;
        private const float BankSlope = 0.45f;     // круче склон не делаем, если есть куда его тянуть
        private const float BankWave = 3f;
        private const int BankNoise = 1501;
        private const int EdgeMixDepth = 13;       // на столько вглубь постройки заходит старая порода
        private const int CaveFillReach = 11;      // и на столько наружу засыпаются срезанные пещеры
        private const int SpringDepth = 10;        // глубина жерла родника ниже дна
        private const int SpringLining = 2;
        private const float MinJungleShare = 0.75f;
        private const float PoorJungleShare = 0.5f;   // последняя попытка: край джунглей лучше, чем мир без деревни
        private const float CenterPullPerTile = 0.06f;
        private const int TreePadHalfWidth = 2;    // ванильному дереву нужна ровная площадка 5 тайлов
        private const int MinTreeSpacing = 6;
        private const int MaxTreeSpacing = 10;
        private const int SearchRadius = 700;
        private const int CanopyGap = 6;           // столько неба оставляем над верхушкой дерева деревни
        private const int SearchStep = 6;
        // Разброс высот в 18 тайлов джунгли не выдерживают: на 150 столбцов холмов
        // его не бывает, и участок не находился вообще. Ровность теперь предпочтение,
        // а не пропуск: берег всё равно выравнивается под один уровень
        private const int MaxSurfaceSpread = 44;
        // За краями постройки снимаем вверх с запасом: берег ровняется по медиане, и холм
        // над ней может подниматься на весь допустимый разброс высот
        private const int ClearAboveHeight = 64;

        private static bool[] _anyTile;

        private const int ReedMaxDepth = 5;        // мель под камыш, глубже — кувшинки

        // Почему участок не подошёл. Нужно только для диагностики в логе
        private enum RejectReason
        {
            None,
            NoGround,
            OutOfBounds,
            Structure,
            Layer,
            NotJungle,
            SkyIsland
        }

        private readonly Mod _mod;

        // Куда встала постройка; Empty — деревни в мире нет. Нужно следующему проходу
        internal static Rectangle VillageArea { get; private set; }

        public JungleLakePass(string name, float loadWeight, Mod mod) : base(name, loadWeight)
        {
            _mod = mod;
        }

        protected override void ApplyPass(GenerationProgress progress, GameConfiguration configuration)
        {
            progress.Message = Terraria.Localization.Language.GetTextValue("Mods.SoADev.WorldGen.JungleLake");
            VillageArea = Rectangle.Empty;

            VillageBlueprint village = VillageBlueprint.Load(_mod);
            if (village == null)
            {
                SoALog.Info("JungleLake", $"постройки {VillageBlueprint.StructureName} нет или в ней нет воды");
                return;
            }

            // Сначала ровный участок в самих джунглях, потом любой в джунглях, потом хотя бы на краю
            if (!TryChooseSite(village, MaxSurfaceSpread, MinJungleShare, out int leftX, out int waterTopY)
                && !TryChooseSite(village, int.MaxValue, MinJungleShare, out leftX, out waterTopY)
                && !TryChooseSite(village, int.MaxValue, PoorJungleShare, out leftX, out waterTopY))
            {
                SoALog.Info("JungleLake", $"участок не найден: центр джунглей x={GenVars.jungleOriginX}");
                return;
            }

            int length = village.Width;
            int rightX = leftX + length - 1;
            int topY = waterTopY - village.WaterRow;

            // Постройка не прямоугольная: холм, оставшийся вне её маски, повис бы между домами
            for (int x = leftX; x <= rightX; x++)
                ClearAbove(x, waterTopY, village.WaterRow + CanopyGap);

            VillageArea = new Rectangle(leftX, topY, length, village.Data.Height);
            ushort[] before = NaturalRockIn(VillageArea);
            StructureIO.Place(village.Data, leftX, topY);

            var cuts = new Queue<CaveCut>();
            int leftReach = BlendBank(leftX, -1, topY + village.LeftBankRow, cuts);
            int rightReach = BlendBank(rightX, 1, topY + village.RightBankRow, cuts);
            SoftenUndergroundEdges(VillageArea, before);
            CloseCutCaves(VillageArea, cuts);
            LevelWater(leftX, rightX, waterTopY, out int waterLeft, out int waterRight);
            CarveSpring(leftX, rightX, waterTopY, VillageArea.Bottom, out int springX, out int springBottomY);
            int deepestY = PlantWater(leftX, rightX, waterTopY, VillageArea.Bottom, springX);
            PlantShoreTrees(leftX, -1, leftReach);
            PlantShoreTrees(rightX, 1, rightReach);
            // После деревьев: площадки под них тоже кладут траву
            int left = leftX - leftReach - MaxTreeSpacing, right = rightX + rightReach + MaxTreeSpacing;
            MuddyBuriedGrass(left, right, topY, VillageArea.Bottom + CaveFillReach);

            JungleLakeWorldData.LeftX = waterLeft;
            JungleLakeWorldData.RightX = waterRight;
            JungleLakeWorldData.WaterTopY = waterTopY;
            JungleLakeWorldData.BedY = deepestY;
            JungleLakeWorldData.SpringX = springX;
            JungleLakeWorldData.SpringY = springBottomY;

            WorldGen.RangeFrame(left, topY - CanopyGap, right, VillageArea.Bottom + CaveFillReach + 2);
            SoALog.Info("JungleLake",
                $"озеро: x={waterLeft}..{waterRight}, зеркало y={waterTopY}, дно y={deepestY}, родник=({springX}, {springBottomY}), "
                + $"склоны {leftReach} и {rightReach}");
        }

        // Ищем ровный участок джунглей: чем меньше разброс высот, тем меньше
        // придётся ломать под ровное зеркало воды
        private static bool TryChooseSite(VillageBlueprint village, int maxSpread, float jungleShare,
            out int leftX, out int waterTopY)
        {
            leftX = -1;
            waterTopY = 0;

            int length = village.Width;
            int origin = GenVars.jungleOriginX;
            float bestScore = float.MaxValue;

            // Счётчики отказов: без них причина неудачи не видна, а каждый прогон
            // стоит генерации мира
            var rejects = new Dictionary<RejectReason, int>();
            int windows = 0;

            for (int left = origin - SearchRadius; left <= origin + SearchRadius - length; left += SearchStep)
            {
                if (left < 120 || left + length >= Main.maxTilesX - 120)
                    continue;

                windows++;
                if (!MeasureWindow(village, left, jungleShare, out int windowWaterY, out int spread, out RejectReason reject))
                {
                    rejects[reject] = rejects.GetValueOrDefault(reject) + 1;
                    continue;
                }

                // К центру джунглей тянемся заметно: на слабой тяге выигрывал
                // ровный край джунглей, и полозера оказывалось на обычной земле
                float score = spread + Math.Abs(left + length / 2 - origin) * CenterPullPerTile;
                if (spread > maxSpread || score >= bestScore)
                    continue;

                bestScore = score;
                leftX = left;
                waterTopY = windowWaterY;
            }

            if (leftX != -1)
                return true;

            string reasons = string.Join(", ", rejects.Select(pair => $"{pair.Key}={pair.Value}"));
            SoALog.Info("JungleLake", $"при разбросе до {maxSpread} и доле джунглей {jungleShare} места нет: "
                + $"окон={windows}, отказы: {reasons}, rockLayer={(int)Main.rockLayer}");
            return false;
        }

        private static bool MeasureWindow(VillageBlueprint village, int left, float jungleShare,
            out int waterTopY, out int spread, out RejectReason reject)
        {
            waterTopY = 0;
            spread = 0;
            reject = RejectReason.None;

            int length = village.Width;
            int[] heights = new int[length];
            int min = int.MaxValue, max = int.MinValue, jungleColumns = 0;

            for (int i = 0; i < length; i++)
            {
                int x = left + i;
                int groundY = GenTiles.FindGroundTop(x);
                if (groundY == -1)
                {
                    reject = RejectReason.NoGround;
                    return false;
                }

                Tile ground = Main.tile[x, groundY];
                if (ground.TileType == TileID.Mud || ground.TileType == TileID.JungleGrass)
                    jungleColumns++;

                heights[i] = groundY;
                min = Math.Min(min, groundY);
                max = Math.Max(max, groundY);
            }

            // Поверхность гарантирует сам FindGroundTop, а от подземелья достаточно того,
            // что низ постройки не достаёт до каменного слоя
            if (max + village.RowsBelowWater >= (int)Main.rockLayer)
            {
                reject = RejectReason.Layer;
                return false;
            }

            // Джунглями считаем участок, где грязи большинство: на поверхности
            // хватает камня и проплешин, но половины мало — озеро вставало на границе
            if (jungleColumns < length * jungleShare)
            {
                reject = RejectReason.NotJungle;
                return false;
            }

            // Порог ровности проверяет вызывающий: ему нужен разброс и у тех участков,
            // которые в порог не влезли, иначе запасной вариант выбрать не из чего
            spread = max - min;

            // Медиана, а не среднее: пара глубоких провалов не должна утаскивать
            // берег вниз, иначе озеро вкапывается в склон
            Array.Sort(heights);
            waterTopY = heights[length / 2] + 1;
            int top = waterTopY - village.WaterRow - CanopyGap;
            int bottom = waterTopY + village.RowsBelowWater;
            if (!GenTiles.InBounds(left - BankBlendColumns, top)
                || !GenTiles.InBounds(left + length + BankBlendColumns, bottom))
            {
                reject = RejectReason.OutOfBounds;
                return false;
            }
            if (HitsStructure(left, length, top, bottom))
            {
                reject = RejectReason.Structure;
                return false;
            }

            // Чужие постройки участок отменяют, а вода и стены нет: лужи и джунглевый фон тут норма,
            // чаша всё равно ложится поверх. Дерево деревни высокое — парящий остров тоже отказ
            for (int x = left; x < left + length; x++)
            {
                for (int y = top; y < bottom; y++)
                {
                    Tile probe = Main.tile[x, y];
                    if (!probe.HasTile)
                        continue;
                    if (IsProtected(probe))
                    {
                        reject = RejectReason.Structure;
                        return false;
                    }
                    if (GenTiles.IsSkyIslandBlock(probe.TileType))
                    {
                        reject = RejectReason.SkyIsland;
                        return false;
                    }
                }
            }
            return true;
        }

        // Постройки, занявшие место в общей карте генерации (мастерская белок из Fargo's Souls):
        // IsProtected узнаёт только сундуки и храм, а стены чужого дома приняла бы за землю
        private static bool HitsStructure(int left, int length, int top, int bottom)
        {
            if (GenVars.structures == null)
                return false;
            _anyTile ??= TileID.Sets.Factory.CreateBoolSet(true);
            return !GenVars.structures.CanPlace(new Rectangle(left - BankBlendColumns, top,
                length + BankBlendColumns * 2, bottom - top), _anyTile);
        }

        // Постройка снята с живого мира, и верхний ряд воды в ней налит не до края, по обе стороны
        // дерева по-разному. Доливаем: зеркало одно на всё озеро. Заодно меряем его края
        private static void LevelWater(int leftX, int rightX, int waterTopY, out int waterLeft, out int waterRight)
        {
            waterLeft = rightX;
            waterRight = leftX;
            for (int x = leftX; x <= rightX; x++)
            {
                Tile tile = Main.tile[x, waterTopY];
                if (tile.LiquidAmount == 0)
                    continue;
                tile.LiquidAmount = 255;
                waterLeft = Math.Min(waterLeft, x);
                waterRight = Math.Max(waterRight, x);
            }
        }

        // Родник — узкое жерло под самым глубоким местом озера, где под дном на всю его глубину
        // один грунт: корни дерева и сваи он не режет. Из равных берём ближнее к середине.
        // Не нашлось — (0, 0), родника нет
        private static void CarveSpring(int leftX, int rightX, int waterTopY, int bottomY,
            out int springX, out int springBottomY)
        {
            springX = springBottomY = 0;
            int middle = (leftX + rightX) / 2, outer = 1 + SpringLining, bedY = 0;
            for (int x = leftX + outer; x <= rightX - outer; x++)
            {
                int bed = waterTopY + WaterDepthAt(x, waterTopY, bottomY) - 1;
                if (bed < waterTopY || bed < bedY
                    || bed == bedY && Math.Abs(x - middle) >= Math.Abs(springX - middle)
                    || !IsSoil(x - outer, bed + 2, x + outer, bed + SpringDepth + SpringLining, bottomY))
                    continue;
                springX = x;
                bedY = bed;
            }
            if (springX == 0)
                return;

            springBottomY = bedY + SpringDepth;
            for (int y = bedY + 1; y <= springBottomY; y++)
            {
                // Жерло сужается книзу: сверху три тайла, у дна два
                int halfRight = y - bedY > SpringDepth / 2 ? 0 : 1;
                for (int x = springX - 1; x <= springX + halfRight; x++)
                {
                    GenTiles.Flood(x, y);
                    Main.tile[x, y].WallType = WallID.None;
                }
            }
        }

        private static bool IsSoil(int left, int top, int right, int bottom, int limitY)
        {
            if (bottom >= limitY)
                return false;
            for (int x = left; x <= right; x++)
            {
                for (int y = top; y <= bottom; y++)
                {
                    Tile tile = Main.tile[x, y];
                    if (!tile.HasTile || tile.TileType is not (TileID.Mud or TileID.JungleGrass or TileID.Stone))
                        return false;
                }
            }
            return true;
        }

        // Сводит рельеф за краем озера к уровню берега: холм срезается в склон, низина подсыпается.
        // Чем больше перепад, тем длиннее склон: на тридцати столбцах большой перепад выходил
        // стенкой траншеи. Возвращает, сколько столбцов ушло на склон
        private static int BlendBank(int edgeX, int direction, int bankY, Queue<CaveCut> cuts)
        {
            int[] ground = GroundProfile(edgeX, direction, out ushort[] cover);
            int reach = ChooseBankReach(ground, edgeX, direction, bankY);
            int[] target = BankProfile(ground, reach, bankY);

            for (int step = 1; step <= reach; step++)
            {
                int x = edgeX + direction * step;
                int naturalY = ground[step], targetY = target[step];
                if (targetY == naturalY)
                    continue;

                ClearAbove(x, Math.Max(naturalY, targetY), ClearAboveHeight);

                // Подсыпаем низину до нового уровня. Срезанному холму тоже нужна
                // корка: срез мог вскрыть пещеру, и склон остался бы с дырой
                for (int y = targetY; y < Math.Max(naturalY, targetY + BankCrust); y++)
                {
                    if (GenTiles.IsSolid(x, y))
                        continue;
                    ushort body = BankSoil(cover, step, x, y, y - targetY).Body;
                    GenTiles.PlaceSolid(x, y, body);
                    cuts.Enqueue(new CaveCut(x, y, 0, body));
                }

                (ushort surfaceBody, ushort top) = BankSoil(cover, step, x, targetY, 0);
                if (Main.tile[x, targetY].TileType == surfaceBody)
                    GenTiles.PlaceSolid(x, targetY, top);
            }
            return reach;
        }

        // Верх земли по столбцам от края постройки и что на нём лежит. Обрывается там, где дальше трогать нельзя:
        // лучше короткий склон, чем срезанный храм или живое дерево
        private static int[] GroundProfile(int edgeX, int direction, out ushort[] cover)
        {
            var ground = new List<int> { 0 };
            var types = new List<ushort> { TileID.Mud };
            for (int step = 1; step <= MaxBankBlend + BankCalm; step++)
            {
                int x = edgeX + direction * step;
                int groundY = GenTiles.FindGroundTop(x);
                if (groundY == -1 || TouchesProtected(x, groundY - ClearAboveHeight, groundY + BankCrust)
                    || step > BankBlendColumns && Main.tile[x, groundY].TileType is (TileID.LivingWood or TileID.LivingMahogany))
                    break;
                ground.Add(groundY);
                types.Add(Main.tile[x, groundY].TileType);
            }
            cover = types.ToArray();
            return ground.ToArray();
        }

        // Где склону сойтись с землёй: перепад должен уложиться в пологий уклон, а место — быть ровным и сухим
        private static int ChooseBankReach(int[] ground, int edgeX, int direction, int bankY)
        {
            int last = Math.Min(MaxBankBlend, ground.Length - 1 - BankCalm);
            if (last < BankBlendColumns)
                return Math.Clamp(last + BankCalm, 0, BankBlendColumns);

            int best = BankBlendColumns;
            float bestScore = float.MaxValue;
            for (int step = BankBlendColumns; step <= last; step++)
            {
                int rough = 0;
                bool wet = false;
                for (int near = step - BankCalm; near <= step + BankCalm; near++)
                {
                    rough = Math.Max(rough, Math.Abs(ground[near] - ground[step]));
                    wet |= Main.tile[edgeX + direction * near, ground[near] - 1].LiquidAmount > 0;
                }
                float steep = Math.Abs(ground[step] - bankY) / (float)step - BankSlope;
                float score = Math.Max(0f, steep) * 120f + Math.Max(0, rough - 2) * 4f + (wet ? 30f : 0f) + step * 0.12f;
                if (score >= bestScore)
                    continue;
                bestScore = score;
                best = step;
            }
            return best;
        }

        // Высоты склона: от берега к сглаженной земле, к концу — к настоящей, без шагов выше одного тайла
        private static int[] BankProfile(int[] ground, int reach, int bankY)
        {
            const int Average = 6;
            var target = new int[reach + 1];
            target[0] = bankY;
            for (int step = 1; step <= reach; step++)
            {
                int from = Math.Max(1, step - Average), to = Math.Min(ground.Length - 1, step + Average), sum = 0;
                for (int near = from; near <= to; near++)
                    sum += ground[near];
                float smooth = sum / (float)(to - from + 1);
                float land = TideNoise.Lerp(smooth, ground[step], TideNoise.SmoothStep(reach - Average * 2, reach, step));

                float t = step / (float)reach;
                float wave = TideNoise.Signed((ground[1] + step) * 0.08f, BankNoise, 2) * BankWave * MathF.Sin(MathF.PI * t);
                int wanted = (int)MathF.Round(TideNoise.Lerp(bankY, land, TideNoise.SmoothStep(0f, 1f, t)) + wave);
                target[step] = Math.Clamp(wanted, target[step - 1] - 1, target[step - 1] + 1);
            }

            int next = ground[Math.Min(reach + 1, ground.Length - 1)];
            for (int step = reach; step > 0; step--)
                next = target[step] = Math.Clamp(target[step], next - 1, next + 1);
            return target;
        }

        // Склон той же породы, что и земля вокруг: за краем джунглей грязь лежала бы заплатой.
        // У самой деревни на поверхности всегда грязь, дальше и глубже породы сменяют друг друга пятнами
        private static (ushort Body, ushort Top) BankSoil(ushort[] cover, int step, int x, int y, int depth)
        {
            const int SoilSearch = 10, MudFrom = 4, MudTo = 22;
            var mud = GenTiles.SoilUnder(TileID.Mud);
            float patches = TideNoise.Fbm(x * 0.11f, y * 0.11f, BankNoise + 7, 3);
            if (patches > TideNoise.SmoothStep(MudFrom, MudTo, step + depth * 1.5f))
                return mud;
            for (int near = step; near < Math.Min(cover.Length, step + SoilSearch); near++)
            {
                ushort type = cover[near];
                if (type is TileID.Grass or TileID.CorruptGrass or TileID.CrimsonGrass or TileID.HallowedGrass or TileID.Dirt
                    or TileID.JungleGrass or TileID.Mud || GenTiles.IsSandFamily(type))
                    return GenTiles.SoilUnder(type == TileID.HardenedSand || type == TileID.Sandstone ? TileID.Sand : type);
            }
            return mud;
        }

        // Подземная часть постройки — прямоугольник, и его края читались на разрезе по линейке.
        // Внутри у краёв возвращаем породу, которая тут лежала, пятнами: камень к камню, земля к земле.
        // Твёрдое меняется только на твёрдое, поэтому озеро не протечёт
        private static void SoftenUndergroundEdges(Rectangle area, ushort[] before)
        {
            for (int x = area.Left; x < area.Right; x++)
            {
                for (int y = area.Top; y < area.Bottom; y++)
                {
                    int toEdge = Math.Min(area.Bottom - 1 - y, Math.Min(x - area.Left, area.Right - 1 - x));
                    if (toEdge >= EdgeMixDepth)
                        continue;
                    ushort natural = before[(x - area.Left) * area.Height + y - area.Top];
                    Tile tile = Main.tile[x, y];
                    if (natural == ushort.MaxValue || !tile.HasTile || tile.TileType is not (TileID.Mud or TileID.Stone or TileID.JungleGrass) || !IsBuried(x, y))
                        continue;
                    if (TideNoise.Fbm(x * 0.09f, y * 0.09f, BankNoise + 13, 3) > TideNoise.SmoothStep(0f, 1f, toEdge / (float)EdgeMixDepth))
                        tile.TileType = GenTiles.StableRock(natural);
                }
            }
        }

        // Клетка, от которой засыпается срезанная пещера. Rock — чем засыпать; 0 — породой из-за пещеры
        private readonly record struct CaveCut(int X, int Y, int Steps, ushort Rock);

        // Пещеры, которые край постройки или подсыпка срезали ровно, засыпаем от среза вглубь: на разную
        // глубину, чтобы и новый тупик не вышел прямым
        private static void CloseCutCaves(Rectangle area, Queue<CaveCut> cuts)
        {
            for (int y = area.Top; y < area.Bottom; y++)
            {
                cuts.Enqueue(new CaveCut(area.Left, y, 0, 0));
                cuts.Enqueue(new CaveCut(area.Right - 1, y, 0, 0));
            }
            for (int x = area.Left; x < area.Right; x++)
                cuts.Enqueue(new CaveCut(x, area.Bottom - 1, 0, 0));

            while (cuts.Count > 0)
            {
                CaveCut cut = cuts.Dequeue();
                if (!GenTiles.IsSolid(cut.X, cut.Y))
                    continue;
                foreach ((int dx, int dy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
                {
                    int x = cut.X + dx, y = cut.Y + dy;
                    float reach = CaveFillReach * (0.15f + TideNoise.Fbm(x * 0.11f, y * 0.11f, BankNoise + 19, 3) * 1.1f);
                    if (cut.Steps + 1 > reach || !GenTiles.InBounds(x, y) || area.Contains(x, y))
                        continue;
                    Tile tile = Main.tile[x, y];
                    if (tile.HasTile && !Main.tileCut[tile.TileType] || !IsUnderground(x, y))
                        continue;

                    ushort wall = tile.WallType;
                    GenTiles.PlaceSolid(x, y, cut.Rock == 0 ? RockBeside(x, y, area) : cut.Rock);
                    tile.WallType = wall;
                    cuts.Enqueue(new CaveCut(x, y, cut.Steps + 1, cut.Rock));
                }
            }
        }

        private static bool IsUnderground(int x, int y)
        {
            int groundY = GenTiles.FindGroundTop(x);
            return groundY != -1 && y > groundY + BankCrust;
        }

        // Порода по ту сторону пещеры, дальше от постройки
        private static ushort RockBeside(int x, int y, Rectangle area)
        {
            int dx = x < area.Left ? -1 : x >= area.Right ? 1 : 0, dy = dx == 0 ? 1 : 0;
            for (int step = 1; step <= CaveFillReach * 2; step++)
            {
                Tile tile = Main.tile[x + dx * step, y + dy * step];
                if (tile.HasTile && GenTiles.IsNaturalRock(GenTiles.StableRock(tile.TileType)))
                    return GenTiles.StableRock(tile.TileType);
            }
            return TileID.Mud;
        }

        // Порода на месте постройки до неё; ushort.MaxValue — там было пусто или не природная порода
        private static ushort[] NaturalRockIn(Rectangle area)
        {
            var before = new ushort[area.Width * area.Height];
            for (int i = 0; i < before.Length; i++)
            {
                Tile tile = Main.tile[area.Left + i / area.Height, area.Top + i % area.Height];
                ushort rock = GenTiles.StableRock(tile.TileType);
                before[i] = tile.HasTile && GenTiles.IsNaturalRock(rock) ? rock : ushort.MaxValue;
            }
            return before;
        }

        // Трава, оказавшаяся в толще: край постройки снят у обрыва, а старая поверхность ушла под
        // подсыпку. Без этого под землёй идут зелёные полосы
        private static void MuddyBuriedGrass(int left, int right, int top, int bottom)
        {
            for (int x = left; x <= right; x++)
            {
                for (int y = top; y < bottom; y++)
                {
                    Tile tile = Main.tile[x, y];
                    if (tile.HasTile && tile.TileType is (TileID.JungleGrass or TileID.Grass) && IsBuried(x, y))
                        tile.TileType = GenTiles.StableRock(tile.TileType);
                }
            }
        }

        private static bool IsBuried(int x, int y)
        {
            for (int nx = x - 1; nx <= x + 1; nx++)
            {
                for (int ny = y - 1; ny <= y + 1; ny++)
                {
                    if (!GenTiles.IsSolid(nx, ny) || TileID.Sets.Platforms[Main.tile[nx, ny].TileType])
                        return false;
                }
            }
            return true;
        }

        // Склоны после сведения голые: ровная лысина вокруг озера выдаёт генератор
        // сильнее всего. Сажаем деревья через ванильный рост, чтобы порода дерева
        // взялась от джунглевой травы
        private static void PlantShoreTrees(int edgeX, int direction, int reach)
        {
            int step = WorldGen.genRand.Next(3, MinTreeSpacing + 1);
            while (step <= reach + MinTreeSpacing)
            {
                int x = edgeX + direction * step;
                int groundY = GenTiles.FindGroundTop(x);
                if (groundY != -1 && Main.tile[x, groundY].TileType is (TileID.JungleGrass or TileID.Grass)
                    && LevelTreePad(x, groundY))
                {
                    WorldGen.GrowTree(x, groundY);
                }

                step += WorldGen.genRand.Next(MinTreeSpacing, MaxTreeSpacing + 1);
            }
        }

        // На сведённом склоне ровных пяти тайлов почти не бывает, и дерево
        // не вырастало ни одно. Подрезаем под ствол маленькую ступеньку
        private static bool LevelTreePad(int centerX, int groundY)
        {
            for (int dx = -TreePadHalfWidth; dx <= TreePadHalfWidth; dx++)
            {
                if (TouchesProtected(centerX + dx, groundY - ClearAboveHeight, groundY + 1))
                    return false;
            }

            (ushort body, ushort top) = GenTiles.SoilUnder(Main.tile[centerX, groundY].TileType);
            for (int dx = -TreePadHalfWidth; dx <= TreePadHalfWidth; dx++)
            {
                int x = centerX + dx;
                ClearAbove(x, groundY, ClearAboveHeight);
                GenTiles.PlaceSolid(x, groundY, top);
                if (!GenTiles.IsSolid(x, groundY + 1))
                    GenTiles.PlaceSolid(x, groundY + 1, body);
            }
            return true;
        }

        private static bool IsProtected(Tile tile)
            => tile.HasTile && (tile.TileType == TileID.LihzahrdBrick || Main.tileContainer[tile.TileType]);

        private static bool TouchesProtected(int x, int fromY, int toY)
        {
            for (int y = fromY; y <= toY; y++)
            {
                if (GenTiles.InBounds(x, y) && IsProtected(Main.tile[x, y]))
                    return true;
            }
            return false;
        }

        // Деревья и лианы над будущим озером снимаем через KillTile: срезанные
        // напрямую, они оставили бы висеть кроны. Сверху вниз: землю под стоящим деревом
        // KillTile не отдаёт, и снизу вверх от каждого оставалась висеть клетка
        private static void ClearAbove(int x, int groundY, int height)
        {
            for (int y = groundY - height; y < groundY; y++)
            {
                if (!GenTiles.InBounds(x, y))
                    continue;

                Tile tile = Main.tile[x, y];
                if (tile.HasTile)
                    WorldGen.KillTile(x, y, noItem: true);

                if (tile.LiquidAmount > 0)
                    tile.LiquidAmount = 0;

                // Подземные стены над срезанным грунтом закрывают небо, и берег
                // выглядит дном пещеры
                tile.WallType = WallID.None;
            }
        }

        // Камыш на мели, кувшинки на открытой воде. Возвращает самый глубокий ряд воды
        private static int PlantWater(int leftX, int rightX, int waterTopY, int bottomY, int springX)
        {
            int deepestY = waterTopY;
            for (int x = leftX; x <= rightX; x++)
            {
                int depth = WaterDepthAt(x, waterTopY, bottomY);
                if (depth <= 0 || Math.Abs(x - springX) <= 1)   // жерло родника — не дно озера
                    continue;

                deepestY = Math.Max(deepestY, waterTopY + depth - 1);
                if (depth <= ReedMaxDepth)
                {
                    // Камыш растёт от дна к поверхности: точную привязку выбирает
                    // сам ванильный хелпер, поэтому пробуем всю мель по высоте
                    if (WorldGen.genRand.NextBool(2))
                        TryPlaceCatTail(x, waterTopY, waterTopY + depth);
                }
                else if (WorldGen.genRand.NextBool(7))
                    WorldGen.PlaceLilyPad(x, waterTopY);
            }
            return deepestY;
        }

        // Открытая вода от зеркала вниз. Мостки и сваи её обрывают: под ними не сажаем и не роем
        private static int WaterDepthAt(int x, int waterTopY, int bottomY)
        {
            int y = waterTopY;
            while (y < bottomY && !Main.tile[x, y].HasTile && Main.tile[x, y].LiquidAmount > 0)
                y++;
            return y - waterTopY;
        }

        private static void TryPlaceCatTail(int x, int fromY, int toY)
        {
            for (int y = fromY; y <= toY; y++)
            {
                if (WorldGen.PlaceCatTail(x, y).X > 0)
                    return;
            }
        }
    }
}
