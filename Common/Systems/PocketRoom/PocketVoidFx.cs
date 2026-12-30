using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Content.Items.Tools;

namespace SoADev.Common.Systems.PocketRoom
{
    // Отказ Карманной пустоты без слов: контур, где встала бы комната, и красным — клетки,
    // из-за которых нельзя (запертое, алтарь, разрезанный край объекта, чужая комната).
    // Пока кнопка зажата, подсветка держится, звук — только в первый раз.
    public class PocketVoidFx : ModSystem
    {
        private const int RefuseTicks = 70;
        private const int ElsewhereCooldown = 50;

        private static Rectangle _area;
        private static readonly List<Point> _bad = new();
        private static int _time;
        private static uint _lastElsewhere;

        public static void Refuse(Rectangle area, List<Point> bad)
        {
            if (Main.dedServ)
                return;
            bool fresh = _time < RefuseTicks - 25 || area != _area;
            _area = area;
            _bad.Clear();
            if (bad != null)
                _bad.AddRange(bad);
            _time = RefuseTicks;
            if (fresh)
                SoundEngine.PlaySound(SoundID.Tink with { Pitch = -0.55f, Volume = 0.8f }, area.Center.ToWorldCoordinates());
        }

        // Комната этого мешка развёрнута в другом мире: мешок пуст, пустота не откликается
        public static void Elsewhere(Player player)
        {
            if (Main.dedServ || Main.GameUpdateCount - _lastElsewhere < ElsewhereCooldown)
                return;
            _lastElsewhere = Main.GameUpdateCount;
            SoundEngine.PlaySound(SoundID.Grab with { Pitch = -0.5f, Volume = 0.7f }, player.Center);
            WorldIconPing.ShowItem(player.Center - new Vector2(0f, (player.height / 2f + 22f) * player.gravDir), ModContent.ItemType<PocketVoid>(), glow: new Color(120, 90, 180));
        }

        public override void ClearWorld() => _time = 0;

        public override void PostUpdateEverything()
        {
            if (_time > 0)
                _time--;
        }

        public override void PostDrawTiles()
        {
            if (_time <= 0)
                return;

            SpriteBatch sb = Main.spriteBatch;
            sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, Main.DefaultSamplerState, DepthStencilState.None,
                Main.Rasterizer, null, Main.GameViewMatrix.TransformationMatrix);

            Texture2D pixel = TextureAssets.MagicPixel.Value;
            float fade = Math.Min(1f, _time / 20f);
            float pulse = 0.65f + 0.35f * MathF.Sin(Main.GlobalTimeWrappedHourly * 10f);

            // контур будущей комнаты: штрих на каждую клетку, тёмная подложка — чтобы читался и на небе
            Vector2 origin = _area.TopLeft() * 16f - Main.screenPosition;
            int ox = (int)origin.X, oy = (int)origin.Y, w = _area.Width * 16, h = _area.Height * 16;
            Color shade = new Color(20, 10, 40) * (0.6f * fade);
            Color outline = new Color(170, 120, 255) * (0.95f * fade);
            for (int x = 0; x < _area.Width; x++)
            {
                Dash(sb, pixel, new Rectangle(ox + x * 16 + 2, oy, 12, 2), shade, outline);
                Dash(sb, pixel, new Rectangle(ox + x * 16 + 2, oy + h - 2, 12, 2), shade, outline);
            }
            for (int y = 0; y < _area.Height; y++)
            {
                Dash(sb, pixel, new Rectangle(ox, oy + y * 16 + 2, 2, 12), shade, outline);
                Dash(sb, pixel, new Rectangle(ox + w - 2, oy + y * 16 + 2, 2, 12), shade, outline);
            }

            Color fill = new Color(210, 40, 70) * (0.38f * fade * pulse);
            Color edge = new Color(255, 96, 120) * (0.9f * fade * pulse);
            foreach (Point p in _bad)
            {
                Vector2 at = p.ToVector2() * 16f - Main.screenPosition;
                var cell = new Rectangle((int)at.X, (int)at.Y, 16, 16);
                sb.Draw(pixel, cell, fill);
                sb.Draw(pixel, new Rectangle(cell.X, cell.Y, 16, 2), edge);
                sb.Draw(pixel, new Rectangle(cell.X, cell.Bottom - 2, 16, 2), edge);
                sb.Draw(pixel, new Rectangle(cell.X, cell.Y, 2, 16), edge);
                sb.Draw(pixel, new Rectangle(cell.Right - 2, cell.Y, 2, 16), edge);
            }
            sb.End();
        }

        private static void Dash(SpriteBatch sb, Texture2D pixel, Rectangle line, Color shade, Color color)
        {
            Rectangle under = line;
            under.Inflate(2, 2);
            sb.Draw(pixel, under, shade);
            sb.Draw(pixel, line, color);
        }
    }
}
