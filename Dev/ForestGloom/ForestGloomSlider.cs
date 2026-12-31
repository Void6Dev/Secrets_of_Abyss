using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.UI;
using SoADev.Common.Config;
using SoADev.Common.Graphics.Atmosphere;

namespace SoADev.Common.UI
{
    // Ползунок темноты Чёрного леса (ForestGloom) поверх игры: лес меняется, пока его тянут.
    // Открывает и закрывает /soaforest dark. Отпустил — число записано в SoADevConfig, оно переживает перезапуск.
    // Чистый кадр без плашки — F11, как для всего интерфейса
    public class ForestGloomSlider : ModSystem
    {
        private const int Width = 360, Height = 62, Top = 24, Pad = 14;
        private const int TrackHeight = 8, KnobWidth = 10, KnobHeight = 20, CloseSize = 16;
        private const int GrabReach = 8;            // за дорожку можно схватиться и чуть мимо неё

        private static bool _open, _dragging, _previousLeft;

        private static Rectangle Panel => new((Main.screenWidth - Width) / 2, Top, Width, Height);
        private static Rectangle Track => new(Panel.X + Pad, Panel.Bottom - Pad - TrackHeight, Width - Pad * 2, TrackHeight);
        private static Rectangle Close => new(Panel.Right - Pad - CloseSize, Panel.Y + 10, CloseSize, CloseSize);

        private static bool Shown => _open && !Main.gameMenu && !Main.hideUI && !StructureToolUi.GameScreenCovered();

        public static void Toggle()
        {
            _open = !_open;
            SoundEngine.PlaySound(_open ? SoundID.MenuOpen : SoundID.MenuClose);
        }

        public override void OnWorldUnload() => _open = _dragging = false;

        public override void UpdateUI(GameTime gameTime)
        {
            bool click = Main.mouseLeft && !_previousLeft;
            _previousLeft = Main.mouseLeft;
            if (_dragging && (!Main.mouseLeft || !Shown))
            {
                _dragging = false;
                SoADevConfig.Instance.ForestDarkness = ForestGloom.Percent;
                SoADevConfig.Instance.SaveChanges();
            }
            if (!Shown)
                return;

            Point mouse = Main.MouseScreen.ToPoint();
            if (_dragging || Panel.Contains(mouse))
                Main.LocalPlayer.mouseInterface = true;

            Rectangle grab = Track;
            grab.Inflate(KnobWidth, GrabReach);
            if (click && Close.Contains(mouse))
                Toggle();
            else if (click && grab.Contains(mouse))
                _dragging = true;
            if (_dragging)
                ForestGloom.Percent = (int)MathF.Round(Math.Clamp((mouse.X - Track.X) / (float)Track.Width, 0f, 1f) * 100f);
        }

        public override void ModifyInterfaceLayers(List<GameInterfaceLayer> layers)
        {
            int at = layers.FindIndex(layer => layer.Name == "Vanilla: Mouse Text");
            if (at >= 0)
                layers.Insert(at, new LegacyGameInterfaceLayer("SoADev: Forest Darkness", Draw, InterfaceScaleType.UI));
        }

        private static bool Draw()
        {
            if (!Shown)
                return true;

            var sb = Main.spriteBatch;
            Rectangle panel = Panel, track = Track, close = Close;
            Point mouse = Main.MouseScreen.ToPoint();
            SoAHudDraw.Card(sb, panel, SoAHudDraw.CardFill * 0.94f, SoAHudDraw.CardBorder);
            SoAHudDraw.Text(sb, "Black Forest darkness", new Vector2(panel.X + Pad, panel.Y + 8), SoAHudDraw.TitleText, 0.9f);
            string value = ForestGloom.Percent + "%";
            SoAHudDraw.Text(sb, value, new Vector2(close.X - 12 - SoAHudDraw.Measure(value, 0.9f).X, panel.Y + 8), Color.White, 0.9f);
            SoAHudDraw.Cross(sb, close.Center.ToVector2(), 10, 2f, close.Contains(mouse) ? Color.White : SoAHudDraw.CloseBorder);

            SoAHudDraw.Inset(sb, track, SoAHudDraw.CardBorder);
            int reach = (int)(track.Width * ForestGloom.Percent / 100f);
            if (reach > 2)
                SoAHudDraw.Fill(sb, new Rectangle(track.X + 1, track.Y + 1, reach - 1, track.Height - 2), SoAHudDraw.CancelBorder);
            var knob = new Rectangle(track.X + reach - KnobWidth / 2, track.Center.Y - KnobHeight / 2, KnobWidth, KnobHeight);
            bool hot = _dragging || knob.Contains(mouse);
            SoAHudDraw.Card(sb, knob, hot ? SoAHudDraw.ActiveBorder : SoAHudDraw.ActiveFill, SoAHudDraw.InsetFill, false);
            return true;
        }
    }
}
