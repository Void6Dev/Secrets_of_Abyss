using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using SoADev.Common.Utils;
using SoADev.Content.Items.Placeables;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace SoADev.Content.Tiles.Nature
{
    // Сланец Разлома: почти отвесные сколы, из щелей смотрят красные глаза. Глаза горят и в полной темноте,
    // но только у поверхности: иначе они были бы видны сквозь толщу породы. Вокруг себя ничего не освещают
    public class RiftSlate_tile : ZoneStoneTile
    {
        private const uint EyePhases = 0x10600602;   // в каких из 32 фаз узора есть глаза
        private const int SurfaceReach = 2;          // дальше стольких клеток от воды глаз виден только на свету
        private const float FullGlowLight = 28f;     // при таком свете клетки (из 255) глаз горит в полную силу

        private static Asset<Texture2D> _glow;

        protected override Color MapColor => new(74, 50, 62);
        protected override Color GapColor => new(9, 7, 12);
        protected override int StoneDust => DustID.Obsidian;
        protected override float Resist => 2.2f;
        protected override int PickPower => 220;
        protected override int StoneItem => ModContent.ItemType<RiftSlate>();

        public override void SetStaticDefaults()
        {
            base.SetStaticDefaults();
            if (!Main.dedServ)
                _glow = ModContent.Request<Texture2D>(Texture + "_Glow");
        }

        public override void Unload() => _glow = null;

        public override void PostDraw(int i, int j, SpriteBatch spriteBatch)
        {
            if ((EyePhases >> PatternTile.Phase(i, j, PatternX, PatternY) & 1) == 0)
                return;

            Color light = Lighting.GetColor(i, j);
            float strength = Math.Min(1f, Math.Max(light.R, Math.Max(light.G, light.B)) / FullGlowLight);
            if (strength < 1f && NearSurface(i, j))
                strength = 1f;
            if (strength > 0f)
                PatternTile.DrawGlow(spriteBatch, i, j, _glow.Value, Color.White * strength, PatternX, PatternY);
        }

        private static bool NearSurface(int i, int j)
        {
            for (int x = i - SurfaceReach; x <= i + SurfaceReach; x++)
                for (int y = j - SurfaceReach; y <= j + SurfaceReach; y++)
                    if (WorldGen.InWorld(x, y) && !WorldGen.SolidTile(x, y))
                        return true;
            return false;
        }
    }
}
