using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using SoADev.Common.Graphics;
using Terraria;
using Terraria.DataStructures;
using Terraria.Enums;
using Terraria.GameContent.Drawing;
using Terraria.ID;
using Terraria.Localization;
using Terraria.ModLoader;
using Terraria.ObjectData;

namespace SoADev.Content.Tiles.Trophies
{
    // Реликвия босса (Master): ванильный пьедестал 3x4, над ним парит золотая статуя. Рисуется в
    // SpecialDraw теми же числами, что у ванильных (TileDrawing.DrawMasterTrophies). Наследник даёт
    // картинку статуи (x2), а свои эффекты рисует в DrawStatue: у каждой реликвии они из боя с её боссом
    // и идут по кругу (Clock).
    // Предмет — Items/Placeables/BossRelic.cs, на его иконке та же статуя с пьедесталом
    public abstract class BossRelicTile : ModTile
    {
        private const int FrameWidth = 18 * 3;
        private const int FrameHeight = 18 * 4;

        protected const float TwoPi = MathHelper.TwoPi;

        // Center — середина статуи на экране, Bob — подъём -1..1
        protected readonly record struct Pose(Vector2 Center, float Bob, Color Light, bool Flip)
        {
            public SpriteEffects Effects => Flip ? SpriteEffects.FlipHorizontally : SpriteEffects.None;
        }

        protected abstract string StatuePath { get; }

        protected Asset<Texture2D> StatueTexture { get; private set; }

        // Пьедестал общий для всех реликвий — берём ванильный лист
        public override string Texture => "Terraria/Images/Tiles_" + TileID.MasterTrophyBase;

        public override void Load()
        {
            if (!Main.dedServ)
                StatueTexture = ModContent.Request<Texture2D>(StatuePath);
        }

        public override void Unload() => StatueTexture = null;

        public override void SetStaticDefaults()
        {
            Main.tileShine[Type] = 400;
            Main.tileFrameImportant[Type] = true;
            TileID.Sets.InteractibleByNPCs[Type] = true;

            TileObjectData.newTile.CopyFrom(TileObjectData.Style3x4);
            TileObjectData.newTile.LavaDeath = false;
            TileObjectData.newTile.DrawYOffset = 2;
            TileObjectData.newTile.Direction = TileObjectDirection.PlaceLeft;
            TileObjectData.newTile.StyleHorizontal = false;
            TileObjectData.newTile.StyleWrapLimitVisualOverride = 2;
            TileObjectData.newTile.StyleMultiplier = 2;
            TileObjectData.newTile.StyleWrapLimit = 2;
            TileObjectData.newTile.styleLineSkipVisualOverride = 0;
            TileObjectData.newAlternate.CopyFrom(TileObjectData.newTile);
            TileObjectData.newAlternate.Direction = TileObjectDirection.PlaceRight;
            TileObjectData.addAlternate(1);
            TileObjectData.addTile(Type);

            AddMapEntry(new Color(233, 207, 94), Language.GetText("MapObject.Relic"));
        }

        public override bool CreateDust(int i, int j, ref int type) => false;

        // Ванильный лист пьедестала — один кадр на направление
        public override void SetDrawPositions(int i, int j, ref int width, ref int offsetY, ref int height,
            ref short tileFrameX, ref short tileFrameY)
        {
            tileFrameX %= FrameWidth;
            tileFrameY %= FrameHeight * 2;
        }

        public override void DrawEffects(int i, int j, SpriteBatch spriteBatch, ref TileDrawInfo drawData)
        {
            if (drawData.tileFrameX % FrameWidth == 0 && drawData.tileFrameY % FrameHeight == 0)
                Main.instance.TilesRenderer.AddSpecialPoint(i, j, TileDrawing.TileCounterType.CustomNonSolid);
        }

        public override void SpecialDraw(int i, int j, SpriteBatch spriteBatch)
        {
            Tile tile = Main.tile[i, j];
            if (!tile.HasTile || tile.TileType != Type || StatueTexture == null)
                return;

            // Центр в (24, 24) от левого верхнего тайла, подъём ±4 px за 5 секунд
            float bob = (float)Math.Sin(Main.GlobalTimeWrappedHourly * TwoPi / 5f);
            Vector2 center = new Vector2(i * 16f + 24f, j * 16f + 24f + bob * 4f) - Main.screenPosition;
            DrawStatue(spriteBatch, new Point(i, j), new Pose(center, bob, Lighting.GetColor(i, j), tile.TileFrameY / FrameHeight != 0));
        }

        // Батч приходит и должен уйти в состоянии TileDrawing.PostDrawTiles
        protected virtual void DrawStatue(SpriteBatch sb, Point tile, Pose pose)
        {
            Texture2D statue = StatueTexture.Value;
            sb.Draw(statue, pose.Center, null, pose.Light, 0f, statue.Size() / 2f, 1f, pose.Effects, 0f);
            DrawHalo(sb, statue, pose.Center, statue.Size() / 2f, 0f, pose, pose.Light);
        }

        // --- Для эффектов наследников ---

        // Где реликвия в своём круге, сек. Соседние не должны мигать хором. cycle делит час без остатка:
        // GlobalTimeWrappedHourly на стыке не дёрнет
        protected static float Clock(Point tile, float cycle) => (Main.GlobalTimeWrappedHourly + Shift(tile, cycle)) % cycle;

        protected static float Shift(Point tile, float cycle) => (tile.X * 3.7f + tile.Y * 5.3f) % cycle;

        protected static float Ramp(float t, float from, float to) => MathHelper.Clamp((t - from) / (to - from), 0f, 1f);

        protected static float Smooth(float t) => t * t * (3f - 2f * t);

        // Середина статуи в мире, без подъёма
        protected static Vector2 Middle(Point tile) => new(tile.X * 16f + 24f, tile.Y * 16f + 24f);

        protected static void BeginPixels(SpriteBatch sb, SpriteSortMode mode = SpriteSortMode.Deferred)
            => sb.Begin(mode, BlendState.AlphaBlend, SamplerState.PointClamp, DepthStencilState.None, Main.Rasterizer, null, Main.Transform);

        // Батч, каким его ждёт TileDrawing.PostDrawTiles
        protected static void BeginTiles(SpriteBatch sb)
            => sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, Main.DefaultSamplerState, DepthStencilState.None, Main.Rasterizer, null, Main.Transform);

        // Квад под шейдер, center — на экране. Батч должен быть Immediate, проход — уже применён
        protected static void DrawQuad(SpriteBatch sb, Vector2 center, Vector2 size)
        {
            Texture2D quad = SoAVfx.Quad;
            sb.Draw(quad, center, null, Color.White, 0f, quad.Size() / 2f, size / quad.Size(), SpriteEffects.None, 0f);
        }

        // Прямоугольник цвета, at — левый верхний угол на экране
        protected static void Spot(SpriteBatch sb, Vector2 at, float width, float height, Color color)
        {
            Texture2D quad = SoAVfx.Quad;
            sb.Draw(quad, at, null, color, 0f, Vector2.Zero, new Vector2(width, height) / quad.Size(), SpriteEffects.None, 0f);
        }

        // Мерцающий ореол, как у ванильных
        protected static void DrawHalo(SpriteBatch sb, Texture2D texture, Vector2 at, Vector2 origin, float rotation, Pose pose, Color color)
        {
            float pulse = (float)Math.Sin(Main.GlobalTimeWrappedHourly * TwoPi / 2f) * 0.3f + 0.7f;
            color.A = 0;
            color *= 0.1f * pulse;
            for (int k = 0; k < 6; k++)
                sb.Draw(texture, at + (TwoPi * k / 6f).ToRotationVector2() * (6f + pose.Bob * 2f), null, color, rotation, origin, 1f, pose.Effects, 0f);
        }
    }
}
