using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.Audio;
using Terraria.Graphics.Effects;
using Terraria.Graphics.Shaders;
using Terraria.ModLoader;
using SoADev.Common.Config;
using SoADev.Common.Utils;

namespace SoADev.Content.Items.Accessories
{
    // Круг вязкого времени вокруг героя (GloveSlowField): волна от колеса гасит в нём мир, кромка круга остаётся
    // видна — где она, там снаряды и вязнут; волна возврата красит обратно — золотом при удаче, багрянцем при
    // проигрыше. Круг идёт за героем. Картинка — GloveTimeStop.fx. Часы тикают из UpdateUI. Места на экране считаются только при рисовании (TimeShader): в UpdateUI размер экрана
    // уже пересчитан под масштаб интерфейса. Выключается настройкой экранных эффектов
    public class GloveTimeFx : ModSystem
    {
        public const int NoOutcome = -1;

        private const string FilterKey = "SoADev:GloveTimeStop";
        private const int StopTicks = 20;
        private const int ResumeTicks = 24;
        private const int SettleTicks = 16;      // волна дошла до края круга и успокаивается в кромку
        private const float SettledRim = 0.4f;
        private const float RimWidth = 60f;      // кромка возврата, px (то же число в GloveTimeStop.fx)
        private const float FlashDecay = 0.86f;
        private const float BeatDecay = 0.955f;

        private static bool _stopped;
        private static int _stopClock;
        private static int _resumeClock = -1;
        private static float _flash;
        private static float _beat;
        private static float _mood;
        private static Vector3 _edge;

        private static readonly Vector3 Gold = new(1f, 0.78f, 0.30f);
        private static readonly Vector3 Crimson = new(0.95f, 0.12f, 0.20f);
        private static readonly Vector3 Ash = new(0.62f, 0.58f, 0.70f);

        public override void Load()
        {
            if (Main.dedServ)
                return;
            Asset<Effect> effect = Mod.Assets.Request<Effect>("Assets/Effects/GloveTimeStop", AssetRequestMode.ImmediateLoad);
            Filters.Scene[FilterKey] = new Filter(new TimeShader(effect), EffectPriority.VeryHigh);
        }

        public override void Unload()
        {
            Texture2D suits = _suits, bigSuits = _bigSuits;
            _suits = _bigSuits = null;
            if (suits != null)
                Main.QueueMainThreadAction(suits.Dispose);
            if (bigSuits != null)
                Main.QueueMainThreadAction(bigSuits.Dispose);
        }

        public static void Begin()
        {
            Reset();
            _stopped = true;
        }

        // Исход вырвался: свет бьёт по решётке. Сам цвет вернёт Resume
        public static void Outcome(int distance)
        {
            _mood = distance >= 5 ? -1f : distance <= 3 ? 1f : 0f;
            _beat = distance switch { 0 => 1.6f, <= 3 => 0.75f, 4 => 0f, _ => 1.1f };
            if (distance is 0 or >= 5)
                _flash = (distance == 0 ? 0.30f : 0.22f) * SoAClientConfig.FlashScale;
            _edge = EdgeColor(distance);
        }

        public static void Resume(int distance)
        {
            if (!_stopped || _resumeClock >= 0)
                return;
            _resumeClock = 0;
            _edge = EdgeColor(distance);
            _flash = (distance == 0 ? 0.45f : distance >= 5 ? 0.3f : 0.08f) * SoAClientConfig.FlashScale;
            SoundEngine.PlaySound(GloveSounds.Resume);
        }

        private static Vector3 EdgeColor(int distance) => GloveHand.Worth(distance, 0) > 0 ? Gold : distance >= 5 ? Crimson : Ash;

        internal static void Update()
        {
            if (Main.dedServ || Main.gameMenu)
                return;

            if (_stopped)
                _stopClock++;
            if (_resumeClock >= 0 && ++_resumeClock > ResumeTicks)
                Reset();
            _flash *= FlashDecay;
            _beat *= BeatDecay;

            Filter filter = Filters.Scene[FilterKey];
            bool needed = _stopped && SoAClientConfig.ScreenFx;
            if (needed && !filter.IsActive())
                Filters.Scene.Activate(FilterKey);
            else if (!needed && filter.IsActive())
                Filters.Scene.Deactivate(FilterKey);
        }

        internal static void Reset()
        {
            _stopped = false;
            _resumeClock = -1;
            _stopClock = 0;
            _flash = _beat = _mood = 0f;
        }

        // Числа ставятся в миг отрисовки: камера, зум и размер окна те же, что у кадра
        private class TimeShader : ScreenShaderData
        {
            public TimeShader(Asset<Effect> effect) : base(effect, "TimePass") { }

            public override void Apply()
            {
                GloveRoulette wheel = Main.LocalPlayer.GetModPlayer<GamblingGlovePlayer>().Roulette;
                Vector2 center = GloveView.WheelCenter(Main.LocalPlayer) - GloveView.Corner;
                // Колесо рисуется на перевёрнутом экране, а фильтр получает уже выпрямленный кадр (FilterManager.EndCapture)
                if (Main.LocalPlayer.gravDir == -1f)
                    center.Y = GloveView.HalfView.Y * 2f - center.Y;
                float stop = GloveSlowField.Radius * SoAEasing.QuadIn(MathHelper.Clamp(_stopClock / (float)StopTicks, 0f, 1f));
                float gone = _resumeClock < 0 ? 0f : _resumeClock / (float)ResumeTicks;
                float resume = (GloveSlowField.Radius + RimWidth) * SoAEasing.QuadIn(gone);
                float settled = MathHelper.Clamp((_stopClock - StopTicks) / (float)SettleTicks, 0f, 1f);
                float fit = GloveView.Fit;

                EffectParameterCollection parameters = Shader.Parameters;
                parameters["uCenter"]?.SetValue(center);
                parameters["uStop"]?.SetValue(_stopped ? stop : 0f);
                parameters["uResume"]?.SetValue(_stopped ? resume : 0f);
                parameters["uRims"]?.SetValue(new Vector2(MathHelper.Lerp(1f, SettledRim, settled) * (1f - gone), 1f - gone * gone));
                parameters["uHole"]?.SetValue(Math.Max(1f, (GloveRoulette.HubRadius + 6f) * wheel.HubOpen * wheel.Scale * fit));
                parameters["uWheel"]?.SetValue(GloveRoulette.OuterRadius * fit);
                parameters["uEdge"]?.SetValue(_edge);
                parameters["uFlash"]?.SetValue(_stopped ? _flash : 0f);
                parameters["uClock"]?.SetValue(_stopClock / 60f);
                parameters["uTension"]?.SetValue(wheel.Tension);
                parameters["uMood"]?.SetValue(_mood);
                parameters["uBeat"]?.SetValue(_beat);
                base.Apply();
                GraphicsDevice device = Main.graphics.GraphicsDevice;
                device.Textures[1] = Suits;
                device.SamplerStates[1] = SamplerState.PointClamp;
            }
        }

        // ---------- масти ----------

        // Пики, черви, бубны, трефы — в том же порядке, что строки листа карт
        public const int SuitSize = 9;
        private static Texture2D _suits;
        private static Texture2D _bigSuits;
        private static readonly string[] SuitRows =
        {
            "....#.....##...##.....#.......###...",
            "...###...####.####...###......###...",
            "..#####..#########..#####.....###...",
            ".#######.#########.#######..##.#.##.",
            "#########.#######.#########.#######.",
            "#########..#####...#######.#########",
            ".##.#.##....###.....#####...##.#.##.",
            "....#........#.......###.......#....",
            "...###................#.......###...",
        };

        public static Texture2D Suits => _suits is { IsDisposed: false } ? _suits : _suits = SuitTexture(1);

        // Те же масти вдвое крупнее, но на той же сетке пикселей: углы сглажены правилом Scale2x
        public static Texture2D BigSuits => _bigSuits is { IsDisposed: false } ? _bigSuits : _bigSuits = SuitTexture(2);

        private static bool Inked(int column, int row)
            => row >= 0 && row < SuitSize && column >= 0 && column < SuitRows[0].Length && SuitRows[row][column] == '#';

        private static bool InkedTwice(int column, int row)
        {
            int x = column / 2, y = row / 2;
            bool own = Inked(x, y);
            bool side = Inked(x + (column % 2 == 0 ? -1 : 1), y), otherSide = Inked(x + (column % 2 == 0 ? 1 : -1), y);
            bool edge = Inked(x, y + (row % 2 == 0 ? -1 : 1)), otherEdge = Inked(x, y + (row % 2 == 0 ? 1 : -1));
            return side == edge && side != otherEdge && edge != otherSide ? side : own;
        }

        private static Texture2D SuitTexture(int scale)
        {
            int width = SuitRows[0].Length * scale, height = SuitSize * scale;
            var pixels = new Color[width * height];
            for (int i = 0; i < pixels.Length; i++)
            {
                bool ink = scale == 1 ? Inked(i % width, i / width) : InkedTwice(i % width, i / width);
                pixels[i] = ink ? Color.White : Color.Transparent;
            }
            var texture = new Texture2D(Main.graphics.GraphicsDevice, width, height);
            texture.SetData(pixels);
            return texture;
        }
    }
}
