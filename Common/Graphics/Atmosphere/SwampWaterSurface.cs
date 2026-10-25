using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using SoA.Common.Config;
using SoA.Common.Systems.JungleLake;

namespace SoA.Common.Graphics.Atmosphere
{
    // Зеркало болотного озера: вязкая рябь. По всей ширине озера — поле высот, столбец на
    // арт-пиксель (2 px). Волна идёт медленно и быстро вязнет: вязкость гасит мелкую рябь раньше
    // крупной, и поверхность колышется тяжело, как кисель. Возмущает её всё, что пересекает
    // зеркало (игрок, мобы, снаряды), капли дождя и лопнувшие пузыри газа (SwampAmbience — Poke).
    // Сваи и блоки в воде — стенки: волна от них отражается, сами они не качаются.
    // Рисует шейдер дымки (SwampHaze.fx): сдвигает кадр у зеркала на высоту волны и кладёт
    // поверх ряску, маслянистый блик и муть. Здесь — только числа и текстура. Только клиент
    public class SwampWaterSurface : ModSystem
    {
        public const int ColumnPx = 2;
        public const float MaxWavePx = 8f;               // = MaxWave в SwampHaze.fx
        public const int BaseUpTiles = 32;               // высота зеркала в текстуре — от WaterTopY минус столько тайлов

        private const int MarginTiles = 4;
        private const int ActiveReachTiles = 160;        // игрок дальше от озера — не считаем
        private const int SurfaceRefreshTicks = 30;
        private const int SurfaceScanUpTiles = 12;       // переполненное озеро стоит выше WaterTopY
        private const int MinWater = 32;                 // столько жидкости в тайле — уже вода

        // Волна
        private const float Spread = 0.25f;              // жёсткость: волна идёт ~0.5 столбца за тик, всплеск гаснет за ~8 тайлов
        private const float Viscosity = 0.1f;            // сглаживает скорость по соседям — мелкая рябь вязнет
        private const float Restore = 0.003f;            // тянет к ровному
        private const float Damping = 0.99f;
        private const float MaxSpeed = 3f;

        // Возмущения
        private const float SurfaceBandPx = 10f;         // сущность в стольких px от зеркала его трогает
        private const float VerticalCoupling = 0.16f;    // вход и выход из воды
        private const float WakeCoupling = 0.05f;        // ход вдоль зеркала
        private const float ProjectileCoupling = 0.5f;
        private const float RainDropsPerColumn = 0.0005f; // за тик в сильный дождь
        private const float RainDropImpulse = 1.1f;

        private static float[] _height = Array.Empty<float>();
        private static float[] _speed = Array.Empty<float>();
        private static float[] _scratch = Array.Empty<float>();
        private static float[] _surface = Array.Empty<float>();   // по тайлам: px мира, -1 — воды нет
        private static float[] _bed = Array.Empty<float>();       // по тайлам: px мира, где под зеркалом начинается дно
        private static bool[] _blocked = Array.Empty<bool>();     // по тайлам: свая или блок на зеркале
        private static Color[] _pixels = Array.Empty<Color>();
        private static Texture2D _texture;
        private static int _leftTile;
        private static int _surfaceAge;

        // Готово для шейдера: текстура столбцов, два ряда. Верхний: R — высота волны, GB — высота
        // зеркала, A — вода (половина — свая в воде). Нижний: GB — высота дна
        public static bool Active { get; private set; }
        public static Texture2D Texture => _texture;
        public static float LeftPx => _leftTile * 16f;
        public static float WidthPx => _height.Length * ColumnPx;
        public static float SurfaceBasePx => (JungleLakeWorldData.WaterTopY - BaseUpTiles) * 16f;

        // Высота волны над ровным зеркалом в этой точке, px (+ вверх)
        public static float WaveAt(float worldX)
        {
            int column = (int)((worldX - LeftPx) / ColumnPx);
            return Active && column >= 0 && column < _height.Length ? _height[column] : 0f;
        }

        // Толкнуть зеркало: impulse < 0 — вниз. Ширина — в столбцах в каждую сторону
        public static void Poke(float worldX, float impulse, int halfWidth = 2)
        {
            if (!Active)
                return;
            int center = (int)((worldX - LeftPx) / ColumnPx);
            for (int c = Math.Max(1, center - halfWidth); c <= Math.Min(_height.Length - 2, center + halfWidth); c++)
                _speed[c] += impulse * (1f - Math.Abs(c - center) / (halfWidth + 1f));
        }

        public override void Unload()
        {
            Texture2D texture = _texture;
            _texture = null;
            if (texture != null)
                Main.QueueMainThreadAction(texture.Dispose);
        }

        public override void OnWorldUnload()
        {
            Active = false;
            _height = Array.Empty<float>();
        }

        public override void PostUpdateEverything()
        {
            if (Main.dedServ)
                return;

            Active = SoAClientConfig.Instance.SwampWaterSurface && JungleLakeWorldData.Exists && PlayerNearLake() && LakeOnScreen();
            if (!Active)
                return;

            EnsureSize();
            if (++_surfaceAge >= SurfaceRefreshTicks || _surfaceAge == 1)
            {
                _surfaceAge = 1;
                RefreshSurface();
            }

            Disturb();
            Step();
            Upload();
        }

        private static bool PlayerNearLake()
        {
            Point p = Main.LocalPlayer.Center.ToTileCoordinates();
            return JungleLakeWorldData.IsNear(p.X, p.Y, ActiveReachTiles);
        }

        private static bool LakeOnScreen()
        {
            float top = (JungleLakeWorldData.WaterTopY - SurfaceScanUpTiles) * 16f;
            float bottom = (JungleLakeWorldData.BedY + 1) * 16f;
            float left = (JungleLakeWorldData.LeftX - MarginTiles) * 16f;
            float right = (JungleLakeWorldData.RightX + MarginTiles + 1) * 16f;
            Vector2 view = new Vector2(Main.screenWidth, Main.screenHeight) / Main.GameViewMatrix.Zoom;
            Vector2 topLeft = Main.screenPosition + (new Vector2(Main.screenWidth, Main.screenHeight) - view) / 2f;
            return topLeft.X < right && topLeft.X + view.X > left && topLeft.Y < bottom && topLeft.Y + view.Y > top;
        }

        private static void EnsureSize()
        {
            int left = Math.Max(0, JungleLakeWorldData.LeftX - MarginTiles);
            int right = Math.Min(Main.maxTilesX - 1, JungleLakeWorldData.RightX + MarginTiles);
            int tiles = right - left + 1;
            int columns = tiles * 16 / ColumnPx;
            if (_height.Length == columns && _leftTile == left && _texture != null && !_texture.IsDisposed)
                return;

            _leftTile = left;
            _height = new float[columns];
            _speed = new float[columns];
            _scratch = new float[columns];
            _pixels = new Color[columns * 2];
            _surface = new float[tiles];
            _bed = new float[tiles];
            _blocked = new bool[tiles];
            _surfaceAge = 0;
            _texture?.Dispose();
            _texture = new Texture2D(Main.graphics.GraphicsDevice, columns, 2);
        }

        // Зеркало в каждой колонке: первая вода сверху, в том числе под полом хижины. Вода в тайле
        // стоит снизу — зеркало на доле незалитой части. Дно — первый блок или конец воды под зеркалом
        private static void RefreshSurface()
        {
            int top = Math.Max(1, JungleLakeWorldData.WaterTopY - SurfaceScanUpTiles);
            int bottom = Math.Min(Main.maxTilesY - 2, JungleLakeWorldData.BedY);
            for (int i = 0; i < _surface.Length; i++)
            {
                int x = _leftTile + i;
                _surface[i] = -1f;
                _blocked[i] = false;
                for (int y = top; y <= bottom; y++)
                {
                    Tile tile = Main.tile[x, y];
                    if (tile.LiquidAmount < MinWater || tile.LiquidType != LiquidID.Water)
                        continue;

                    _surface[i] = y * 16f + 16f * (1f - tile.LiquidAmount / 255f);
                    _blocked[i] = Post(tile) || Post(Main.tile[x, y - 1]);
                    int bed = y + 1;
                    while (bed < Main.maxTilesY - 1 && !Blocks(Main.tile[x, bed]) && Main.tile[x, bed].LiquidAmount >= MinWater)
                        bed++;
                    _bed[i] = bed * 16f;
                    break;
                }
            }
        }

        // Дно: дальше вода не идёт
        private static bool Blocks(Tile tile)
            => tile.HasTile && !tile.IsActuated && Main.tileSolid[tile.TileType] && !Main.tileSolidTop[tile.TileType];

        // Стоит в зеркале и держит волну: свая, балка, блок
        private static bool Post(Tile tile)
            => tile.HasTile && !tile.IsActuated && (TileID.Sets.IsBeam[tile.TileType] || Main.tileSolid[tile.TileType] && !Main.tileSolidTop[tile.TileType]);

        private static float SurfaceAt(float worldX)
        {
            int i = (int)(worldX / 16f) - _leftTile;
            return i >= 0 && i < _surface.Length && !_blocked[i] ? _surface[i] : -1f;
        }

        private static void Disturb()
        {
            foreach (Player player in Main.ActivePlayers)
            {
                if (!player.dead)
                    Push(player.Hitbox, player.velocity, 1f);
            }
            foreach (NPC npc in Main.ActiveNPCs)
                Push(npc.Hitbox, npc.velocity, 1f);
            foreach (Projectile projectile in Main.ActiveProjectiles)
                Push(projectile.Hitbox, projectile.velocity, ProjectileCoupling);

            // Дождь — только под открытым небом
            float rain = Main.raining ? MathHelper.Clamp(Main.cloudAlpha, 0f, 1f) : 0f;
            if (rain <= 0f)
                return;
            int first = Math.Max(0, (int)((Main.screenPosition.X - LeftPx) / ColumnPx));
            int last = Math.Min(_height.Length - 1, (int)((Main.screenPosition.X + Main.screenWidth - LeftPx) / ColumnPx));
            float drops = (last - first) * RainDropsPerColumn * rain;
            for (; drops > 0f; drops -= 1f)
            {
                if (drops < 1f && Main.rand.NextFloat() > drops)
                    break;
                int column = Main.rand.Next(first, last + 1);
                float x = LeftPx + column * ColumnPx;
                float surface = SurfaceAt(x);
                if (surface >= 0f && SwampSurface.At((int)(x / 16f)) * 16f >= surface - 16f)
                    _speed[column] -= RainDropImpulse * Main.rand.NextFloat(0.5f, 1f);
            }
        }

        // Что пересекает зеркало, толкает его по ширине своего хитбокса: вниз, когда входит
        // и когда идёт вдоль, вверх — когда выходит и тянет воду за собой
        private static void Push(Rectangle box, Vector2 velocity, float scale)
        {
            if (velocity.LengthSquared() < 0.01f || box.Right < LeftPx || box.Left > LeftPx + WidthPx)
                return;
            float surface = SurfaceAt(box.Center.X);
            if (surface < 0f || box.Bottom < surface - SurfaceBandPx || box.Top > surface + SurfaceBandPx)
                return;

            float force = -(velocity.Y * VerticalCoupling + Math.Abs(velocity.X) * WakeCoupling) * scale;
            int first = Math.Max(1, (int)((box.Left - LeftPx) / ColumnPx));
            int last = Math.Min(_height.Length - 2, (int)((box.Right - LeftPx) / ColumnPx));
            int count = last - first + 1;
            if (count <= 0)
                return;
            for (int c = first; c <= last; c++)
            {
                float window = MathF.Sin(MathHelper.Pi * (c - first + 0.5f) / count);
                _speed[c] += force * window / MathF.Sqrt(count);
            }
        }

        private static void Step()
        {
            int n = _height.Length;
            for (int i = 1; i < n - 1; i++)
            {
                if (Wall(i))
                    continue;
                float accel = Spread * (_height[i - 1] + _height[i + 1] - 2f * _height[i]) - Restore * _height[i];
                _scratch[i] = _speed[i] + accel + Viscosity * (_speed[i - 1] + _speed[i + 1] - 2f * _speed[i]);
            }
            for (int i = 1; i < n - 1; i++)
            {
                if (Wall(i))
                {
                    _height[i] = 0f;
                    _speed[i] = 0f;
                    continue;
                }
                _speed[i] = MathHelper.Clamp(_scratch[i] * Damping, -MaxSpeed, MaxSpeed);
                _height[i] = MathHelper.Clamp(_height[i] + _speed[i], -MaxWavePx, MaxWavePx);
            }
        }

        private static bool Wall(int column)
        {
            int tile = column * ColumnPx / 16;
            return _surface[tile] < 0f || _blocked[tile];
        }

        private static void Upload()
        {
            float basePx = SurfaceBasePx;
            for (int i = 0; i < _height.Length; i++)
            {
                int tile = i * ColumnPx / 16;
                float surface = _surface[tile];
                if (surface < 0f)
                {
                    _pixels[i] = new Color(128, 0, 0, 0);
                    _pixels[_height.Length + i] = new Color(0, 0, 0, 0);
                    continue;
                }

                int offset = Offset(surface, basePx);
                byte wave = (byte)Math.Clamp((int)MathF.Round(127.5f + _height[i] / MaxWavePx * 127.5f), 0, 255);
                _pixels[i] = new Color(wave, (byte)(offset >> 8), (byte)(offset & 255), _blocked[tile] ? (byte)128 : (byte)255);
                int bed = Offset(_bed[tile], basePx);
                _pixels[_height.Length + i] = new Color(0, (byte)(bed >> 8), (byte)(bed & 255), 255);
            }
            _texture.SetData(_pixels);
        }

        private static int Offset(float worldY, float basePx) => Math.Clamp((int)MathF.Round(worldY - basePx), 0, 65535);
    }
}
