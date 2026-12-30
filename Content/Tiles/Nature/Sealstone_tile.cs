using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using SoADev.Common.Utils;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace SoADev.Content.Tiles.Nature
{
    // Печатный камень: глубинная порода по стенке чаши со стороны суши, ниже первой
    // печати. Держит биом от подкопа из пещер джунглей — без него любую зону
    // за печатью можно открыть сбоку, и печати превращаются в декорацию.
    // Ни один ванильный инструмент его не берёт (сильнейший, лазерный бур, — 230), взрывы тоже.
    // Щели между глыбами светятся: рисунок света лежит в _Glow с той же раскладкой листа
    public class Sealstone_tile : ModTile
    {
        private const int RequiredPickPower = 350;
        private const float FullGlowLight = 28f;    // при таком свете клетки (из 255) щели горят в полную силу

        private static readonly Vector3 OldModeLight = new(0.03f, 0.13f, 0.17f);
        private static readonly Color GapColor = new(13, 11, 24);   // самый тёмный тон листа

        private static Asset<Texture2D> _glow;

        public override void SetStaticDefaults()
        {
            if (!Main.dedServ)
                _glow = ModContent.Request<Texture2D>(Texture + "_Glow");

            Main.tileSolid[Type] = true;
            Main.tileBlockLight[Type] = true;
            Main.tileLighted[Type] = true;
            Main.tileMerge[Type][ModContent.TileType<Tidestone_tile>()] = true;
            Main.tileMerge[ModContent.TileType<Tidestone_tile>()][Type] = true;
            Main.tileMerge[Type][TileID.Stone] = true;
            Main.tileMerge[TileID.Stone][Type] = true;

            MinPick = RequiredPickPower;
            MineResist = 4f;
            DustType = DustID.Obsidian;
            HitSound = SoundID.Tink;

            AddMapEntry(new Color(52, 46, 74), CreateMapEntryName());
        }

        public override void Unload() => _glow = null;

        public override bool CanExplode(int i, int j) => false;

        public override void AnimateIndividualTile(int type, int i, int j, ref int frameXOffset, ref int frameYOffset)
            => PatternTile.PickFrame(type, i, j, ref frameXOffset, ref frameYOffset);

        private static bool IsSolid(int i, int j) => WorldGen.InWorld(i, j) && WorldGen.SolidTile(i, j);

        // Обычно светом занят SealstoneLight. Здесь запасной слабый свет для старых режимов освещения,
        // где готовой карты света нет; светит тоже только поверхность
        public override void ModifyLight(int i, int j, ref float r, ref float g, ref float b)
        {
            if (Lighting.UsingNewLighting || IsSolid(i - 1, j) && IsSolid(i + 1, j) && IsSolid(i, j - 1) && IsSolid(i, j + 1))
                return;

            r = OldModeLight.X;
            g = OldModeLight.Y;
            b = OldModeLight.Z;
        }

        public override bool PreDraw(int i, int j, SpriteBatch spriteBatch)
        {
            PatternTile.FillEdgeGaps(spriteBatch, i, j, GapColor);
            return true;
        }

        public override void PostDraw(int i, int j, SpriteBatch spriteBatch)
        {
            Color light = Lighting.GetColor(i, j);
            float strength = Math.Min(1f, Math.Max(light.R, Math.Max(light.G, light.B)) / FullGlowLight);
            if (strength > 0f)
                PatternTile.DrawGlow(spriteBatch, i, j, _glow.Value, Color.White * strength);
        }
    }
}
