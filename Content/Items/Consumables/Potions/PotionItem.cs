using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Common.Utils;

namespace SoADev.Content.Items.Consumables.Potions
{
    // Всё, что пьётся из бутылки: жест, звук, капли у рта.
    //
    // «Живое» зелье (задан Shine) вдобавок светится и плещет при глотке. Если кадров больше одного, спрайт —
    // лист из FrameCount кадров сверху вниз, нижние 2 px каждого пустые: игра их срезает.
    // Бутыль с героя ростом в мире уменьшают через WorldScale, а в ячейке всё, что крупнее 32 px, рисуется
    // больше обычного: игра вписывает предмет в эти 32 px, и детали терялись.
    // Исходники — Docs/art_sources, экспорт листа: aseprite -b X.aseprite --scale 2 --sheet X.png --sheet-type vertical
    public abstract class PotionItem : ModItem
    {
        private const int FrameTicks = 7;
        private const int BreathTicks = 56;
        private const int SlotFit = 32;             // в столько px игра вписывает предмет в ячейке
        private const float SlotZoom = 1.3f;
        private const int GlowThreshold = 224;      // ярче этого пиксель светится в темноте

        protected abstract Color[] DrinkColors { get; }

        private uint _splashTick;

        // Цвет ореола живого зелья, null — обычная бутылка
        protected virtual Color? Shine => null;
        protected virtual int FrameCount => 1;
        protected virtual float WorldScale => 1f;

        public override void SetStaticDefaults()
        {
            Item.ResearchUnlockCount = 20;
            ItemID.Sets.DrinkParticleColors[Type] = DrinkColors;
            if (FrameCount <= 1)
                return;
            ItemAnimations.Register(Type, FrameCount, FrameTicks);
            ItemID.Sets.AnimatesAsSoul[Type] = true;
        }

        public override void SetDefaults()
        {
            Item.width = 20;
            Item.height = 30;
            Item.useStyle = ItemUseStyleID.DrinkLiquid;
            Item.useAnimation = 17;
            Item.useTime = 17;
            Item.useTurn = true;
            Item.UseSound = SoundID.Item3;
            Item.maxStack = Item.CommonMaxStack;
            Item.consumable = true;
            Item.rare = ItemRarityID.Green;
            Item.scale = WorldScale;
        }

        // Зовётся на каждый глоток, и с клавиш быстрого лечения и быстрых баффов тоже.
        // Из руки игра зовёт дважды на одном тике: на взмах и на время предмета, — а всплеск нужен один
        public override bool? UseItem(Player player)
        {
            if (Shine is not Color shine || Main.dedServ || _splashTick == Main.GameUpdateCount)
                return null;

            _splashTick = Main.GameUpdateCount;
            DrinkFx(player, Mouth(player), shine);
            return null;
        }

        protected static Vector2 Mouth(Player player) => player.MountedCenter + new Vector2(6f * player.direction, -10f * player.gravDir);

        // Всплеск у рта. Наследник добавляет своё поверх общего
        protected virtual void DrinkFx(Player player, Vector2 mouth, Color shine) => PotionFx.Splash(player, mouth, shine, DrinkColors);

        public override void PostUpdate()
        {
            if (Shine is Color shine)
                Lighting.AddLight(Item.Center, shine.ToVector3() * 0.45f);
        }

        public override bool PreDrawInWorld(SpriteBatch spriteBatch, Color lightColor, Color alphaColor, ref float rotation, ref float scale, int whoAmI)
        {
            if (Shine is not Color shine)
                return true;

            Texture2D tex = TextureAssets.Item[Type].Value;
            Rectangle frame = ItemAnimations.WorldFrame(Type, tex, whoAmI);
            Vector2 origin = frame.Size() / 2f;
            // Игра ставит на низ хитбокса полный кадр, и уменьшенная бутыль висела бы над землёй
            Vector2 center = Item.Bottom - Main.screenPosition - new Vector2(0f, origin.Y * scale);
            float dark = Darkness(lightColor);

            Texture2D soft = SoAVfx.SoftGlow;
            spriteBatch.Draw(soft, center, null, SoAVfx.Additive(shine) * ((0.35f + 0.45f * dark) * Breath()),
                0f, soft.Size() / 2f, 150f * scale / soft.Width, SpriteEffects.None, 0f);
            spriteBatch.Draw(tex, center, frame, alphaColor, rotation, origin, scale, SpriteEffects.None, 0f);
            // Маска возвращает светлым пикселям ровно то, что отняла темнота, днём спрайт как есть
            Texture2D mask = RuntimeGlowMask.Get(tex, nameof(PotionItem), Glows);
            spriteBatch.Draw(mask, center, frame, Color.White * (0.9f * dark), rotation, origin, scale, SpriteEffects.None, 0f);
            return false;
        }

        public override bool PreDrawInInventory(SpriteBatch spriteBatch, Vector2 position, Rectangle frame,
            Color drawColor, Color itemColor, Vector2 origin, float scale)
        {
            if (Shine is not Color shine)
                return true;

            if (Math.Max(frame.Width, frame.Height) > SlotFit)
                scale *= SlotZoom;
            Texture2D soft = SoAVfx.SoftGlow;
            spriteBatch.Draw(soft, position, null, SoAVfx.Additive(shine) * (0.6f * Breath() * (drawColor.A / 255f)),
                0f, soft.Size() / 2f, frame.Height * 1.9f * scale / soft.Width, SpriteEffects.None, 0f);
            spriteBatch.Draw(TextureAssets.Item[Type].Value, position, frame, drawColor, 0f, origin, scale, SpriteEffects.None, 0f);
            return false;
        }

        // Ореол дышит
        private static float Breath()
            => 0.85f + 0.15f * MathF.Sin(Main.GameUpdateCount * MathHelper.TwoPi / BreathTicks);

        private static float Darkness(Color light) => 1f - (light.R + light.G + light.B) / 765f;

        private static bool Glows(Color c) => c.R >= GlowThreshold || c.G >= GlowThreshold || c.B >= GlowThreshold;
    }
}
