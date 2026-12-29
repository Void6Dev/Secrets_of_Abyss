using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.DataStructures;
using Terraria.GameContent;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Common.Players;

namespace SoADev.Content.Items.Accessories
{
    // Герой-утопленник (WarmShardPlayer): кожа бледнеет в синеву, в груди горит осколок, под ногами лужа.
    // Когда тянет на дно, весь собранный рисунок героя съезжает вниз и срезается по её поверхности
    public class WarmShardLayer : PlayerDrawLayer
    {
        private const float SinkDepth = 64f;
        private const int PoolHalfWidth = 28;
        private const int PoolRows = 4;

        private static readonly Color PoolDeep = new(12, 34, 50);
        private static readonly Color PoolBody = new(30, 84, 108);
        private static readonly Color PoolRipple = new(128, 214, 220);
        private static readonly Color ShardCore = new(255, 250, 222);
        private static readonly Color ShardBody = new(255, 188, 84);
        private static readonly Color ShardRim = new(206, 92, 30);

        private static readonly Rectangle PixelSource = new(0, 0, 1, 1);

        public override Position GetDefaultPosition() => PlayerDrawLayers.AfterLastVanillaLayer;

        public override bool GetDefaultVisibility(PlayerDrawSet drawInfo)
        {
            var shard = drawInfo.drawPlayer.GetModPlayer<WarmShardPlayer>();
            return !drawInfo.headOnlyRender && !Main.gameMenu && (shard.Wet > 0f || shard.Sink > 0f);
        }

        protected override void Draw(ref PlayerDrawSet drawInfo)
        {
            Player player = drawInfo.drawPlayer;
            var shard = player.GetModPlayer<WarmShardPlayer>();
            if (player.dead)
            {
                if (shard.Sink > 0f)
                    drawInfo.DrawDataCache.Clear();
                return;
            }

            bool solid = drawInfo.shadow == 0f;
            if (solid && shard.Drowned)
                DrawShard(ref drawInfo, player, shard.Glow);
            if (player.gravDir < 0f)
                return;

            Vector2 feet = (drawInfo.Position + new Vector2(player.width / 2f, player.height) - Main.screenPosition).Floor();
            if (shard.Sink > 0f)
                Submerge(drawInfo.DrawDataCache, MathF.Floor(shard.Sink * shard.Sink * SinkDepth / 2f) * 2f, feet.Y);
            // Лужа только на опоре: в прыжке под ногами воздух
            if (solid && (player.velocity.Y == 0f || shard.Sink > 0f))
                DrawPool(ref drawInfo, feet, shard.Wet * (1f + 0.35f * shard.Sink), Lighting.GetColor(player.Bottom.ToTileCoordinates()));
        }

        // Кристалл 3x5 арт-пикселей сквозь одежду и тёплый ореол вокруг
        private static void DrawShard(ref PlayerDrawSet drawInfo, Player player, float glow)
        {
            Vector2 chest = drawInfo.Position + new Vector2(player.width / 2f + player.direction * 2f, player.height / 2f - 2f * player.gravDir);
            chest = SoAVfx.OnPlayerGrid(chest - Main.screenPosition, drawInfo.Position);
            Texture2D soft = SoAVfx.SoftGlow;
            float size = 34f + 26f * glow;
            SoAVfx.AddPlayerDraw(ref drawInfo, soft, chest + Vector2.One, SoAVfx.Additive(WarmShardPlayer.ShardLight) * (0.35f + 0.5f * glow), 0f,
                soft.Size() / 2f, new Vector2(size / soft.Width));

            Color body = Color.Lerp(ShardRim, ShardBody, 0.4f + 0.6f * glow);
            Color core = Color.Lerp(ShardBody, ShardCore, 0.3f + 0.7f * glow);
            Pixels(ref drawInfo, chest + new Vector2(0f, -4f), 1, 1, body);
            Pixels(ref drawInfo, chest + new Vector2(-2f, -2f), 1, 3, body);
            Pixels(ref drawInfo, chest + new Vector2(0f, -2f), 1, 3, core);
            Pixels(ref drawInfo, chest + new Vector2(2f, -2f), 1, 3, ShardRim);
            Pixels(ref drawInfo, chest + new Vector2(0f, 4f), 1, 1, ShardRim);
        }

        // Всё, что уже нарисовано, уходит вниз на sink; ниже поверхности ничего не остаётся
        private static void Submerge(List<DrawData> cache, float sink, float surface)
        {
            for (int i = cache.Count - 1; i >= 0; i--)
            {
                DrawData data = cache[i];
                if (data.texture == null || data.useDestinationRectangle)
                {
                    cache.RemoveAt(i);
                    continue;
                }
                data.position.Y += sink;
                Rectangle source = data.sourceRect ?? data.texture.Bounds;
                float top = data.position.Y - data.origin.Y * data.scale.Y;
                int visible = (int)MathF.Floor((surface - top) / data.scale.Y);
                // Повёрнутое по прямой не срезать: убираем, когда его середина под водой
                if (data.rotation != 0f ? data.position.Y >= surface : visible <= 0)
                {
                    cache.RemoveAt(i);
                    continue;
                }
                if (data.rotation == 0f && visible < source.Height)
                {
                    source.Height = visible;
                    data.sourceRect = source;
                }
                cache[i] = data;
            }
        }

        // Лужа рядами по арт-пикселю; по верхнему краю бегут блики, в середине отсвет осколка
        private static void DrawPool(ref PlayerDrawSet drawInfo, Vector2 feet, float amount, Color light)
        {
            Vector3 lit = Vector3.Max(light.ToVector3(), new Vector3(0.22f));
            int half = (int)(PoolHalfWidth * amount / 2f);
            if (half < 2)
                return;
            float x0 = MathF.Floor(feet.X / 2f) * 2f;
            for (int row = 0; row < PoolRows; row++)
            {
                float across = (row - (PoolRows - 1) / 2f) / (PoolRows / 2f);
                int w = (int)(half * MathF.Sqrt(1f - across * across * 0.8f));
                Color body = new(Color.Lerp(PoolBody, PoolDeep, row / (float)(PoolRows - 1)).ToVector3() * lit);
                Pixels(ref drawInfo, new Vector2(x0 - w * 2f, feet.Y - 4f + row * 2f), w * 2, 1, body * 0.92f);
            }
            int run = (int)(Main.GameUpdateCount / 5);
            var ripple = new Color(PoolRipple.ToVector3() * lit);
            for (int k = -half; k < half; k++)
            {
                int wave = ((k + (k < 0 ? run : -run)) % 9 + 9) % 9;      // кольца расходятся от ног
                if (wave < 2 && Math.Abs(k) > 3)
                    Pixels(ref drawInfo, new Vector2(x0 + k * 2f, feet.Y - 4f + (Math.Abs(k) < half * 0.7f ? 0f : 2f)), 1, 1, ripple);
            }
        }

        // w x h арт-пикселей
        private static void Pixels(ref PlayerDrawSet drawInfo, Vector2 at, int w, int h, Color color)
            => SoAVfx.AddPlayerDraw(ref drawInfo, TextureAssets.MagicPixel.Value, at, color, 0f, Vector2.Zero,
                new Vector2(w * 2f, h * 2f), SpriteEffects.None, PixelSource);
    }

    // Синева кожи и мокрая одежда: цвета меняются до слоёв, поэтому отдельный ModPlayer-хук, а не слой
    public class WarmShardSkin : ModPlayer
    {
        private static readonly Vector3 DeadSkin = new(0.50f, 0.68f, 0.72f);
        private static readonly Vector3 WetCloth = new(0.62f, 0.82f, 0.92f);
        private static readonly Color EyeLight = new(190, 250, 240);

        public override void ModifyDrawInfo(ref PlayerDrawSet drawInfo)
        {
            float wet = Main.gameMenu ? 0f : Player.GetModPlayer<WarmShardPlayer>().Wet;
            if (wet <= 0f || Player.dead)
                return;
            Vector3 light = Lighting.GetColor(Player.Center.ToTileCoordinates()).ToVector3();
            Skin(ref drawInfo.colorHead, light, wet);
            Skin(ref drawInfo.colorBodySkin, light, wet);
            Skin(ref drawInfo.colorLegs, light, wet);
            Cloth(ref drawInfo.colorHair, wet);
            Cloth(ref drawInfo.colorShirt, wet);
            Cloth(ref drawInfo.colorUnderShirt, wet);
            Cloth(ref drawInfo.colorPants, wet);
            Cloth(ref drawInfo.colorShoes, wet);
            Cloth(ref drawInfo.colorArmorHead, wet);
            Cloth(ref drawInfo.colorArmorBody, wet);
            Cloth(ref drawInfo.colorArmorLegs, wet);
            drawInfo.colorEyeWhites = Color.Lerp(drawInfo.colorEyeWhites, EyeLight, wet * drawInfo.colorEyeWhites.A / 255f);
            drawInfo.colorEyes = Color.Lerp(drawInfo.colorEyes, EyeLight, wet * drawInfo.colorEyes.A / 255f);
        }

        private static void Skin(ref Color color, Vector3 light, float wet)
        {
            float a = color.A / 255f;      // невидимость и мигание остаются
            Vector3 dead = DeadSkin * light * a;
            color = new Color(new Vector4(Vector3.Lerp(color.ToVector3(), dead, wet * 0.85f), a));
        }

        private static void Cloth(ref Color color, float wet)
            => color = new Color(new Vector4(color.ToVector3() * Vector3.Lerp(Vector3.One, WetCloth, wet), color.A / 255f));
    }
}
