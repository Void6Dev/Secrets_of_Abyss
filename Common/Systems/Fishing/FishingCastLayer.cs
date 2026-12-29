using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.DataStructures;
using Terraria.GameContent;
using Terraria.ModLoader;
using SoADev.Common.Players;

namespace SoADev.Common.Systems.Fishing
{
    // Замах удочкой: поплавок на короткой леске крутится у кончика. Сначала он висит
    // и лениво ходит по кругу под кончиком, с раскруткой круг растёт, а центр поднимается
    // к кончику — леска разлетается в стороны. На быстрых оборотах за поплавком тянется
    // пара бледных следов. Рисуется сразу поверх удочки в руке
    public class FishingCastLayer : PlayerDrawLayer
    {
        private const float HangSlow = 18f;
        private const float HangFast = 6f;
        private const float RadiusSlow = 6f;
        private const float RadiusFast = 18f;

        private const int TrailCount = 2;
        private const float TrailSpacing = 0.35f;
        private const float TrailFrom = 0.4f;
        private const float TrailAlpha = 0.35f;

        // Хукам лески модовых удочек нужен снаряд-поплавок, а его на замахе ещё нет:
        // подсовываем пустой с нужным владельцем
        private static Projectile _probe;

        public override Position GetDefaultPosition() => new AfterParent(PlayerDrawLayers.HeldItem);

        public override bool GetDefaultVisibility(PlayerDrawSet drawInfo)
            => drawInfo.shadow == 0f && drawInfo.drawPlayer.GetModPlayer<FishingCastPlayer>().Charging;

        public override void Unload()
        {
            _probe = null;
        }

        protected override void Draw(ref PlayerDrawSet drawInfo)
        {
            Player player = drawInfo.drawPlayer;
            var caster = player.GetModPlayer<FishingCastPlayer>();
            int bobberType = player.HeldItem.shoot;
            if (bobberType <= 0)
                return;

            _probe ??= new Projectile();
            _probe.owner = player.whoAmI;
            _probe.type = bobberType;
            Vector2 tip = FishingRodPose.RodTip(_probe, player, player.MountedCenter, out Color lineColor);

            Main.instance.LoadProjectile(bobberType);
            Texture2D texture = TextureAssets.Projectile[bobberType].Value;
            Rectangle frame = texture.Frame(1, Math.Max(1, Main.projFrames[bobberType]));
            List<DrawData> cache = drawInfo.DrawDataCache;

            float spin = caster.Spin;
            if (spin > TrailFrom)
            {
                float trail = (spin - TrailFrom) / (1f - TrailFrom);
                for (int i = TrailCount; i >= 1; i--)
                {
                    float angle = caster.SpinAngle - i * TrailSpacing * player.direction;
                    Vector2 ghost = BobberAt(tip, angle, spin);
                    Color color = Lighting.GetColor(ghost.ToTileCoordinates()) * (TrailAlpha * trail / i);
                    cache.Add(BobberData(texture, frame, tip, ghost, color));
                }
            }

            Vector2 bobber = BobberAt(tip, caster.SpinAngle, spin);
            FishingRodPose.DrawLine(tip, bobber, lineColor, 0f, 1f, cache.Add);
            cache.Add(BobberData(texture, frame, tip, bobber, Lighting.GetColor(bobber.ToTileCoordinates())));
        }

        private static Vector2 BobberAt(Vector2 tip, float angle, float spin)
        {
            float hang = MathHelper.Lerp(HangSlow, HangFast, spin);
            float radius = MathHelper.Lerp(RadiusSlow, RadiusFast, spin);
            return tip + new Vector2(0f, hang) + new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * radius;
        }

        // Поплавок смотрит верхушкой на кончик удочки, как на натянутой леске
        private static DrawData BobberData(Texture2D texture, Rectangle frame, Vector2 tip, Vector2 at, Color color)
        {
            float rotation = (at - tip).ToRotation() - MathHelper.PiOver2;
            return new DrawData(texture, (at - Main.screenPosition).Floor(), frame, color, rotation,
                new Vector2(frame.Width / 2f, 0f), 1f, SpriteEffects.None);
        }
    }
}
