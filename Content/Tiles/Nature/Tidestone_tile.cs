using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using Microsoft.Xna.Framework;
using SoADev.Content.Items.Placeables;

namespace SoADev.Content.Tiles.Nature
{
    // Приливный камень: скальное основание Ничьего берега.
    // Текстура — донная порода: округлые булыжники тёмного базальта (свет сверху-слева,
    // щели между камнями, часть камней в водорослях), силуэт краёв как у ванильного камня.
    // Раскладка камней в кадре бесшовная (через край заворачивает), а камень на углу кадра
    // одинаков во всех вариантах — соседние тайлы стыкуются без тёмных полос по сетке;
    // ил и известковые водоросли на гранях, открытых воде
    public class Tidestone_tile : ModTile
    {
        public override void SetStaticDefaults()
        {
            Main.tileSolid[Type] = true;
            Main.tileMergeDirt[Type] = true;
            Main.tileBlockLight[Type] = true;
            Main.tileMerge[Type][TileID.Stone] = true;
            Main.tileMerge[TileID.Stone][Type] = true;
            Main.tileMerge[Type][ModContent.TileType<Tidesand_tile>()] = true;
            Main.tileMerge[ModContent.TileType<Tidesand_tile>()][Type] = true;

            MinPick = 35;
            MineResist = 1.2f;
            DustType = DustID.Stone;
            HitSound = SoundID.Tink;

            // Контрастный серо-стальной цвет карты: скалы должны отличаться от Tidesand
            AddMapEntry(new Color(84, 96, 102), CreateMapEntryName());
            RegisterItemDrop(ModContent.ItemType<Tidestone>());
        }

        public override void NumDust(int i, int j, bool fail, ref int num)
        {
            num = fail ? 1 : 3;
        }
    }
}
