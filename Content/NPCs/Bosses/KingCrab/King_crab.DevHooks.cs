using Microsoft.Xna.Framework.Graphics;
using Terraria;

namespace SoADev.Content.NPCs.Bosses.KingCrab
{
    // Точки входа dev-инструментов: лаборатория рига, позы, отладка боя. Реализации — в Dev/Crab/
    // и только в dev-сборке (см. SoADev.csproj). В обычной сборке реализаций нет, и компилятор
    // выбрасывает вместе с объявлениями все их вызовы: в игре от них не остаётся ничего.
    // Поэтому каждый хук — void с ref-параметром: значение по умолчанию и есть релизное поведение.
    public partial class King_crab
    {
        // OnSpawn: true — появление взяла на себя лаборатория (сразу на грунте, без кат-сцены)
        partial void DevSpawn(ref bool handled);

        // AI: true — король стоит в позе и не воюет
        partial void DevHoldPose(Player target, ref bool held);

        // Темп атак вместо темпа по здоровью
        partial void DevTempo(ref float tempo);

        // UpdateAnimation: true — стоп-кадр, остальное обновление анимации в этом тике пропускается
        partial void DevAnimFreeze(ref bool frozen);

        // Какой базовый клип играть, перезапустить ли его и с какой скоростью
        partial void DevAnimOverride(ref string clip, ref bool restart, ref float rate);

        // Последний слой PreDraw, мировые координаты
        partial void DevDrawOverlay(SpriteBatch spriteBatch);
    }
}
