using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.DataStructures;
using Terraria.ModLoader;
using SoADev.Common.Graphics;

namespace SoADev.Common.Players
{
    // Жемчужина у пояса, пока в ней есть давление или его набирают. Сколько в ней — видно по цвету и сиянию,
    // а от большого заряда она ещё и дрожит
    public class PearlChargeLayer : PlayerDrawLayer
    {
        private const float GlowPx = 34f, GlowPerCharge = 22f;
        private const float ShakeCharge = 1.8f;     // с такого заряда дрожит
        private const int ShakeTicks = 3;
        private const float FullHeat = 2.5f, CoreScale = 2.6f;

        private static Asset<Texture2D> _texture;

        public override void Load() => _texture = ModContent.Request<Texture2D>("SoADev/Assets/Textures/Vfx/PearlCharge");

        public override void Unload() => _texture = null;

        public override Position GetDefaultPosition() => new AfterParent(PlayerDrawLayers.ArmOverItem);

        public override bool GetDefaultVisibility(PlayerDrawSet drawInfo)
        {
            if (drawInfo.shadow != 0f || drawInfo.drawPlayer.dead)
                return false;
            var pearl = drawInfo.drawPlayer.GetModPlayer<PearlPressurePlayer>();
            return pearl.Charge > 0f || pearl.Gathering;
        }

        protected override void Draw(ref PlayerDrawSet drawInfo)
        {
            var pearl = drawInfo.drawPlayer.GetModPlayer<PearlPressurePlayer>();
            float level = Math.Max(pearl.Charge, pearl.GatherShare);
            float opacity = pearl.Charge > 0f ? 1f : pearl.GatherShare;
            Color heat = PearlPressurePlayer.Heat(level);

            Vector2 at = SoAVfx.OnPlayerGrid(pearl.PearlCenter - Main.screenPosition, drawInfo.Position);
            if (pearl.Charge >= ShakeCharge && Main.GameUpdateCount / ShakeTicks % 2 == 0)
                at.X += 2f;

            Texture2D glow = SoAVfx.SoftGlow;
            float pulse = 1f + 0.08f * MathF.Sin(Main.GameUpdateCount * 0.12f);
            float size = (GlowPx + GlowPerCharge * level) * pulse;
            SoAVfx.AddPlayerDraw(ref drawInfo, glow, at, SoAVfx.Additive(heat * opacity), 0f, glow.Size() / 2f,
                new Vector2(size / glow.Width, size / glow.Height));

            Texture2D texture = _texture.Value;
            SoAVfx.AddPlayerDraw(ref drawInfo, texture, at, Color.Lerp(heat, Color.White, 0.35f) * opacity, 0f, texture.Size() / 2f, Vector2.One);
            // Раскалённая светится и сама, иначе на фоне сияния смотрится тёмным камнем
            float core = texture.Width * CoreScale;
            SoAVfx.AddPlayerDraw(ref drawInfo, glow, at, SoAVfx.Additive(heat * (opacity * Math.Min(level / FullHeat, 1f))), 0f, glow.Size() / 2f,
                new Vector2(core / glow.Width, core / glow.Height));
        }
    }
}
