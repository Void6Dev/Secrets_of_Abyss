using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics;

namespace SoADev.Content.Items.Consumables
{
    // Мешок мини-босса. Чем отличается от мешка босса (KingCrabBag):
    //   падает на любой сложности, а не только в Expert, и поэтому без радужной подписи;
    //   выглядит не мешком с эмблемой, а вещью самого мини-босса;
    //   лежит без ванильного фиолетового ореола: изнутри бьётся свой свет (Glow).
    // Если в мешке набор «одно из нескольких», повторов в нём не будет (Common/Systems/Loot/BagRounds)
    public abstract class MiniBossBag : ModItem
    {
        private const int HaloCopies = 4;
        private const float HaloOffset = 4f;

        protected abstract Color Glow { get; }
        protected abstract SoundStyle OpenSound { get; }

        public override void SetStaticDefaults()
        {
            ItemID.Sets.OpenableBag[Type] = true;
            Item.ResearchUnlockCount = 3;
        }

        public override void SetDefaults()
        {
            Item.maxStack = Item.CommonMaxStack;
            Item.consumable = true;
            Item.width = 32;
            Item.height = 32;
            Item.rare = ItemRarityID.Green;
        }

        public override void ModifyResearchSorting(ref ContentSamples.CreativeHelper.ItemGroup itemGroup)
            => itemGroup = ContentSamples.CreativeHelper.ItemGroup.BossBags;

        public override bool CanRightClick() => true;

        public override void RightClick(Player player) => SoundEngine.PlaySound(OpenSound, player.Center);

        // Два удара и пауза, как сердце
        private static float Beat()
        {
            float t = Main.GlobalTimeWrappedHourly % 1.6f;
            return Math.Max(Pulse(t), 0.6f * Pulse(t - 0.28f));
        }

        private static float Pulse(float t) => t < 0f ? 0f : MathF.Exp(-t * 5f);

        public override void PostUpdate() => Lighting.AddLight(Item.Center, Glow.ToVector3() * (0.45f + 0.4f * Beat()));

        public override bool PreDrawInWorld(SpriteBatch spriteBatch, Color lightColor, Color alphaColor,
            ref float rotation, ref float scale, int whoAmI)
        {
            Texture2D texture = TextureAssets.Item[Type].Value;
            Vector2 origin = texture.Size() / 2f;
            Vector2 at = new Vector2(Item.Center.X, Item.Bottom.Y - origin.Y) - Main.screenPosition;
            Color halo = SoAVfx.Additive(Glow) * (0.18f + 0.4f * Beat());
            for (int i = 0; i < HaloCopies; i++)
                spriteBatch.Draw(texture, at + (MathHelper.TwoPi * i / HaloCopies).ToRotationVector2() * HaloOffset, null, halo, rotation, origin, scale, SpriteEffects.None, 0f);
            return true;
        }
    }
}
