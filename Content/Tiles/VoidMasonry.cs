using Microsoft.Xna.Framework;
using SoA.Common.Utils;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace SoA.Content.Tiles
{
    // Рамка комнаты Карманной пустоты. Ставит её только сумка (предмета-блока нет), ломается
    // как обычный кирпич и ничего не роняет: прорубил дверь — проём останется в комнате навсегда,
    // и в следующий раз сумка откроет комнату уже с ним. Звёзды в кладке чуть светят изнутри.
    public class VoidMasonry : ModTile
    {
        public override void SetStaticDefaults()
        {
            Main.tileSolid[Type] = true;
            Main.tileBlockLight[Type] = true;
            Main.tileBrick[Type] = true;
            DustType = DustID.Shadowflame;
            HitSound = SoundID.Tink;
            MineResist = 1.5f;
            AddMapEntry(new Color(62, 38, 104));
        }

        public override void NumDust(int i, int j, bool fail, ref int num) => num = fail ? 1 : 3;

        public override void AnimateIndividualTile(int type, int i, int j, ref int frameXOffset, ref int frameYOffset)
            => PatternTile.PickFrame(type, i, j, ref frameXOffset, ref frameYOffset);

        public override void ModifyLight(int i, int j, ref float r, ref float g, ref float b)
        {
            r = 0.07f;
            g = 0.04f;
            b = 0.12f;
        }
    }
}
