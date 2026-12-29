using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.Graphics.Effects;
using Terraria.Graphics.Shaders;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Systems;

namespace SoADev.Common.Graphics
{
    // Зрение в зонах (SightZoneSystem). Клетки зоны темны всегда, кроме тех, что игрок видит
    // по прямой: снаружи в дом заглянуть можно только через дверь или окно. Пока голова
    // игрока сама в зоне, так же темнеет и всё остальное вне взгляда — даже освещённое.
    // Видимость считается shadowcasting'ом от головы
    // по сетке тайлов видимой области, сглаживается по клеткам и уходит в экранный фильтр
    // SightFog.fx маской «тексель на тайл». Чисто клиентское, сеть не нужна.
    //
    // Дёшево: пока зоны нет рядом с экраном, система не делает ничего. В зоне пересчёт идёт только когда голова
    // сдвинулась на тайл, сдвинулась область или раз в RecastEveryTicks (открылась дверь,
    // сломали блок). Shadowcasting обходит только видимые клетки — стены отсекают сектора разом.
    public class SightVision : ModSystem
    {
        public const string FilterKey = "SoADev:Sight";

        private const int MarginTiles = 3;          // запас за краем кадра: камера едет между тиками
        // Включаемся заранее, пока зона ещё за краем кадра: фильтр ванилла проявляет
        // не мгновенно, и без запаса дом на краю экрана на миг показал бы нутро
        private const int WakeMarginTiles = 24;
        private const int RecastEveryTicks = 4;
        private const float FadeInPerTick = 1f / 20f;   // вход в зону: тьма за треть секунды
        private const float FadeOutPerTick = 1f / 15f;
        private const float RevealRate = 0.45f;     // клетка проявляется быстро...
        private const float HideRate = 0.2f;        // ...а гаснет мягче, без мигания на шаге
        private const int EyeOffsetPx = 10;         // глаза ниже макушки

        // Октанты shadowcasting'а: множители перевода (dx, dy) октанта в мир
        private static readonly int[] OctantXX = { 1, 0, 0, -1, -1, 0, 0, 1 };
        private static readonly int[] OctantXY = { 0, 1, -1, 0, 0, -1, 1, 0 };
        private static readonly int[] OctantYX = { 0, 1, 1, 0, 0, -1, -1, 0 };
        private static readonly int[] OctantYY = { 1, 0, 0, 1, -1, 0, 0, -1 };

        private static SightShaderData _shaderData;

        private static bool[] _visible = Array.Empty<bool>();
        private static bool[] _inZone = Array.Empty<bool>();
        private static bool[] _shell = Array.Empty<bool>();
        private static Point _lastEye = new(-1, -1);
        private static int _lastZoneVersion = -1;
        private static int _recastTimer;
        private static bool _snap;

        // Для CastLight: глаз и радиус текущего пересчёта
        private static int _eyeX, _eyeY, _radius;

        // Голова в зоне: 0 — снаружи (темны только клетки зон), 1 — внутри (темно всё вне взгляда)
        public static float Inside { get; private set; }

        public static bool Active { get; private set; }

        // Маска в тайлах мира: Smoothed[y * MaskWidth + x], 1 — видно
        public static Point MaskOrigin { get; private set; }
        public static int MaskWidth { get; private set; }
        public static int MaskHeight { get; private set; }
        internal static float[] Smoothed { get; private set; } = Array.Empty<float>();

        public override void Load()
        {
            if (Main.dedServ)
                return;

            _shaderData = new SightShaderData(
                Mod.Assets.Request<Effect>("Assets/Effects/SightFog", AssetRequestMode.ImmediateLoad), "SightPass");
            // Поверх остальных фильтров: тьма прячет и подводные лучи, и дымку
            Filters.Scene[FilterKey] = new Filter(_shaderData, EffectPriority.VeryHigh);
        }

        public override void Unload()
        {
            SightShaderData shaderData = _shaderData;
            _shaderData = null;
            if (shaderData != null)
                Main.QueueMainThreadAction(shaderData.DisposeMask);
        }

        public override void OnWorldUnload()
        {
            if (!Main.dedServ && Filters.Scene[FilterKey]?.IsActive() == true)
                Filters.Scene.Deactivate(FilterKey);
            Inside = 0f;
            Active = false;
            _lastEye = new Point(-1, -1);
        }

        public override void PostUpdateEverything()
        {
            if (Main.dedServ)
                return;

            Player player = Main.LocalPlayer;
            Point eye = EyeTile(player);
            bool alive = player.active && !player.dead && !player.ghost;
            bool inZone = alive && SightZoneSystem.Contains(eye.X, eye.Y);

            Inside = inZone
                ? Math.Min(1f, Inside + FadeInPerTick)
                : Math.Max(0f, Inside - FadeOutPerTick);

            bool wasActive = Active;
            Active = alive && (Inside > 0f || SightZoneSystem.AnyNear(WakeArea()));

            Filter filter = Filters.Scene[FilterKey];
            if (!Active)
            {
                if (filter.IsActive())
                    Filters.Scene.Deactivate(FilterKey);
                _lastEye = new Point(-1, -1);
                return;
            }

            // Только что включились: маску не тянем из прошлого раза, ставим сразу
            if (!wasActive)
                _snap = true;

            if (!filter.IsActive())
                Filters.Scene.Activate(FilterKey);
            // Ванилла проявляет фильтр около секунды — нутро зоны успело бы мелькнуть.
            // Плавность даёт сама маска (Inside и сглаживание клеток), фильтр включаем сразу
            filter.Opacity = 1f;
            filter.GetShader().UseOpacity(1f);

            UpdateMask(eye);
        }

        private static Rectangle WakeArea()
        {
            Vector2 viewSize = new Vector2(Main.screenWidth, Main.screenHeight) / Main.GameViewMatrix.Zoom;
            Vector2 topLeft = Main.screenPosition + (new Vector2(Main.screenWidth, Main.screenHeight) - viewSize) / 2f;
            return new Rectangle((int)(topLeft.X / 16f) - WakeMarginTiles, (int)(topLeft.Y / 16f) - WakeMarginTiles,
                (int)(viewSize.X / 16f) + WakeMarginTiles * 2, (int)(viewSize.Y / 16f) + WakeMarginTiles * 2);
        }

        // Клетка глаз: чуть ниже макушки (при перевёрнутой гравитации — над низом хитбокса)
        private static Point EyeTile(Player player)
        {
            Vector2 eye = player.gravDir < 0f
                ? player.Bottom - new Vector2(0f, EyeOffsetPx)
                : player.Top + new Vector2(0f, EyeOffsetPx);
            return eye.ToTileCoordinates();
        }

        // --- Маска ---

        private static void UpdateMask(Point eye)
        {
            Vector2 worldViewSize = new Vector2(Main.screenWidth, Main.screenHeight) / Main.GameViewMatrix.Zoom;
            Vector2 worldTopLeft = Main.screenPosition
                + (new Vector2(Main.screenWidth, Main.screenHeight) - worldViewSize) / 2f;

            var origin = new Point((int)(worldTopLeft.X / 16f) - MarginTiles, (int)(worldTopLeft.Y / 16f) - MarginTiles);
            int width = (int)(worldViewSize.X / 16f) + MarginTiles * 2 + 1;
            int height = (int)(worldViewSize.Y / 16f) + MarginTiles * 2 + 1;

            bool recast = eye != _lastEye || --_recastTimer <= 0 || SightZoneSystem.Version != _lastZoneVersion;

            if (width != MaskWidth || height != MaskHeight || Smoothed.Length != width * height)
            {
                MaskWidth = width;
                MaskHeight = height;
                MaskOrigin = origin;
                Smoothed = new float[width * height];
                _visible = new bool[width * height];
                _inZone = new bool[width * height];
                _shell = new bool[width * height];
                _snap = true;
                recast = true;
            }
            else if (origin != MaskOrigin)
            {
                ShiftSmoothed(origin);
                recast = true;
            }

            if (recast)
            {
                Recast(eye);
                MarkZones();
                _lastEye = eye;
                _lastZoneVersion = SightZoneSystem.Version;
                _recastTimer = RecastEveryTicks;
            }

            // Клетка зоны вне взгляда темна всегда; прочая — только пока игрок сам внутри.
            // Оболочка постройки (её блоки, что смотрят на улицу) видна снаружи как силуэт
            float outsideLight = 1f - Inside;
            for (int i = 0; i < Smoothed.Length; i++)
            {
                float target = _visible[i] ? 1f
                    : !_inZone[i] ? outsideLight
                    : _shell[i] ? outsideLight
                    : 0f;
                if (_snap || float.IsNaN(Smoothed[i]))
                {
                    Smoothed[i] = target;
                    continue;
                }
                float current = Smoothed[i];
                Smoothed[i] = current + (target - current) * (target > current ? RevealRate : HideRate);
            }
            _snap = false;
        }

        private static void MarkZones()
        {
            for (int y = 0; y < MaskHeight; y++)
            {
                for (int x = 0; x < MaskWidth; x++)
                {
                    int worldX = MaskOrigin.X + x, worldY = MaskOrigin.Y + y;
                    int i = y * MaskWidth + x;
                    _inZone[i] = SightZoneSystem.Contains(worldX, worldY);
                    _shell[i] = _inZone[i] && BlocksSight(worldX, worldY)
                        && (FacesOutside(worldX - 1, worldY) || FacesOutside(worldX + 1, worldY)
                            || FacesOutside(worldX, worldY - 1) || FacesOutside(worldX, worldY + 1));
                }
            }
        }

        // Соседняя клетка вне зоны — улица или земля под полом
        private static bool FacesOutside(int x, int y) => !SightZoneSystem.Contains(x, y);

        // Область уехала вслед за камерой: переносим сглаженные значения на новые места.
        // Открывшийся край помечен NaN и получает своё значение сразу, без плавного перехода:
        // иначе на бегу край экрана мигал бы — чёрным снаружи или светлым нутром зоны
        private static void ShiftSmoothed(Point newOrigin)
        {
            var shifted = new float[Smoothed.Length];
            Array.Fill(shifted, float.NaN);
            int dx = newOrigin.X - MaskOrigin.X;
            int dy = newOrigin.Y - MaskOrigin.Y;

            for (int y = 0; y < MaskHeight; y++)
            {
                int oldY = y + dy;
                if (oldY < 0 || oldY >= MaskHeight)
                    continue;
                for (int x = 0; x < MaskWidth; x++)
                {
                    int oldX = x + dx;
                    if (oldX >= 0 && oldX < MaskWidth)
                        shifted[y * MaskWidth + x] = Smoothed[oldY * MaskWidth + oldX];
                }
            }

            Smoothed = shifted;
            MaskOrigin = newOrigin;
        }

        // --- Shadowcasting (рекурсивный, по 8 октантам) ---

        private static void Recast(Point eye)
        {
            Array.Clear(_visible);
            _eyeX = eye.X;
            _eyeY = eye.Y;
            // До дальнего края области — дальше видимое всё равно не нужно
            _radius = Math.Max(
                Math.Max(eye.X - MaskOrigin.X, MaskOrigin.X + MaskWidth - eye.X),
                Math.Max(eye.Y - MaskOrigin.Y, MaskOrigin.Y + MaskHeight - eye.Y));

            MarkVisible(eye.X, eye.Y);
            for (int octant = 0; octant < 8; octant++)
                CastLight(1, 1f, 0f, OctantXX[octant], OctantXY[octant], OctantYX[octant], OctantYY[octant]);
        }

        // Ряд за рядом от глаза; сплошной блок сужает сектор, за ним — рекурсия в
        // оставшуюся часть. Сам блок, в который упёрся взгляд, видим: стену комнаты видно
        private static void CastLight(int row, float start, float end, int xx, int xy, int yx, int yy)
        {
            if (start < end)
                return;

            float newStart = 0f;
            for (int distance = row; distance <= _radius; distance++)
            {
                int dx = -distance - 1;
                int dy = -distance;
                bool blocked = false;

                while (dx <= 0)
                {
                    dx++;
                    float leftSlope = (dx - 0.5f) / (dy + 0.5f);
                    float rightSlope = (dx + 0.5f) / (dy - 0.5f);
                    if (start < rightSlope)
                        continue;
                    if (end > leftSlope)
                        break;

                    int x = _eyeX + dx * xx + dy * xy;
                    int y = _eyeY + dx * yx + dy * yy;
                    MarkVisible(x, y);
                    bool opaque = BlocksSight(x, y);

                    if (blocked)
                    {
                        if (opaque)
                        {
                            newStart = rightSlope;
                            continue;
                        }
                        blocked = false;
                        start = newStart;
                    }
                    else if (opaque && distance < _radius)
                    {
                        blocked = true;
                        CastLight(distance + 1, start, leftSlope, xx, xy, yx, yy);
                        newStart = rightSlope;
                    }
                }

                if (blocked)
                    break;
            }
        }

        private static void MarkVisible(int x, int y)
        {
            int localX = x - MaskOrigin.X;
            int localY = y - MaskOrigin.Y;
            if (localX >= 0 && localY >= 0 && localX < MaskWidth && localY < MaskHeight)
                _visible[localY * MaskWidth + localX] = true;
        }

        // Взгляд держат сплошные блоки и закрытые двери. Платформы, открытые двери,
        // выключенные актуатором блоки, стекло и фоновые стены — прозрачны
        public static bool BlocksSight(int x, int y)
        {
            if (!WorldGen.InWorld(x, y, 1))
                return true;

            Tile tile = Main.tile[x, y];
            if (!tile.HasTile || tile.IsActuated)
                return false;

            ushort type = tile.TileType;
            return Main.tileSolid[type] && !Main.tileSolidTop[type] && type != TileID.Glass;
        }
    }

    // Маску переводим в текстуру в момент отрисовки — как у TideUnderwaterShaderData:
    // камера двигается после тика, и видимая часть мира берётся из этого же кадра
    public class SightShaderData : ScreenShaderData
    {
        private const int MaskSampler = 1;   // uImage1 в шейдере

        private Texture2D _mask;
        private Color[] _pixels = Array.Empty<Color>();

        public SightShaderData(Asset<Effect> shader, string passName) : base(shader, passName)
        {
        }

        public override void Apply()
        {
            Vector2 screenPixels = new(Main.screenWidth, Main.screenHeight);
            Vector2 worldViewSize = screenPixels / Main.GameViewMatrix.Zoom;
            Vector2 worldTopLeft = Main.screenPosition + (screenPixels - worldViewSize) / 2f;

            UploadMask();

            EffectParameterCollection parameters = Shader.Parameters;
            parameters["uWorldTopLeft"]?.SetValue(worldTopLeft);
            parameters["uWorldViewSize"]?.SetValue(worldViewSize);
            parameters["uMaskOriginTiles"]?.SetValue(SightVision.MaskOrigin.ToVector2());
            parameters["uMaskSizeTiles"]?.SetValue(new Vector2(SightVision.MaskWidth, SightVision.MaskHeight));
            base.Apply();

            // Сглаживание текстуры даёт мягкий край тени в полтайла
            GraphicsDevice device = Main.graphics.GraphicsDevice;
            device.Textures[MaskSampler] = _mask;
            device.SamplerStates[MaskSampler] = SamplerState.LinearClamp;
        }

        private void UploadMask()
        {
            int width = Math.Max(1, SightVision.MaskWidth);
            int height = Math.Max(1, SightVision.MaskHeight);
            float[] smoothed = SightVision.Smoothed;

            if (_mask == null || _mask.IsDisposed || _mask.Width != width || _mask.Height != height)
            {
                _mask?.Dispose();
                _mask = new Texture2D(Main.graphics.GraphicsDevice, width, height);
                _pixels = new Color[width * height];
            }

            int count = Math.Min(_pixels.Length, smoothed.Length);
            for (int i = 0; i < count; i++)
            {
                byte value = (byte)(Math.Clamp(smoothed[i], 0f, 1f) * 255f);
                _pixels[i] = new Color(value, value, value, (byte)255);
            }
            _mask.SetData(_pixels);
        }

        public void DisposeMask()
        {
            _mask?.Dispose();
            _mask = null;
        }
    }
}
