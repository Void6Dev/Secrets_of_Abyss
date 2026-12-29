using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using SoADev.Common.Utils;
using Terraria;
using Terraria.Graphics;
using Terraria.ID;
using Terraria.ModLoader;

namespace SoADev.Content.Walls
{
    // Живой риф: сросшиеся колонии — мозговой, звёздчатый и трубчатый кораллы. Из него сложены арки
    // открытой воды (CoralArchPass). На их глубину дневной свет не доходит, поэтому риф слабо светится
    // сам, а вставки PatternWall — ярче: у них есть пара в _Glow с той же раскладкой листа.
    // LegacyName — арки в старых мирах стояли из треснувшей кладки и сами становятся коралловыми
    [LegacyName("Tidestone_wall_cracked")]
    public class ReefCoral_wall : TideWall
    {
        private static readonly Vector3 ReefLight = new(0.45f, 0.43f, 0.56f);
        private static readonly Vector3 PolypLight = new(0.25f, 0.95f, 0.95f);
        private static readonly Vector3 AnemoneLight = new(0.95f, 0.42f, 0.66f);
        private const int AnemoneAccent = 1;    // какая из вставок листа — анемоны

        private static Asset<Texture2D> _glow;

        public override void SetStaticDefaults()
        {
            if (!Main.dedServ)
                _glow = ModContent.Request<Texture2D>(Texture + "_Glow");
            DustType = DustID.Coralstone;
            HitSound = SoundID.Dig;
            AddMapEntry(new Color(74, 52, 104));
        }

        public override void Unload() => _glow = null;

        public override void ModifyLight(int i, int j, ref float r, ref float g, ref float b)
        {
            int accent = PatternWall.AccentAt(Main.tile[i, j]);
            Vector3 light = accent < 0 ? ReefLight : accent == AnemoneAccent ? AnemoneLight : PolypLight;
            r = light.X;
            g = light.Y;
            b = light.Z;
        }

        // Стены идут через tileBatch — свечение туда же, иначе оно окажется под ними
        public override void PostDraw(int i, int j, SpriteBatch spriteBatch)
        {
            Tile tile = Main.tile[i, j];
            if (PatternWall.AccentAt(tile) < 0)
                return;
            float range = Main.drawToScreen ? 0f : Main.offScreenRange;
            var position = new Vector2(i * 16 - (int)Main.screenPosition.X - 8 + range, j * 16 - (int)Main.screenPosition.Y - 8 + range);
            var frame = new Rectangle(tile.WallFrameX, tile.WallFrameY, 32, 32);
            Main.tileBatch.Draw(_glow.Value, position, frame, new VertexColors(Color.White), Vector2.Zero, 1f, SpriteEffects.None);
        }
    }
}
