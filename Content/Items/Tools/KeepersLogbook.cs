using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.UI;

namespace SoADev.Content.Items.Tools
{
    // Журнал смотрительницы: где что ловится и как часто. Продаёт она сама. Окно — LogbookUI,
    // шансы — CatchOdds, воды — FishingWaters.
    // Исходники спрайтов — Docs/art_sources/KeepersLogbook*.aseprite
    public class KeepersLogbook : ModItem
    {
        private static Asset<Texture2D> _closed, _opened;

        public override void Load()
        {
            if (Main.dedServ)
                return;
            _closed = ModContent.Request<Texture2D>(Texture);
            _opened = ModContent.Request<Texture2D>(Texture + "_Open");
        }

        // Пока журнал читают, книга раскрыта. Подменяется сама текстура предмета: так она
        // меняется разом и в слоте, и в руке
        internal static void ShowReading(bool reading)
        {
            if (!Main.dedServ && _opened != null)
                TextureAssets.Item[ModContent.ItemType<KeepersLogbook>()] = reading ? _opened : _closed;
        }

        public override void SetStaticDefaults() => Item.ResearchUnlockCount = 1;

        public override void SetDefaults()
        {
            Item.width = 32;
            Item.height = 36;
            Item.useStyle = ItemUseStyleID.HoldUp;
            Item.useTime = Item.useAnimation = 20;
            Item.noMelee = true;
            Item.rare = ItemRarityID.Blue;
            Item.value = Item.buyPrice(silver: 50);
        }

        public override bool? UseItem(Player player)
        {
            if (player.whoAmI == Main.myPlayer && player.ItemAnimationJustStarted)
                LogbookUI.Toggle();
            return true;
        }
    }
}
