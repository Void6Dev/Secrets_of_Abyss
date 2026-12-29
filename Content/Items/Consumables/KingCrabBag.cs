using Microsoft.Xna.Framework;
using Terraria;
using Terraria.GameContent.ItemDropRules;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Content.Items.Materials.MonsterDrops;
using SoADev.Content.NPCs.Bosses.KingCrab;

namespace SoADev.Content.Items.Consumables
{
    // Мешок Короля-краба. Как у ванильных боссов: падает в Expert и Master, каждому игроку свой;
    // в Classic всё это падает напрямую (см. King_crab.ModifyNPCLoot).
    // В мешке: одно оружие из трёх (Регалия, посох краба-мага, раковина краба-паладина), клешни, Крабья корона
    // (предмет Expert), маска 1/7, трофей 1/10, в Master — реликвия.
    // Ключ Врат в мешок не кладём: в сцене смерти он собирается из песка там, где выпадает
    public class KingCrabBag : ModItem
    {
        private static readonly Vector3 GroundGlow = new(0.25f, 0.45f, 0.6f); // морской отсвет, как у ткани мешка

        public override void SetStaticDefaults()
        {
            ItemID.Sets.BossBag[Type] = true;
            // Как у мешков ранних боссов: броня разработчиков выпадает только на особых сидах
            ItemID.Sets.PreHardmodeLikeBossBag[Type] = true;
            Item.ResearchUnlockCount = 3;
        }

        public override void SetDefaults()
        {
            Item.maxStack = Item.CommonMaxStack;
            Item.consumable = true;
            Item.width = 32;
            Item.height = 32;
            Item.rare = ItemRarityID.Purple;
            Item.expert = true;
        }

        public override bool CanRightClick() => true;

        public override void ModifyItemLoot(ItemLoot itemLoot)
        {
            itemLoot.Add(ItemDropRule.OneFromOptionsNotScalingWithLuck(1, King_crab.WeaponDrops()));
            itemLoot.Add(ItemDropRule.Common(ModContent.ItemType<RoyalChitin>(), 1,
                King_crab.RoyalChitinDropMin, King_crab.RoyalChitinDropMax));
            // Маска и трофей — без учёта удачи, как в ванильных мешках
            itemLoot.Add(ItemDropRule.NotScalingWithLuck(ModContent.ItemType<Armor.KingCrabMask>(), King_crab.MaskDropChance));
            itemLoot.Add(ItemDropRule.NotScalingWithLuck(ModContent.ItemType<Placeables.KingCrabTrophy>(), King_crab.TrophyDropChance));
            itemLoot.Add(ItemDropRule.Common(ModContent.ItemType<Accessories.ShellfishCrown>())); // предмет Expert — в каждом мешке
            itemLoot.Add(ItemDropRule.CoinsBasedOnNPCValue(ModContent.NPCType<King_crab>()));
        }

        // Лежащий на земле мешок светится, как ванильные: его видно в тёмной воде
        public override void PostUpdate() => Lighting.AddLight(Item.Center, GroundGlow);
    }
}
