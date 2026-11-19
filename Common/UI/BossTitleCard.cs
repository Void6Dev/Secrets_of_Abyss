using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Graphics;
using Terraria;
using Terraria.GameContent;
using Terraria.Localization;
using Terraria.ModLoader;
using Terraria.UI;
using Terraria.UI.Chat;
using Terraria.Audio;
using SoA.Content.NPCs.Bosses.KingCrab;

namespace SoA.Common.UI
{
    public enum TitleCardStyle
    {
        Simple,
        Royal, // первая встреча с королём: по буквам, линии разворачиваются из центра, золотой блик
    }

    // Имя босса посреди экрана: крупное название, под ним подзаголовок с тонкими линиями по бокам.
    // Появляется, стоит и тает. Чистый клиентский интерфейс: вызывающий сам решает, когда
    // показать (обычно — на рёве после появления). Стиль Royal — для первой встречи: имя
    // собирается по буквам и получает низкий удар и блик
    public class BossTitleCard : ModSystem
    {
        private const int FadeInTicks = 25;
        private const int FadeOutTicks = 45;
        private const float RiseDistance = 14f;        // название чуть всплывает на входе
        private const float ScreenHeightShare = 0.27f; // высота строки названия на экране
        private const float TitleScale = 1.05f;
        private const float SubtitleScale = 1.15f;
        private const float OrnamentLength = 90f;
        private const float OrnamentGap = 14f;

        private static readonly Color TitleColor = new(255, 208, 112);
        private static readonly Color SubtitleColor = new(170, 215, 255);

        // ---------- ROYAL ----------
        private const int RoyalLineTicks = 26;        // линии расходятся от центра
        private const int RoyalLetterStagger = 2;     // шаг между буквами
        private const int RoyalLetterFade = 14;
        private const int RoyalSubtitleDelay = 56;
        private const int RoyalShineStart = 44;       // блик бежит по имени
        private const int RoyalShineTicks = 34;
        private const float RoyalLetterRise = 22f;
        private const float RoyalBandAlpha = 0.45f;
        private static readonly Color RoyalLineColor = new(255, 208, 112);

        private static LocalizedText _title;
        private static LocalizedText _subtitle;
        private static int _timer;
        private static int _duration;
        private static TitleCardStyle _style;

        public static void Show(LocalizedText title, LocalizedText subtitle, int durationTicks, TitleCardStyle style = TitleCardStyle.Simple)
        {
            if (Main.dedServ)
                return;
            _title = title;
            _subtitle = subtitle;
            _duration = Math.Max(durationTicks, FadeInTicks + FadeOutTicks);
            _timer = 0;
            _style = style;

            if (style == TitleCardStyle.Royal)
            {
                SoundEngine.PlaySound(CrabSounds.TitleHit);
                SoundEngine.PlaySound(CrabSounds.TitleShine);
            }
        }

        public override void OnWorldUnload() => _duration = 0;

        public override void PostUpdateEverything()
        {
            if (_duration > 0 && ++_timer >= _duration)
                _duration = 0;
        }

        public override void ModifyInterfaceLayers(List<GameInterfaceLayer> layers)
        {
            if (_duration <= 0)
                return;

            // Под инвентарём и подсказками: надпись не должна перекрывать интерфейс игрока
            int index = layers.FindIndex(layer => layer.Name == "Vanilla: Inventory");
            layers.Insert(index >= 0 ? index : 0, new LegacyGameInterfaceLayer(
                "SoA: Boss Title Card", () => { Draw(Main.spriteBatch); return true; }, InterfaceScaleType.UI));
        }

        private static void Draw(SpriteBatch sb)
        {
            float fadeIn = MathHelper.Clamp(_timer / (float)FadeInTicks, 0f, 1f);
            float fadeOut = MathHelper.Clamp((_duration - _timer) / (float)FadeOutTicks, 0f, 1f);
            float alpha = Math.Min(fadeIn, fadeOut);
            if (_style == TitleCardStyle.Royal)
            {
                DrawRoyal(sb, fadeOut);
                return;
            }
            float rise = (1f - (1f - fadeIn) * (1f - fadeIn)) * RiseDistance;

            float centerX = Main.screenWidth / 2f;
            float titleY = Main.screenHeight * ScreenHeightShare + RiseDistance - rise;

            DynamicSpriteFont titleFont = FontAssets.DeathText.Value;
            string title = _title?.Value ?? string.Empty;
            Vector2 titleSize = titleFont.MeasureString(title) * TitleScale;
            ChatManager.DrawColorCodedStringWithShadow(sb, titleFont, title,
                new Vector2(centerX, titleY), TitleColor * alpha, 0f, titleSize / TitleScale / 2f, new Vector2(TitleScale));

            string subtitle = _subtitle?.Value ?? string.Empty;
            if (subtitle.Length == 0)
                return;
            DynamicSpriteFont subtitleFont = FontAssets.MouseText.Value;
            Vector2 subtitleSize = subtitleFont.MeasureString(subtitle) * SubtitleScale;
            float subtitleY = titleY + titleSize.Y * 0.55f + subtitleSize.Y * 0.5f;
            ChatManager.DrawColorCodedStringWithShadow(sb, subtitleFont, subtitle,
                new Vector2(centerX, subtitleY), SubtitleColor * alpha, 0f, subtitleSize / SubtitleScale / 2f,
                new Vector2(SubtitleScale));

            // Тонкие линии по бокам подзаголовка — разворачиваются вместе с появлением
            Texture2D pixel = TextureAssets.MagicPixel.Value;
            float length = OrnamentLength * fadeIn;
            float lineY = subtitleY;
            float left = centerX - subtitleSize.X / 2f - OrnamentGap;
            float right = centerX + subtitleSize.X / 2f + OrnamentGap;
            Color lineColor = TitleColor * (alpha * 0.8f);
            sb.Draw(pixel, new Rectangle((int)(left - length), (int)lineY, (int)length, 2), new Rectangle(0, 0, 1, 1), lineColor);
            sb.Draw(pixel, new Rectangle((int)right, (int)lineY, (int)length, 2), new Rectangle(0, 0, 1, 1), lineColor);
        }

        // Королевский вход: линии, тёмная полоса под текстом, буквы по одной, блик вдоль имени,
        // подзаголовок последним
        private static void DrawRoyal(SpriteBatch sb, float fadeOut)
        {
            float centerX = Main.screenWidth / 2f;
            float titleY = Main.screenHeight * ScreenHeightShare;
            DynamicSpriteFont titleFont = FontAssets.DeathText.Value;
            string title = _title?.Value ?? string.Empty;
            Vector2 titleSize = titleFont.MeasureString(title) * TitleScale;
            Texture2D pixel = TextureAssets.MagicPixel.Value;

            float lineT = MathHelper.Clamp(_timer / (float)RoyalLineTicks, 0f, 1f);
            float bandHeight = titleSize.Y * 1.7f;
            int bandTop = (int)(titleY - bandHeight * 0.55f);
            for (int row = 0; row < (int)bandHeight; row += 2)
            {
                float edge = 1f - Math.Abs(row / bandHeight - 0.5f) * 2f;
                Color band = Color.Black * (RoyalBandAlpha * edge * lineT * fadeOut);
                sb.Draw(pixel, new Rectangle(0, bandTop + row, Main.screenWidth, 2), new Rectangle(0, 0, 1, 1), band);
            }

            float length = (titleSize.X * 0.5f + 140f) * lineT;
            Color lineColor = RoyalLineColor * (0.85f * fadeOut);
            int lineTop = bandTop + 2;
            int lineBottom = bandTop + (int)bandHeight - 4;
            sb.Draw(pixel, new Rectangle((int)(centerX - length), lineTop, (int)(length * 2f), 2), new Rectangle(0, 0, 1, 1), lineColor);
            sb.Draw(pixel, new Rectangle((int)(centerX - length), lineBottom, (int)(length * 2f), 2), new Rectangle(0, 0, 1, 1), lineColor);

            float x = centerX - titleSize.X / 2f;
            float shineX = centerX - titleSize.X / 2f + titleSize.X * MathHelper.Clamp((_timer - RoyalShineStart) / (float)RoyalShineTicks, -0.2f, 1.2f);
            for (int i = 0; i < title.Length; i++)
            {
                string letter = title[i].ToString();
                float letterWidth = titleFont.MeasureString(letter).X * TitleScale;
                float t = MathHelper.Clamp((_timer - RoyalLineTicks * 0.5f - i * RoyalLetterStagger) / RoyalLetterFade, 0f, 1f);
                if (t > 0f)
                {
                    float rise = (1f - t) * (1f - t) * RoyalLetterRise;
                    Color color = Color.Lerp(TitleColor, Color.White, (1f - t) * 0.8f);
                    float shine = 1f - MathHelper.Clamp(Math.Abs(x + letterWidth / 2f - shineX) / 46f, 0f, 1f);
                    color = Color.Lerp(color, new Color(255, 245, 220), shine * 0.9f);
                    ChatManager.DrawColorCodedStringWithShadow(sb, titleFont, letter,
                        new Vector2(x + letterWidth * 0.5f, titleY + rise), color * (t * fadeOut), 0f,
                        titleFont.MeasureString(letter) / 2f, new Vector2(TitleScale));
                }
                x += letterWidth;
            }

            string subtitle = _subtitle?.Value ?? string.Empty;
            if (subtitle.Length == 0)
                return;
            float subT = MathHelper.Clamp((_timer - RoyalSubtitleDelay) / 28f, 0f, 1f);
            if (subT <= 0f)
                return;
            DynamicSpriteFont subtitleFont = FontAssets.MouseText.Value;
            Vector2 subtitleSize = subtitleFont.MeasureString(subtitle) * SubtitleScale;
            float subtitleY = titleY + titleSize.Y * 0.62f + subtitleSize.Y * 0.5f + (1f - subT) * 8f;
            ChatManager.DrawColorCodedStringWithShadow(sb, subtitleFont, subtitle,
                new Vector2(centerX, subtitleY), SubtitleColor * (subT * fadeOut), 0f, subtitleSize / SubtitleScale / 2f,
                new Vector2(SubtitleScale));
        }
    }
}
