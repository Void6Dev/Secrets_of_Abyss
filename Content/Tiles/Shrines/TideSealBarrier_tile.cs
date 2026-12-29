using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using Microsoft.Xna.Framework.Graphics;
using SoADev.Common.Systems;

namespace SoADev.Content.Tiles.Shrines
{
    // Мембрана печати: ею затыкается проход между зонами, пока ступень не пройдена.
    // Не ломается ничем — ни киркой, ни взрывчаткой, ни жидкостью: единственный способ
    // её убрать — выполнить условие ступени и активировать печать (ПКМ по мембране
    // или замку), тогда TideSealSystem снимет её сам.
    //
    // Свет пропускает намеренно: глухая пробка в шахте читалась бы как тупик,
    // а игрок должен видеть, что ход есть, просто заперт.
    //
    // У печати I мембрана невидима: поверх неё TideGateView рисует Врата Прилива.
    public class TideSealBarrier_tile : ModTile
    {
        // Временная подмена: своего спрайта нет. Стекло выбрано за читаемость —
        // сквозь пробку видно продолжение шахты
        public override string Texture => "Terraria/Images/Tiles_" + TileID.Glass;

        public override void SetStaticDefaults()
        {
            Main.tileSolid[Type] = true;
            Main.tileBlockLight[Type] = false;
            Main.tileNoSunLight[Type] = false;
            Main.tileWaterDeath[Type] = false;
            Main.tileLavaDeath[Type] = false;
            Main.tileNoFail[Type] = false;

            TileID.Sets.DisableSmartCursor[Type] = true;
            TileID.Sets.DrawsWalls[Type] = true;   // сквозь мембрану видна стена

            DustType = DustID.Glass;
            HitSound = SoundID.Item27;

            AddMapEntry(new Color(96, 178, 210), CreateMapEntryName());
        }

        public override bool CanKillTile(int i, int j, ref bool blockDamaged)
        {
            blockDamaged = false;
            return false;
        }

        public override bool CanExplode(int i, int j) => false;

        public override bool Slope(int i, int j) => false;

        public override bool RightClick(int i, int j) => TideSeal_tile.Interact(i, j);

        public override void MouseOver(int i, int j) => TideSeal_tile.ShowKeyCursor(i, j);

        public override bool PreDraw(int i, int j, SpriteBatch spriteBatch)
            => TideSealSystem.StepAt(i, j) != TideGate.Step;

        public override bool CanReplace(int i, int j, int tileTypeBeingPlaced) => false;
    }
}
