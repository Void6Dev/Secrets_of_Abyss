using Terraria;
using Terraria.Localization;
using Terraria.ModLoader;
using SoADev.Content.Biomes;

namespace SoADev.Content.Items.Materials.Fishes
{
    // Квестовая рыба рыбака: фонарник из тёмной воды Ничьего берега
    public class LanternfishQuestFish : ModItem
    {
        public override void SetDefaults()
        {
            Item.width = 26;
            Item.height = 18;
            Item.DefaultToQuestFish();
        }

        public override bool IsQuestFish() => true;

        // Квест выдаётся только если Ничей берег есть в мире
        public override bool IsAnglerQuestAvailable() => NobodysShoreWorldData.OceanSide != 0;

        public override void AnglerQuestChat(ref string description, ref string catchLocation)
        {
            description = Language.GetTextValue("Mods.SoADev.Items.LanternfishQuestFish.QuestDescription");
            catchLocation = Language.GetTextValue("Mods.SoADev.Items.LanternfishQuestFish.QuestCatchLocation");
        }

        public override void PostUpdate()
        {
            Lighting.AddLight(Item.Center, 0f, 0.5f, 1f);
        }
    }
}
