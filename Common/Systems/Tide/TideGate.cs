using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Content.Biomes;
using SoADev.Content.Tiles.Nature;
using SoADev.Content.Tiles.Shrines;

namespace SoADev.Common.Systems
{
    // Врата Прилива — печать I: плита 10x10 тайлов в шахте и косяки по 5 тайлов с боков. Здесь размеры,
    // время сцены и правка тайлов; рисует и озвучивает TideGateView, открывает TideSealSystem.
    //
    // Проём в породе у каждого мира неровный (9–12 тайлов), поэтому под врата он выравнивается: средние
    // десять столбцов целиком держит плита, а промоины в косяках закрывает невидимая мембрана — она остаётся
    // и после открытия. Порода косяков стоит на месте, но не ломается (TideGateTileLock)
    public static class TideGate
    {
        public const int Step = 1;
        public const int JambTiles = 5;
        public const int SlabTiles = 10;
        public const int ArtSize = SlabTiles * 8;       // арт-пикселей на сторону плиты, 1 = 2x2 px мира
        private const float ArtCenter = 39.5f;

        // Время сцены, тики от поворота ключа игроком. Плитка снимается по мере того, как расходятся створы
        public const int KeyOut = 40, Seat = 82, Turn = 104, Snap = Turn + 9, Flow = 122, Spin = 200, Stop = 306,
            Crack = 326, Jerk = 344, Slide = 362, Slam = 424;
        public const float OpenShift = 54f;             // сдвиг створы, при котором она ушла в косяк, арт-px
        private const float JerkShift = 5f;
        private const int OpenTilesInterval = 4;

        public static bool IsAperture(in TideSealSite site, int x) => x >= site.X + JambTiles && x < site.X + JambTiles + SlabTiles;

        public static Vector2 SlabCorner(in TideSealSite site) => new Vector2(site.X + JambTiles, site.Y) * 16f;

        public static Vector2 SlabCenter(in TideSealSite site) => SlabCorner(site) + new Vector2(SlabTiles * 8f);

        // Стык створ: x стыка от середины плиты на высоте y, арт-px. Та же формула в TideGate.fx
        public static float SeamX(float y)
        {
            float u = Math.Clamp(Math.Abs(y) / ArtCenter, 0f, 1f);
            float bend = 15f * MathF.Sin(MathF.PI * MathF.Pow(u, 0.8f)) * (1f - 0.25f * u);
            int row = (int)MathF.Floor(y / 3f);
            return -Math.Sign(y) * bend + (row & 1);
        }

        // Насколько разошлась каждая створа к этому тику, арт-px
        public static float ShiftAt(int age)
        {
            if (age < Jerk)
                return 0f;
            float jerk = MathHelper.Clamp((age - Jerk) / 5f, 0f, 1f);
            if (age < Slide)
                return JerkShift * jerk * jerk * (3f - 2f * jerk);
            float slide = MathHelper.Clamp((age - Slide) / (float)(Slam - Slide), 0f, 1f);
            return JerkShift + (OpenShift - JerkShift) * MathF.Pow(slide, 2.2f);
        }

        // Одиночная игра и сервер: каждый тик сцены
        public static void UpdateOpening(in TideSealSite site, int age)
        {
            // Замок — многотайл: снятый по частям, он рассыпался бы сам. Меняем на мембрану целиком
            if (age == Jerk)
            {
                Point origin = site.LockOrigin;
                for (int x = origin.X; x < origin.X + TideSeal_tile.SizeInTiles; x++)
                    for (int y = origin.Y; y < origin.Y + TideSeal_tile.SizeInTiles; y++)
                        PutBarrier(x, y);
                Sync(site);
                return;
            }

            if (age <= Slide || age % OpenTilesInterval != 0)
                return;
            float shift = ShiftAt(age);
            bool changed = false;
            for (int x = site.X + JambTiles; x < site.X + JambTiles + SlabTiles; x++)
            {
                for (int y = site.Y; y < site.Y + site.Height; y++)
                {
                    float artX = (x - site.X - JambTiles) * 8 + 4 - ArtCenter;
                    float artY = (y - site.Y) * 8 + 4 - ArtCenter;
                    if (Math.Abs(artX - SeamX(artY)) + 4f <= shift)
                        changed |= Flood(x, y);
                }
            }
            if (changed)
                Sync(site);
        }

        // Створы ушли: проём свободен, косяки стоят
        public static void ClearAperture(in TideSealSite site)
        {
            for (int x = site.X + JambTiles; x < site.X + JambTiles + SlabTiles; x++)
                for (int y = site.Y; y < site.Y + site.Height; y++)
                    Flood(x, y);
            Sync(site);
        }

        // Подгоняет тайлы под врата: при генерации и при первом тике в уже созданных мирах.
        // Готовые врата не трогает, поэтому звать можно сколько угодно раз
        public static void Fit(in TideSealSite site, bool opened)
        {
            ushort barrier = (ushort)ModContent.TileType<TideSealBarrier_tile>();
            ushort lockType = (ushort)ModContent.TileType<TideSeal_tile>();
            bool changed = false;

            for (int x = site.X; x < site.X + site.Width; x++)
            {
                for (int y = site.Y; y < site.Y + site.Height; y++)
                {
                    if (!WorldGen.InWorld(x, y, 12))
                        continue;
                    Tile tile = Main.tile[x, y];
                    if (tile.HasTile && Main.tileContainer[tile.TileType])
                        continue;

                    if (IsAperture(site, x))
                    {
                        if (opened)
                        {
                            // Только породу и остатки печати: в открытом проёме игрок мог что-то построить
                            if (tile.HasTile && (tile.TileType == barrier || tile.TileType == lockType || IsZoneRock(tile.TileType)))
                                changed |= Flood(x, y);
                        }
                        else if (!tile.HasTile || tile.TileType != barrier && tile.TileType != lockType)
                        {
                            PutBarrier(x, y);
                            changed = true;
                        }
                        continue;
                    }

                    if (!tile.HasTile || !Main.tileSolid[tile.TileType] || Main.tileSolidTop[tile.TileType])
                    {
                        PutBarrier(x, y);
                        changed = true;
                    }
                    else if (tile.Slope != SlopeType.Solid || tile.IsHalfBlock)
                    {
                        tile.Slope = SlopeType.Solid;
                        tile.IsHalfBlock = false;
                        changed = true;
                    }
                }
            }

            if (!opened)
                changed |= PutLock(site, lockType);
            if (changed && !WorldGen.generatingWorld)
                Sync(site);
        }

        private static bool PutLock(in TideSealSite site, ushort lockType)
        {
            Point origin = site.LockOrigin;
            bool whole = true;
            for (int dx = 0; dx < TideSeal_tile.SizeInTiles; dx++)
                for (int dy = 0; dy < TideSeal_tile.SizeInTiles; dy++)
                {
                    Tile tile = Main.tile[origin.X + dx, origin.Y + dy];
                    whole &= tile.HasTile && tile.TileType == lockType && tile.TileFrameX == dx * TideSeal_tile.FrameStep;
                }
            if (whole)
                return false;

            for (int dx = 0; dx < TideSeal_tile.SizeInTiles; dx++)
                for (int dy = 0; dy < TideSeal_tile.SizeInTiles; dy++)
                {
                    Tile tile = Main.tile[origin.X + dx, origin.Y + dy];
                    tile.ResetToType(lockType);
                    tile.TileFrameX = (short)(dx * TideSeal_tile.FrameStep);
                    tile.TileFrameY = (short)(dy * TideSeal_tile.FrameStep);
                    tile.LiquidAmount = 0;
                }
            return true;
        }

        private static bool IsZoneRock(int type)
            => type == ModContent.TileType<Tidestone_tile>() || type == ModContent.TileType<Rootstone_tile>();

        private static void PutBarrier(int x, int y)
        {
            Tile tile = Main.tile[x, y];
            tile.ResetToType((ushort)ModContent.TileType<TideSealBarrier_tile>());
            tile.LiquidAmount = 0;
        }

        // Врата стоят глубоко под водой: пустой карман засосало бы течением, заливаем сразу
        private static bool Flood(int x, int y)
        {
            Tile tile = Main.tile[x, y];
            if (!tile.HasTile)
                return false;
            tile.HasTile = false;
            tile.LiquidType = LiquidID.Water;
            tile.LiquidAmount = 255;
            return true;
        }

        private static void Sync(in TideSealSite site)
        {
            if (Main.netMode == NetmodeID.Server)
                NetMessage.SendTileSquare(-1, site.X, site.Y, site.Width, site.Height);
        }
    }

    // Порода под косяками врат не ломается: иначе арка повисла бы над дырой, а печать можно было бы обойти впритык
    public class TideGateTileLock : GlobalTile
    {
        private static bool Locked(int i, int j)
            => TideSealSystem.StepAt(i, j) == TideGate.Step && TideSealSystem.TryGetSite(TideGate.Step, out TideSealSite site)
               && !TideGate.IsAperture(site, i);

        public override bool CanKillTile(int i, int j, int type, ref bool blockDamaged) => !Locked(i, j);

        public override bool CanExplode(int i, int j, int type) => !Locked(i, j);

        public override bool CanReplace(int i, int j, int type, int tileTypeBeingPlaced) => !Locked(i, j);

        public override bool Slope(int i, int j, int type) => !Locked(i, j);
    }
}
