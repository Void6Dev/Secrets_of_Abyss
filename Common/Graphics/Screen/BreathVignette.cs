using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.ModLoader;
using Terraria.UI;
using SoADev.Common.Players;

namespace SoADev.Common.Graphics.Screen
{
    // Задержка дыхания Поющей раковины: последние секунды перед удушьем края экрана темнеют,
    // задыхаясь — темнота пульсирует, как стук в висках, и густеет. Отпустил — уходит за секунду.
    // Только у своего героя, под интерфейсом. Этой же темнотой душит и шнурок Скитальца (Request)
    public class BreathVignette : ModSystem
    {
        private const int WarningTicks = 5 * 60;          // столько до удушья края начинают темнеть
        private const float WarningStrength = 0.45f;
        private const float SuffocateStrength = 0.6f;
        private const float SuffocateMaxStrength = 0.85f;
        private const int SuffocateRampTicks = 10 * 60;   // за столько удушья темнота доходит до предела
        private const float PulseStrength = 0.12f;
        private const float FadeInPerTick = 1f / 12f;
        private const float FadeOutPerTick = 1f / 60f;
        private const int TextureSize = 256;

        private static readonly Color Shade = new(4, 8, 20);

        private static Texture2D _texture;
        private static float _strength;
        private static float _asked;

        // Темнота такой силы на этот тик: звать каждый тик, пока душат
        internal static void Request(float strength) => _asked = Math.Max(_asked, strength);

        public override void Unload()
        {
            Texture2D texture = _texture;
            _texture = null;
            if (texture != null)
                Main.QueueMainThreadAction(texture.Dispose);
        }

        public override void OnWorldUnload() => _strength = 0f;

        public override void PostUpdateEverything()
        {
            if (Main.dedServ)
                return;

            float target = Math.Max(Target(Main.LocalPlayer.GetModPlayer<SingingConchPlayer>()), _asked);
            _asked = 0f;
            _strength = target >= _strength ? Math.Min(target, _strength + FadeInPerTick) : Math.Max(target, _strength - FadeOutPerTick);
        }

        private static float Target(SingingConchPlayer song)
        {
            int hold = song.HoldTicks;
            int warnFrom = SingingConchPlayer.BreathLimitTicks - WarningTicks;
            if (hold <= warnFrom)
                return 0f;
            if (!song.Suffocating)
                return WarningStrength * (hold - warnFrom) / WarningTicks;

            float ramp = Math.Min(1f, (hold - SingingConchPlayer.BreathLimitTicks) / (float)SuffocateRampTicks);
            // Двойной удар, как пульс: резкий подъём и спад, пауза
            float beat = Main.GameUpdateCount % 50 / 50f;
            float pulse = MathF.Max(MathF.Max(0f, 1f - beat * 8f), MathF.Max(0f, 1f - Math.Abs(beat - 0.22f) * 10f) * 0.6f);
            return MathHelper.Lerp(SuffocateStrength, SuffocateMaxStrength, ramp) + PulseStrength * pulse;
        }

        public override void ModifyInterfaceLayers(List<GameInterfaceLayer> layers)
        {
            if (_strength <= 0f)
                return;
            layers.Insert(0, new LegacyGameInterfaceLayer("SoADev: Breath Vignette", () =>
            {
                Draw(Main.spriteBatch);
                return true;
            }, InterfaceScaleType.UI));
        }

        private static void Draw(SpriteBatch sb)
        {
            _texture ??= CreateTexture();
            var screen = new Rectangle(0, 0, (int)MathF.Ceiling(Main.screenWidth / Main.UIScale),
                (int)MathF.Ceiling(Main.screenHeight / Main.UIScale));
            sb.Draw(_texture, screen, Shade * Math.Min(1f, _strength));
        }

        // Прозрачный центр, плотные края: по эллипсу экрана, мягкий спад
        private static Texture2D CreateTexture()
        {
            var data = new Color[TextureSize * TextureSize];
            float half = TextureSize / 2f;
            for (int y = 0; y < TextureSize; y++)
            {
                for (int x = 0; x < TextureSize; x++)
                {
                    float dx = (x + 0.5f - half) / half;
                    float dy = (y + 0.5f - half) / half;
                    float r = MathF.Sqrt(dx * dx + dy * dy) / MathF.Sqrt(2f);
                    float a = MathHelper.SmoothStep(0f, 1f, MathHelper.Clamp((r - 0.35f) / 0.6f, 0f, 1f));
                    data[y * TextureSize + x] = Color.White * a;
                }
            }
            var texture = new Texture2D(Main.graphics.GraphicsDevice, TextureSize, TextureSize);
            texture.SetData(data);
            return texture;
        }
    }
}
