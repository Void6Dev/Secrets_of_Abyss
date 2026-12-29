using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Utils;
using SoADev.Content.Items.Materials.MonsterDrops;

namespace SoADev.Content.Items.Consumables
{
    // Чужая молитва: призывает Культиста-лунатика без ритуала у входа в данж (запасной путь, если культисты не приходят)
    public class BorrowedPrayer : ModItem
    {
        private const int EctoplasmCost = 5;
        private const int FrameCount = 6; // знак пульсирует, эктоплазма стекает
        private const int FrameTicks = 8;
        private static readonly Vector3 LightRgb = new(0.1f, 0.4f, 0.45f);

        public override void SetStaticDefaults()
        {
            ItemAnimations.Register(Type, FrameCount, FrameTicks);
            ItemID.Sets.AnimatesAsSoul[Type] = true;
            ItemID.Sets.SortingPriorityBossSpawns[Type] = 18; // между Солнечной табличкой и Небесной печатью
            // Культиста нет в ванильном списке: без этого сервер молча отбросит призыв от клиента
            NPCID.Sets.MPAllowedEnemies[NPCID.CultistBoss] = true;
        }

        public override void SetDefaults()
        {
            Item.width = 44;
            Item.height = 56;
            Item.useStyle = ItemUseStyleID.HoldUp;
            Item.useTime = 45;
            Item.useAnimation = 45;
            Item.consumable = true;
            Item.maxStack = Item.CommonMaxStack;
            Item.rare = ItemRarityID.Yellow;
        }

        public override void PostUpdate() => Lighting.AddLight(Item.Center, LightRgb);

        // Пока стоят башни или жив Лунный лорд, второй культист запустил бы события заново
        public override bool CanUseItem(Player player)
            => !NPC.LunarApocalypseIsUp && !NPC.AnyNPCs(NPCID.CultistBoss) && !NPC.AnyNPCs(NPCID.MoonLordCore);

        public override bool? UseItem(Player player)
        {
            SoundEngine.PlaySound(SoundID.Roar, player.Center);
            if (player.whoAmI != Main.myPlayer)
                return true;

            if (Main.netMode == NetmodeID.MultiplayerClient)
                NetMessage.SendData(MessageID.SpawnBossUseLicenseStartEvent, number: player.whoAmI, number2: NPCID.CultistBoss);
            else
                NPC.SpawnOnPlayer(player.whoAmI, NPCID.CultistBoss);
            return true;
        }

        public override void AddRecipes() => CreateRecipe()
            .AddIngredient(ItemID.Ectoplasm, EctoplasmCost)
            .AddIngredient<StrangeMatter>()
            .AddTile(TileID.MythrilAnvil)
            .Register();
    }
}
