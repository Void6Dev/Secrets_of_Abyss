using Microsoft.Xna.Framework;
using Terraria.Audio;

namespace SoADev.Common.UI
{
    // Чем заставка одного босса отличается от другой: имя, шрифт, цвет, эмблема, звук.
    // Всё остальное (рамка, движение, тайминг) общее и живёт в BossIntro.
    // Новый босс — новый экземпляр рядом с кодом босса и два вызова: Prepare и Slam
    public sealed class BossIntroStyle
    {
        // Ключи локализации. Подзаголовка может не быть
        public string NameKey { get; init; }
        public string EpithetKey { get; init; }

        // Атлас букв имени: Docs/tools/boss_intro_font.py делает его из любого ttf
        public string Font { get; init; }
        // Маленький знак перед подзаголовком, в тех же номерах красок, что и буквы
        public string Emblem { get; init; }

        // Цвет босса: клин, штрихи, мазок под именем. Тёмный — его тень и толщина букв
        public Color Accent { get; init; }
        public Color AccentDark { get; init; }
        public Color Ink { get; init; } = new(9, 9, 20);
        public Color Line { get; init; } = new(255, 208, 112);

        // Краски букв сверху вниз: блик, свет, тело, тень
        public Color Shine { get; init; } = new(255, 250, 224);
        public Color Light { get; init; } = new(255, 224, 138);
        public Color Mid { get; init; } = new(244, 172, 66);
        public Color Dark { get; init; } = new(196, 106, 40);

        public SoundStyle? HitSound { get; init; }   // рамку выбило
        public SoundStyle? ShineSound { get; init; } // блик по имени
    }
}
