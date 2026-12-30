using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.Audio;
using Terraria.GameContent;
using Terraria.GameContent.Drawing;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Systems.Verses;

namespace SoADev.Content.Tiles.Nature
{
    // Корень, который держит раковину чащи (VerseSystem). Их несколько в разных концах леса, рвутся от чего угодно
    // и обратно не вырастают. Клеток четыре, а рисунок крупнее: весь лист рисует SpecialDraw, повёрнутым к раковине.
    // Что соединяет его с ней — RootThreads
    public class RootKnot_tile : ForestPropTile
    {
        public const int Size = 2;
        private const int FrameWidth = 76, FrameHeight = 58, Variants = 3, Sink = 8;    // Sink — столько px под землёй

        private static Asset<Texture2D> _glow;

        protected override (int Width, int Height) Tiles => (Size, Size);
        protected override bool Breakable => true;
        protected override Vector3 LightColor => new(0.20f, 0.07f, 0.18f);
        protected override Color MapColor => new(205, 85, 150);

        public override void SetStaticDefaults()
        {
            Main.tileCut[Type] = true;
            Main.tileNoFail[Type] = true;
            base.SetStaticDefaults();
            DustType = DustID.PurpleTorch;
            HitSound = SoundID.Item50 with { Pitch = -0.3f, Volume = 0.6f };
            if (!Main.dedServ)
                _glow = ModContent.Request<Texture2D>(Texture + "_Glow");
        }

        public override void Unload() => _glow = null;

        public override bool CanDrop(int i, int j) => false;

        public override void NumDust(int i, int j, bool fail, ref int num) => num = fail ? 1 : 4;

        public override bool PreDraw(int i, int j, SpriteBatch spriteBatch)
        {
            if (IsOrigin(Main.tile[i, j]))
                Main.instance.TilesRenderer.AddSpecialPoint(i, j, TileDrawing.TileCounterType.CustomNonSolid);
            return false;
        }

        public override void SpecialDraw(int i, int j, SpriteBatch spriteBatch)
        {
            int root = 0;
            while (root < VerseSystem.Roots.Count && VerseSystem.Roots[root] != new Point(i, j))
                root++;
            bool known = root < VerseSystem.Roots.Count;

            var foot = new Vector2((i + Size * 0.5f) * 16f, (j + Size) * 16f);
            Vector2 at = (foot + new Vector2(-FrameWidth / 2f, Sink - FrameHeight) - Main.screenPosition).Floor();
            var frame = new Rectangle((known ? root : i) % Variants * FrameWidth, 0, FrameWidth, FrameHeight);
            SpriteEffects flip = known && RootThreads.TowardShell(root) < 0 ? SpriteEffects.FlipHorizontally : SpriteEffects.None;
            float glow = known ? RootThreads.RootGlow(root) : 1f;
            spriteBatch.Draw(TextureAssets.Tile[Type].Value, at, frame, RootThreads.Lit(foot - new Vector2(0f, 16f)), 0f, Vector2.Zero, 1f, flip, 0f);
            spriteBatch.Draw(_glow.Value, at, frame, new Color(glow, glow, glow, 0f), 0f, Vector2.Zero, 1f, flip, 0f);
        }
    }
}
