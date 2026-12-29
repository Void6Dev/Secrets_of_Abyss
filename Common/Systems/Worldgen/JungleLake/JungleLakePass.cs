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
        // Сколько столбцов за краем озера уходит на сведение рельефа к уровню берега
        private const int BankBlendColumns = 30;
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
            progress.Message = "A still lake settles in the jungle";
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

            StructureIO.Place(village.Data, leftX, topY);
            VillageArea = new Rectangle(leftX, topY, length, village.Data.Height);

            BlendBank(leftX, -1, topY + village.LeftBankRow);
            BlendBank(rightX, 1, topY + village.RightBankRow);
            LevelWater(leftX, rightX, waterTopY, out int waterLeft, out int waterRight);
            CarveSpring(leftX, rightX, waterTopY, VillageArea.Bottom, out int springX, out int springBottomY);
            int deepestY = PlantWater(leftX, rightX, waterTopY, VillageArea.Bottom, springX);
            PlantShoreTrees(leftX, -1);
            PlantShoreTrees(rightX, 1);
            // После деревьев: площадки под них тоже кладут траву
            int reach = BankBlendColumns + MaxTreeSpacing;
            MuddyBuriedGrass(leftX - reach, rightX + reach, topY, VillageArea.Bottom);

            JungleLakeWorldData.LeftX = waterLeft;
            JungleLakeWorldData.RightX = waterRight;
            JungleLakeWorldData.WaterTopY = waterTopY;
            JungleLakeWorldData.BedY = deepestY;
            JungleLakeWorldData.SpringX = springX;
            JungleLakeWorldData.SpringY = springBottomY;

            int margin = BankBlendColumns + 6;
            WorldGen.RangeFrame(leftX - margin, topY - CanopyGap, rightX + margin, VillageArea.Bottom + 6);
            SoALog.Info("JungleLake",
                $"озеро: x={waterLeft}..{waterRight}, зеркало y={waterTopY}, дно y={deepestY}, родник=({springX}, {springBottomY})");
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

        // Сводит рельеф за краем озера к уровню берега: холм срезается в склон,
        // низина подсыпается. Нужен пологий спуск к воде, а не стенка траншеи
        private static void BlendBank(int edgeX, int direction, int bankY)
        {
            for (int step = 1; step <= BankBlendColumns; step++)
            {
                int x = edgeX + direction * step;
                int naturalY = GenTiles.FindGroundTop(x);
                if (naturalY == -1)
                    return;

                float t = TideNoise.SmoothStep(0f, 1f, step / (float)BankBlendColumns);
                int targetY = (int)MathF.Round(TideNoise.Lerp(bankY, naturalY, t));
                if (targetY == naturalY)
                    continue;

                // Дальше чужой постройки берег не трогаем: лучше короткий склон,
                // чем срезанный храм
                if (TouchesProtected(x, Math.Min(naturalY, targetY) - ClearAboveHeight, Math.Max(naturalY, targetY)))
                    return;

                ClearAbove(x, Math.Max(naturalY, targetY), ClearAboveHeight);

                // Подсыпаем низину до нового уровня. Срезанному холму тоже нужна
                // корка: срез мог вскрыть пещеру, и склон остался бы с дырой
                for (int y = targetY; y < Math.Max(naturalY, targetY + 3); y++)
                {
                    if (!GenTiles.IsSolid(x, y))
                        GenTiles.PlaceSolid(x, y, TileID.Mud);
                }

                if (Main.tile[x, targetY].TileType == TileID.Mud)
                    GenTiles.PlaceSolid(x, targetY, TileID.JungleGrass);
            }
        }

        // Трава, оказавшаяся в толще: край постройки снят у обрыва, а старая поверхность ушла под
        // подсыпку. Без этого под землёй идут зелёные полосы
        private static void MuddyBuriedGrass(int left, int right, int top, int bottom)
        {
            for (int x = left; x <= right; x++)
            {
                for (int y = top; y < bottom; y++)
                {
                    if (Main.tile[x, y].HasTile && Main.tile[x, y].TileType == TileID.JungleGrass && IsBuried(x, y))
                        Main.tile[x, y].TileType = TileID.Mud;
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
        private static void PlantShoreTrees(int edgeX, int direction)
        {
            int step = WorldGen.genRand.Next(3, MinTreeSpacing + 1);
            while (step <= BankBlendColumns + MinTreeSpacing)
            {
                int x = edgeX + direction * step;
                int groundY = GenTiles.FindGroundTop(x);
                if (groundY != -1 && Main.tile[x, groundY].TileType == TileID.JungleGrass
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

            for (int dx = -TreePadHalfWidth; dx <= TreePadHalfWidth; dx++)
            {
                int x = centerX + dx;
                ClearAbove(x, groundY, ClearAboveHeight);
                GenTiles.PlaceSolid(x, groundY, TileID.JungleGrass);
                if (!GenTiles.IsSolid(x, groundY + 1))
                    GenTiles.PlaceSolid(x, groundY + 1, TileID.Mud);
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
