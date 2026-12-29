using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.GameContent;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Common.Players;

namespace SoADev.Content.Items.Accessories
{
    // Крабья корона — предмет Expert из мешка Короля-краба (Т14): подъём на струе воды, пока держишь клавишу.
    // Со Щитом Ктулху собирается в «Золочёная эгида» (GildedAegis).
    // Вся механика — в ShellfishCrownPlayer. Спрайт — уменьшенная корона короля (KingCrabCrown.png), в её палитре.
    // На персонаже — на макушке (ShellfishCrown_Face.png).
    // На земле камни светятся сами и мягко пульсируют: в мире предмет читается, спрайт не трогаем
    [AutoloadEquip(EquipType.Face)]
    public class ShellfishCrown : ModItem
    {
        private const string KeyToken = "%KEY%";

        public override void SetDefaults()
        {
            Item.width = 30;
            Item.height = 26;
            Item.accessory = true;
            Item.expert = true;
            Item.value = Item.sellPrice(gold: 3);
        }

        public override void UpdateAccessory(Player player, bool hideVisual)
        {
            player.GetModPlayer<ShellfishCrownPlayer>().Equip(Item, hideVisual);
        }

        private static readonly Color GemLight = new(190, 90, 255);
        private static Texture2D _gemMask, _gemSource;

        public override void PostUpdate()
        {
            Lighting.AddLight(Item.Center, GemLight.ToVector3() * 0.3f);
        }

        // Камни поверх лежащей короны: их же цвета, без учёта освещения, с пульсом и мягким ореолом
        public override void PostDrawInWorld(SpriteBatch spriteBatch, Color lightColor, Color alphaColor, float rotation, float scale, int whoAmI)
        {
            Texture2D tex = TextureAssets.Item[Type].Value;
            Texture2D mask = GemMask(tex);
            if (mask == null)
                return;
            float pulse = 0.5f + 0.5f * MathF.Sin(Main.GlobalTimeWrappedHourly * 2.4f + whoAmI);
            Vector2 center = Item.Bottom - new Vector2(0f, tex.Height / 2f) - Main.screenPosition;

            Texture2D soft = SoAVfx.SoftGlow;
            spriteBatch.Draw(soft, center, null, SoAVfx.Additive(GemLight) * (0.18f + 0.1f * pulse), 0f, soft.Size() / 2f,
                (30f + 6f * pulse) * scale / soft.Width, SpriteEffects.None, 0f);
            spriteBatch.Draw(mask, center, null, Color.White * (0.55f + 0.35f * pulse), rotation, tex.Size() / 2f, scale, SpriteEffects.None, 0f);
        }

        // Камень — фиолетовые пиксели спрайта (тени жемчужин и контур не в счёт); маска пересобирается, если спрайт сменили
        private static Texture2D GemMask(Texture2D tex)
        {
            if (tex == null)
                return null;
            if (_gemSource == tex && _gemMask is { IsDisposed: false })
                return _gemMask;
            Color[] px = new Color[tex.Width * tex.Height];
            tex.GetData(px);
            for (int i = 0; i < px.Length; i++)
            {
                Color c = px[i];
                bool gem = c.A > 0 && c.R > c.G && c.B > c.G * 1.25f && c.B > 80;
                px[i] = gem ? new Color(c.R, c.G, c.B, 0) : Color.Transparent; // A = 0 — ложится аддитивно
            }
            _gemMask = new Texture2D(Main.graphics.GraphicsDevice, tex.Width, tex.Height);
            _gemMask.SetData(px);
            _gemSource = tex;
            return _gemMask;
        }

        public override void Unload()
        {
            _gemMask = null;
            _gemSource = null;
        }

        // В подсказке — клавиша, которая назначена сейчас, а не та, что по умолчанию
        public override void ModifyTooltips(List<TooltipLine> tooltips)
        {
            string key = ShellfishCrownSystem.KeyName();
            foreach (TooltipLine line in tooltips)
            {
                if (line.Text.Contains(KeyToken))
                    line.Text = line.Text.Replace(KeyToken, key);
            }
        }
    }
}
