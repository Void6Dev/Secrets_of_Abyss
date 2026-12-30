using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics.Particles;
using SoADev.Content.Tiles.Furniture;
using SoADev.Content.Tiles.Lighthouse;
using SoADev.Content.Tiles.Shrines;

namespace SoADev.Content.Items.Placeables
{
    public class Ttorch : ModItem
    {
        private const int FrameTicks = 6;

        // Палитра угольков: голубой, глубокий синий, бирюза — общая с поставленным факелом
        internal static readonly Color[] EmberColors = { new(70, 200, 255), new(40, 110, 255), new(60, 230, 215) };
        private static readonly Color WispColor = new(30, 110, 190);
        private static readonly Color BubbleColor = new(150, 225, 255);

        // Ваниль зовёт HoldItem у факелов дважды за тик (ItemCheck и EmitHeldItemLight) —
        // частицы выпускаем один раз
        private static readonly uint[] _lastEmitTick = new uint[Main.maxPlayers + 1];
        public override void SetStaticDefaults()
        {
            Item.ResearchUnlockCount = 100;
            ItemID.Sets.Torches[Type] = true;      // участвует в торч-свапе и удаче факелов
            ItemID.Sets.WaterTorches[Type] = true; // умный курсор ставит его под водой

            // Пламя мерцает: три кадра по 22x22 друг под другом, по FrameTicks тиков. В инвентаре,
            // в руке и выброшенным на землю (AnimatesAsSoul)
            Main.RegisterItemAnimation(Type, new DrawAnimationVertical(FrameTicks, 3));
            ItemID.Sets.AnimatesAsSoul[Type] = true;
        }

        public override void SetDefaults()
        {
            Item.width = 10;
            Item.height = 12;
            Item.maxStack = 9999;
            Item.value = 50;
            Item.rare = ItemRarityID.White;

            Item.useStyle = ItemUseStyleID.Swing;
            Item.holdStyle = ItemHoldStyleID.HoldFront;
            Item.useTime = 10;
            Item.useAnimation = 15;
            Item.autoReuse = true;
            Item.useTurn = true;
            Item.flame = true; // noWet не ставим — факел горит и в воде

            Item.consumable = true;
            Item.createTile = ModContent.TileType<Ttorch_tile>();
        }

        public override void HoldItem(Player player)
        {
            Vector2 flamePos = player.RotatedRelativePoint(
                new Vector2(player.itemLocation.X + 12f * player.direction, player.itemLocation.Y - 14f), true);
            Lighting.AddLight(flamePos, 0.15f, 0.65f, 0.95f);

            if (Main.dedServ || _lastEmitTick[player.whoAmI] == Main.GameUpdateCount)
                return;
            _lastEmitTick[player.whoAmI] = Main.GameUpdateCount;

            Vector2 flame = player.RotatedRelativePoint(new Vector2(
                player.itemLocation.X + (player.direction == -1 ? -14f : 12f), player.itemLocation.Y - 14f * player.gravDir), true);
            bool underwater = player.wet && !player.lavaWet && !player.honeyWet;

            // Угольки: стоят на месте рождения, поэтому на бегу тянутся за факелом шлейфом
            float speed = player.velocity.Length();
            int emberChance = underwater ? 7 : speed > 3f ? 2 : 3;
            if (Main.rand.NextBool(emberChance))
                SpawnEmber(flame, new Vector2(Main.rand.NextFloatDirection() * 0.4f - player.velocity.X * 0.1f,
                    -Main.rand.NextFloat(0.6f, 1.6f) * player.gravDir));

            // Мягкий «выдох» пламени — светлое марево над огнём
            if (Main.rand.NextBool(6))
                SoAParticles.SpawnGlow(flame + Main.rand.NextVector2Circular(2f, 2f), new Vector2(0f, -0.6f * player.gravDir),
                    WispColor * 0.5f, 8f, 20f, 24);

            if (underwater && Main.rand.NextBool(8))
                SoAParticles.SpawnBubble(flame, new Vector2(Main.rand.NextFloatDirection() * 0.3f, -0.5f),
                    Main.rand.NextFloat(2f, 4f), BubbleColor, 90);

            // Взмах: сноп искр по ходу удара
            if (player.itemAnimation == player.itemAnimationMax - 1)
            {
                for (int i = 0; i < 8; i++)
                {
                    Vector2 velocity = new(player.direction * Main.rand.NextFloat(1.5f, 3.5f), -Main.rand.NextFloat(0.5f, 2.5f) * player.gravDir);
                    SpawnEmber(flame, velocity, 60);
                    if (i % 2 == 0)
                        SoAParticles.SpawnStreak(flame, velocity * 1.4f, EmberColors[0] * 0.8f, 1.5f, 0.05f, 14, 2.5f);
                }
            }
        }

        // Уголёк случайного цвета из палитры; изредка крупный — крошится на лету
        internal static void SpawnEmber(Vector2 position, Vector2 velocity, int life = 0)
        {
            SoAParticles.SpawnEmber(position, velocity, EmberColors[Main.rand.Next(EmberColors.Length)],
                Main.rand.NextBool(10) ? 4f : 2f, life > 0 ? life : Main.rand.Next(40, 80));
        }

        public override void PostUpdate()
        {
            Lighting.AddLight(Item.Center, 0.1f, 0.45f, 0.65f);
        }

        public override void AddRecipes()
        {
            Recipe recipe = CreateRecipe(3);
            recipe.AddIngredient(ItemID.Torch, 3);
            recipe.AddIngredient(ItemID.Coral, 1);
            recipe.AddTile(TileID.WorkBenches);
            recipe.Register();

            Recipe altRecipe = CreateRecipe(9);
            altRecipe.AddIngredient(ItemID.Wood, 3);
            altRecipe.AddIngredient<Materials.MonsterDrops.DarkLumen>(1);
            altRecipe.AddTile(TileID.WorkBenches);
            altRecipe.Register();
        }
    }
}
