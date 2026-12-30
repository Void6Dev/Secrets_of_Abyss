using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.DataStructures;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Common.Players;

namespace SoADev.Content.Items.Consumables.Potions
{
    // Рыбий жир лечит: вокруг героя кругом ходит косяк рыбок в золотом свете. Удар его распугивает (FishOilPlayer).
    // Два слоя: дальняя половина круга проходит за героем, ближняя — перед ним.
    // FishOil_Shoal.png — три кадра сверху вниз: хвост вверх, хвост вниз (обе носом влево), разворот анфас
    public abstract class FishOilShoalLayer : PlayerDrawLayer
    {
        public const int FishCount = 3;

        private const float OrbitX = 36f;
        private const float OrbitY = 9f;
        private const float TurnSpeed = 0.075f;
        private const float RiseStep = 13f;         // рыбки идут на разной высоте
        private const int WagTicks = 6;
        private const int FrameCount = 3;
        private const int TurnFrame = 2;
        private const float TurnDepth = 0.3f;       // у краёв круга рыбка видна спереди
        private static readonly Color Oil = new(255, 176, 52);

        protected abstract bool Front { get; }

        private static float Angle(int age, int fish) => age * TurnSpeed + MathHelper.TwoPi * fish / FishCount;

        // Где сейчас рыбка относительно середины героя. spread 0 — у самого тела, 1 — на круге
        public static Vector2 Orbit(int age, int fish, float spread)
        {
            float angle = Angle(age, fish);
            float height = (fish - 1) * RiseStep + MathF.Sin(age * 0.06f + fish * 2.1f) * 3f;
            return new Vector2(MathF.Cos(angle) * OrbitX * spread, MathF.Sin(angle) * OrbitY * spread + height);
        }

        public override bool GetDefaultVisibility(PlayerDrawSet drawInfo)
            => drawInfo.shadow == 0f && !Main.gameMenu && drawInfo.drawPlayer.GetModPlayer<FishOilPlayer>().Shoal > 0f;

        protected override void Draw(ref PlayerDrawSet drawInfo)
        {
            Player player = drawInfo.drawPlayer;
            var oil = player.GetModPlayer<FishOilPlayer>();
            float shoal = oil.Shoal;
            float spread = 0.35f + 0.65f * MathF.Sin(shoal * MathHelper.PiOver2);

            Texture2D tex = ModContent.Request<Texture2D>("SoADev/Content/Items/Consumables/Potions/FishOil_Shoal").Value;
            Texture2D soft = SoAVfx.SoftGlow;
            Vector2 center = drawInfo.Position + player.Size / 2f - Main.screenPosition;
            for (int fish = 0; fish < FishCount; fish++)
            {
                float depth = MathF.Sin(Angle(oil.ShoalAge, fish));
                if (depth >= 0f != Front)
                    continue;

                Vector2 offset = Orbit(oil.ShoalAge, fish, spread);
                bool turning = MathF.Abs(depth) < TurnDepth;
                int frame = turning ? TurnFrame : (oil.ShoalAge / WagTicks + fish) % TurnFrame;
                Rectangle source = tex.Frame(1, FrameCount, 0, frame);
                // Перед героем круг идёт влево, за ним — вправо
                SpriteEffects effects = Front ? SpriteEffects.None : SpriteEffects.FlipHorizontally;
                if (player.gravDir < 0f)
                    effects |= SpriteEffects.FlipVertically; // вверх ногами вместе с героем
                float near = Front ? 1f : 0.7f;

                SoAVfx.AddPlayerDraw(ref drawInfo, soft, center + offset, SoAVfx.Additive(Oil) * (0.7f * shoal * near), 0f,
                    soft.Size() / 2f, new Vector2(76f / soft.Width));
                Vector2 at = SoAVfx.OnPlayerGrid(center + offset - source.Size() / 2f, drawInfo.Position);
                SoAVfx.AddPlayerDraw(ref drawInfo, tex, at, Color.White * (shoal * near), 0f, Vector2.Zero, Vector2.One, effects, source);
            }
        }
    }

    public class FishOilShoalBack : FishOilShoalLayer
    {
        protected override bool Front => false;
        public override Position GetDefaultPosition() => PlayerDrawLayers.BeforeFirstVanillaLayer;
    }

    public class FishOilShoalFront : FishOilShoalLayer
    {
        protected override bool Front => true;
        public override Position GetDefaultPosition() => PlayerDrawLayers.AfterLastVanillaLayer;
    }
}
