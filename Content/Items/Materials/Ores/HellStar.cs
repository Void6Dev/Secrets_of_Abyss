using System;
using Terraria;
using Terraria.ModLoader;
using Terraria.ID;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria.GameContent;
using SoADev.Common.Graphics;
using SoADev.Common.Utils;

namespace SoADev.Content.Items.Materials.Ores
{
    // Жар вспыхивает в ядре, расходится к кончикам лучей и слетает с них искрами.
    // Исходник Docs/art_sources/HellStar.aseprite (13x16 арт-пикселей, нижняя строка пустая:
    // игра срезает 2 px снизу каждого кадра). Экспорт:
    // aseprite -b Docs/art_sources/HellStar.aseprite --scale 2 --sheet Content/Items/Materials/Ores/HellStar.png --sheet-type vertical
    public class HellStar : ModItem
    {
        private const int FrameCount = 8;
        private const int FrameTicks = 6;

        // Яркость ореола по кадрам: растёт вместе с жаром, гаснет, когда искры слетели
        private static readonly float[] Pulse = { 0.6f, 0.75f, 0.95f, 1.1f, 1.2f, 1f, 0.8f, 0.65f };
        private static readonly Color HaloColor = new(255, 110, 20);
        // Центр звезды от центра кадра: сверху оставлено место для искр
        private static readonly Vector2 StarOffset = new(0f, 3f);

        private int _evaporateTimer;

        public override void SetStaticDefaults()
        {
            ItemAnimations.Register(Type, FrameCount, FrameTicks);
            ItemID.Sets.AnimatesAsSoul[Type] = true; // и на земле листает кадры, у каждого предмета своя фаза
            ItemID.Sets.ItemIconPulse[Item.type] = false;
        }

        public override void SetDefaults()
        {
            Item.width = 16;
            Item.height = 16;
            Item.scale = 1;
            Item.value = Item.buyPrice(gold: 10);
            Item.maxStack = 9999;
            Item.rare = ItemRarityID.Orange;
        }

        public override void PostUpdate()
        {
            Lighting.AddLight(Item.Center, 1.2f, 0.4f, 0.0f);

            bool onSurface = Item.Center.Y / 16f < Main.worldSurface;

            if (onSurface)
            {
                _evaporateTimer++;

                // Учащённые частицы во время испарения
                int dustChance = Math.Max(1, 5 - _evaporateTimer / 12);
                if (Main.rand.NextBool(dustChance))
                {
                    Dust d = Dust.NewDustDirect(Item.position, Item.width, Item.height, DustID.Smoke);
                    d.noGravity = true;
                    d.scale    = Main.rand.NextFloat(0.6f, 1.2f);
                    d.velocity = new Vector2(Main.rand.NextFloatDirection() * 1.0f, -Main.rand.NextFloat(2f, 5f));
                    d.color    = new Color(200, 80, 0);
                    d.fadeIn   = 0.8f;
                }

                if (_evaporateTimer >= 60)
                {
                    for (int i = 0; i < 12; i++)
                    {
                        Dust d = Dust.NewDustDirect(Item.position, Item.width, Item.height, DustID.Torch);
                        d.noGravity = true;
                        d.scale    = Main.rand.NextFloat(1f, 2f);
                        d.velocity = new Vector2(Main.rand.NextFloatDirection() * 3f, -Main.rand.NextFloat(3f, 7f));
                        d.fadeIn   = 1f;
                    }
                    Item.TurnToAir();
                    return;
                }
            }
            else
            {
                _evaporateTimer = 0;
            }

            if (Main.rand.NextBool(6))
            {
                Dust d = Dust.NewDustDirect(Item.position, Item.width, Item.height, DustID.Torch);
                d.noGravity = true;
                d.scale    = Main.rand.NextFloat(0.5f, 1.0f);
                d.velocity = new Vector2(Main.rand.NextFloatDirection() * 0.6f, -Main.rand.NextFloat(1.5f, 3.0f));
                d.fadeIn   = 0.5f;
            }
        }

        public override Color? GetAlpha(Color lightColor) => Color.White;

        // Мягкий ореол за звездой, саму звезду рисует игра
        public override bool PreDrawInWorld(SpriteBatch spriteBatch, Color lightColor, Color alphaColor,
            ref float rotation, ref float scale, int whoAmI)
        {
            Texture2D tex = TextureAssets.Item[Type].Value;
            Rectangle frame = ItemAnimations.WorldFrame(Type, tex, whoAmI);
            float pulse = Pulse[frame.Y / (tex.Height / FrameCount) % FrameCount];
            // Как в Main.DrawItem: кадр стоит низом на низ хитбокса, по X по центру
            Vector2 center = Item.position - Main.screenPosition + new Vector2(Item.width / 2f, Item.height - frame.Height / 2f);

            Texture2D soft = SoAVfx.SoftGlow;
            spriteBatch.Draw(soft, center + StarOffset.RotatedBy(rotation) * scale, null,
                SoAVfx.Additive(HaloColor) * (0.35f * pulse),
                0f, soft.Size() / 2f, (44f + 10f * pulse) * scale / soft.Width, SpriteEffects.None, 0f);
            return true;
        }
    }
}
