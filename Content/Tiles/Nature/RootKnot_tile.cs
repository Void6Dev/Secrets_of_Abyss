using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;

namespace SoADev.Content.Tiles.Nature
{
    // Корневой узел: держит раковину чащи. Рвётся от чего угодно, но отрастает, если остальные целы (VerseSystem)
    public class RootKnot_tile : ForestPropTile
    {
        public const int Size = 2;

        protected override (int Width, int Height) Tiles => (Size, Size);
        protected override bool Breakable => true;
        protected override Vector3 LightColor => new(0.15f, 0.05f, 0.19f);
        protected override Color MapColor => new(150, 70, 170);

        public override void SetStaticDefaults()
        {
            Main.tileCut[Type] = true;
            Main.tileNoFail[Type] = true;
            base.SetStaticDefaults();
            DustType = DustID.PurpleTorch;
            HitSound = SoundID.Item50 with { Pitch = -0.3f, Volume = 0.6f };
        }

        public override bool CanDrop(int i, int j) => false;

        public override void NumDust(int i, int j, bool fail, ref int num) => num = fail ? 1 : 4;
    }
}
