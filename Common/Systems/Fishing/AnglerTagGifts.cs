using Terraria;
using Terraria.ID;
using Terraria.Localization;
using Terraria.ModLoader;
using SoADev.Common.Players;
using SoADev.Content.Items.Accessories;

namespace SoADev.Common.Systems.Fishing
{
    // Рыбак хвалит за серию чистых выловов и выдаёт бирку — каждую по разу на героя.
    // Смотрит на лучшую серию, а не на текущую: дойти до него, не упустив ни одной рыбы,
    // не нужно. Разговор открывается на клиенте, там же и выдача, как у ванильных подарков
    public class AnglerTagGifts : GlobalNPC
    {
        public override bool AppliesToEntity(NPC entity, bool lateInstantiation) => entity.type == NPCID.Angler;

        public override void GetChat(NPC npc, ref string chat)
        {
            Player player = Main.LocalPlayer;
            var fisher = player.GetModPlayer<FishingFightPlayer>();
            int[] tags = [ModContent.ItemType<CopperAnglerTag>(), ModContent.ItemType<IronAnglerTag>(), ModContent.ItemType<GoldAnglerTag>()];

            int best = -1;
            for (int i = 0; i < tags.Length; i++)
            {
                var tag = (AnglerTag)ContentSamples.ItemsByType[tags[i]].ModItem;
                int bit = 1 << i;
                if (fisher.BestStreak < tag.Streak || (fisher.ClaimedTags & bit) != 0)
                    continue;

                fisher.ClaimedTags |= bit;
                player.QuickSpawnItem(npc.GetSource_GiftOrReward(), tags[i]);
                best = i;
            }

            if (best >= 0)
                chat = Language.GetTextValue($"Mods.SoADev.AnglerTags.Praise{best}", fisher.BestStreak);
        }
    }
}
