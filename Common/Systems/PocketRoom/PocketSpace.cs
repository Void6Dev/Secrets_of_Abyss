using System;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.GameContent;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Content.Projectiles;
using SoADev.Content.Walls;

namespace SoADev.Common.Systems.PocketRoom
{
    // Космос Карманной пустоты (Assets/Effects/PocketSpace.fx). Стены комнаты — окно в космос:
    // туманность переливается, звёзды мерцают, падают метеоры, слои едут с параллаксом. Рисуется
    // каждый кадр сразу после стен (сами стены игра перерисовывает раз в четыре кадра — переливы бы
    // дёргались) и под блоками, мебелью и жителями. Пустота при раскрытии и воронка из мешка — тот же
    // космос (CoverPass, FunnelPass), поэтому, сходя, пустота остаётся на стенах.
    // Им же рисуют себя Пустотный скиталец и изнанка его мешка (VoidWanderer, CloakArenaView).
    // Пасхалка: изредка за стенами проплывает солнце — ванильное, в очках, если они на игроке,
    // и затмённое в затмение, как на небе. Светит в комнату по-настоящему.
    public class PocketSpace : ModSystem
    {
        private const float DarkFloor = 0.62f;          // яркость космоса в полной темноте
        private const float SunParallax = 0.1f;         // солнце далеко: почти стоит на экране
        private const int SunTicks = 16 * 60;           // пролёт через окно
        private const float SunMargin = 84f;            // за краем окна — начало и конец пути, px
        private const int SunFirstMin = 90 * 60, SunFirstMax = 240 * 60;
        private const int SunNextMin = 150 * 60, SunNextMax = 360 * 60;

        private static Asset<Effect> _effect;
        private static Asset<Texture2D> _noise;
        private static Texture2D _mask;
        private static readonly Color[] _maskData = new Color[PocketRoomSystem.Width * PocketRoomSystem.Height];

        private sealed class SunFlight
        {
            public Rectangle Room;
            public Vector2 From, To;                    // в слое солнца, px
            public int Time;
        }

        private static SunFlight _sun;
        private static int _sunWait;

        public override void Load()
        {
            if (Main.dedServ)
                return;
            _effect = Mod.Assets.Request<Effect>("Assets/Effects/PocketSpace");
            _noise = ModContent.Request<Texture2D>("SoADev/Assets/Textures/Vfx/SwampNoise");
            On_Main.DoDraw_WallsAndBlacks += DrawAfterWalls;
        }

        public override void Unload()
        {
            _effect = null;
            _noise = null;
            Main.QueueMainThreadAction(() => _mask?.Dispose());
            _mask = null;
        }

        public override void OnWorldLoad()
        {
            _sun = null;
            _sunWait = Main.rand.Next(SunFirstMin, SunFirstMax);
        }

        internal static bool Ready => _effect != null && _effect.IsLoaded && _noise.IsLoaded;

        // Сдвиг мира, в котором считается космос. Плащ скитальца переносит игрока через полмира, а
        // узор пустоты вокруг него не должен скакнуть: на сколько прыгнул игрок, на столько и сдвиг
        internal static Vector2 WorldShift;

        private static Vector2 Camera => Main.screenPosition + new Vector2(Main.screenWidth, Main.screenHeight) / 2f - WorldShift;

        internal static EffectParameterCollection Parameters => _effect.Value.Parameters;

        // Другой проход того же шейдера внутри уже начатого Begin
        internal static EffectPass Pass(string name) => _effect.Value.CurrentTechnique.Passes[name];

        internal static void SetArea(Rectangle world)
            => Parameters["uArea"]?.SetValue(new Vector4(world.X - WorldShift.X, world.Y - WorldShift.Y, world.Width, world.Height));

        // xy — центр кольца в мире, z — радиус, w — сила
        internal static void SetPulse(Vector4 pulse)
            => Parameters["uPulse"]?.SetValue(pulse - new Vector4(WorldShift, 0f, 0f));

        // Где туманность тает, чтобы на ней читались фигуры: xy — центр в мире, z — радиус, w — 0 или 1
        internal static void SetCalm(Vector4 calm)
            => Parameters["uCalm"]?.SetValue(calm - new Vector4(WorldShift, 0f, 0f));

        internal static void SetMask(Texture2D mask)
        {
            GraphicsDevice device = Main.graphics.GraphicsDevice;
            device.Textures[1] = mask;
            device.SamplerStates[1] = SamplerState.PointClamp;
        }

        // Сдвиг слоя с параллаксом k — как LayerOffset в шейдере
        private static Vector2 LayerOffset(float k)
        {
            Vector2 c = Camera * (1f - k) / 2f;
            return new Vector2(MathF.Floor(c.X), MathF.Floor(c.Y)) * 2f;
        }

        internal static Rectangle WorldRect(Rectangle area) => new(area.X * 16, area.Y * 16, area.Width * 16, area.Height * 16);

        private static bool OnScreen(Rectangle area)
        {
            Rectangle screen = new((int)Main.screenPosition.X - 64, (int)Main.screenPosition.Y - 64, Main.screenWidth + 128, Main.screenHeight + 128);
            return screen.Intersects(WorldRect(area));
        }

        // --- Солнце ---

        public override void PostUpdateEverything()
        {
            if (Main.dedServ || Main.gameMenu)
                return;

            if (_sun != null)
            {
                _sun.Time++;
                if (_sun.Time >= SunTicks || PocketRoomSystem.Rooms.All(r => r.Area != _sun.Room))
                    _sun = null;
                else
                    SunLight();
                return;
            }

            PocketRoomSystem.Room seen = null;
            foreach (PocketRoomSystem.Room room in PocketRoomSystem.Rooms)
            {
                if (OnScreen(room.Area))
                {
                    seen = room;
                    break;
                }
            }
            if (seen != null && --_sunWait <= 0)
                LaunchSun(seen.Area);
        }

        // Солнце проходит через окно комнаты: от одного края до другого, чуть наискосок
        public static void LaunchSun(Rectangle area)
        {
            _sunWait = Main.rand.Next(SunNextMin, SunNextMax);
            Rectangle world = WorldRect(area);
            Vector2 center = world.Center.ToVector2() - WorldShift - LayerOffset(SunParallax);
            int dir = Main.rand.NextBool() ? 1 : -1;
            float half = world.Width / 2f + SunMargin;
            float y = Main.rand.NextFloat(-0.25f, 0.2f) * world.Height;
            float slope = Main.rand.NextFloat(-0.25f, 0.25f) * world.Height;
            _sun = new SunFlight
            {
                Room = area,
                From = center + new Vector2(-dir * half, y - slope),
                To = center + new Vector2(dir * half, y + slope),
            };
        }

        private static Vector2 SunLayerPos
        {
            get
            {
                float t = _sun.Time / (float)SunTicks;
                Vector2 at = Vector2.Lerp(_sun.From, _sun.To, t);
                at.Y -= MathF.Sin(t * MathHelper.Pi) * 10f;      // лёгкая дуга
                return at;
            }
        }

        // Тёплый свет в комнату — пока солнце в окне или рядом с ним
        private static void SunLight()
        {
            Rectangle inner = WorldRect(_sun.Room);
            inner.Inflate(-16, -16);
            Vector2 sun = SunLayerPos + LayerOffset(SunParallax) + WorldShift;
            Vector2 near = Vector2.Clamp(sun, inner.TopLeft(), inner.BottomRight());
            float strength = MathHelper.Clamp(1f - Vector2.Distance(sun, near) / 70f, 0f, 1f);
            if (strength <= 0f)
                return;
            Lighting.AddLight(near, new Vector3(1.05f, 0.78f, 0.42f) * strength);
            Lighting.AddLight(near + new Vector2(0f, 40f), new Vector3(0.5f, 0.36f, 0.2f) * strength);
        }

        private static Texture2D SunTexture()
        {
            if (Main.eclipse)
                return TextureAssets.Sun3.Value;
            if (Main.LocalPlayer.head == 12)                // солнечные очки — как ванильное солнце
                return TextureAssets.Sun2.Value;
            return TextureAssets.Sun.Value;
        }

        // --- Рисунок ---

        private static Texture2D Mask
        {
            get
            {
                if (_mask == null || _mask.IsDisposed)
                    _mask = new Texture2D(Main.graphics.GraphicsDevice, PocketRoomSystem.Width, PocketRoomSystem.Height);
                return _mask;
            }
        }

        private static void DrawAfterWalls(On_Main.orig_DoDraw_WallsAndBlacks orig, Main self)
        {
            orig(self);
            if (!Ready || PocketRoomSystem.Rooms.Count == 0)
                return;

            bool any = false;
            foreach (PocketRoomSystem.Room room in PocketRoomSystem.Rooms)
                any |= OnScreen(room.Area);
            if (!any)
                return;

            SpriteBatch sb = Main.spriteBatch;
            sb.End();
            EffectPass pass = Begin(sb, "SpacePass");
            foreach (PocketRoomSystem.Room room in PocketRoomSystem.Rooms)
            {
                if (OnScreen(room.Area))
                    DrawRoom(sb, pass, room.Area);
            }
            sb.End();
            sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, Main.DefaultSamplerState, DepthStencilState.None,
                Main.Rasterizer, null, Main.Transform);
        }

        // Immediate: маска меняется между комнатами, каждый квад рисуется сразу. transform — если рисуем не
        // в мире, а прямо на экране (телескоп)
        internal static EffectPass Begin(SpriteBatch sb, string passName, Matrix? transform = null)
        {
            sb.Begin(SpriteSortMode.Immediate, BlendState.AlphaBlend, SamplerState.PointClamp, DepthStencilState.None,
                transform == null ? Main.Rasterizer : RasterizerState.CullNone, null, transform ?? Main.Transform);
            Effect effect = _effect.Value;
            GraphicsDevice device = Main.graphics.GraphicsDevice;
            device.Textures[2] = _noise.Value;
            device.SamplerStates[2] = SamplerState.LinearWrap;
            device.Textures[3] = SunTexture();
            device.SamplerStates[3] = SamplerState.LinearClamp;
            EffectParameterCollection p = effect.Parameters;
            p["uCamera"]?.SetValue(Camera);
            p["uTime"]?.SetValue(Main.GlobalTimeWrappedHourly);
            p["uFloor"]?.SetValue(DarkFloor);
            p["uCells"]?.SetValue(new Vector2(PocketRoomSystem.Width, PocketRoomSystem.Height));
            p["uSun"]?.SetValue(Vector4.Zero);
            p["uPulse"]?.SetValue(Vector4.Zero);
            return Pass(passName);
        }

        private static void DrawRoom(SpriteBatch sb, EffectPass pass, Rectangle area)
        {
            int wall = ModContent.WallType<VoidMasonryWall>();
            bool showInvisible = Main.ShouldShowInvisibleWalls();
            for (int y = 0; y < area.Height; y++)
            {
                for (int x = 0; x < area.Width; x++)
                {
                    int i = area.X + x, j = area.Y + y;
                    Tile tile = Main.tile[i, j];
                    bool open = tile.WallType == wall && (!tile.IsWallInvisible || showInvisible);
                    Color light = Lighting.GetColor(i, j);
                    byte level = Math.Max(light.R, Math.Max(light.G, light.B));
                    _maskData[y * area.Width + x] = new Color(open ? (byte)255 : (byte)0, level, (byte)0, (byte)255);
                }
            }
            Texture2D mask = Mask;
            Main.graphics.GraphicsDevice.Textures[1] = null;
            mask.SetData(_maskData);
            SetMask(mask);

            EffectParameterCollection p = Parameters;
            Rectangle world = WorldRect(area);
            SetArea(world);
            p["uSeed"]?.SetValue((area.X * 0.37f + area.Y * 0.11f) % 17f);
            if (_sun != null && _sun.Room == area)
            {
                Texture2D sun = SunTexture();
                p["uSun"]?.SetValue(new Vector4(SunLayerPos, sun.Width, 1f));
            }
            else
                p["uSun"]?.SetValue(Vector4.Zero);
            pass.Apply();
            DrawQuad(sb, world);
        }

        internal static void DrawQuad(SpriteBatch sb, Rectangle world)
        {
            Texture2D quad = SoAVfx.Quad;
            sb.Draw(quad, world.TopLeft() - Main.screenPosition, null, Color.White, 0f, Vector2.Zero,
                new Vector2(world.Width / (float)quad.Width, world.Height / (float)quad.Height), SpriteEffects.None, 0f);
        }

        // Пустота мешков в руках — над блоками и жителями, под игроками, снарядами и пылью
        public override void PostDrawTiles()
        {
            if (!Ready)
                return;
            SpriteBatch sb = Main.spriteBatch;
            bool begun = false;
            EffectPass pass = null;
            foreach (Projectile proj in Main.ActiveProjectiles)
            {
                if (proj.ModProjectile is not PocketVoidHoldout holdout || !holdout.HasCover || !OnScreen(holdout.CoverArea))
                    continue;
                if (!begun)
                {
                    pass = Begin(sb, "CoverPass");
                    begun = true;
                }
                Rectangle area = holdout.CoverArea;
                for (int y = 0; y < area.Height; y++)
                    for (int x = 0; x < area.Width; x++)
                        _maskData[y * area.Width + x] = new Color((byte)(holdout.CoverOf(x, y) * 255f), (byte)0, (byte)0, (byte)255);
                Texture2D mask = Mask;
                Main.graphics.GraphicsDevice.Textures[1] = null;
                mask.SetData(_maskData);
                SetMask(mask);

                EffectParameterCollection p = Parameters;
                Rectangle world = WorldRect(area);
                SetArea(world);
                p["uSeed"]?.SetValue((area.X * 0.37f + area.Y * 0.11f) % 17f);
                SetPulse(holdout.Pulse);
                pass.Apply();
                DrawQuad(sb, world);
            }
            if (begun)
                sb.End();
        }

        // Воронка из горла мешка. Зовётся из прохода игрока (снаряд в heldProj): батч там Immediate,
        // его возвращает вызывающий
        public static void DrawFunnel(SpriteBatch sb, Vector2 mouth, float height, float radius, float power, int spin)
        {
            if (!Ready || power <= 0.02f)
                return;
            sb.End();
            EffectPass pass = Begin(sb, "FunnelPass");
            float reach = (3f + radius) * (0.4f + 0.6f * power) + 8f;
            var world = new Rectangle((int)(mouth.X - reach), (int)(mouth.Y - height * power - reach * 0.4f - 8f),
                (int)(reach * 2f), (int)(height * power + reach * 0.4f + 24f));
            EffectParameterCollection p = Parameters;
            SetArea(world);
            p["uFunnel"]?.SetValue(new Vector4(mouth - WorldShift, height, radius));
            p["uFunnelSpin"]?.SetValue(new Vector2(power, spin));
            pass.Apply();
            DrawQuad(sb, world);
        }
    }
}
