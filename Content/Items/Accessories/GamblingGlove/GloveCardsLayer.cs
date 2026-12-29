using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Common.Utils;
using SoADev.Content.Buffs;

namespace SoADev.Content.Items.Accessories
{
    // Удача Перчатки азарта на герое: вокруг него каруселью ходят тузы. Это рука серии (GloveHand):
    // красные масти — крит, чёрные — ход и защита. На крите вспыхивают, под конец разлетаются.
    // Два слоя: дальняя половина круга проходит за героем, ближняя — перед ним
    public abstract class GloveCardsLayer : PlayerDrawLayer
    {
        private const float OrbitX = 38f;
        private const float OrbitY = 10f;
        private const float TurnSpeed = 0.045f;
        private const int DealTicks = 26;
        private const int ScatterTicks = 30;

        protected abstract bool Front { get; }

        // Где сейчас карта номер index из count относительно середины героя
        public static Vector2 Orbit(int age, int index, int count, float spread)
        {
            float angle = age * TurnSpeed + MathHelper.TwoPi * index / count;
            float bob = MathF.Sin(age * 0.07f + index * 1.9f) * 3f;
            return new Vector2(MathF.Cos(angle) * OrbitX * spread, MathF.Sin(angle) * OrbitY * spread + bob);
        }

        public override bool GetDefaultVisibility(PlayerDrawSet drawInfo)
        {
            Player player = drawInfo.drawPlayer;
            var glove = player.GetModPlayer<GamblingGlovePlayer>();
            return drawInfo.shadow == 0f && !player.dead && !Main.gameMenu && glove.Lucky && glove.Hand.Count > 0;
        }

        protected override void Draw(ref PlayerDrawSet drawInfo)
        {
            Player player = drawInfo.drawPlayer;
            var glove = player.GetModPlayer<GamblingGlovePlayer>();
            int count = glove.Hand.Count;

            int buff = player.FindBuffIndex(ModContent.BuffType<HotHandBuff>());
            float left = buff < 0 ? 0f : player.buffTime[buff] / (float)ScatterTicks;
            float scatter = 1f - MathHelper.Clamp(left, 0f, 1f);
            float spread = SoAEasing.BackOut(MathHelper.Clamp(glove.CardAge / (float)DealTicks, 0f, 1f), 2.2f) + scatter * 1.6f;
            if (scatter > 0f && glove.CardAge / 3 % 2 == 0)
                return;

            Vector2 center = drawInfo.Position + player.Size / 2f - Main.screenPosition - new Vector2(0f, 4f * player.gravDir);
            for (int i = 0; i < count; i++)
            {
                float angle = glove.CardAge * TurnSpeed + MathHelper.TwoPi * i / count;
                float depth = MathF.Sin(angle);
                if (depth >= 0f != Front)
                    continue;

                Vector2 offset = Orbit(glove.CardAge, i, count, spread);
                // Карта смотрит наружу: спереди лицо, по бокам ребро, сзади рубашка
                int frame = depth > 0.62f ? 0 : depth > 0.16f ? 1 : depth > -0.16f ? 2 : depth > -0.62f ? 3 : 4;
                Rectangle source = GloveRouletteDraw.CardFrame(glove.Hand.Suit(i), frame);
                Vector2 at = SoAVfx.OnPlayerGrid(center + offset - source.Size() / 2f, drawInfo.Position);

                Color light = Lighting.GetColor((center + offset + Main.screenPosition).ToTileCoordinates());
                Color color = Color.Lerp(light, Color.White, Front ? 0.65f : 0.35f);
                SoAVfx.AddPlayerDraw(ref drawInfo, GloveRouletteDraw.Cards, at, color, 0f, Vector2.Zero, Vector2.One, source: source);
                if (glove.CardFlash > 0f)
                {
                    Color flash = SoAVfx.Additive(new Color(255, 205, 110)) * glove.CardFlash;
                    SoAVfx.AddPlayerDraw(ref drawInfo, GloveRouletteDraw.Cards, at, flash, 0f, Vector2.Zero, Vector2.One, source: source);
                }
            }
        }
    }

    public class GloveCardsBack : GloveCardsLayer
    {
        protected override bool Front => false;
        public override Position GetDefaultPosition() => PlayerDrawLayers.BeforeFirstVanillaLayer;
    }

    public class GloveCardsFront : GloveCardsLayer
    {
        protected override bool Front => true;
        public override Position GetDefaultPosition() => PlayerDrawLayers.AfterLastVanillaLayer;
    }
}
