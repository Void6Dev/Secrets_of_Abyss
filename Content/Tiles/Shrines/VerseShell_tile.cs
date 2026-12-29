using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.GameContent.Drawing;
using SoADev.Common.Graphics;
using SoADev.Common.Graphics.Particles;
using SoADev.Common.Systems.Verses;
using SoADev.Content.Tiles.Nature;

namespace SoADev.Content.Tiles.Shrines
{
    // Поющая раковина Чёрного леса (VerseSystem). Лист: слева спящая, приоткрытая, справа проснувшаяся.
    // Состояние тайл не хранит, кадр выбирает AnimateIndividualTile.
    //
    // Поверх рисуется то, что говорит без слов: кольцо от каждой спетой ноты, а у раковины-молчуньи — дуга,
    // которая краснеет от шума и заполняется, пока она привыкает. Проснувшаяся светит и даёт воздух (BubbleShellPlayer)
    public class VerseShell_tile : ForestPropTile
    {
        public const int Width = 4, Height = 3;

        private const int RingDots = 36;
        private const float RingFrom = 26f, RingTo = 150f;
        private const int ArcDots = 21;
        private const float ArcRadius = 50f;
        private static readonly Vector3 SleepLight = new(0.05f, 0.13f, 0.15f);
        private static readonly Vector3 AwakeLight = new(0.11f, 0.26f, 0.25f);
        private const float SleepHalo = 60f, AwakeHalo = 88f;
        private const float SleepHaloGain = 0.16f, AwakeHaloGain = 0.26f;

        protected override (int Width, int Height) Tiles => (Width, Height);
        protected override Vector3 LightColor => SleepLight;
        protected override Color MapColor => new(120, 235, 225);

        protected override Vector3 LightAt(int i, int j)
            => VerseSystem.ShellAt(i, j) is var shell and >= 0 && VerseSystem.IsAwake(shell) ? AwakeLight : SleepLight;

        public override void AnimateIndividualTile(int type, int i, int j, ref int frameXOffset, ref int frameYOffset)
        {
            if (VerseSystem.ShellAt(i, j) is var shell and >= 0 && VerseSystem.IsAwake(shell))
                frameXOffset = Width * 18;
        }

        public override void EmitParticles(int i, int j, Tile tile, short tileFrameX, short tileFrameY, Color tileLight, bool visible)
        {
            if (!visible || !IsOrigin(tile) || !Main.rand.NextBool(6) || VerseSystem.ShellAt(i, j) is not (var shell and >= 0) || !VerseSystem.IsAwake(shell))
                return;
            Vector2 at = VerseSystem.Shells[shell].Center + new Vector2(Main.rand.NextFloat(-22f, 22f), -8f);
            SoAParticles.SpawnBubble(at, new Vector2(Main.rand.NextFloat(-0.4f, 0.4f), -Main.rand.NextFloat(0.6f, 1.6f)),
                Main.rand.NextFloat(3f, 7f), VerseSong.SongColor, 150);
        }

        public override bool PreDraw(int i, int j, SpriteBatch spriteBatch)
        {
            if (IsOrigin(Main.tile[i, j]))
                Main.instance.TilesRenderer.AddSpecialPoint(i, j, TileDrawing.TileCounterType.CustomNonSolid);
            return true;
        }

        public override void SpecialDraw(int i, int j, SpriteBatch spriteBatch)
        {
            int shell = VerseSystem.ShellAt(i, j);
            if (shell < 0)
                return;

            Vector2 center = VerseSystem.Shells[shell].Center - Main.screenPosition;
            bool awake = VerseSystem.IsAwake(shell);
            float breath = 0.8f + 0.2f * MathF.Sin(Main.GlobalTimeWrappedHourly * 2f + shell);
            Glow(spriteBatch, center, awake ? AwakeHalo : SleepHalo, VerseSong.SongColor * ((awake ? AwakeHaloGain : SleepHaloGain) * breath));

            float wave = VerseSong.WaveProgress(shell);
            if (wave < 1f)
            {
                float radius = MathHelper.Lerp(RingFrom, RingTo, 1f - (1f - wave) * (1f - wave));
                for (int k = 0; k < RingDots; k++)
                    Dot(spriteBatch, center + (MathHelper.TwoPi * k / RingDots).ToRotationVector2() * radius, VerseSong.SongColor * ((1f - wave) * 0.8f));
            }

            if (!awake && VerseSystem.Shells[shell].Trial == VerseTrial.Silence)
                DrawAttention(spriteBatch, center);
        }

        // Дуга над молчуньей: краснеет с краёв от шума, заполняется от середины доверием
        private static void DrawAttention(SpriteBatch spriteBatch, Vector2 center)
        {
            float noise = SilenceTrial.Closed ? 1f : SilenceTrial.Noise;
            float trust = SilenceTrial.Trust;
            float shown = Math.Max(noise, trust);
            if (shown <= 0.02f)
                return;

            int half = ArcDots / 2;
            for (int k = -half; k <= half; k++)
            {
                float side = Math.Abs(k) / (float)half;
                float angle = -MathHelper.PiOver2 + k * 0.085f;
                Color color = side >= 1f - noise ? VerseSong.AlarmColor : side <= trust ? VerseSong.SongColor : new Color(60, 90, 100);
                Dot(spriteBatch, center + angle.ToRotationVector2() * ArcRadius, color * Math.Min(1f, shown * 3f));
            }
        }

        // Точка на пиксельной сетке 2x2
        private static void Dot(SpriteBatch spriteBatch, Vector2 at, Color color)
        {
            at = new Vector2(MathF.Round(at.X / 2f), MathF.Round(at.Y / 2f)) * 2f;
            spriteBatch.Draw(SoAVfx.Quad, new Rectangle((int)at.X - 1, (int)at.Y - 1, 2, 2), color);
        }

        internal static void Glow(SpriteBatch spriteBatch, Vector2 at, float size, Color color)
        {
            Texture2D glow = SoAVfx.SoftGlow;
            spriteBatch.Draw(glow, at, null, SoAVfx.Additive(color), 0f, glow.Size() / 2f, size / glow.Width, SpriteEffects.None, 0f);
        }
    }
}
