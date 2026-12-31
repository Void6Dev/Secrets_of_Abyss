using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.IO;
using Terraria.ModLoader;
using Terraria.WorldBuilding;
using SoADev.Common.Systems.TideOcean;
using SoADev.Common.Utils;
using SoADev.Content.Biomes;
using SoADev.Content.Tiles.Nature;
using SoADev.Content.Tiles.Shrines;
using SoADev.Content.Walls;

namespace SoADev.Common.Systems
{
    // Камера с мерцанием под пляжем Ничьего берега — единственное мерцание в мире: ванильный
    // Эфир не строится (AetherGrottoSitePass).
    //
    // Почти горизонтальный ход со склона шельфа, петляющий спуск, зал с озером: форму рисует
    // ShimmerCave. Ход перегорожен Вратами, их отпирает ключ (ShimmerVaultSystem). За вратами
    // стоит плёнка из пузырей: игрок проходит, вода нет. Без неё море залило бы зал,
    // а мерцание на стыке с водой превратилось бы в эфириевые блоки.
    //
    // Всё, начиная с врат, лежит в скорлупе из печатного камня: сверху к залу не прокопаться.
    // Идёт после корабля и до арок: ReefCleanupPass уберёт кораллы, срезанные входом.
    // Агат, островок посреди озера и друзы — ShimmerVaultDecor
    public class ShimmerVaultPass : GenPass
    {
        private const int ShellThickness = 5;
        private const int LiningThickness = 2;        // податливый камень на стенах пещеры внутри скорлупы
        private const int CorridorHalfHeight = ShimmerCave.CorridorHalfHeight;
        private const int MinGateDistance = 8;        // от устья до врат
        private const int MaxGateDistance = 60;
        private const int GateWidth = 3;
        private const int FilmGap = 2;                // просвет между вратами и плёнкой
        private const int FilmWidth = 2;
        private const int LiningMargin = 4;           // у плёнки податливого камня нет: её обошли бы подкопом
        private const int ShoreScan = 160;
        private const int MinSeaDepth = 50;

        private const float MouthDepthShare = 0.3f;   // доля глубины моря, на которой открывается вход
        private const int MinMouthDepth = 14;
        private const int MaxMouthDepth = 42;
        private const int ShapeTries = 12;
        private const int GoodPool = 260;             // мерцания хватает, форму больше не перебираем

        private int _mouthX, _inland, _corridorY;
        private int _gateFrom, _filmFrom;
        private int _firstColumn;
        private int[] _seabed;                        // верх грунта до стройки, по столбцам пещеры
        private ShimmerCave _cave;

        public ShimmerVaultPass(string name, float loadWeight) : base(name, loadWeight)
        {
        }

        protected override void ApplyPass(GenerationProgress progress, GameConfiguration configuration)
        {
            progress.Message = Terraria.Localization.Language.GetTextValue("Mods.SoADev.WorldGen.Shimmer");

            if (!NobodysShoreWorldData.HasBounds || TideOceanPass.SeaShoreX <= 0)
            {
                SoALog.Info("ShimmerVault", "биома нет — камеру ставить негде");
                return;
            }
            if (!Measure(out string reason))
            {
                SoALog.Info("ShimmerVault", "камера НЕ построена: " + reason);
                return;
            }

            Rectangle area = Span(_cave.From - ShellThickness, _cave.To + ShellThickness,
                _cave.Top - ShellThickness, _cave.Bottom + ShellThickness);
            BuildShell(area);
            CarveCave(area);
            ClearMouthDebris();
            Rectangle gate = FillColumn(_gateFrom, GateWidth, (ushort)ModContent.TileType<AetherGate_tile>());
            Rectangle film = FillColumn(_filmFrom, FilmWidth, TileID.Bubble);
            Rectangle hall = OpenBounds(_cave.From, _cave.HallTop, _cave.Bottom);
            // Спуск отдельно от зала: общий прямоугольник захватил бы воду перед устьем
            Rectangle neck = OpenBounds(_filmFrom, _cave.Top, _cave.HallTop - 1);
            ShimmerVaultSystem.Register(neck, hall, gate, film, _cave.PoolTop);
            ShimmerVaultDecor.Dress();

            WorldGen.RangeFrame(area.Left - 2, area.Top - 2, area.Right + 2, area.Bottom + 2);
            SoALog.Info("ShimmerVault", $"пещера: устье {_mouthX},{_corridorY}, врата {gate}, спуск {neck}, "
                + $"зал {hall}, озеро с y={_cave.PoolTop}, мерцания {_cave.PoolSize()}");
        }

        private int ToX(int distance) => _mouthX + _inland * distance;

        // Все размеры считаются от глубины моря: в маленьком мире оно вдвое мельче
        private bool Measure(out string reason)
        {
            _inland = NobodysShoreWorldData.InlandDir;
            int waterTop = NobodysShoreWorldData.WaterTopY;
            int seaBottom = NobodysShoreWorldData.ZoneBottomY[0];
            int seaDepth = seaBottom - waterTop;
            reason = $"море мельче {MinSeaDepth}: {seaDepth}";
            if (seaDepth < MinSeaDepth)
                return false;

            int mouthDepth = Math.Clamp((int)(seaDepth * MouthDepthShare), MinMouthDepth, MaxMouthDepth);
            _mouthX = -1;
            for (int step = 0; step < ShoreScan && _mouthX < 0; step++)
            {
                int x = TideOceanPass.SeaShoreX - _inland * step;
                if (SeabedY(x) >= waterTop + mouthDepth)
                    _mouthX = x;
            }
            reason = $"склон не дошёл до глубины {mouthDepth}";
            if (_mouthX < 0)
                return false;

            // Врата встают там, где над ходом уже хватает грунта на скорлупу
            _corridorY = SeabedY(_mouthX) - 1;
            int roofNeeded = _corridorY - CorridorHalfHeight - ShellThickness - 1;
            _gateFrom = -1;
            for (int distance = MaxGateDistance; distance >= MinGateDistance; distance--)
            {
                if (SeabedY(ToX(distance)) > roofNeeded)
                    break;
                _gateFrom = distance + ShellThickness;
            }
            reason = "над ходом мало грунта";
            if (_gateFrom < 0)
                return false;

            _filmFrom = _gateFrom + GateWidth + FilmGap;
            // Дно скорлупы ложится на каменную перемычку между I зоной и Чёрным лесом
            int bottom = seaBottom - ShellThickness + 1;
            _cave = null;
            int best = 0;
            for (int attempt = 0; attempt < ShapeTries; attempt++)
            {
                var cave = new ShimmerCave(_gateFrom, _filmFrom + FilmWidth - 1, _corridorY, bottom);
                ScanSeabed(cave);
                cave.Trim(ShellThickness, ShellFits);
                int size = cave.Passable() ? cave.PoolSize() : 0;
                if (size <= best)
                    continue;
                best = size;
                _cave = cave;
                if (best >= GoodPool)
                    break;
            }
            reason = "зал не поместился";
            if (_cave == null)
                return false;

            ScanSeabed(_cave);
            reason = null;
            return true;
        }

        private void ScanSeabed(ShimmerCave cave)
        {
            _firstColumn = cave.From - ShellThickness;
            _seabed = new int[cave.To + ShellThickness - _firstColumn + 1];
            for (int i = 0; i < _seabed.Length; i++)
                _seabed[i] = SeabedY(ToX(_firstColumn + i));
        }

        private bool ShellFits(int distance, int y)
            => y > _seabed[distance - _firstColumn] && !SunkenShipSystem.Contains(ToX(distance), y);

        // Верх грунта под водой или под пляжем
        private static int SeabedY(int x)
        {
            int y = NobodysShoreWorldData.WaterTopY - 40;
            int limit = NobodysShoreWorldData.ZoneBottomY[0];
            ushort sand = (ushort)ModContent.TileType<Tidesand_tile>();
            ushort stone = (ushort)ModContent.TileType<Tidestone_tile>();
            while (y < limit && !(Main.tile[x, y].HasTile && (Main.tile[x, y].TileType == sand || Main.tile[x, y].TileType == stone)))
                y++;
            return y;
        }

        // Рамка пустот в полосе строк, от столбца from вглубь суши
        private Rectangle OpenBounds(int from, int top, int bottom)
        {
            int left = int.MaxValue, right = int.MinValue, first = int.MaxValue, last = int.MinValue;
            for (int distance = from; distance <= _cave.To; distance++)
            {
                for (int y = top; y <= bottom; y++)
                {
                    if (!_cave.IsSealed(distance, y))
                        continue;
                    left = Math.Min(left, distance);
                    right = Math.Max(right, distance);
                    first = Math.Min(first, y);
                    last = Math.Max(last, y);
                }
            }
            return Span(left, right, first, last);
        }

        private Rectangle Span(int from, int to, int top, int bottom)
            => new(Math.Min(ToX(from), ToX(to)), top, to - from + 1, bottom - top + 1);

        private void BuildShell(Rectangle area)
        {
            ushort seal = (ushort)ModContent.TileType<Sealstone_tile>();
            ushort lining = (ushort)ModContent.TileType<Tidestone_tile>();
            int liningFrom = _filmFrom + FilmWidth + LiningMargin;
            int liningBelow = _corridorY + CorridorHalfHeight + ShellThickness;

            for (int x = area.Left; x < area.Right; x++)
            {
                int distance = (x - _mouthX) * _inland;
                for (int y = Math.Max(area.Top, _seabed[distance - _firstColumn]); y < area.Bottom; y++)
                {
                    if (SunkenShipSystem.Contains(x, y) || _cave.IsOpen(distance, y))
                        continue;

                    int depth = Depth(distance, y, ShellThickness, _cave.IsSealed);
                    bool shell = depth <= ShellThickness;
                    // Перед вратами хватает каменной облицовки: песок со свода осыпался бы в ход
                    if (!shell && (distance < 0 || Depth(distance, y, LiningThickness, _cave.IsOpen) > LiningThickness))
                        continue;

                    bool soft = !shell || depth <= LiningThickness && (distance >= liningFrom || y > liningBelow);
                    Tile tile = Main.tile[x, y];
                    tile.ResetToType(soft ? lining : seal);
                    tile.LiquidAmount = 0;
                }
            }
        }

        // Сколько тайлов до полости (по Чебышёву); дальше limit — неважно
        private static int Depth(int distance, int y, int limit, Func<int, int, bool> open)
        {
            for (int radius = 1; radius <= limit; radius++)
            {
                for (int offset = -radius; offset <= radius; offset++)
                {
                    if (open(distance + offset, y - radius) || open(distance + offset, y + radius)
                        || open(distance - radius, y + offset) || open(distance + radius, y + offset))
                        return radius;
                }
            }
            return int.MaxValue;
        }

        private void CarveCave(Rectangle area)
        {
            ushort wall = (ushort)ModContent.WallType<Tidestone_wall>();
            for (int x = area.Left; x < area.Right; x++)
            {
                int distance = (x - _mouthX) * _inland;
                for (int y = area.Top; y < area.Bottom; y++)
                {
                    bool dry = _cave.IsSealed(distance, y);
                    // Выше дна — открытая вода перед устьем, там менять нечего
                    if (!_cave.IsOpen(distance, y)
                        || !dry && (y < _seabed[distance - _firstColumn] || SunkenShipSystem.Contains(x, y)))
                        continue;

                    Tile tile = Main.tile[x, y];
                    tile.ClearTile();
                    tile.WallType = wall;

                    bool pool = _cave.IsPool(distance, y);
                    tile.LiquidType = pool ? LiquidID.Shimmer : LiquidID.Water;
                    tile.LiquidAmount = (byte)(pool || !dry ? 255 : 0);
                }
            }
            SmoothEdges(area);
        }

        // Устье срезает карниз склона, и его остатки повисали глыбами в воде перед входом
        private void ClearMouthDebris()
        {
            const int Reach = 26, Up = 34, Down = 14;
            int top = Math.Max(NobodysShoreWorldData.WaterTopY + 1, _corridorY - Up);
            Rectangle area = Span(-Reach, _gateFrom - 1, top, _corridorY + Down);
            GenTiles.FloodFloating(area, SunkenShipSystem.Contains);
        }

        // Скосы на ступеньках, как в ванильных пещерах. Проём врат остаётся ровным
        private void SmoothEdges(Rectangle area)
        {
            for (int x = area.Left; x < area.Right; x++)
            {
                int distance = (x - _mouthX) * _inland;
                if (_cave.InFrame(distance))
                    continue;
                for (int y = Math.Max(area.Top, _seabed[distance - _firstColumn] + 1); y < area.Bottom; y++)
                {
                    if (!_cave.IsOpen(distance, y) && Main.tile[x, y].HasTile && Depth(distance, y, 1, _cave.IsOpen) == 1)
                        Tile.SmoothSlope(x, y, applyToNeighbors: false);
                }
            }
        }

        // Столбцы во всю высоту хода: врата или плёнка
        private Rectangle FillColumn(int from, int width, ushort type)
        {
            int top = _corridorY - CorridorHalfHeight;
            Rectangle area = Span(from, from + width - 1, top, _corridorY + CorridorHalfHeight);
            for (int x = area.Left; x < area.Right; x++)
            {
                for (int y = area.Top; y < area.Bottom; y++)
                {
                    Tile tile = Main.tile[x, y];
                    ushort wall = tile.WallType;
                    tile.ResetToType(type);
                    tile.WallType = wall;
                    tile.LiquidAmount = 0;
                }
            }
            return area;
        }
    }
}
