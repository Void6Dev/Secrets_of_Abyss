using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.GameContent;
using Terraria.ModLoader;
using SoADev.Common.Systems;

namespace SoADev.Common.Graphics.Atmosphere
{
    // Задник большого лавового озера, где живёт Шлакоед (LavaLairSystem.Lair). У озера он сменяет
    // ванильный фон Преисподней, в мирах без озера не появляется. От дальнего к ближнему:
    // дым с заревом → тонкие лавопады из-за сосулек свода → далёкие скалы → море лавы → пустой панцирь
    // старого червя и большой лавопад → рога и вздыбленные плиты шлака → чёрные осколки у самых островов.
    // Море продолжает настоящее озеро: его горизонт стоит чуть выше зеркала лавы, а строки моря едут за
    // камерой каждая со своей скоростью, ближние быстрее, — плоскость уходит вдаль. Всё, что стоит в лаве,
    // едет ровно со строкой под своим подножием, а по высоте картина ходит за камерой вся разом: предмет
    // со своим ходом скользил бы по морю и дёргался. Глубина поэтому задаётся только строкой подножия (Foot).
    // Свет в рисунке идёт снизу, от лавы. Небо и море нарочно тёмные: бой читается. Лава самого озера
    // перекрашивается в тон этому морю, пока виден задник, — .Lake.cs.
    // Картина собирается в цель до кадра, поэтому и проступает целиком, а не слоями друг сквозь друга.
    // Места — в арт-пикселях с шагом в половину, то есть в 1 px экрана: с целым шагом медленный ход рвётся.
    // На снимок камерой (flat) рисуется прямо в кадр, без параллакса.
    // Картинки — Common/Backgrounds/LavaLair, 1 px = арт-пиксель, раскалённое — отдельно (*_Glow), пена у
    // подножий — лентой кадров (*_Foam). Всё, что живёт само (лавопады, пузыри, капли, извержения, червь), — в .Life.cs
    public partial class LavaLairBackdrop : ModSystem
    {
        private readonly struct Layer
        {
            public readonly string Name;
            public readonly float Closeness;    // доля хода камеры вбок, на которую сдвигается слой
            public readonly int Foot;           // подножие — на столько строк ниже горизонта моря
            public readonly int Below;          // строк картинки ниже подножия
            public readonly int Shift;          // начало плитки от середины озера; у одиночного — его середина
            public readonly bool Once;

            // Над лавой: ход свой
            public Layer(string name, float closeness, int foot)
            {
                Name = name;
                Closeness = closeness;
                Foot = foot;
                Below = Shift = 0;
                Once = false;
            }

            // Стоит в лаве: едет вместе с ней
            public Layer(string name, int foot, int below, int shift, bool once = false)
            {
                Name = name;
                Closeness = SeaCloseness(foot);
                Foot = foot;
                Below = below;
                Shift = shift;
                Once = once;
            }
        }

        private const int Smoke = 0, Ceiling = 1, Far = 2, Husk = 3, Crags = 4, Near = 5;

        private static readonly Layer[] Layers =
        {
            new("Haze", 0.04f, 0),
            new("Ceiling", SeaCloseness(DripRow), -CeilingHeight),
            new("FarCrags", 0, 6, 0),
            new("Husk", 6, 10, 200, once: true),
            new("Crags", 14, 10, -830),
            new("NearCrags", 34, 30, -300),
        };

        private const string Folder = "SoADev/Common/Backgrounds/LavaLair/";
        private const int Pixel = 2;                    // px экрана в арт-пикселе
        private const float EyeAbove = 70f;             // камера стоящего на острове — на столько px выше лавы
        private const float HorizonAbove = 64f;         // тогда горизонт на столько px выше её зеркала
        private const int CeilingHeight = 168;          // нижний край рисунка свода над горизонтом

        private const float Rise = 0.10f;               // доля хода камеры по высоте, одна на всю картину
        private const float SeaFar = 0.08f, SeaNear = 0.5f;     // ход моря вбок: у горизонта и куда он стремится вблизи
        private const float SeaDepth = 100f;            // чем меньше, тем быстрее он набирается от строки к строке
        private const float SeaSwing = 0.03f, SeaSwingSpeed = 0.35f;
        private const int FlowRows = 96, FlowFrames = 12;       // верхние строки моря дышат, дальше — неподвижный рисунок

        private static readonly Color Deep = new(26, 12, 24);           // над сводом

        private const int NearTiles = 20, LeaveTiles = 8;   // от берегов озера; уходит чуть дальше, чем приходит
        private const float FadeStep = 1f / 50f;

        private static readonly string[] SheetNames = { "Sea", "SeaFlow", "Lavafall", "FallBase", "Bubbles", "Fountain", "FarLight", "Leap", "Lake" };
        private const int Sea = 0, SeaFlow = 1, Falls = 2, FallBase = 3, Bubbles = 4, Fountain = 5, FarLight = 6, Leap = 7, Lake = 8;

        private static Asset<Texture2D>[] _layers, _glows, _foams, _sheets;
        private static RenderTarget2D _target;
        private static float _presence;
        private static bool _near, _snap = true, _drawn, _broken;
        private static float _time, _lastTime;      // свои часы: на паузе картина и лава стоят вместе с миром

        // Местный игрок у озера: задник здесь уже свой
        internal static bool PlayerNear => _near;

        public override void Load()
        {
            if (Main.dedServ)
                return;
            _sheets = Array.ConvertAll(SheetNames, n => ModContent.Request<Texture2D>(Folder + n));
            _layers = Array.ConvertAll(Layers, l => ModContent.Request<Texture2D>(Folder + l.Name));
            _glows = Array.ConvertAll(Layers, l => Optional(l.Name + "_Glow"));
            _foams = Array.ConvertAll(Layers, l => Optional(l.Name + "_Foam"));
            On_Main.CheckMonoliths += RenderBeforeFrame;
            On_Main.DrawUnderworldBackgroudLayer += DrawInstead;
            LoadLake();
        }

        private static Asset<Texture2D> Optional(string name)
            => ModContent.RequestIfExists(Folder + name, out Asset<Texture2D> texture) ? texture : null;

        public override void Unload()
        {
            RenderTarget2D target = _target;
            _target = null;
            _layers = _glows = _foams = _sheets = null;
            UnloadLake();
            if (target != null)
                Main.QueueMainThreadAction(target.Dispose);
        }

        public override void ClearWorld()
        {
            _presence = 0f;
            _near = false;
            _snap = true;
        }

        public override void PostUpdateEverything()
        {
            if (Main.dedServ)
                return;
            _near = AtLake(_near ? NearTiles + LeaveTiles : NearTiles);
            // Вход в мир и телепорт: ванильный фон в этот миг тоже меняется без перехода
            bool snap = _snap || Main.instantBGTransitionCounter > 0;
            _snap = false;
            float goal = _near ? 1f : 0f;
            _presence = snap ? goal : MathHelper.Clamp(goal, _presence - FadeStep, _presence + FadeStep);
        }

        private static bool AtLake(int margin)
        {
            Rectangle lair = LavaLairSystem.Lair;
            if (lair == Rectangle.Empty)
                return false;
            float x = Camera.X / 16f;
            return x > lair.Left - margin && x < lair.Right + margin && Camera.Y / 16f > Main.UnderworldLayer - margin;
        }

        private static Vector2 Camera => Main.screenPosition + new Vector2(Main.screenWidth, Main.screenHeight) / 2f;

        private static bool Loaded()
            => _layers != null && AllLoaded(_layers) && AllLoaded(_glows) && AllLoaded(_foams) && AllLoaded(_sheets) && _lakeEffect is not { IsLoaded: false };

        private static bool AllLoaded(Asset<Texture2D>[] assets) => Array.TrueForAll(assets, a => a is not { IsLoaded: false });

        #region В кадр

        private static void RenderBeforeFrame(On_Main.orig_CheckMonoliths orig)
        {
            orig();
            TickClock();
            _drawn = false;
            if (_broken || Main.gameMenu || _presence <= 0f || !Main.BackgroundEnabled || !Loaded())
                return;

            GraphicsDevice device = Main.graphics.GraphicsDevice;
            RenderTargetBinding[] previous = device.GetRenderTargets();
            try
            {
                // DrawBG рисует в кадре, сжатом до ForcedMinimumZoom: на больших экранах пиксели крупнее
                int width = (int)MathF.Ceiling(Main.screenWidth / Main.ForcedMinimumZoom);
                int height = (int)MathF.Ceiling(Main.screenHeight / Main.ForcedMinimumZoom);
                if (_target == null || _target.IsDisposed || _target.Width != width || _target.Height != height)
                {
                    _target?.Dispose();
                    _target = new RenderTarget2D(device, width, height, false, SurfaceFormat.Color, DepthFormat.None, 0,
                        RenderTargetUsage.PreserveContents);
                }
                device.SetRenderTarget(_target);
                device.Clear(Deep);
                SpriteBatch sb = Main.spriteBatch;
                sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp, DepthStencilState.None, RasterizerState.CullNone,
                    null, Matrix.CreateScale(Pixel));
                try
                {
                    Paint(sb, width, height, Camera, MathHelper.Clamp(Main.GameZoomTarget, 1f, 2f), flat: false);
                }
                finally
                {
                    sb.End();
                }
                _drawn = true;
            }
            catch (Exception exception)
            {
                // Сломалось — остаётся ванильный фон, в лог один раз
                _broken = true;
                ModContent.GetInstance<LavaLairBackdrop>().Mod.Logger.Warn("Lava lake backdrop failed: " + exception);
            }
            finally
            {
                if (previous.Length > 0)
                    device.SetRenderTargets(previous);
                else
                    device.SetRenderTarget(null);
            }
        }

        // Часы игры идут и на паузе, и пока окно не в фокусе, а жидкости и существа замирают
        private static void TickClock()
        {
            float now = Main.GlobalTimeWrappedHourly, passed = now - _lastTime;
            _lastTime = now;
            if (!Main.gamePaused && passed > 0f)
                _time = (_time + Math.Min(passed, 1f)) % 3600f;
        }

        // Ванильные слои идут от 4 (дальний) к 0. Наш ложится поверх последнего; проступил целиком — их не рисуем.
        // Небо боссов (SkyManager) ваниль дорисовывает после слоёв, оно остаётся сверху
        private static void DrawInstead(On_Main.orig_DrawUnderworldBackgroudLayer orig, bool flat, Vector2 screenOffset, float pushUp, int layerTextureIndex)
        {
            bool shown = flat ? _presence >= 0.5f && !_broken && Loaded() : _drawn;
            if (!shown || !flat && _presence < 1f)
                orig(flat, screenOffset, pushUp, layerTextureIndex);
            if (!shown || layerTextureIndex != 0)
                return;

            SpriteBatch sb = Main.spriteBatch;
            sb.End();
            if (flat)
            {
                // Снимок камерой собирается из кусков: всё стоит на своих местах в мире
                sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp, DepthStencilState.None, RasterizerState.CullNone,
                    null, Matrix.CreateScale(Pixel));
                Paint(sb, Main.screenWidth, Main.screenHeight, Camera, 1f, flat: true);
                sb.End();
                sb.Begin();
                return;
            }
            Matrix matrix = Main.CurrentFrameFlags.Hacks.CurrentBackgroundMatrixForCreditsRoll;
            sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp, DepthStencilState.None, Main.Rasterizer, null, matrix);
            sb.Draw(_target, Vector2.Zero, null, Color.White * _presence);
            sb.End();
            sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp, DepthStencilState.None, Main.Rasterizer, null, matrix);
        }

        #endregion

        #region Картина

        // Кадр и место камеры относительно озера. Width и Height — в арт-пикселях, с запасом до целого
        private readonly struct View
        {
            public readonly int Width, Height;
            public readonly float Horizon;
            private readonly float _middle, _x;
            private readonly bool _flat;

            public View(int width, int height, Vector2 fromLake, float zoom, bool flat)
            {
                Width = (width + Pixel - 1) / Pixel;
                Height = (height + Pixel - 1) / Pixel;
                _middle = width / 2;
                _x = fromLake.X;
                _flat = flat;
                // Фон увеличением игры не растягивается, а озеро растягивается: горизонт опускается вслед за его зеркалом
                Horizon = MathF.Floor(height / 2 + EyeAbove * zoom - HorizonAbove - (fromLake.Y + EyeAbove) * (flat ? 1f : Rise)) / Pixel;
            }

            // Где на экране точка слоя, что стоит против середины озера
            public float Middle(float closeness) => MathF.Floor(_middle - _x * (_flat ? 1f : closeness)) / Pixel;
        }

        // Ход строки моря вбок; row — строк ниже горизонта
        private static float SeaCloseness(float row) => SeaNear - (SeaNear - SeaFar) * MathF.Exp(-row / SeaDepth);

        private static void Paint(SpriteBatch sb, int width, int height, Vector2 camera, float zoom, bool flat)
        {
            var view = new View(width, height, camera - LavaLairSystem.LakeMiddle, zoom, flat);
            float time = _time;
            float ceiling = view.Horizon - CeilingHeight - _layers[Ceiling].Value.Height;
            if (ceiling > 0f)
                sb.Draw(TextureAssets.MagicPixel.Value, Vector2.Zero, new Rectangle(0, 0, 1, 1), Deep, 0f, Vector2.Zero,
                    new Vector2(view.Width, ceiling), SpriteEffects.None, 0f);

            DrawLayer(sb, Smoke, view, time);
            DrawEruptions(sb, view, time, light: true);
            foreach (Fall fall in FarFalls)     // льются из-за сосулек
                DrawFall(sb, fall, view, ceiling, time);
            DrawLayer(sb, Ceiling, view, time);
            DrawLayer(sb, Far, view, time);
            DrawEruptions(sb, view, time, light: false);
            DrawSea(sb, view, time);
            DrawFallBases(sb, FarFalls, view, time);
            DrawBubbles(sb, FarBubbles, view, time);
            DrawDrips(sb, Ceiling, CeilingDrips, view, time);
            DrawFall(sb, BigFall, view, ceiling, time);
            DrawLayer(sb, Husk, view, time);
            DrawDrips(sb, Husk, HuskDrips, view, time);
            DrawBubbles(sb, MiddleBubbles, view, time);
            DrawLeap(sb, view, time);
            DrawLayer(sb, Crags, view, time);
            DrawBubbles(sb, NearBubbles, view, time);
            DrawEmbers(sb, view, time);
            DrawLayer(sb, Near, view, time);
            DrawBubbles(sb, FrontBubbles, view, time);
        }

        private static void DrawLayer(SpriteBatch sb, int index, View view, float time)
        {
            Layer layer = Layers[index];
            Texture2D texture = _layers[index].Value;
            float top = view.Horizon + layer.Foot + layer.Below - texture.Height;
            if (top >= view.Height || top + texture.Height <= 0)
                return;
            float x = LayerLeft(index, view);
            if (index == Smoke)
                x += Snap(time * SmokeDrift);
            if (layer.Once)
            {
                DrawPiece(sb, index, new Vector2(x, top), view, time);
                return;
            }
            for (x = Wrap(x, texture.Width) - texture.Width; x < view.Width; x += texture.Width)
                DrawPiece(sb, index, new Vector2(x, top), view, time);
        }

        // Левый край слоя, у плитки — её начало против середины озера
        private static float LayerLeft(int index, View view)
        {
            Layer layer = Layers[index];
            return view.Middle(layer.Closeness) + layer.Shift - (layer.Once ? _layers[index].Value.Width / 2 : 0);
        }

        private static void DrawPiece(SpriteBatch sb, int index, Vector2 at, View view, float time)
        {
            Texture2D texture = _layers[index].Value;
            sb.Draw(texture, at, Color.White);
            if (_glows[index] != null)
                DrawHeat(sb, index, at, view, time);
            if (_foams[index] == null)
                return;
            var frame = new Rectangle(0, (int)(time * FoamRate + index * 2.7f) % FoamFrames * FoamRows, texture.Width, FoamRows);
            sb.Draw(_foams[index].Value, at + new Vector2(0f, texture.Height - Layers[index].Below - FoamAbove), frame, Color.White);
        }

        private static void DrawSea(SpriteBatch sb, View view, float time)
        {
            Texture2D sea = _sheets[Sea].Value, flow = _sheets[SeaFlow].Value;
            for (int row = Math.Max(0, (int)MathF.Floor(-view.Horizon)); view.Horizon + row < view.Height; row++)
            {
                // Кадры ряби сменяются волной от горизонта к зрителю, а не всем морем разом
                bool flows = row < FlowRows;
                int line = flows ? (int)Wrap(MathF.Floor(time * 5f - row * 0.05f), FlowFrames) * FlowRows + row : Mirror(row, sea.Height);
                var source = new Rectangle(0, line, sea.Width, 1);
                for (float x = Wrap(OnSea(view, row, time), sea.Width) - sea.Width; x < view.Width; x += sea.Width)
                    sb.Draw(flows ? flow : sea, new Vector2(x, view.Horizon + row), source, Color.White);
            }
        }

        // Где строка моря стоит сейчас: ход за камерой и лёгкая качка
        private static float OnSea(View view, int row, float time)
            => view.Middle(SeaCloseness(row)) + Snap(MathF.Sin(time * SeaSwingSpeed + row * 0.09f) * row * SeaSwing);

        // Высоко над озером моря видно больше, чем нарисовано: дальше идёт отражённый рисунок
        private static int Mirror(int row, int height)
        {
            if (row < height)
                return row;
            int half = height / 2, back = (row - height) % (half * 2);
            return back < half ? height - 1 - back : height - half * 2 + back;
        }

        private static float Roll(int index, int salt)
            => (float)(Math.Abs(Math.Sin((index * 127.1 + salt * 311.7) % 6283.0) * 43758.5453) % 1.0);

        private static float Wrap(float value, int size) => value - MathF.Floor(value / size) * size;

        // На пиксель экрана — в тех же половинах арт-пикселя, что и View
        private static float Snap(float value) => MathF.Round(value * Pixel) / Pixel;

        #endregion
    }
}
