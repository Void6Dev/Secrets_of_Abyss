using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Utils;
using SoADev.Content.NPCs.Bosses;

namespace SoADev.Content.NPCs.Critters
{
    // Пойманный Жареный червяк — наживка на Шлакоеда: забросить в глубокую лаву Преисподней любой
    // удочкой. Клёв — WormBaitPlayer. Живой ползает у лавы — FriedWormNPC. Наживка лавовая, поэтому
    // ванилла даёт ловить его только огнеупорным сачком, как прочих зверушек Преисподней
    public class FriedWorm : ModItem
    {
        private const int BaitPower = 666;      // как у трюфельного червя

        public override void SetStaticDefaults()
        {
            Item.ResearchUnlockCount = 3;
            ItemAnimations.Register(Type, frameCount: 8, ticksPerFrame: 7);
            ItemID.Sets.AnimatesAsSoul[Type] = true; // и на земле листает кадры
            ItemID.Sets.IsLavaBait[Type] = true;
            ItemID.Sets.SortingPriorityBossSpawns[Type] = 12;
        }

        public override void SetDefaults()
        {
            Item.width = 30;
            Item.height = 30;
            Item.maxStack = Item.CommonMaxStack;
            Item.value = Item.sellPrice(silver: 20);
            Item.rare = ItemRarityID.Orange;
            Item.bait = BaitPower;

            Item.useStyle = ItemUseStyleID.Swing;
            Item.useTime = 15;
            Item.useAnimation = 15;
            Item.consumable = true;
            Item.noUseGraphic = true;
            Item.makeNPC = ModContent.NPCType<FriedWormNPC>();
        }

        // Уходит ровно одна на червя. Пока клевало, его мог вытащить другой игрок — тогда второй
        // не появится (LavaWorm.SettleWhereSpawned) и наживка цела
        public override bool? CanConsumeBait(Player player) => !NPC.AnyNPCs(ModContent.NPCType<LavaWorm>());
    }
}
