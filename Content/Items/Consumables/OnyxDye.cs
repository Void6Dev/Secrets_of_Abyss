using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.Graphics.Shaders;
using Terraria.ID;
using Terraria.ModLoader;

namespace SoADev.Content.Items.Consumables
{
    // Ониксовая краска: «фиолетовый и чёрный» в палитре Onyx Blaster — глянцевый чёрный и неон (Assets/Effects/OnyxDye.fx).
    // Исходник Docs/art_sources/OnyxDye.aseprite
    public class OnyxDye : ModItem
    {
        private const int SoulsPerDye = 3;

        public override void SetStaticDefaults()
        {
            Item.ResearchUnlockCount = 3;

            if (!Main.dedServ)
                GameShaders.Armor.BindShader(Type, new ArmorShaderData(
                    Mod.Assets.Request<Effect>("Assets/Effects/OnyxDye", AssetRequestMode.ImmediateLoad), "OnyxPass"));
        }

        public override void SetDefaults()
        {
            // Номер шейдера tML ставит до SetDefaults, CloneDefaults затёр бы его ванильным
            int shaderId = Item.dye;
            Item.CloneDefaults(ItemID.PurpleandBlackDye);
            Item.dye = shaderId;
            Item.rare = ItemRarityID.Orange;
        }

        public override void AddRecipes() => CreateRecipe()
            .AddIngredient(ItemID.PurpleandBlackDye)
            .AddIngredient(ItemID.SoulofNight, SoulsPerDye)
            .AddTile(TileID.DyeVat)
            .Register();
    }
}
