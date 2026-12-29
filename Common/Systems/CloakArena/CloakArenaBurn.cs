using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Audio;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.ObjectData;
using SoADev.Common.Graphics.Particles;
using SoADev.Common.Utils;
using SoADev.Content.NPCs.Bosses;
using SoADev.Content.Projectiles.VoidWandererFight;

namespace SoADev.Common.Systems.CloakArena
{
    // Украденное солнце сжигает обстановку арены (лучи пускает StolenSun.Burn.cs). Клетка копит жар, пока на ней свет:
    // чернеет, тлеет, а разгоревшись, догорает и в тени. Сгоревшего до конца боя нет: арену заново ставит только новый бой.
    // Горит всё, кроме самого мешка. Жар каждая машина считает сама — по нему рисуется тление; убирает клетки сервер
    // и рассылает их номера: тысяча клеток — два килобайта.
    public class CloakArenaBurn : ModSystem
    {
        internal const int SweepTicks = 4;                  // раз во столько тиков свет проходит по арене
        private const float BlockTicks = 105f, LooseTicks = 72f, WallTicks = 180f;    // сколько держится на свету
        private const float Uneven = 0.35f;                 // разброс: выгорает рваным краем, а не строем
        private const float Caught = 0.7f;                  // разгорелось: дальше горит само
        private const float Alone = 0.35f;                  // с какой скоростью против горения на свету
        private const float TearRagged = 150f;              // неровность края, по который всё уже сорвано, px

        private static Rectangle _area;
        private static float[] _tileHeat = [], _wallHeat = [];
        private static int[] _seen = [];
        private static bool[] _taken = [];
        private static int _sweep;
        private static readonly List<int> _tiles = [], _walls = [];

        public override void ClearWorld() => Forget();

        public override void Unload() => Forget();

        private static void Forget()
        {
            _area = Rectangle.Empty;
            _tileHeat = [];
            _wallHeat = [];
            _seen = [];
            _taken = [];
        }

        private static bool Ready
        {
            get
            {
                Rectangle area = CloakArenaSystem.Area;
                if (area.Width <= 0 || CloakArenaSystem.Data == null)
                    return false;
                if (area == _area)
                    return true;
                _area = area;
                int count = area.Width * area.Height;
                _tileHeat = new float[count];
                _wallHeat = new float[count];
                _seen = new int[count];
                _taken = new bool[count];
                _sweep = 0;
                return true;
            }
        }

        public override void PostUpdateEverything()
        {
            if (!CloakArenaSystem.Standing && _area.Width > 0)
                Forget();       // следующая арена может встать на то же место
        }

        private static int Index(int x, int y) => x * _area.Height + y;

        private static float Hash(int index, int salt) => VoidWanderer.HashOf(index % 4999, salt + index / 4999);

        private static bool Solid(int type) => Main.tileSolid[type] && !Main.tileSolidTop[type];

        // Золотой зажим горловины держит мешок: он остаётся
        private static bool Burns(int x, int y) => !CloakArenaSystem.IsOutside(x, y);
        private static bool TileBurns(Tile tile) => tile.HasTile && tile.TileType != TileID.GoldBrick;

        // --- Жар ---

        internal static bool BeginSweep()
        {
            if (!Ready)
                return false;
            _sweep++;
            return true;
        }

        // Свет дошёл до клетки (x, y от угла арены); power — во сколько раз он жарче полуденного. За проход считается один раз
        internal static void Singe(int x, int y, float power)
        {
            int i = Index(x, y);
            if (_seen[i] == _sweep || !Burns(x, y))
                return;
            _seen[i] = _sweep;
            Tile tile = Main.tile[_area.X + x, _area.Y + y];
            if (TileBurns(tile))
                _tileHeat[i] += power * TileStep(tile, i);
            if (tile.WallType != WallID.None)
                _wallHeat[i] += power * WallStep(i);
        }

        private static float TileStep(Tile tile, int i) => SweepTicks / ((Solid(tile.TileType) ? BlockTicks : LooseTicks) * MathHelper.Lerp(1f - Uneven, 1f + Uneven, Hash(i, 1)));
        private static float WallStep(int i) => SweepTicks / (WallTicks * MathHelper.Lerp(1f - Uneven, 1f + Uneven, Hash(i, 2)));

        // Проход кончился: что разгорелось, горит дальше, что догорело, исчезает
        internal static void EndSweep()
        {
            for (int x = 0; x < _area.Width; x++)
            {
                for (int y = 0; y < _area.Height; y++)
                {
                    int i = Index(x, y);
                    bool hotTile = _tileHeat[i] >= Caught, hotWall = _wallHeat[i] >= Caught;
                    if (!hotTile && !hotWall)
                        continue;
                    Tile tile = Main.tile[_area.X + x, _area.Y + y];
                    if (hotTile && tile.HasTile)
                    {
                        _tileHeat[i] = MathF.Min(1f, _tileHeat[i] + Alone * TileStep(tile, i));
                        if (_tileHeat[i] >= 1f)
                            TakeTile(x, y);
                    }
                    if (hotWall && tile.WallType != WallID.None)
                    {
                        _wallHeat[i] = MathF.Min(1f, _wallHeat[i] + Alone * WallStep(i));
                        if (_wallHeat[i] >= 1f)
                            _walls.Add(i);
                    }
                }
            }
            Remove(torn: false);
        }

        // Дыра срывает всё, что ближе reach
        internal static void Tear(Vector2 hole, float reach)
        {
            if (!Ready)
                return;
            for (int x = 0; x < _area.Width; x++)
            {
                for (int y = 0; y < _area.Height; y++)
                {
                    Tile tile = Main.tile[_area.X + x, _area.Y + y];
                    if (!tile.HasTile && tile.WallType == WallID.None || !Burns(x, y))
                        continue;
                    int i = Index(x, y);
                    if (Vector2.Distance(hole, new Vector2(_area.X + x, _area.Y + y) * 16f + new Vector2(8f)) + TearRagged * Hash(i, 3) > reach)
                        continue;
                    if (TileBurns(tile))
                        TakeTile(x, y);
                    if (tile.WallType != WallID.None)
                        _walls.Add(i);
                }
            }
            Remove(torn: true);
        }

        // Мебель исчезает целиком: от сундука не остаётся половины
        private static void TakeTile(int x, int y)
        {
            Tile tile = Main.tile[_area.X + x, _area.Y + y];
            if (Main.tileFrameImportant[tile.TileType] && TileObjectData.GetTileData(tile) is { } data && (data.Width > 1 || data.Height > 1))
            {
                Point16 corner = TileObjectData.TopLeft(_area.X + x, _area.Y + y);
                for (int i = 0; i < data.Width; i++)
                {
                    for (int j = 0; j < data.Height; j++)
                    {
                        if (_area.Contains(corner.X + i, corner.Y + j) && Main.tile[corner.X + i, corner.Y + j] is { HasTile: true } part && part.TileType == tile.TileType)
                            Take(Index(corner.X + i - _area.X, corner.Y + j - _area.Y));
                    }
                }
            }
            Take(Index(x, y));
        }

        private static void Take(int i)
        {
            if (_taken[i])
                return;
            _taken[i] = true;
            _tiles.Add(i);
        }

        // --- Убрать клетки ---

        private static void Remove(bool torn)
        {
            if (_tiles.Count + _walls.Count > 0 && Main.netMode != NetmodeID.MultiplayerClient)
            {
                if (Main.netMode == NetmodeID.Server)
                    Send(torn);
                Apply(torn);
            }
            foreach (int i in _tiles)
                _taken[i] = false;
            _tiles.Clear();
            _walls.Clear();
        }

        private static void Send(bool torn)
        {
            ModPacket packet = ModContent.GetInstance<SoADev>().GetPacket();
            packet.Write((byte)SoAPacketType.WandererBurn);
            packet.Write(torn);
            foreach (List<int> cells in (ReadOnlySpan<List<int>>)[_tiles, _walls])
            {
                packet.Write((ushort)cells.Count);
                foreach (int i in cells)
                    packet.Write((ushort)i);
            }
            packet.Send();
        }

        internal static void Receive(BinaryReader reader)
        {
            bool torn = reader.ReadBoolean();
            var tiles = new List<int>();
            var walls = new List<int>();
            foreach (List<int> cells in (ReadOnlySpan<List<int>>)[tiles, walls])
            {
                for (int left = reader.ReadUInt16(); left > 0; left--)
                    cells.Add(reader.ReadUInt16());
            }
            if (Main.netMode != NetmodeID.MultiplayerClient || !Ready)
                return;
            int count = _area.Width * _area.Height;
            _tiles.Clear();
            _walls.Clear();
            _tiles.AddRange(tiles.FindAll(i => i < count));
            _walls.AddRange(walls.FindAll(i => i < count));
            Apply(torn);
            _tiles.Clear();
            _walls.Clear();
        }

        private static void Apply(bool torn)
        {
            Vector2 middle = Vector2.Zero;
            foreach (int i in _tiles)
            {
                Point at = Cell(i);
                Tile tile = Main.tile[at.X, at.Y];
                if (!Main.dedServ && tile.HasTile)
                    StolenSun.Shed(at.X, at.Y, torn);
                if (Main.netMode != NetmodeID.MultiplayerClient)
                    Empty(at.X, at.Y);
                tile.ClearTile();
                _tileHeat[i] = 0f;
                middle += at.ToWorldCoordinates();
                StolenSun.Opened(i);
            }
            foreach (int i in _walls)
            {
                Point at = Cell(i);
                if (!Main.dedServ && !torn && Main.rand.NextBool(3))
                    StolenSun.Shed(at.X, at.Y, torn: false);
                Main.tile[at.X, at.Y].WallType = WallID.None;
                _wallHeat[i] = 0f;
            }
            foreach (int i in _tiles)
                Settle(Cell(i), tiles: true);
            foreach (int i in _walls)
                Settle(Cell(i), tiles: false);
            if (!Main.dedServ && !torn && _tiles.Count > 0)
                SoundEngine.PlaySound(SoundID.LiquidsWaterLava with { Volume = 0.35f, Pitch = -0.3f, PitchVariance = 0.3f, MaxInstances = 3 }, middle / _tiles.Count);
        }

        private static Point Cell(int i) => new(_area.X + i / _area.Height, _area.Y + i % _area.Height);

        // Сундук и табличка — не только тайл
        private static void Empty(int x, int y)
        {
            Tile tile = Main.tile[x, y];
            if (!tile.HasTile)
                return;
            if (Main.tileContainer[tile.TileType] && Chest.FindChest(x, y) is >= 0 and var chest)
                ChestRemoval.Remove(chest);
            if (Main.tileSign[tile.TileType])
            {
                for (int i = 0; i < Main.sign.Length; i++)
                {
                    if (Main.sign[i] != null && Main.sign[i].x == x && Main.sign[i].y == y)
                        Main.sign[i] = null;
                }
            }
            if (TileEntity.ByPosition.TryGetValue(new Point16(x, y), out TileEntity entity))
            {
                TileEntity.ByID.Remove(entity.ID);
                TileEntity.ByPosition.Remove(new Point16(x, y));
            }
        }

        // Соседи перерисовывают край, а мебель, оставшаяся без опоры, занимается сама
        private static void Settle(Point at, bool tiles)
        {
            for (int x = Math.Max(at.X - 1, _area.X); x <= Math.Min(at.X + 1, _area.Right - 1); x++)
            {
                for (int y = Math.Max(at.Y - 1, _area.Y); y <= Math.Min(at.Y + 1, _area.Bottom - 1); y++)
                {
                    Tile tile = Main.tile[x, y];
                    if (!tiles)
                    {
                        if (tile.WallType != WallID.None)
                            Framing.WallFrame(x, y);
                    }
                    else if (tile.HasTile && !Main.tileFrameImportant[tile.TileType])
                        WorldGen.TileFrame(x, y);
                    else if (tile.HasTile && !TileID.Sets.Platforms[tile.TileType] && Burns(x - _area.X, y - _area.Y))
                    {
                        int i = Index(x - _area.X, y - _area.Y);
                        _tileHeat[i] = MathF.Max(_tileHeat[i], Caught);
                    }
                }
            }
        }

        // --- Вид ---

        internal static float HeatAt(int x, int y) => _area.Width > 0 && _area.Contains(x, y) ? _tileHeat[Index(x - _area.X, y - _area.Y)] : 0f;

        // Как выглядит горящая клетка: tint — насколько почернела, ember — как светится жаром (без альфы: свет)
        internal static bool Look(int x, int y, out Color tint, out Color ember)
        {
            float heat = HeatAt(x, y);
            tint = Color.White;
            ember = Color.Transparent;
            if (heat <= 0.04f)
                return false;
            tint = Color.Lerp(Color.White, new Color(74, 52, 48), MathF.Min(1f, heat * 1.3f));
            float glow = MathHelper.Clamp((heat - 0.25f) / 0.75f, 0f, 1f);
            // тлеет ступенями и вразнобой, как угли
            float beat = 0.7f + 0.3f * MathF.Sin(Main.GameUpdateCount * 0.21f + Hash(Index(x - _area.X, y - _area.Y), 4) * MathHelper.TwoPi);
            glow = MathF.Floor(glow * beat * 6f + 0.5f) / 6f;
            ember = Color.Lerp(new Color(255, 72, 20, 0), new Color(255, 196, 96, 0), glow) * glow;
            return true;
        }

        // Раз в тик: угли светят, искрят и дымят
        internal static void Smoulder()
        {
            if (!Ready)
                return;
            Rectangle view = new((int)(Main.screenPosition.X / 16f) - 6, (int)(Main.screenPosition.Y / 16f) - 6, Main.screenWidth / 16 + 12, Main.screenHeight / 16 + 12);
            view = Rectangle.Intersect(view, _area);
            for (int x = view.X; x < view.Right; x++)
            {
                for (int y = view.Y; y < view.Bottom; y++)
                {
                    float heat = _tileHeat[Index(x - _area.X, y - _area.Y)];
                    if (heat < 0.35f || !Main.tile[x, y].HasTile)
                        continue;
                    if ((x + y) % 2 == 0)
                        Lighting.AddLight(x, y, 0.9f * heat, 0.4f * heat, 0.12f * heat);
                    if (Main.rand.NextFloat() > 0.05f * heat)
                        continue;
                    var at = new Vector2(x * 16 + Main.rand.Next(16), y * 16 + Main.rand.Next(16));
                    if (Main.rand.NextBool(3))
                        Dust.NewDustPerfect(at, DustID.Smoke, new Vector2(Main.rand.NextFloat(-0.4f, 0.4f), -1.2f), 120, new Color(60, 50, 56), Main.rand.NextFloat(0.9f, 1.4f)).noGravity = true;
                    else
                        SoAParticles.SpawnEmber(at, new Vector2(Main.rand.NextFloat(-0.5f, 0.5f), Main.rand.NextFloat(-2f, -0.6f)), new Color(255, 128, 48), 2f, Main.rand.Next(20, 40));
                }
            }
        }
    }

    public class CloakArenaBurnLook : GlobalTile
    {
        public override void DrawEffects(int i, int j, int type, Microsoft.Xna.Framework.Graphics.SpriteBatch spriteBatch, ref TileDrawInfo drawData)
        {
            if (!CloakArenaBurn.Look(i, j, out Color tint, out Color ember))
                return;
            drawData.colorTint = drawData.colorTint.MultiplyRGB(tint);
            drawData.finalColor = drawData.finalColor.MultiplyRGB(tint);
            // Свечение игра рисует целым кадром: на скосах оно вылезло бы за край
            if (ember.PackedValue == 0 || drawData.glowTexture != null || drawData.tileCache.Slope != SlopeType.Solid || drawData.tileCache.IsHalfBlock)
                return;
            drawData.glowTexture = drawData.drawTexture;
            drawData.glowSourceRect = new Rectangle(drawData.tileFrameX + drawData.addFrX, drawData.tileFrameY + drawData.addFrY, drawData.tileWidth, drawData.tileHeight);
            drawData.glowColor = ember;
        }
    }
}
