using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Systems;
using SoADev.Common.Utils;
using SoADev.Content.Walls;

namespace SoADev.Common.Graphics.Atmosphere
{
    // Вид пещеры с мерцанием: жеода. По стенам идут кольца агата, повторяющие её очертания (AgatePainter),
    // в проёме между ними виден дальний грот, куда уходит озеро (.Scene.cs). Всё это фон: рисуется сразу поверх
    // стен, под блоками и существами, и только там, где стоит природная стена Agate_wall, — свою стену игрока
    // не закрывает, в пещерах из старых миров без неё не появляется.
    //
    // Рисунок считается в фоновом потоке, когда игрок подходит к вратам, и заново, если форма пещеры изменилась.
    // Свет: проём и жилы светят сами (точки _lamps), агат освещён миром; всё складывает шейдер ShimmerVault.fx.
    // Блоки островка тоже берут рисунок отсюда (AgateSlab), их рисует сам Agate_tile.
    // «Фон: выкл.» прячет дальний грот, на его месте сплошной агат
    public partial class ShimmerVaultView : ModSystem
    {
        private const int Margin = 3;                  // тайлов вокруг пещеры: игрок мог раскопать стенки
        private const int WatchTiles = 70;             // за столько до пещеры рисунок уже готовится
        private const int CheckPeriod = 40;            // тиков между проверками формы
        private const int FirstCheckPeriod = 8;        // пока рисунка нет
        private const int LampStep = 3;                // свой свет пещеры — точка на 3x3 тайла
        private const int ArtPx = 2;

        private static readonly Vector3 LampHigh = new(0.42f, 0.34f, 0.62f);        // проём под сводом
        private static readonly Vector3 LampLow = new(0.74f, 0.58f, 0.94f);         // проём у озера
        private static readonly Vector3 VeinLight = new(0.50f, 0.45f, 0.64f);       // агат без проёма: спуск
        private static readonly Vector3 TipLight = new(0.40f, 0.44f, 0.62f);

        private static readonly Vector3 SlabLight = new(0.80f, 0.76f, 0.88f);       // срез островка просвечивает: в толще блоков света нет

        private static Asset<Effect> _effect;
        private static Texture2D _agate, _marks, _light, _slab;
        private static Color[] _lightCells;
        private static Task<(AgatePainter Walls, AgateSlab Island)> _painting;
        private static int _paintingShape, _shownShape;
        private static Rectangle _paintingArea, _paintingIsland;
        private static int _paintingPool;

        // Готовый рисунок: клетки мира, которые он занимает, строка озера и точки света
        private static Rectangle _area, _slabArea;
        private static int _poolTop;
        private static readonly List<(Point Tile, Vector3 Color)> _lamps = new();

        private static bool Ready => _agate != null;

        public override void Load()
        {
            if (Main.dedServ)
                return;
            _effect = Mod.Assets.Request<Effect>("Assets/Effects/ShimmerVault");
            LoadScene();
            On_Main.CheckMonoliths += PaintSceneBeforeFrame;
            On_Main.DoDraw_WallsAndBlacks += DrawAfterWalls;
        }

        public override void Unload()
        {
            if (Main.dedServ)
                return;
            _effect = null;
            _painting = null;
            UnloadScene();
            Main.QueueMainThreadAction(DropPicture);
        }

        public override void ClearWorld()
        {
            _painting = null;
            _shownShape = _paintingShape = 0;
            if (!Main.dedServ)
                Main.QueueMainThreadAction(DropPicture);
        }

        private static void DropPicture()
        {
            _agate?.Dispose();
            _marks?.Dispose();
            _light?.Dispose();
            _slab?.Dispose();
            _agate = _marks = _light = _slab = null;
            _lamps.Clear();
            _drips.Clear();
        }

        private static Rectangle CaveArea()
        {
            Rectangle area = Rectangle.Union(ShimmerVaultSystem.Neck, ShimmerVaultSystem.Chamber);
            area.Inflate(Margin, Margin);
            return area;
        }

        private static Rectangle ScreenTiles(int margin)
            => new((int)(Main.screenPosition.X / 16f) - margin, (int)(Main.screenPosition.Y / 16f) - margin,
                Main.screenWidth / 16 + margin * 2 + 2, Main.screenHeight / 16 + margin * 2 + 2);

        public override void PostUpdateEverything()
        {
            if (Main.dedServ || !ShimmerVaultSystem.Placed)
                return;
            Rectangle area = CaveArea();
            if (!area.Intersects(ScreenTiles(WatchTiles)))
                return;
            TakePainted();
            if (_painting == null && Main.GameUpdateCount % (uint)(Ready ? CheckPeriod : FirstCheckPeriod) == 0)
                CheckShape(area);
            if (Ready)
                Shine();
        }

        #region Рисунок

        // Клетки полости вместе со скосами и вырытым игроком. Островок — не стенка: кольца вокруг него не нужны
        private static void CheckShape(Rectangle area)
        {
            if (!IsLoaded(area))
                return;
            int wall = ModContent.WallType<Agate_wall>();
            var open = new bool[area.Width * area.Height];
            int shape = 17, count = 0;
            for (int y = 0; y < area.Height; y++)
            {
                for (int x = 0; x < area.Width; x++)
                {
                    Tile tile = Main.tile[area.X + x, area.Y + y];
                    bool hollow = tile.WallType == wall
                        && (!ShimmerVaultDecor.IsRock(tile) || ShimmerVaultSystem.Island.Contains(area.X + x, area.Y + y));
                    open[y * area.Width + x] = hollow;
                    if (hollow)
                        count++;
                    shape = unchecked(shape * 31 + (hollow ? 7 : 3));
                }
            }
            if (count == 0)
                return;
            int pool = ShimmerVaultSystem.PoolTop - area.Y;
            shape = unchecked(shape * 31 + pool);
            AgateSlab.Piece[] pieces = IslandPieces(out Rectangle island);
            foreach (AgateSlab.Piece piece in pieces)
                shape = unchecked(shape * 31 + (int)piece);
            if (shape == _shownShape)
                return;

            int neckBottom = ShimmerVaultSystem.Chamber.Y - area.Y, seed = area.X * 7919 + area.Y;
            _paintingShape = shape;
            _paintingArea = area;
            _paintingPool = pool;
            _paintingIsland = island;
            _painting = Task.Run(() =>
            {
                var painter = new AgatePainter(open, area.Width, area.Height, pool, seed, (_, y) => y < neckBottom);
                painter.Paint();
                return (painter, pieces.Length == 0 ? null : new AgateSlab(pieces, island.Width, island.Height, seed));
            });
        }

        // Дно под островком от него отличает стена (ShimmerVaultDecor.MarkBed)
        private static bool IsIslandBlock(int x, int y)
            => ShimmerVaultSystem.Island.Contains(x, y) && Main.tile[x, y].WallType != WallID.None;

        // Блоки островка с каёмкой в клетку: где он врастает в дно, кромки нет
        private static AgateSlab.Piece[] IslandPieces(out Rectangle area)
        {
            area = ShimmerVaultSystem.Island;
            if (area.IsEmpty)
                return [];
            area.Inflate(1, 1);
            var pieces = new AgateSlab.Piece[area.Width * area.Height];
            for (int i = 0; i < pieces.Length; i++)
            {
                Tile tile = Main.tile[area.X + i % area.Width, area.Y + i / area.Width];
                if (!tile.HasTile || !Main.tileSolid[tile.TileType])
                    continue;
                if (!IsIslandBlock(area.X + i % area.Width, area.Y + i / area.Width))
                {
                    pieces[i] = AgateSlab.Piece.Bed;
                    continue;
                }
                pieces[i] = tile.Slope switch
                {
                    SlopeType.SlopeDownLeft => AgateSlab.Piece.NoTopRight,
                    SlopeType.SlopeDownRight => AgateSlab.Piece.NoTopLeft,
                    SlopeType.SlopeUpLeft => AgateSlab.Piece.NoBottomRight,
                    SlopeType.SlopeUpRight => AgateSlab.Piece.NoBottomLeft,
                    _ => AgateSlab.Piece.Full,
                };
            }
            return pieces;
        }

        // У клиента в сетевой игре мир приходит кусками
        private static bool IsLoaded(Rectangle area)
            => Main.sectionManager.TileLoaded(area.Left, area.Top) && Main.sectionManager.TileLoaded(area.Right - 1, area.Top)
                && Main.sectionManager.TileLoaded(area.Left, area.Bottom - 1) && Main.sectionManager.TileLoaded(area.Right - 1, area.Bottom - 1);

        private static void TakePainted()
        {
            if (_painting is not { IsCompleted: true })
                return;
            Task<(AgatePainter Walls, AgateSlab Island)> done = _painting;
            _painting = null;
            _shownShape = _paintingShape;
            if (done.IsFaulted)
            {
                ModContent.GetInstance<ShimmerVaultView>().Mod.Logger.Warn("Shimmer cave picture failed: " + done.Exception);
                return;
            }

            (AgatePainter painter, AgateSlab slab) = done.Result;
            DropPicture();
            _area = _paintingArea;
            _poolTop = _area.Y + _paintingPool;
            GraphicsDevice device = Main.graphics.GraphicsDevice;
            _agate = new Texture2D(device, painter.Width, painter.Height);
            _agate.SetData(painter.Colors);
            _marks = new Texture2D(device, painter.Width, painter.Height);
            _marks.SetData(painter.Marks);
            if (slab != null)
            {
                _slabArea = _paintingIsland;
                _slab = new Texture2D(device, slab.Width * ArtPx, slab.Height * ArtPx);
                _slab.SetData(Doubled(slab));
            }
            _light = new Texture2D(device, _area.Width, _area.Height);
            _lightCells = new Color[_area.Width * _area.Height];
            PlaceLamps(painter);
            PlaceDrips(painter);
        }

        // Блоки игра рисует со сглаживанием: растянутый срез размылся бы, поэтому он сразу в пикселях мира
        private static Color[] Doubled(AgateSlab slab)
        {
            var pixels = new Color[slab.Width * slab.Height * ArtPx * ArtPx];
            for (int i = 0; i < pixels.Length; i++)
            {
                int width = slab.Width * ArtPx, from = (i / width / ArtPx * slab.Width + i % width / ArtPx) * 4;
                pixels[i] = new Color(slab.Colors[from], slab.Colors[from + 1], slab.Colors[from + 2], slab.Colors[from + 3]);
            }
            return pixels;
        }

        private static void PlaceLamps(AgatePainter painter)
        {
            float room = Math.Max(_poolTop - ShimmerVaultSystem.Chamber.Y, 1);
            for (int y = LampStep / 2; y < _area.Height; y += LampStep)
            {
                for (int x = LampStep / 2; x < _area.Width; x += LampStep)
                {
                    int artX = x * AgatePainter.Cell + AgatePainter.Cell / 2, artY = y * AgatePainter.Cell + AgatePainter.Cell / 2;
                    if (!painter.IsHollow(artX, artY))
                        continue;
                    float up = MathHelper.Clamp((_poolTop - _area.Y - y) / room, 0f, 1f);
                    Vector3 color = painter.IsOpening(artX, artY) ? Vector3.Lerp(LampLow, LampHigh, up) : VeinLight;
                    _lamps.Add((new Point(_area.X + x, _area.Y + y), color));
                }
            }
            foreach ((int x, int y) in painter.Tips)
                _lamps.Add((new Point(_area.X + x / AgatePainter.Cell, _area.Y + y / AgatePainter.Cell), TipLight));
        }

        private static void Shine()
        {
            Rectangle seen = ScreenTiles(20);
            foreach ((Point tile, Vector3 color) in _lamps)
            {
                if (seen.Contains(tile))
                    Lighting.AddLight(tile.X, tile.Y, color.X, color.Y, color.Z);
            }
        }

        #endregion

        #region В кадр

        private static void DrawAfterWalls(On_Main.orig_DoDraw_WallsAndBlacks orig, Main self)
        {
            orig(self);
            if (Main.gameMenu || !Ready || !ShimmerVaultSystem.Placed || !_effect.IsLoaded || !_area.Intersects(ScreenTiles(1)))
                return;

            GatherLight();
            GraphicsDevice device = Main.graphics.GraphicsDevice;
            SpriteBatch sb = Main.spriteBatch;
            Vector2 corner = (_area.Location.ToVector2() * 16f - Main.screenPosition).Floor();
            var size = new Vector2(_area.Width, _area.Height) * 16f;
            var screen = new Vector2(Main.screenWidth, Main.screenHeight);

            SoAVfx.BeginPixelImmediate(sb);
            Effect effect = _effect.Value;
            EffectParameterCollection p = effect.Parameters;
            p["uTime"].SetValue(Main.GlobalTimeWrappedHourly);
            p["uSize"].SetValue(new Vector2(_agate.Width, _agate.Height));
            p["uTiles"].SetValue(new Vector2(_area.Width, _area.Height));
            p["uSceneScale"].SetValue(size / screen);
            p["uSceneShift"].SetValue(corner / screen);
            p["uPool"].SetValue((float)(_poolTop - _area.Y) * AgatePainter.Cell);
            p["uSceneOn"].SetValue(_sceneDrawn ? 1f : 0f);
            p["uView"].SetValue((Main.screenPosition + screen / 2f - _area.Center.ToVector2() * 16f) / ArtPx);
            device.Textures[1] = _sceneDrawn ? _scene : _agate;
            device.SamplerStates[1] = SamplerState.PointClamp;
            device.Textures[2] = _marks;
            device.SamplerStates[2] = SamplerState.PointClamp;
            device.Textures[3] = _light;
            device.SamplerStates[3] = SamplerState.LinearClamp;
            effect.CurrentTechnique.Passes["VaultPass"].Apply();
            sb.Draw(_agate, corner, null, Color.White, 0f, Vector2.Zero, ArtPx, SpriteEffects.None, 0f);

            SoAVfx.BeginPixelDeferred(sb);
            DrawDrips(sb, corner);
            DrawMotes(sb, corner);
            SoAVfx.EndPixelBatch(sb);
        }

        // Блок островка: вместо узора плитки — кусок его среза. false — рисовать обычную плитку.
        // Четыре четверти клетки, каждая со своим светом
        internal static bool TryDrawIsland(SpriteBatch sb, int i, int j)
        {
            Tile tile = Main.tile[i, j];
            if (_slab == null || !IsIslandBlock(i, j) || tile.TileColor != PaintID.None || tile.IsHalfBlock || tile.IsActuated)
                return false;
            const int Quarter = 8;
            Vector2 zero = Main.drawToScreen ? Vector2.Zero : new Vector2(Main.offScreenRange);
            for (int k = 0; k < 4; k++)
            {
                int u = k % 2, v = k / 2;
                var world = new Vector2(i * 16 + u * Quarter, j * 16 + v * Quarter);
                var source = new Rectangle((i - _slabArea.X) * 16 + u * Quarter, (j - _slabArea.Y) * 16 + v * Quarter, Quarter, Quarter);
                var color = new Color(Vector3.Max(Lighting.GetSubLight(world + new Vector2(Quarter / 2f)), SlabLight));
                sb.Draw(_slab, world - Main.screenPosition.Floor() + zero, source, color);
            }
            return true;
        }

        // Свет мира по клеткам; в альфе — можно ли здесь рисовать: своя стена игрока остаётся своей
        private static void GatherLight()
        {
            int wall = ModContent.WallType<Agate_wall>();
            Rectangle seen = Rectangle.Intersect(_area, ScreenTiles(2));
            for (int y = seen.Top; y < seen.Bottom; y++)
            {
                for (int x = seen.Left; x < seen.Right; x++)
                {
                    Tile tile = Main.tile[x, y];
                    Color light = Lighting.GetColor(x, y);
                    light.A = tile.WallType == wall || ShimmerVaultDecor.IsRock(tile) ? byte.MaxValue : (byte)0;
                    _lightCells[(y - _area.Y) * _area.Width + x - _area.X] = light;
                }
            }
            _light.SetData(_lightCells);
        }

        #endregion
    }
}
