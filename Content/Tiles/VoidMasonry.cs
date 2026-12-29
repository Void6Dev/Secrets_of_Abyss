using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using SoADev.Common.Utils;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace SoADev.Content.Tiles
{
    // Рамка комнаты Карманной пустоты. Ставит её только сумка (предмета-блока нет), ломается
    // как обычный кирпич и ничего не роняет: прорубил дверь — проём останется в комнате навсегда,
    // и в следующий раз сумка откроет комнату уже с ним. Звёзды в кладке горят и в темноте,
    // но вокруг себя ничего не освещают.
    public class VoidMasonry : ModTile
    {
        private static Asset<Texture2D> _glow;

        public override void SetStaticDefaults()
        {
            if (!Main.dedServ)
                _glow = ModContent.Request<Texture2D>(Texture + "_Glow");

            Main.tileSolid[Type] = true;
            Main.tileBlockLight[Type] = true;
            Main.tileBrick[Type] = true;
            DustType = DustID.Shadowflame;
            HitSound = SoundID.Tink;
            MineResist = 1.5f;
            AddMapEntry(new Color(62, 38, 104));
        }

        public override void Unload() => _glow = null;

        public override void NumDust(int i, int j, bool fail, ref int num) => num = fail ? 1 : 3;

        public override void AnimateIndividualTile(int type, int i, int j, ref int frameXOffset, ref int frameYOffset)
            => PatternTile.PickFrame(type, i, j, ref frameXOffset, ref frameYOffset);

        public override void PostDraw(int i, int j, SpriteBatch spriteBatch)
            => PatternTile.DrawGlow(spriteBatch, i, j, _glow.Value, Color.White * 0.8f);
    }
}
