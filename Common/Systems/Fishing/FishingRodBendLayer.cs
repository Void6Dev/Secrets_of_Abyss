using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.DataStructures;
using Terraria.GameContent;
using Terraria.ModLoader;
using SoADev.Common.Players;

namespace SoADev.Common.Systems.Fishing
{
    // Удочку в руке рисует ванилла; мы только подменяем её текстуру на согнутую
    // (RodBendTextures). Метка перед слоем предмета запоминает, откуда в кэше начинаются
    // его куски, слой после — меняет в них текстуру и сдвигает точку крепления на запас
    // холста. Перевёрнутую гравитацию не гнём: там удочка остаётся прямой
    public class FishingRodBendMark : PlayerDrawLayer
    {
        public static int CacheStart;

        public override Position GetDefaultPosition() => new BeforeParent(PlayerDrawLayers.HeldItem);

        protected override void Draw(ref PlayerDrawSet drawInfo) => CacheStart = drawInfo.DrawDataCache.Count;
    }

    public class FishingRodBendLayer : PlayerDrawLayer
    {
        public override Position GetDefaultPosition() => new AfterParent(PlayerDrawLayers.HeldItem);

        public override bool GetDefaultVisibility(PlayerDrawSet drawInfo)
        {
            Player player = drawInfo.drawPlayer;
            return drawInfo.shadow == 0f && player.gravDir == 1f && FishingRodStats.IsRod(player.HeldItem)
                && RodBendTextures.Level(player.GetModPlayer<FishingRodMotion>().Bend) != 0;
        }

        protected override void Draw(ref PlayerDrawSet drawInfo)
        {
            Player player = drawInfo.drawPlayer;
            int type = player.HeldItem.type;
            if (!TextureAssets.Item[type].IsLoaded)
                return;

            Texture2D source = TextureAssets.Item[type].Value;
            Texture2D bent = RodBendTextures.Get(type, source, RodBendTextures.Level(player.GetModPlayer<FishingRodMotion>().Bend));
            if (bent == null)
                return;

            int margin = RodBendTextures.Margin(source);
            var cache = drawInfo.DrawDataCache;
            for (int i = FishingRodBendMark.CacheStart; i < cache.Count; i++)
            {
                DrawData data = cache[i];
                bool wholeSprite = data.sourceRect == null || data.sourceRect.Value.Height == source.Height;
                if (data.texture != source || !wholeSprite)
                    continue;

                data.texture = bent;
                data.sourceRect = new Rectangle(0, 0, bent.Width, bent.Height);
                data.origin.Y += margin;
                cache[i] = data;
            }
        }
    }
}
