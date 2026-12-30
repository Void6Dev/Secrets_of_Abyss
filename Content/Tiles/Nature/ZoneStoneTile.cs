using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using SoADev.Common.Utils;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace SoADev.Content.Tiles.Nature
{
    // Основа пород глубоких зон (и приливного кирпича): узор 8×4 тайла и рваный край. Какая зона из чего сложена — ZoneStones
    public abstract class ZoneStoneTile : ModTile
    {
        protected const int PatternX = 8, PatternY = 4;
        private const int StarterPickPower = 35;   // слабейшие кирки игры: медная, оловянная, кактусовая

        protected abstract Color MapColor { get; }
        protected abstract Color GapColor { get; }   // самый тёмный тон листа
        protected abstract int StoneDust { get; }
        protected abstract float Resist { get; }
        protected abstract int PickPower { get; }    // слабее этой кирка породу не берёт
        protected abstract int StoneItem { get; }

        public override void SetStaticDefaults()
        {
            Main.tileSolid[Type] = true;
            Main.tileBlockLight[Type] = true;

            Merge(TileID.Stone);
            Merge(ModContent.TileType<Tidesand_tile>());
            Merge(ModContent.TileType<Sealstone_tile>());
            foreach (int stone in ZoneStones.All)
                if (stone != Type)
                    Merge(stone);

            MinPick = PickPower;
            MineResist = Resist;
            DustType = StoneDust;
            HitSound = SoundID.Tink;

            AddMapEntry(MapColor, CreateMapEntryName());
            RegisterItemDrop(StoneItem);
        }

        private void Merge(int other)
        {
            Main.tileMerge[Type][other] = true;
            Main.tileMerge[other][Type] = true;
        }

        // Взрыв на силу кирки не смотрит: без запрета динамит прошёл бы и там, где нужна кирка получше
        public override bool CanExplode(int i, int j) => PickPower <= StarterPickPower;

        public override void NumDust(int i, int j, bool fail, ref int num) => num = fail ? 1 : 3;

        public override void AnimateIndividualTile(int type, int i, int j, ref int frameXOffset, ref int frameYOffset)
            => PatternTile.PickFrame(type, i, j, ref frameXOffset, ref frameYOffset, PatternX, PatternY);

        public override bool PreDraw(int i, int j, SpriteBatch spriteBatch)
        {
            PatternTile.FillEdgeGaps(spriteBatch, i, j, GapColor);
            return true;
        }
    }
}
