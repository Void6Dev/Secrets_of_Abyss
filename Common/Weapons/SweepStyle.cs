using Microsoft.Xna.Framework;

namespace SoADev.Common.Weapons
{
    // Вид серпа замаха (ClubProjectile.SwingSweep, шейдер ClubSweep.fx): палитра от пенной кромки
    // к тёмной изнанке и зубья по внешнему краю
    public readonly struct SweepStyle
    {
        public Color Foam { get; init; }
        public Color Light { get; init; }
        public Color Body { get; init; }
        public Color Dark { get; init; }
        public Color Deep { get; init; }
        public float Width { get; init; }        // толщина на полном заряде, px; без заряда — 0.4 от неё
        public float Reach { get; init; }        // на сколько серп выходит за дальнюю точку оружия
        public float ToothHeight { get; init; }  // на полном заряде, px; 0 — без зубьев
        public float ToothPitch { get; init; }
        public Color Tooth { get; init; }
        public Color ToothShade { get; init; }
    }
}
