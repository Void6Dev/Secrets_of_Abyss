using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.GameContent;
using Terraria.ModLoader;
using SoADev.Common.Systems;

namespace SoADev.Common.Graphics.Atmosphere
{
    // Дальний грот за проёмом и всё, что в пещере живёт само: свет, бегущий по кристаллам, капли, искры над озером.
    //
    // От дальнего к ближнему: дымка → ряд кристаллов у горизонта → свод → озеро с отражениями → кристаллы-гиганты →
    // друзы у самого берега. Озеро продолжает настоящее: горизонт чуть выше его зеркала, строки едут за камерой
    // каждая со своей скоростью, а что стоит в воде, едет со строкой под своим подножием (как в LavaLairBackdrop).
    // По высоте картина привязана к озеру намертво. Собирается в цель до кадра; координаты в ней — арт-пиксели
    // с шагом в половину. Картинки — Common/Backgrounds/ShimmerVault, замкнуты по ширине; рисует их
    // ~/.cache/soa-art/shimmer_vault/far.py
    public partial class ShimmerVaultView
    {
        private const string Folder = "SoADev/Common/Backgrounds/ShimmerVault/";
        private const int HorizonAbove = 30;            // арт-px над зеркалом озера
        private const int RoofEdge = 52;                // строка рисунка свода, где кончается камень
        private const float RoofDrop = 0.34f;           // свод дальнего грота ниже настоящего, в долях высоты зала
        private const float HazeCloseness = 0.10f, RoofCloseness = 0.30f;
        private const float LakeFar = 0.22f, LakeNear = 0.55f, LakeDepth = 22f;
        private const float MirrorSquash = 3.2f;        // отражение сплющено: строка озера — столько строк кристалла
        private const int FarFoot = 1, GiantFoot = 7, NearFoot = 23, NearBelow = 3;
        private const float WavePeriod = 11f, WaveWidth = 90f;      // свет, бегущий по гигантам: секунды и арт-px
        private const int WaveSlice = 6;

        private static Asset<Texture2D> _haze, _far, _roof, _lake, _giants, _giantsGlow, _near;
        private static RenderTarget2D _scene;
        private static bool _sceneDrawn, _sceneBroken;

        private static void LoadScene()
        {
            _haze = ModContent.Request<Texture2D>(Folder + "Haze");
            _far = ModContent.Request<Texture2D>(Folder + "FarCrystals");
            _roof = ModContent.Request<Texture2D>(Folder + "Roof");
            _lake = ModContent.Request<Texture2D>(Folder + "Lake");
            _giants = ModContent.Request<Texture2D>(Folder + "Giants");
            _giantsGlow = ModContent.Request<Texture2D>(Folder + "Giants_Glow");
            _near = ModContent.Request<Texture2D>(Folder + "NearCrystals");
        }

        private static void UnloadScene()
        {
            RenderTarget2D scene = _scene;
            _scene = null;
            _haze = _far = _roof = _lake = _giants = _giantsGlow = _near = null;
            if (scene != null)
                Main.QueueMainThreadAction(scene.Dispose);
        }

        private static bool SceneLoaded()
            => _haze is { IsLoaded: true } && _far.IsLoaded && _roof.IsLoaded && _lake.IsLoaded && _giants.IsLoaded
                && _giantsGlow.IsLoaded && _near.IsLoaded;

        private static void PaintSceneBeforeFrame(On_Main.orig_CheckMonoliths orig)
        {
            orig();
            _sceneDrawn = false;
            if (_sceneBroken || Main.gameMenu || !Ready || !Main.BackgroundEnabled || !SceneLoaded()
                || !ShimmerVaultSystem.Chamber.Intersects(ScreenTiles(1)))
                return;

            GraphicsDevice device = Main.graphics.GraphicsDevice;
            RenderTargetBinding[] previous = device.GetRenderTargets();
            try
            {
                if (_scene == null || _scene.IsDisposed || _scene.Width != Main.screenWidth || _scene.Height != Main.screenHeight)
                {
                    _scene?.Dispose();
                    _scene = new RenderTarget2D(device, Main.screenWidth, Main.screenHeight, false, SurfaceFormat.Color,
                        DepthFormat.None, 0, RenderTargetUsage.PreserveContents);
                }
                device.SetRenderTarget(_scene);
                device.Clear(Color.Black);
                SpriteBatch sb = Main.spriteBatch;
                sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp, DepthStencilState.None,
                    RasterizerState.CullNone, null, Matrix.CreateScale(ArtPx));
                try
                {
                    PaintScene(sb);
                }
                finally
                {
                    sb.End();
                }
                _sceneDrawn = true;
            }
            catch (Exception exception)
            {
                // Сломалось — на месте проёма остаётся агат, в лог один раз
                _sceneBroken = true;
                ModContent.GetInstance<ShimmerVaultView>().Mod.Logger.Warn("Shimmer cave backdrop failed: " + exception);
            }
            finally
            {
                if (previous.Length > 0)
                    device.SetRenderTargets(previous);
                else
                    device.SetRenderTarget(null);
            }
        }

        #region Дальний грот

        private static float Closeness(float row) => LakeNear - (LakeNear - LakeFar) * MathF.Exp(-row / LakeDepth);

        // Где на экране точка слоя, что стоит против середины зала. С точностью до пикселя экрана
        private static float MiddleX(float closeness)
        {
            float middle = ShimmerVaultSystem.Chamber.Center.X * 16f;
            float camera = Main.screenPosition.X + Main.screenWidth / 2f - middle;
            return MathF.Floor(Main.screenWidth / 2f - camera * closeness) / ArtPx;
        }

        private static float Snap(float value) => MathF.Round(value * ArtPx) / ArtPx;

        private static void PaintScene(SpriteBatch sb)
        {
            float time = Main.GlobalTimeWrappedHourly;
            Rectangle hall = ShimmerVaultSystem.Chamber;
            float pool = MathF.Floor(_poolTop * 16f - Main.screenPosition.Y) / ArtPx, horizon = pool - HorizonAbove;
            float top = MathF.Floor(hall.Y * 16f - Main.screenPosition.Y) / ArtPx;

            DrawWide(sb, _haze.Value, HazeCloseness, horizon - _haze.Height());
            DrawWide(sb, _far.Value, Closeness(FarFoot), horizon + FarFoot - _far.Height());
            DrawWide(sb, _roof.Value, RoofCloseness, Snap(top + (pool - top) * RoofDrop) - RoofEdge);
            DrawLake(sb, horizon, time);
            DrawMirror(sb, _far.Value, FarFoot, horizon, pool, 0.55f, time);
            DrawMirror(sb, _giants.Value, GiantFoot, horizon, pool, 0.75f, time);
            float giants = horizon + GiantFoot - _giants.Height();
            DrawWide(sb, _giants.Value, Closeness(GiantFoot), giants);
            DrawWave(sb, giants, time);
            DrawWide(sb, _near.Value, Closeness(NearFoot), horizon + NearFoot + NearBelow - _near.Height());
        }

        private static void DrawWide(SpriteBatch sb, Texture2D texture, float closeness, float y)
        {
            float width = Main.screenWidth / (float)ArtPx;
            if (y >= Main.screenHeight / (float)ArtPx || y + texture.Height <= 0f)
                return;
            for (float x = Wrap(MiddleX(closeness), texture.Width) - texture.Width; x < width; x += texture.Width)
                sb.Draw(texture, new Vector2(x, y), Color.White);
        }

        private static float Wrap(float value, int size) => value - MathF.Floor(value / size) * size;

        private static void DrawRow(SpriteBatch sb, Texture2D texture, int row, float x, float y, Color color)
        {
            var source = new Rectangle(0, row, texture.Width, 1);
            float width = Main.screenWidth / (float)ArtPx;
            for (x = Wrap(x, texture.Width) - texture.Width; x < width; x += texture.Width)
                sb.Draw(texture, new Vector2(x, y), source, color);
        }

        private static void DrawLake(SpriteBatch sb, float horizon, float time)
        {
            Texture2D lake = _lake.Value;
            for (int row = 0; row < lake.Height; row++)
                DrawRow(sb, lake, row, MiddleX(Closeness(row)) + Snap(MathF.Sin(time * 0.35f + row * 0.21f) * row * 0.12f), horizon + row, Color.White);
        }

        // Строка озера берёт строку кристаллов на ту же высоту над их подножием и качается на ряби
        private static void DrawMirror(SpriteBatch sb, Texture2D texture, int foot, float horizon, float pool, float strength, float time)
        {
            float middle = MiddleX(Closeness(foot));
            for (int row = 0; horizon + foot + row < pool + 4f; row++)
            {
                int line = texture.Height - 1 - (int)(row * MirrorSquash);
                if (line < 0)
                    break;
                float sway = Snap(1.6f * MathF.Sin(row * 1.3f + time * 2f) * (0.4f + row * 0.06f));
                DrawRow(sb, texture, line, middle + sway, horizon + foot + row, Color.White * (strength * (1f - row / 60f)));
            }
        }

        // Изредка по гигантам слева направо проходит волна света
        private static void DrawWave(SpriteBatch sb, float y, float time)
        {
            Texture2D glow = _giantsGlow.Value;
            float left = MiddleX(Closeness(GiantFoot)), width = Main.screenWidth / (float)ArtPx;
            float crest = Wrap(time / WavePeriod, 1) * (glow.Width + WaveWidth * 4f) - WaveWidth * 2f;
            for (int slice = 0; slice < glow.Width; slice += WaveSlice)
            {
                float away = (slice - crest) / WaveWidth;
                float light = 0.16f + 0.08f * MathF.Sin(time * 0.8f + slice * 0.013f) + 0.62f * MathF.Exp(-away * away);
                light = MathF.Round(light * 10f) / 10f;
                if (light <= 0f)
                    continue;
                var source = new Rectangle(slice, 0, WaveSlice, glow.Height);
                for (float x = Wrap(left + slice, glow.Width) - glow.Width; x < width; x += glow.Width)
                    sb.Draw(glow, new Vector2(x, y), source, new Color(light, light, light, 0f));
            }
        }

        #endregion

        #region Капли и искры

        private readonly record struct Drip(int X, int Y, int Fall, float Period, float Offset);

        private const float DripGravity = 420f;         // арт-px/с²
        private const float DripSwell = 0.9f;           // секунд набухает на кончике
        private const float RingTime = 0.8f;
        private const int MaxDrips = 9, MinDripFall = 26;
        private const int MotesPerTile = 1;             // искр на столбец озера
        private const float MoteRise = 62f;

        private static readonly Color DripColor = new(214, 236, 246);
        private static readonly Color[] MoteColors = [new(255, 206, 236), new(188, 240, 232), new(226, 206, 255), new(255, 232, 190)];

        private static readonly List<Drip> _drips = new();
        private static AgatePainter _shape;

        private static float Roll(int index, int salt)
            => (float)(Math.Abs(Math.Sin((index * 127.1 + salt * 311.7) % 6283.0) * 43758.5453) % 1.0);

        // Капает с длинных кристаллов, под которыми до самого озера пусто
        private static void PlaceDrips(AgatePainter painter)
        {
            _shape = painter;
            int pool = (_poolTop - _area.Y) * AgatePainter.Cell;
            for (int i = 0; i < painter.Tips.Count && _drips.Count < MaxDrips; i++)
            {
                (int x, int y) = painter.Tips[i];
                bool clear = pool - y >= MinDripFall;
                for (int below = y; below < pool && clear; below += AgatePainter.Cell)
                    clear = painter.IsHollow(x, below) && !IsIsland(x, below);
                if (clear && !IsIsland(x, pool + 2))
                    _drips.Add(new Drip(x, y, pool - y, 5f + 9f * Roll(i, 1), 20f * Roll(i, 2)));
            }
        }

        private static bool IsIsland(int x, int y)
            => ShimmerVaultSystem.Island.Contains(_area.X + x / AgatePainter.Cell, _area.Y + y / AgatePainter.Cell);

        private static void Dot(SpriteBatch sb, Vector2 corner, float x, float y, int width, int height, Color color)
            => sb.Draw(TextureAssets.MagicPixel.Value, corner + new Vector2(MathF.Floor(x), MathF.Floor(y)) * ArtPx, new Rectangle(0, 0, 1, 1),
                color, 0f, Vector2.Zero, new Vector2(width, height) * ArtPx, SpriteEffects.None, 0f);

        private static void DrawDrips(SpriteBatch sb, Vector2 corner)
        {
            foreach (Drip drip in _drips)
            {
                float age = (Main.GlobalTimeWrappedHourly + drip.Offset) % drip.Period;
                float fall = MathF.Sqrt(2f * drip.Fall / DripGravity);
                if (age < DripSwell)
                {
                    Dot(sb, corner, drip.X, drip.Y + 1, 1, age > DripSwell * 0.6f ? 2 : 1, DripColor * 0.8f);
                    continue;
                }
                age -= DripSwell;
                if (age < fall)
                {
                    float y = 0.5f * DripGravity * age * age;
                    Dot(sb, corner, drip.X, drip.Y + y, 1, y > 20f ? 3 : 2, DripColor * 0.9f);
                    continue;
                }
                age -= fall;
                if (age >= RingTime)
                    continue;
                // Круг на воде сбоку — расходящаяся черта с просветом посередине
                float spread = age / RingTime;
                int reach = 1 + (int)(spread * 8f), gap = (int)(spread * 6f);
                Color ring = DripColor * (MathF.Ceiling((1f - spread) * 3f) / 3f * 0.8f);
                int surface = drip.Y + drip.Fall - 1;
                Dot(sb, corner, drip.X - reach, surface, reach - gap, 1, ring);
                Dot(sb, corner, drip.X + 1 + gap, surface, reach - gap, 1, ring);
                if (age < 0.16f)
                    Dot(sb, corner, drip.X, surface - 2 - (int)(age * 18f), 1, 2, DripColor);
            }
        }

        // Искры поднимаются от озера и гаснут. Без состояния: место каждой — от времени и номера
        private static void DrawMotes(SpriteBatch sb, Vector2 corner)
        {
            if (_shape == null)
                return;
            Rectangle hall = ShimmerVaultSystem.Chamber;
            int left = (hall.X - _area.X) * AgatePainter.Cell, width = hall.Width * AgatePainter.Cell;
            int pool = (_poolTop - _area.Y) * AgatePainter.Cell;
            for (int i = 0; i < hall.Width * MotesPerTile; i++)
            {
                float period = 6f + 6f * Roll(i, 3);
                float clock = Main.GlobalTimeWrappedHourly / period + Roll(i, 4);
                int life = (int)MathF.Floor(clock);
                float age = clock - life;
                float x = left + width * Roll(i + life * 57, 5) + 5f * MathF.Sin(age * 7f + i);
                float y = pool - 2f - MoteRise * (0.4f + 0.9f * Roll(i + life * 31, 6)) * age;
                if (!_shape.IsHollow((int)x, (int)y) || IsIsland((int)x, (int)y))
                    continue;
                float light = MathF.Sin(age * MathHelper.Pi) * (0.65f + 0.35f * MathF.Sin(age * 40f + i * 2f));
                light = MathF.Ceiling(Math.Max(light, 0f) * 4f) / 4f;
                Color color = MoteColors[i % MoteColors.Length] * (light * 0.8f);
                color.A = 0;
                Dot(sb, corner, x, y, 1, 1, color);
                // Каждая пятая — покрупнее, крестиком
                if (i % 5 != 0 || light < 0.7f)
                    continue;
                Color ray = color * 0.45f;
                Dot(sb, corner, x - 1, y, 3, 1, ray);
                Dot(sb, corner, x, y - 1, 1, 3, ray);
            }
        }

        #endregion
    }
}
