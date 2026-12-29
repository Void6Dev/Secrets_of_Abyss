using System;
using System.Collections.Generic;
using System.Reflection;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.IO;
using Terraria.ModLoader;
using Terraria.Utilities;
using Terraria.WorldBuilding;
using SoADev.Common.Systems.TideOcean;
using SoADev.Common.Utils;

namespace SoADev.Common.Systems
{
    // Глубины Thorium живут под океаном со стороны джунглей — там же, где Ничей берег, и он
    // заливал их породой целиком. К другому океану их не увести: там Бездна Calamity.
    // Поэтому они переезжают под джунгли, за дальнюю стенку берега. Биом строит сам Thorium,
    // мы подменяем только место: какие тайлы он превращает в себя и откуда в него вход
    public class ThoriumDepths : ModSystem
    {
        private const string PassType = "ThoriumMod.WorldGeneration.Depths.AquaticDepthsBiomePass";

        private const string ToolsType = "ThoriumMod.WorldGeneration.WorldGenerationSystem";

        // Форма как у Thorium: капля, вытянутая от моря вглубь суши и чуть вниз
        private const float DropRadius = 130f;
        private const float DropStretch = 0.65f;
        private const float DropBackSquash = 1.5f;
        private const float DropLean = 0.4f;
        private const float DropRagged = 0.1f;        // доля радиуса, на которой край рвётся шумом
        private static readonly float[] Scales = { 1f, 0.85f, 0.7f };

        // Поиск места идёт по клеткам: по тайлам он занял бы минуты
        private const int Cell = 8;
        private const int BelowSurface = 40;
        private const int AboveUnderworld = 260;
        private const int ShoreGap = 12;              // порода между берегом и глубинами
        private const float FarthestShare = 0.45f;    // дальше от своего края мира не ищем
        private const float ForeignCost = 40000f;     // цена чужого против близости к берегу, в тайлах: один процент — четыреста
        private const float ShrinkCost = 2000f;       // цена уменьшения: 0,85 стоит трёхсот тайлов пути
        private const float JungleEnough = 0.3f;      // при такой доле джунглей место уже «под джунглями»
        private const float JungleCost = 800f;

        // Вход — затопленный колодец из дна пещеры над биомом
        private const int ShaftHalfWidth = 3;
        private const int ShaftLining = 2;
        private const int ShaftMaxLength = 170;
        private const int ShaftIntoBiome = 22;        // на такой глубине от верха биома лежит входной зал
        private const int ShaftCenterShare = 3;       // колодец ищется в средней трети капли
        private const int CaveClearance = 5;
        private const int ObstacleMargin = 6;
        private const float ShaftSway = 5f;
        private const int ChEdge = 1511;
        private const int ChShaft = 1523;

        private delegate void OrigApply(object self, GenerationProgress progress, GameConfiguration configuration);
        private delegate void HookApply(OrigApply orig, object self, GenerationProgress progress, GameConfiguration configuration);
        private delegate void OrigSelect(object self, Vector2 from, Vector2 lean, float power, float dithering, float ditheringStart);
        private delegate void HookSelect(OrigSelect orig, object self, Vector2 from, Vector2 lean, float power, float dithering, float ditheringStart);
        private delegate void OrigTunnel(Point origin, Point destination, int width, int clearance, float funnel, bool flood, UnifiedRandom rand);
        private delegate void HookTunnel(OrigTunnel orig, Point origin, Point destination, int width, int clearance, float funnel, bool flood, UnifiedRandom rand);
        private delegate void OrigRoom(object self, Point from);
        private delegate void HookRoom(OrigRoom orig, object self, Point from);

        private static FieldInfo _toMorph, _toAvoid;
        private static MethodInfo _canMorph;
        private static ushort _lining, _liningWall;

        // Место в мире, который сейчас генерируется
        private static bool _moved;
        private static Vector2 _origin;
        private static float _scale;
        private static int _inland;     // куда от моря: 1 — вправо
        private static Point _room;     // входной зал
        private static bool _roomCarved;
        private static int _shaftTop;   // дно пещеры, из которой идёт колодец; -1 — пещеры нет

        public override void Load()
        {
            if (!ModLoader.TryGetMod("ThoriumMod", out Mod thorium))
                return;

            const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            Type pass = thorium.Code.GetType(PassType);
            MethodInfo apply = pass?.GetMethod("ApplyPass", Any), select = pass?.GetMethod("Scan_SelectEliptic", Any),
                room = pass?.GetMethod("GenerateBiomeCaveRoom", Any),
                tunnel = thorium.Code.GetType(ToolsType)?.GetMethod("CustomDigTunnel", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            _toMorph = pass?.GetField("_tilesToMorph", Any);
            _toAvoid = pass?.GetField("_tilesToAvoid", Any);
            _canMorph = pass?.GetMethod("CanMorphTile", Any);
            if (apply == null || select == null || tunnel == null || room == null
                || _toMorph?.FieldType != typeof(HashSet<Point>) || _toAvoid?.FieldType != typeof(HashSet<Point>) || _canMorph == null)
            {
                Mod.Logger.Warn("Генерация глубин Thorium изменилась: они останутся под Ничьим берегом и пропадут");
                return;
            }

            // Шаги MorphStep_0 и MorphStep_4 сами в одну строку: JIT встраивает их, и перехват молчит.
            // Поэтому ловим то, что они вызывают
            MonoModHooks.Add(apply, (HookApply)Apply);
            MonoModHooks.Add(select, (HookSelect)Select);
            MonoModHooks.Add(tunnel, (HookTunnel)Tunnel);
            MonoModHooks.Add(room, (HookRoom)Room);
        }

        public override void Unload()
        {
            _toMorph = _toAvoid = null;
            _canMorph = null;
        }

        private static void Apply(OrigApply orig, object self, GenerationProgress progress, GameConfiguration configuration)
        {
            TideNoise.Reseed(WorldGen.genRand.Next(1, int.MaxValue));   // иначе шум достался бы от прошлого мира
            _roomCarved = false;
            _moved = FindSite();
            if (!_moved)
                SoALog.Info("ThoriumDepths", "места под сушей нет, глубины останутся под берегом");

            orig(self, progress, configuration);

            if (_moved)
                DigShaft();
            _moved = false;
        }

        // Вместо капли под океаном отдаём Thorium каплю в найденном месте
        private static void Select(OrigSelect orig, object self, Vector2 from, Vector2 lean, float power, float dithering, float ditheringStart)
        {
            if (!_moved)
            {
                orig(self, from, lean, power, dithering, ditheringStart);
                return;
            }

            var morph = (HashSet<Point>)_toMorph.GetValue(self);
            var avoid = (HashSet<Point>)_toAvoid.GetValue(self);
            var canMorph = _canMorph.CreateDelegate<Func<int, int, bool>>(self);
            Rectangle box = DropBox(_scale);
            box.Offset((int)_origin.X, (int)_origin.Y);
            for (int x = box.Left; x < box.Right; x++)
            {
                for (int y = box.Top; y < box.Bottom; y++)
                {
                    if (!GenTiles.InBounds(x, y))
                        continue;
                    float edge = 1f - DropRagged * TideNoise.Fbm(x * 0.06f, y * 0.06f, ChEdge, 3);
                    if (DropDistance(x - _origin.X, y - _origin.Y) > _scale * edge)
                        continue;
                    (canMorph(x, y) ? morph : avoid).Add(new Point(x, y));
                }
            }
        }

        // Туннель с морского дна вёл бы в Ничей берег
        private static void Tunnel(OrigTunnel orig, Point origin, Point destination, int width, int clearance, float funnel, bool flood, UnifiedRandom rand)
        {
            if (!_moved)
                orig(origin, destination, width, clearance, funnel, flood, rand);
        }

        // Первый зал Thorium режет под своим туннелем — теперь он под нашим колодцем
        private static void Room(OrigRoom orig, object self, Point from)
        {
            if (_moved && !_roomCarved)
            {
                _roomCarved = true;
                from = _room;
            }
            orig(self, from);
        }

        // Меньше масштаба — внутри капли. Начало координат у её тупого конца, со стороны моря
        private static float DropDistance(float dx, float dy)
        {
            float distance = MathF.Sqrt(dx * dx + dy * dy);
            if (distance < 1f)
                return 0f;
            float along = (dx * _inland + dy * DropLean) / (distance * MathF.Sqrt(1f + DropLean * DropLean));
            if (along < 0f)
                along *= DropBackSquash;
            return distance * (1f - along * DropStretch) / DropRadius;
        }

        // Рамка капли относительно её начала координат
        private static Rectangle DropBox(float scale)
        {
            int reach = (int)(DropRadius / (1f - DropStretch)) + 2;
            int left = reach, right = -reach, top = reach, bottom = -reach;
            for (int x = -reach; x <= reach; x += 2)
            {
                for (int y = -reach; y <= reach; y += 2)
                {
                    if (DropDistance(x, y) > 1f)
                        continue;
                    left = Math.Min(left, x);
                    right = Math.Max(right, x);
                    top = Math.Min(top, y);
                    bottom = Math.Max(bottom, y);
                }
            }
            left = (int)(left * scale) - 2;
            top = (int)(top * scale) - 2;
            return new Rectangle(left, top, (int)(right * scale) + 3 - left, (int)(bottom * scale) + 3 - top);
        }

        private static bool FindSite()
        {
            int side = -GenVars.dungeonSide;    // Ничей берег всегда напротив данжа
            _inland = -side;
            int near = TideOceanPass.PlannedReach(side) + ShoreGap;
            int far = Math.Max(near + 1, (int)(Main.maxTilesX * FarthestShare));
            int top = (int)Main.worldSurface + BelowSurface, bottom = Main.maxTilesY - AboveUnderworld;
            int left = side == -1 ? near : Main.maxTilesX - far;

            int columns = (far - near) / Cell, rows = (bottom - top) / Cell;
            if (columns <= 0 || rows <= 0)
                return false;
            var foreign = new float[columns, rows];
            var jungle = new float[columns, rows];
            MeasureCells(left, top, foreign, jungle);

            float best = float.MaxValue, alien = 0f;
            foreach (float scale in Scales)
            {
                if (!TryScale(scale, left, top, foreign, jungle, side, out Vector2 origin, out float share, out float cost))
                    continue;
                cost += (1f - scale) * ShrinkCost;
                if (cost >= best)
                    continue;
                best = cost;
                alien = share;
                _origin = origin;
                _scale = scale;
            }
            if (best == float.MaxValue)
                return false;

            Rectangle box = DropBox(_scale);
            box.Offset((int)_origin.X, (int)_origin.Y);
            FindEntrance(box);
            GenVars.structures?.AddProtectedStructure(box);
            SoALog.Info("ThoriumDepths", $"глубины: {box}, масштаб {_scale}, чужого {alien:P1}, вход {_room}, пещера {_shaftTop}");
            return true;
        }

        // Доля чужого и джунглей в каждой клетке. Чужое — данж, храм, ульи, корни живых деревьев, расщелины заразы, пустыня, снег и всё,
        // что другие пассы уже застолбили: сам Thorium чужих броней не проверяет
        private static void MeasureCells(int left, int top, float[,] foreign, float[,] jungle)
        {
            var anyTile = new bool[TileLoader.TileCount];
            Array.Fill(anyTile, true);
            for (int column = 0; column < foreign.GetLength(0); column++)
            {
                for (int row = 0; row < foreign.GetLength(1); row++)
                {
                    int x0 = left + column * Cell, y0 = top + row * Cell;
                    bool taken = GenVars.structures != null && !GenVars.structures.CanPlace(new Rectangle(x0, y0, Cell, Cell), anyTile);
                    int alien = 0, green = 0;
                    for (int x = x0; x < x0 + Cell; x++)
                    {
                        for (int y = y0; y < y0 + Cell; y++)
                        {
                            Tile tile = Main.tile[x, y];
                            if (IsForeign(tile))
                                alien++;
                            else if (tile.HasTile && tile.TileType is TileID.Mud or TileID.JungleGrass)
                                green++;
                        }
                    }
                    foreign[column, row] = taken ? 1f : alien / (float)(Cell * Cell);
                    jungle[column, row] = green / (float)(Cell * Cell);
                }
            }
        }

        private static bool IsForeign(Tile tile)
        {
            if (Main.wallDungeon[tile.WallType] || tile.WallType is WallID.LihzahrdBrickUnsafe or WallID.HiveUnsafe or WallID.LivingWoodUnsafe
                or WallID.EbonstoneUnsafe or WallID.CrimstoneUnsafe)
                return true;
            if (!tile.HasTile)
                return false;
            ushort type = tile.TileType;
            return Main.tileDungeon[type]
                || type is TileID.LihzahrdBrick or TileID.Hive or TileID.LivingWood or TileID.Ebonstone or TileID.Crimstone or TileID.Sandstone or TileID.HardenedSand or TileID.SnowBlock or TileID.IceBlock;
        }

        private static bool TryScale(float scale, int left, int top, float[,] foreign, float[,] jungle, int side,
            out Vector2 origin, out float share, out float best)
        {
            origin = default;
            share = 0f;
            best = float.MaxValue;
            Rectangle box = DropBox(scale);
            int columns = foreign.GetLength(0), rows = foreign.GetLength(1);
            int wide = box.Width / Cell + 1, high = box.Height / Cell + 1;

            var cells = new List<Point>();
            for (int column = 0; column < wide; column++)
            {
                for (int row = 0; row < high; row++)
                {
                    if (DropDistance(box.X + (column + 0.5f) * Cell, box.Y + (row + 0.5f) * Cell) <= scale)
                        cells.Add(new Point(column, row));
                }
            }

            for (int column = 0; column + wide <= columns; column++)
            {
                int fromShore = (side == -1 ? column : columns - wide - column) * Cell;
                for (int row = 0; row + high <= rows; row++)
                {
                    float alien = 0f, jungles = 0f;
                    foreach (Point cell in cells)
                    {
                        alien += foreign[column + cell.X, row + cell.Y];
                        jungles += jungle[column + cell.X, row + cell.Y];
                    }
                    alien /= cells.Count;
                    jungles /= cells.Count;
                    // Чем выше, тем ближе вход к пещерам, где игрок уже ходит
                    float cost = fromShore + row * Cell + alien * ForeignCost
                        + JungleCost * (1f - Math.Min(1f, jungles / JungleEnough));
                    if (cost >= best)
                        continue;
                    best = cost;
                    share = alien;
                    origin = new Vector2(left + column * Cell - box.X, top + row * Cell - box.Y);
                }
            }
            return best < float.MaxValue;
        }

        // Самая короткая дорога из пещеры над биомом. Не нашлась — колодца нет, входной зал
        // всё равно вырежется, и до него можно докопаться
        private static void FindEntrance(Rectangle box)
        {
            _shaftTop = -1;
            _room = new Point(box.Center.X, box.Center.Y);
            int shortest = int.MaxValue;
            int third = box.Width / ShaftCenterShare;
            for (int x = box.Center.X - third / 2; x <= box.Center.X + third / 2; x++)
            {
                int roof = box.Top;
                while (roof < box.Bottom && DropDistance(x - _origin.X, roof - _origin.Y) > _scale)
                    roof++;

                for (int y = roof - 1; y > roof - ShaftMaxLength && y > Main.worldSurface; y--)
                {
                    int length = roof - y;
                    if (length >= shortest || ObstacleNear(x, y))
                        break;
                    if (!IsCaveFloor(x, y))
                        continue;
                    shortest = length;
                    _shaftTop = y + 1;
                    _room = new Point(x, roof + (int)(ShaftIntoBiome * _scale));
                    break;
                }
            }
            if (_shaftTop == -1)
                SoALog.Info("ThoriumDepths", "пещеры над глубинами нет, колодца не будет");
        }

        // Пустота над ровным полом, в которой игрок помещается и заметит воду под ногами
        private static bool IsCaveFloor(int x, int y)
        {
            for (int dx = -ShaftHalfWidth; dx <= ShaftHalfWidth; dx++)
            {
                if (!GenTiles.IsSolid(x + dx, y + 1 + CaveClearance))
                    return false;
                for (int dy = 0; dy < CaveClearance; dy++)
                {
                    Tile tile = Main.tile[x + dx, y - dy];
                    if (GenTiles.IsSolid(x + dx, y - dy) || tile.LiquidAmount > 0 && tile.LiquidType != LiquidID.Water)
                        return false;
                }
            }
            return true;
        }

        private static bool ObstacleNear(int x, int y)
        {
            for (int dx = -ObstacleMargin; dx <= ObstacleMargin; dx += 2)
            {
                Tile tile = Main.tile[x + dx, y];
                if (IsForeign(tile) || tile.HasTile && !TileID.Sets.GeneralPlacementTiles[tile.TileType]
                    || tile.LiquidAmount > 0 && tile.LiquidType != LiquidID.Water)
                    return true;
            }
            return false;
        }

        // Стенки из породы глубин: вода не уходит в боковые пещеры, а вход виден издалека
        private static void DigShaft()
        {
            if (_shaftTop == -1)
                return;

            int length = _room.Y - _shaftTop;
            for (int step = 0; step <= length; step++)
            {
                int y = _shaftTop + step;
                // У пещеры и у зала колодец приходит точно в середину
                float loose = Math.Min(1f, Math.Min(step, length - step) / 12f);
                int center = _room.X + (int)(TideNoise.Signed(y * 0.05f, ChShaft, 2) * ShaftSway * loose);
                for (int dx = -ShaftHalfWidth - ShaftLining; dx <= ShaftHalfWidth + ShaftLining; dx++)
                {
                    int x = center + dx;
                    if (!GenTiles.InBounds(x, y) || !TileID.Sets.GeneralPlacementTiles[Main.tile[x, y].TileType] && Main.tile[x, y].HasTile)
                        continue;
                    if (Math.Abs(dx) <= ShaftHalfWidth)
                    {
                        Main.tile[x, y].ClearEverything();
                        GenTiles.Flood(x, y);
                        GenTiles.SetWall(x, y, LiningWall);
                    }
                    else if (Main.tile[x, y].WallType != LiningWall)   // внутри биома стенки уже есть, залы не перегораживаем
                    {
                        GenTiles.PlaceSolid(x, y, Lining);
                    }
                }
            }
        }

        private static ushort Lining => _lining != 0 ? _lining : _lining = ModContent.Find<ModTile>("ThoriumMod/LeakyMarineBlock").Type;
        private static ushort LiningWall => _liningWall != 0 ? _liningWall : _liningWall = ModContent.Find<ModWall>("ThoriumMod/MarineWall").Type;
    }
}
