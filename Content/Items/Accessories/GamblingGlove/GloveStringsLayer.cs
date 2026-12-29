using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.ModLoader;
using SoADev.Common.Graphics;

namespace SoADev.Content.Items.Accessories
{
    // Тильт: перчатка водит героем, как куклой. От руки в сторону рывка тянутся три багровые нити — сперва провисают
    // и дрожат, к рывку натягиваются в струну. По ним видно, куда дёрнет. Каждый удар на рывке рвёт одну: сколько нитей, столько
    // раз ещё отыгрываться
    public class GloveStringsLayer : PlayerDrawLayer
    {
        private const int Segments = 26;
        private const float Length = 92f;
        private const float HandReach = 14f;

        public override Position GetDefaultPosition() => new AfterParent(PlayerDrawLayers.ArmOverItem);

        public override bool GetDefaultVisibility(PlayerDrawSet drawInfo)
        {
            Player player = drawInfo.drawPlayer;
            return drawInfo.shadow == 0f && !player.dead && !Main.gameMenu && player.GetModPlayer<GamblingGlovePlayer>().PullTaut > 0f;
        }

        protected override void Draw(ref PlayerDrawSet drawInfo)
        {
            Player player = drawInfo.drawPlayer;
            var glove = player.GetModPlayer<GamblingGlovePlayer>();
            float taut = glove.PullTaut;
            Vector2 along = glove.PullDirection;
            Vector2 across = along.RotatedBy(MathHelper.PiOver2);
            Vector2 hand = drawInfo.Position + player.Size / 2f - Main.screenPosition + along * HandReach;
            float time = (float)Main.timeForVisualEffects;

            int strings = glove.StringsLeft;
            for (int i = 0; i < strings; i++)
            {
                float fan = i - (strings - 1) / 2f;
                for (int k = 0; k < Segments; k++)
                {
                    float t = k / (float)Segments;
                    // Дальний конец тает через один пиксель
                    if (t > 0.55f && (k + i) % 2 == 0 || t > 0.85f && k % 3 != 0)
                        continue;
                    float slack = MathF.Sin(t * MathHelper.Pi) * (1f - taut);
                    float sway = slack * (10f + 6f * MathF.Sin(time * 0.3f + i * 2.1f));
                    float hum = taut >= 1f ? MathF.Sin(time * 2.4f + k * 0.9f + i) * 1.4f : 0f;
                    Vector2 at = hand + along * (t * Length * (0.45f + 0.55f * taut)) + across * (fan * t * 20f + sway + hum);

                    // По натянутой нити к руке бежит свет
                    float pulse = MathF.Sin(t * 9f + time * 0.55f + i * 1.7f);
                    Color color = pulse > 0.75f ? new Color(255, 190, 160) : pulse > 0f ? new Color(226, 50, 70) : new Color(130, 16, 40);
                    SoAVfx.AddPlayerDraw(ref drawInfo, SoAVfx.Quad, SoAVfx.OnPlayerGrid(at, drawInfo.Position), color, 0f, Vector2.Zero,
                        new Vector2(2f / SoAVfx.Quad.Width));
                }
            }
        }
    }
}
