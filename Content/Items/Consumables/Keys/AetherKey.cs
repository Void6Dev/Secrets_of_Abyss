using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.GameContent;
using Terraria.Graphics.Shaders;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Content.Items.Materials.MonsterDrops;

namespace SoADev.Content.Items.Consumables.Keys
{
    // Ключ от Врат камеры с мерцанием (ShimmerVaultSystem), тратится. Лежит в сундуке
    // эфириевого грота, запасной падает с Пустотного скитальца, пока врата заперты.
    // Рецепт — на случай, если грота в мире нет или ключ потеряли. Золотой ключ в нём нарочно:
    // он из данжа, и найти грот выходит раньше, чем сковать замену
    // Жемчужина в кольце — та же, что во вратах, и переливается тем же шейдером (AetherGate.fx, KeyPass).
    // Арт: Docs/art_sources/AetherKey.aseprite (16x16, экспорт x2)
    public class AetherKey : ModItem
    {
        private const int LumensPerKey = 5;
        private const int AmethystsPerKey = 8;

        private static readonly Vector3 LightRgb = new(0.5f, 0.3f, 0.6f);

        internal static readonly Color GlowColor = new(215, 150, 235);

        public override void SetStaticDefaults()
        {
            Item.ResearchUnlockCount = 1;
            // Ключ один на мир: в лаве не сгорит, в мерцании ни во что не превратится
            ItemID.Sets.IsLavaImmuneRegardlessOfRarity[Type] = true;
        }

        public override void SetDefaults()
        {
            Item.width = 32;
            Item.height = 32;
            Item.maxStack = 1;
            Item.rare = ItemRarityID.LightPurple;
            Item.value = 0;
        }

        public override void AddRecipes()
        {
            CreateRecipe()
                .AddIngredient(ItemID.GoldenKey)
                .AddIngredient(ModContent.ItemType<DarkLumen>(), LumensPerKey)
                .AddIngredient(ItemID.Amethyst, AmethystsPerKey)
                .AddTile(TileID.Anvils)
                .DisableDecraft() // ключ в мерцании не распадается
                .Register();
        }

        public override void PostUpdate() => Lighting.AddLight(Item.Center, LightRgb);

        // Светит сам: в тёмном гроте не теряется
        public override Color? GetAlpha(Color lightColor) => GateKey.Lit(lightColor);

        public override bool PreDrawInWorld(SpriteBatch spriteBatch, Color lightColor, Color alphaColor,
            ref float rotation, ref float scale, int whoAmI)
        {
            SoAVfx.DrawTintedGlow(spriteBatch, Item.Center, new Vector2(110f), SoAVfx.Additive(GlowColor * 0.35f));
            SoAVfx.DrawTintedGlow(spriteBatch, Item.Center, new Vector2(48f), SoAVfx.Additive(GlowColor * 0.5f));

            Texture2D texture = TextureAssets.Item[Type].Value;
            SoAVfx.BeginPixelImmediate(spriteBatch);
            ApplyShader();
            spriteBatch.Draw(texture, Item.Center - Main.screenPosition, null, alphaColor, rotation,
                texture.Size() / 2f, scale, SpriteEffects.None, 0f);
            SoAVfx.EndPixelBatch(spriteBatch);
            return false;
        }

        public override bool PreDrawInInventory(SpriteBatch spriteBatch, Vector2 position, Rectangle frame,
            Color drawColor, Color itemColor, Vector2 origin, float scale)
        {
            spriteBatch.End();
            // Обрезка окна, в котором лежит предмет (списки со скроллом у других модов), должна уцелеть
            RasterizerState rasterizer = spriteBatch.GraphicsDevice.RasterizerState;
            spriteBatch.Begin(SpriteSortMode.Immediate, BlendState.AlphaBlend, SamplerState.PointClamp,
                DepthStencilState.None, rasterizer, null, Main.UIScaleMatrix);
            ApplyShader();
            spriteBatch.Draw(TextureAssets.Item[Type].Value, position, frame, drawColor, 0f, origin, scale, SpriteEffects.None, 0f);
            spriteBatch.End();
            spriteBatch.Begin(SpriteSortMode.Deferred, null, null, null, rasterizer, null, Main.UIScaleMatrix);
            return false;
        }

        internal static void ApplyShader()
        {
            MiscShaderData shader = GameShaders.Misc["SoADev:AetherKey"];
            shader.UseOpacity(1f);
            shader.Apply();
        }
    }
}
