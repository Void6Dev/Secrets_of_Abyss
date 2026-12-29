using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.GameInput;

namespace SoADev.Content.Items.Accessories
{
    // Где на экране колесо и куда смотрит мышь — одно место на весь эффект: колесо, волны времени, частицы и ввод.
    // Main.screenWidth, Main.screenHeight и Main.MouseScreen сюда брать нельзя: ваниль пересчитывает их под масштаб
    // интерфейса (UpdateUI) или под зум мира (слои InterfaceScaleType.Game), и центр выходил разным в разных местах —
    // при зуме живое пятно и волна уезжали от колеса. Здесь всё от настоящего размера окна.
    // Координаты — «мир на экране»: точка мира минус Main.screenPosition, до увеличения камерой
    public static class GloveView
    {
        private const float EdgeMargin = 6f;

        public static Vector2 Half => new Vector2(PlayerInput.RealScreenWidth, PlayerInput.RealScreenHeight) * 0.5f;
        public static float Zoom => Main.GameViewMatrix.Zoom.X;

        // Половина видимой области и её левый верхний угол
        public static Vector2 HalfView => Half / Zoom;
        public static Vector2 Corner => Half - HalfView;

        public static Vector2 Mouse => (new Vector2(PlayerInput.MouseX, PlayerInput.MouseY) - Half) / Zoom + Half;

        // Колесо держит размер мира, пока влезает; в маленьком окне с большим зумом ужимается, чтобы были видны все сектора
        public static float Fit
        {
            get
            {
                Vector2 view = HalfView;
                return Math.Clamp((Math.Min(view.X, view.Y) - EdgeMargin) / GloveRoulette.OuterRadius, 0.25f, 1f);
            }
        }

        // Колесо вокруг героя, но целиком на экране. Чётный сдвиг от угла спрайта — сетка арт-пикселей героя
        public static Vector2 WheelCenter(Player player)
        {
            Vector2 corner = (player.position + new Vector2(0f, player.gfxOffY) - Main.screenPosition).Floor();
            Vector2 center = corner + new Vector2(10f, 20f);
            if (player.gravDir < 0f)
                center.Y = Half.Y * 2f - center.Y;
            if (player.whoAmI != Main.myPlayer)
                return center;

            Vector2 room = Vector2.Max(HalfView - new Vector2(GloveRoulette.OuterRadius * Fit + EdgeMargin), Vector2.Zero);
            Vector2 inside = Vector2.Clamp(center, Half - room, Half + room);
            return center + Snap(inside - center);
        }

        public static Vector2 Snap(Vector2 offset) => new(MathF.Round(offset.X / 2f) * 2f, MathF.Round(offset.Y / 2f) * 2f);
    }
}
