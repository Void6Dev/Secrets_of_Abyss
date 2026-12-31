using Microsoft.Xna.Framework;

namespace SoADev.Common.Systems.BlackForest
{
    // Кто держит ложный пузырь воздуха: рисует его AirBubbles тем же листом и тем же слоем, что настоящие.
    // Выдаёт его одно: он не всплывает
    public interface IBubbleDecoy
    {
        // growth 0..1 — вырос ли; pop — тиков с тех пор, как лопнул, 0 — цел. false — пузыря нет
        bool TryGetBubble(out Vector2 center, out float growth, out int pop);
    }
}
