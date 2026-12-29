using Microsoft.Xna.Framework;
using SoADev.Common.Utils;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace SoADev.Content.Tiles
{
    // Бархат скитальца — стенка арены второй фазы (Assets/Structures/CloakArena.str): тот же синий
    // бархат с золотым швом, из которого сшит его мешок. Предмета-блока нет; на арене её не сломать
    // (CloakArenaTileLock), а вместе с ареной она исчезает
    public class WandererVelvet : ModTile
    {
        public override void SetStaticDefaults()
        {
            Main.tileSolid[Type] = true;
            Main.tileBlockLight[Type] = true;
            DustType = DustID.BlueTorch;
            HitSound = SoundID.Grass;
            AddMapEntry(new Color(58, 63, 166));
        }

        public override void NumDust(int i, int j, bool fail, ref int num) => num = fail ? 1 : 3;

        public override void AnimateIndividualTile(int type, int i, int j, ref int frameXOffset, ref int frameYOffset)
            => PatternTile.PickFrame(type, i, j, ref frameXOffset, ref frameYOffset);

        // Подкладка чуть светит сама: стенку видно и там, куда не достают фонари
        public override void ModifyLight(int i, int j, ref float r, ref float g, ref float b)
        {
            r = 0.07f;
            g = 0.07f;
            b = 0.17f;
        }
    }
}
