using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.ModLoader;
using SoADev.Common.Systems;
using SoADev.Common.Systems.Telescope;
using SoADev.Content.NPCs.Bosses;

namespace SoADev.Common.Graphics.Atmosphere
{
    // Разлом в небе на месте убитого Пустотного скитальца: небо треснуло, как стекло, вокруг дыры висят осколки, за ней другое
    // небо, вниз стекает пустота.
    // Виден без телескопа, но только ночью; стоит на месте, как ванильные звёзды, под дугой луны, чтобы её не закрывать.
    // Рвётся на глазах в сцене смерти (VoidWanderer.Verdict.cs), дальше его помнит мир.
    // Рисует WandererRift.fx в свои маленькие цели до кадра: батч звёзд при этом не трогаем. Контур, пластины
    // и трещины — WandererRiftShape.png и Near (для телескопа), их делает Docs/art_sources/WandererHole/shape.py.
    public class WandererHole : ModSystem
    {
        private const int Cells = 144, NearCells = 240;        // сторона рисунка, арт-пиксели
        private const float NearScale = NearCells / (float)Cells;
        private static readonly Vector2 Middle = new(80f, 50f);  // середина разлома в рисунке, = Center в шейдере
        private const float RiftUp = 40f;                        // столько рисунка над серединой, арт-пиксели

        // Дуга луны, как в Main.DrawSunAndMoon: верх, спад к краям неба, полудиск
        private const float HangX = 0.58f, MoonTop = 180f, MoonDrop = 250f, MoonHalf = 30f, MoonGap = 16f;
        private const double Dusk = 2700.0;                      // столько тиков проступает вечером и гаснет под утро

        private static Asset<Effect> _effect;
        private static Asset<Texture2D> _noise, _shape, _shapeNear;
        private static RenderTarget2D _small, _far, _near;       // _small — рисунок для неба точка в точку, _far — он же в размер экрана
        private static bool _farReady, _nearReady;
        private static float _open;                             // 0 — неба ещё не касались, 1 — порвано
        private static bool _torn;
        private static Vector2 _place = new(1100f, 120f);        // середина на экране в прошлом кадре

        public override void Load()
        {
            if (Main.dedServ)
                return;
            _effect = Mod.Assets.Request<Effect>("Assets/Effects/WandererRift");
            _noise = ModContent.Request<Texture2D>("SoADev/Assets/Textures/Vfx/SwampNoise");
            _shape = ModContent.Request<Texture2D>("SoADev/Assets/Textures/Ambience/WandererRiftShape");
            _shapeNear = ModContent.Request<Texture2D>("SoADev/Assets/Textures/Ambience/WandererRiftShapeNear");
            On_Main.CheckMonoliths += PaintBeforeFrame;
            On_Main.DrawStarsInBackground += DrawOverStars;
        }

        public override void Unload()
        {
            RenderTarget2D small = _small, far = _far, near = _near;
            _small = _far = _near = null;
            _effect = null;
            _noise = _shape = _shapeNear = null;
            if (small != null || far != null || near != null)
                Main.QueueMainThreadAction(() => { small?.Dispose(); far?.Dispose(); near?.Dispose(); });
        }

        public override void ClearWorld()
        {
            _open = 0f;
            _torn = false;
        }

        // Сцена рвёт небо сама: звать каждый тик, share — насколько порвано
        internal static void Tear(float share)
        {
            _open = MathF.Max(_open, share);
            _torn = true;
        }

        // Середина разлома (или его места среди звёзд) в точках мира: туда уходит пощажённый
        internal static Vector2 PlaceInWorld => Main.screenPosition + Vector2.Transform(_place, Matrix.Invert(Main.GameViewMatrix.TransformationMatrix));

        public override void PostUpdateEverything()
        {
            if (Main.dedServ)
                return;
            if (DownedBossSystem.slainVoidWanderer)
                _open = _torn ? MathF.Min(1f, _open + 0.01f) : 1f;      // вошёл в мир, где это уже случилось
            else if (!NPC.AnyNPCs(ModContent.NPCType<VoidWanderer>()))
                _open = 0f;
        }

        // Днём его нет. Сцена смерти держит свои сумерки (WandererDusk) в любой час и погоду — с ними он и гаснет
        private static float Alpha
        {
            get
            {
                float night = Main.dayTime ? 0f : MathHelper.Clamp((float)(Math.Min(Main.time, Main.nightLength - Main.time) / Dusk), 0f, 1f);
                night *= MathF.Max(0f, 1f - Main.cloudAlpha * 1.5f * Main.atmo) * MathF.Max(0f, 1f - Main.GraveyardVisualIntensity * 1.4f)
                    * (1f - BloodMoonEye.Share);
                return MathF.Max(night, WandererDusk.Share) * (1f - Main.shimmerAlpha);
            }
        }

        // ---------- РИСУНОК ----------

        private static void PaintBeforeFrame(On_Main.orig_CheckMonoliths orig)
        {
            orig();
            _farReady = _nearReady = false;
            if (Main.gameMenu || _open <= 0f || !_effect.IsLoaded || !_noise.IsLoaded || !_shape.IsLoaded || !_shapeNear.IsLoaded)
                return;
            if (Alpha > 0f && SkySeen)
            {
                // Батч звёзд сглаживает, поэтому увеличиваем сами; шейдер при этом считает каждую клетку один раз
                Paint(ref _small, Cells, 1f, _shape.Value);
                Grow(ref _far, Cells * Pixel, _small);
                _farReady = true;
            }
            if (TelescopeView.Showing)
            {
                Paint(ref _near, NearCells, NearScale, _shapeNear.Value);
                _nearReady = true;
            }
        }

        // Под землёй неба не видно
        private static bool SkySeen => Main.screenPosition.Y < Main.worldSurface * 16.0 + 16.0;

        // Точек экрана в арт-пикселе: на больших экранах луна крупнее, разлом тоже
        private static int Pixel => Math.Max(2, (int)MathF.Round(2f * Main.ForcedMinimumZoom));

        private static void Paint(ref RenderTarget2D target, int cells, float scale, Texture2D shape)
        {
            GraphicsDevice device = Main.graphics.GraphicsDevice;
            SpriteBatch sb = Main.spriteBatch;
            RenderTargetBinding[] previous = Aim(device, ref target, cells);
            try
            {
                sb.Begin(SpriteSortMode.Immediate, BlendState.AlphaBlend, SamplerState.PointClamp, DepthStencilState.None, RasterizerState.CullNone);
                device.Textures[1] = _noise.Value;
                device.SamplerStates[1] = SamplerState.LinearWrap;
                device.Textures[2] = shape;
                device.SamplerStates[2] = SamplerState.PointClamp;
                EffectParameterCollection p = _effect.Value.Parameters;
                p["uCells"]?.SetValue(new Vector2(cells));
                p["uScale"]?.SetValue(scale);
                p["uTime"]?.SetValue(Main.GlobalTimeWrappedHourly);
                p["uOpen"]?.SetValue(_open);
                _effect.Value.CurrentTechnique.Passes["RiftPass"].Apply();
                sb.Draw(SoAVfx.Quad, new Rectangle(0, 0, cells, cells), Color.White);
                sb.End();
            }
            finally
            {
                Restore(device, previous);
            }
        }

        private static void Grow(ref RenderTarget2D target, int side, Texture2D small)
        {
            GraphicsDevice device = Main.graphics.GraphicsDevice;
            SpriteBatch sb = Main.spriteBatch;
            RenderTargetBinding[] previous = Aim(device, ref target, side);
            try
            {
                sb.Begin(SpriteSortMode.Deferred, BlendState.Opaque, SamplerState.PointClamp, DepthStencilState.None, RasterizerState.CullNone);
                sb.Draw(small, new Rectangle(0, 0, side, side), Color.White);
                sb.End();
            }
            finally
            {
                Restore(device, previous);
            }
        }

        // Чистая цель нужного размера; возвращает, куда рисовали до неё
        private static RenderTargetBinding[] Aim(GraphicsDevice device, ref RenderTarget2D target, int side)
        {
            if (target == null || target.IsDisposed || target.Width != side)
            {
                target?.Dispose();
                target = new RenderTarget2D(device, side, side, false, SurfaceFormat.Color, DepthFormat.None, 0, RenderTargetUsage.PreserveContents);
            }
            RenderTargetBinding[] previous = device.GetRenderTargets();
            device.SetRenderTarget(target);
            device.Clear(Color.Transparent);
            return previous;
        }

        private static void Restore(GraphicsDevice device, RenderTargetBinding[] previous)
        {
            if (previous.Length > 0)
                device.SetRenderTargets(previous);
            else
                device.SetRenderTarget(null);
        }

        private static void DrawOverStars(On_Main.orig_DrawStarsInBackground orig, Main self, Main.SceneArea area, bool artificial)
        {
            if (!artificial && !Main.gameMenu)
                area.bgTopY += SkyGaze.SkyDrop;
            orig(self, area, artificial);
            if (artificial || Main.gameMenu || !SkySeen)
                return;
            // Луна проходит ровно над ним и не касается даже верхних трещин и осколков
            float aside = 1f - 2f * HangX, moon = MoonTop + MoonDrop * aside * aside + (MoonHalf + MoonGap) * Main.ForcedMinimumZoom;
            _place = new Vector2(area.totalWidth * HangX, area.bgTopY + moon + RiftUp * Pixel) + area.SceneLocalScreenPositionOffset;
            float alpha = Alpha;
            if (_farReady && alpha > 0f)
                Main.spriteBatch.Draw(_far, Snap(_place) - Middle * Pixel, Color.White * alpha);
        }

        // Батч телескопа открыт: арт-пиксель в нём — 2 точки
        internal static void DrawInTelescope(SpriteBatch sb, Vector2 at, float zoom, float alpha)
        {
            if (_nearReady && alpha > 0f)
                sb.Draw(_near, at - Snap(Middle * NearScale * 2f * zoom), null, Color.White * alpha, 0f, Vector2.Zero, 2f * zoom, SpriteEffects.None, 0f);
        }

        private static Vector2 Snap(Vector2 v) => new(MathF.Round(v.X / 2f) * 2f, MathF.Round(v.Y / 2f) * 2f);
    }
}
