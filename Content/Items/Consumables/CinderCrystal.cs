using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics.Particles;
using SoADev.Common.Players;
using SoADev.Content.Items.Materials.Ores;

namespace SoADev.Content.Items.Consumables
{
    // Тлеющий кристалл: кристалл маны, сплавленный со Звёздами ада. Поднимает максимум маны
    // с 200 до 250 (CinderCrystalPlayer), действует только после всех ванильных кристаллов.
    // Исходник Docs/art_sources/CinderCrystal.aseprite
    public class CinderCrystal : ModItem
    {
        private const int StarsPerCrystal = 3;
        private static readonly Color AbsorbColor = new(255, 120, 30);

        public override void SetDefaults()
        {
            Item.width = 20;
            Item.height = 20;
            Item.useStyle = ItemUseStyleID.HoldUp;
            Item.useTime = 30;
            Item.useAnimation = 30;
            Item.UseSound = SoundID.Item29;
            Item.consumable = true;
            Item.maxStack = Item.CommonMaxStack;
            Item.rare = ItemRarityID.LightRed;
            Item.value = Item.sellPrice(gold: 3);
        }

        public override bool CanUseItem(Player player)
            => player.ConsumedManaCrystals >= Player.ManaCrystalMax
            && player.GetModPlayer<CinderCrystalPlayer>().Crystals < CinderCrystalPlayer.MaxCrystals;

        public override bool? UseItem(Player player)
        {
            // Счётчик меняет только владелец, остальным он уйдёт через SendClientChanges
            if (player.whoAmI == Main.myPlayer)
            {
                player.UseManaMaxIncreasingItem(CinderCrystalPlayer.ManaPerCrystal);
                player.GetModPlayer<CinderCrystalPlayer>().Crystals++;
            }

            if (!Main.dedServ)
            {
                for (int i = 0; i < 20; i++)
                {
                    Vector2 offset = Main.rand.NextVector2CircularEdge(40f, 40f);
                    SoAParticles.SpawnStreak(player.Center + offset, -offset * 0.08f, AbsorbColor, 1.6f, 0f, 22);
                }
                SoAParticles.AddLight(player.Center, AbsorbColor, 1.5f, 30);
            }
            return true;
        }

        public override void AddRecipes() => CreateRecipe()
            .AddIngredient(ItemID.ManaCrystal)
            .AddIngredient(ModContent.ItemType<HellStar>(), StarsPerCrystal)
            .AddTile(TileID.Hellforge)
            .Register();
    }
}
