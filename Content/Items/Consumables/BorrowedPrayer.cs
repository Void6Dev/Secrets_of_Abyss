using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.DataStructures;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Common.Utils;
using SoADev.Content.Items.Materials.MonsterDrops;

namespace SoADev.Content.Items.Consumables
{
    // Чужая молитва: призывает Культиста-лунатика без ритуала у входа в данж (запасной путь, если культисты не приходят)
    public class BorrowedPrayer : ModItem
    {
        private const int EctoplasmCost = 5;
        // Покой, свет поднимается по знаку, вспышка, свет стекает в потёки, капля срывается
        private static readonly int[] FrameTicks = [23, 7, 5, 4, 4, 6, 6, 7, 8, 4, 4, 6];
        private static readonly Vector3 LightRgb = new(0.1f, 0.4f, 0.45f);

        public override void SetStaticDefaults()
        {
            ItemAnimations.Register(Type, FrameTicks);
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

        // Знак и потёки в темноте горят своим цветом, камень и золото освещает мир
        public static Texture2D GlowMask(Texture2D sprite) => RuntimeGlowMask.Get(sprite, nameof(BorrowedPrayer), Glows);

        // Белый и бирюзовый: на камне чисто белых пикселей нет, а его синева слишком серая
        private static bool Glows(Color c) => c == Color.White || (c.B - c.R >= 80 && c.G - c.R >= 50);

        public override void PostDrawInWorld(SpriteBatch spriteBatch, Color lightColor, Color alphaColor, float rotation, float scale, int whoAmI)
        {
            Texture2D sprite = TextureAssets.Item[Type].Value;
            Rectangle frame = ItemAnimations.WorldFrame(Type, sprite, whoAmI);
            // Непрозрачность от игры: в мерцании предмет растворяется, и свечение вместе с ним
            spriteBatch.Draw(GlowMask(sprite), ItemAnimations.WorldCenter(Item, frame) - Main.screenPosition, frame,
                Color.White * (alphaColor.A / 255f), rotation, frame.Size() / 2f, scale, SpriteEffects.None, 0f);
        }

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

    // В руке предмет рисует игра; слой повторяет её же рисунок маской свечения, поэтому поворот,
    // разворот героя и перевёрнутая гравитация совпадают сами
    public class BorrowedPrayerGlowLayer : PlayerDrawLayer
    {
        public override Position GetDefaultPosition() => new AfterParent(PlayerDrawLayers.HeldItem);

        public override bool GetDefaultVisibility(PlayerDrawSet drawInfo)
            => drawInfo.shadow == 0f && drawInfo.heldItem.type == ModContent.ItemType<BorrowedPrayer>();

        protected override void Draw(ref PlayerDrawSet drawInfo)
        {
            Texture2D sprite = TextureAssets.Item[drawInfo.heldItem.type].Value;
            int drawn = drawInfo.DrawDataCache.FindLastIndex(data => data.texture == sprite);
            if (drawn < 0)
                return;

            DrawData glow = drawInfo.DrawDataCache[drawn];
            glow.texture = BorrowedPrayer.GlowMask(sprite);
            glow.color = Color.White;
            drawInfo.DrawDataCache.Add(glow);
        }
    }
}
