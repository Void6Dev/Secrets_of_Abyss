using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.GameContent;
using Terraria.ModLoader;
using Terraria.ID;
using SoADev.Common.Players;

namespace SoADev.Content.Items.Accessories
{
    // Кость в горле. Выпадает из проклятого черепа в данже (CursedSkull_tile). Механика — в BoneToPickPlayer. Спрайт — арт пользователя; поверх него в глазницах
    // горят те же пиксельные искры, что у героя под бонусом, а лежащий череп выпускает души (BoneToPickSouls).
    // На персонаже — череп на поясе (BoneToPick_Waist.png)
    [AutoloadEquip(EquipType.Waist)]
    public class BoneToPick : ModItem
    {
        public override string Texture => "SoADev/Content/Items/Accessories/BoneToPick/BoneToPick";

        // Середины глазниц на спрайте (пиксели текстуры, кратно 2 — сетка арт-пикселей). Череп смотрит
        // влево в три четверти: дальняя глазница меньше, её искра тусклее
        private static readonly Vector2 NearEye = new(32f, 18f);
        private static readonly Vector2 FarEye = new(12f, 18f);
        private const float FarEyeDim = 0.7f;

        private static readonly Color EyeLight = new(200, 70, 255);

        private int _soulTimer = 30;

        public override void SetDefaults()
        {
            Item.width = 20;
            Item.height = 20;
            Item.accessory = true;
            Item.value = Item.sellPrice(silver: 30);
            Item.rare = ItemRarityID.Blue;
        }

        public override void UpdateAccessory(Player player, bool hideVisual)
        {
            player.GetModPlayer<BoneToPickPlayer>().Equip(Item, hideVisual);
        }

        // Лежит в мире: глаза светят, время от времени из черепа вырывается пачка душ
        public override void PostUpdate()
        {
            Lighting.AddLight(Item.Center, EyeLight.ToVector3() * 0.25f);
            if (Main.dedServ || --_soulTimer > 0)
                return;
            _soulTimer = Main.rand.Next(45, 85);
            Texture2D tex = TextureAssets.Item[Type].Value;
            Vector2 center = Item.Bottom - new Vector2(0f, tex.Height / 2f);
            BoneToPickSouls.Burst(center + new Vector2(0f, -4f), Main.rand.Next(1, 4));
        }

        public override void PostDrawInWorld(SpriteBatch spriteBatch, Color lightColor, Color alphaColor, float rotation, float scale, int whoAmI)
        {
            Texture2D tex = TextureAssets.Item[Type].Value;
            Vector2 topLeft = Item.Bottom - new Vector2(tex.Width / 2f, tex.Height) - Main.screenPosition;
            DrawEyes(spriteBatch, topLeft.Floor(), scale, whoAmI);
        }

        public override void PostDrawInInventory(SpriteBatch spriteBatch, Vector2 position, Rectangle frame, Color drawColor,
            Color itemColor, Vector2 origin, float scale)
        {
            DrawEyes(spriteBatch, position - origin * scale, scale, 0);
        }

        // Искра-крестик в каждой глазнице, как у героя: белая середина, розовые лучи; лучи изредка
        // вытягиваются, у глазниц — в разное время
        private static void DrawEyes(SpriteBatch sb, Vector2 topLeft, float scale, int seed)
        {
            uint tick = Main.GameUpdateCount + (uint)(seed * 37);
            DrawSpark(sb, topLeft, NearEye, scale, 1f, (tick % 90) < 5);
            DrawSpark(sb, topLeft, FarEye, scale, FarEyeDim, ((tick + 45) % 90) < 5);
        }

        private static void DrawSpark(SpriteBatch sb, Vector2 topLeft, Vector2 eye, float scale, float alpha, bool flare)
        {
            Color[] ramp = BoneToPickEyeLayer.Ramp;
            Pixel(sb, topLeft, eye, scale, ramp[0] * alpha);
            int reach = flare ? 2 : 1;
            for (int r = 1; r <= reach; r++)
            {
                Color c = (r == 1 ? ramp[1] : ramp[2]) * alpha;
                float d = r * 2f;
                Pixel(sb, topLeft, eye + new Vector2(d, 0f), scale, c);
                Pixel(sb, topLeft, eye - new Vector2(d, 0f), scale, c);
                Pixel(sb, topLeft, eye + new Vector2(0f, d), scale, c);
                Pixel(sb, topLeft, eye - new Vector2(0f, d), scale, c);
            }
        }

        // Один арт-пиксель (2x2 пикселя текстуры) в точке спрайта
        private static void Pixel(SpriteBatch sb, Vector2 topLeft, Vector2 texPx, float scale, Color color)
        {
            sb.Draw(TextureAssets.MagicPixel.Value, topLeft + texPx * scale, new Rectangle(0, 0, 1, 1), color, 0f,
                Vector2.Zero, new Vector2(2f * scale), SpriteEffects.None, 0f);
        }
    }
}
