using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.DataStructures;
using Terraria.Enums;
using Terraria.GameContent.Drawing;
using Terraria.ID;
using Terraria.Localization;
using Terraria.ModLoader;
using Terraria.ObjectData;

namespace SoA.Content.Tiles.Trophies
{
    // Реликвия Короля-краба (Master): ванильный пьедестал 3x4, над ним парит золотая статуя.
    // Корона — отдельная текстура: она сидит на панцире и покачивается сама по себе.
    // Статуя и корона рисуются в SpecialDraw, как у ванильных реликвий (TileDrawing.DrawMasterTrophies).
    // Исходник — Docs/art_sources/KingCrabRelicStatue.aseprite: слои Statue и Crown стоят как в игре,
    // каждый экспортируется отдельно x2 в KingCrabRelic_Statue.png и KingCrabRelic_Crown.png.
    public class KingCrabRelic : KingCrabRelicTile
    {
        protected override string StatuePath => "SoA/Content/Tiles/Trophies/KingCrabRelic_Statue";
        protected override string CrownPath => "SoA/Content/Tiles/Trophies/KingCrabRelic_Crown";
    }

    // Альтернативная реликвия (из обычной в мерцании и обратно): статуя цельная, корона нарисована на ней,
    // поэтому отдельной качающейся короны нет. Картинка общая с иконкой предмета —
    // Content/Items/Placeables/KingCrabRelic_alt.png (x2), перерисуешь иконку — поменяется и статуя на пьедестале.
    public class KingCrabRelicAlt : KingCrabRelicTile
    {
        protected override string StatuePath => "SoA/Content/Items/Placeables/KingCrabRelic_alt";
    }

    public abstract class KingCrabRelicTile : ModTile
    {
        private const int FrameWidth = 18 * 3;
        private const int FrameHeight = 18 * 4;

        // Низ-центр короны относительно центра статуи (мировые px): корона садится на макушку панциря.
        // X = -1: корона нечётной ширины (11 арт-px) на статуе чётной (26), без сдвига она встала бы
        // между арт-пикселями. При отражении X меняет знак. Перерисуешь статую другой высоты — подвинь Y.
        private static readonly Vector2 CrownAnchor = new(-1f, -6f);
        private const float CrownSwayRadians = 0.09f; // ±5° — корона чуть велика королю
        private const float CrownSwayPeriod = 3.2f;   // сек; не кратно 5 с подъёма статуи, чтобы не повторялось в такт

        protected abstract string StatuePath { get; }
        protected virtual string CrownPath => null; // null — корона нарисована на самой статуе

        private Asset<Texture2D> statueTexture;
        private Asset<Texture2D> crownTexture;

        // Пьедестал общий для всех реликвий — берём ванильный лист
        public override string Texture => "Terraria/Images/Tiles_" + TileID.MasterTrophyBase;

        public override void Load()
        {
            if (Main.dedServ)
                return;
            statueTexture = ModContent.Request<Texture2D>(StatuePath);
            if (CrownPath != null)
                crownTexture = ModContent.Request<Texture2D>(CrownPath);
        }

        public override void Unload()
        {
            statueTexture = null;
            crownTexture = null;
        }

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
            if (!tile.HasTile || statueTexture == null)
                return;

            Texture2D statue = statueTexture.Value;
            Texture2D crown = crownTexture?.Value;
            bool flip = tile.TileFrameY / FrameHeight != 0;
            SpriteEffects effects = flip ? SpriteEffects.FlipHorizontally : SpriteEffects.None;

            // Те же числа, что у ванильных реликвий: центр в (24, 24) от левого верхнего тайла,
            // подъём ±4 px за 5 секунд
            const float TwoPi = MathHelper.TwoPi;
            float bob = (float)Math.Sin(Main.GlobalTimeWrappedHourly * TwoPi / 5f);
            Vector2 center = new Point(i, j).ToWorldCoordinates(24f, 64f) + new Vector2(0f, -40f + bob * 4f) - Main.screenPosition;
            Color color = Lighting.GetColor(i, j);

            Vector2 statueOrigin = statue.Size() / 2f;
            Vector2 crownOrigin = crown == null ? Vector2.Zero : new(crown.Width / 2f, crown.Height);
            float sway = (float)Math.Sin(Main.GlobalTimeWrappedHourly * TwoPi / CrownSwayPeriod) * CrownSwayRadians;
            Vector2 crownPos = center + new Vector2(flip ? -CrownAnchor.X : CrownAnchor.X, CrownAnchor.Y);

            spriteBatch.Draw(statue, center, null, color, 0f, statueOrigin, 1f, effects, 0f);
            if (crown != null)
                spriteBatch.Draw(crown, crownPos, null, color, sway, crownOrigin, 1f, effects, 0f);

            // Мерцающий ореол, как у ванильных
            float pulse = (float)Math.Sin(Main.GlobalTimeWrappedHourly * TwoPi / 2f) * 0.3f + 0.7f;
            Color glow = color;
            glow.A = 0;
            glow *= 0.1f * pulse;
            for (float k = 0f; k < 1f; k += 1f / 6f)
            {
                Vector2 off = (TwoPi * k).ToRotationVector2() * (6f + bob * 2f);
                spriteBatch.Draw(statue, center + off, null, glow, 0f, statueOrigin, 1f, effects, 0f);
                if (crown != null)
                    spriteBatch.Draw(crown, crownPos + off, null, glow, sway, crownOrigin, 1f, effects, 0f);
            }
        }
    }
}
