using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Players;

namespace SoADev.Content.Items.Accessories
{
    // Лоскутная накидка: шкура Воздухана (AirHog). Замер в воде — и ты лоза: не видят ни твари леса, ни змей (RagCloakPlayer).
    // Носят в слоте маунта, работает прямо оттуда. Клавиша маунта её пропускает и берёт того, кто лежит в сумке
    public class RagCloak : ModItem
    {
        public override string Texture => "SoADev/Content/Items/Accessories/BlackForest/RagCloak";

        public override void SetDefaults()
        {
            Item.width = 38;
            Item.height = 46;
            Item.mountType = ModContent.MountType<RagCloakMount>();
            Item.rare = ItemRarityID.Orange;
            Item.value = Item.sellPrice(gold: 2);
        }

        public override bool CanUseItem(Player player) => false;
    }

    // Пропуск в слот: он берёт только то, у чего есть свой маунт. Сесть на него нельзя
    public class RagCloakMount : ModMount { }
}
