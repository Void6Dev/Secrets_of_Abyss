using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace SoADev.Common.Graphics.Atmosphere
{
    // Взгляд в небо в сценах: горы и лес задника уходят вниз, звёзды и луна опускаются в кадр, словно голову задрали.
    // Задник рисуется так, будто камера поднялась высоко над землёй: каждый слой едет со своим параллаксом, поэтому
    // годится любой — ванильный и чужой; болото у деревни (SwampBackdrop) спрашивает Lift само. Берегу это не нужно: скалы
    // там низкие, а море без горизонта пропало бы. Сцена зовёт Look каждый тик, само возвращается обратно.
    public class SkyGaze : ModSystem
    {
        private const float High = 0.3f;                // откуда смотрит задник: доля высоты от края мира до поверхности
        private const float Ease = 0.05f;
        private const float Drop = 0.1f;                // на столько кадра опускается небо: из-под чёрной полосы сцены

        // Камера уходит вверх на столько кадра. Если там холм или дерево — выше, пока место среди звёзд не откроется
        private const float Rise = 0.3f, RiseStep = 0.1f, RiseMax = 1.3f;
        private const int ClearLeft = 9, ClearRight = 9, ClearUp = 6, ClearDown = 12;       // тайлов вокруг места

        private static float _gaze, _request;

        public override void Load()
        {
            if (!Main.dedServ)
                On_Main.DrawBG += DrawFromAbove;
        }

        public override void ClearWorld() => _gaze = _request = 0f;

        internal static void Look(float share) => _request = MathF.Max(_request, share);

        public override void PostUpdateEverything()
        {
            _gaze = MathHelper.Lerp(_gaze, _request, Ease);
            if (_request <= 0f && _gaze < 0.002f)
                _gaze = 0f;
            _request = 0f;
        }

        // На столько точек поднята камера задника
        internal static float Lift => Main.gameMenu ? 0f
            : _gaze * MathF.Max(0f, Main.screenPosition.Y + Main.screenHeight / 2f - (float)Main.worldSurface * 16f * High);

        internal static int SkyDrop => (int)(Main.screenHeight * Drop * _gaze);

        private static void DrawFromAbove(On_Main.orig_DrawBG orig, Main self)
        {
            Vector2 camera = Main.screenPosition;
            Main.screenPosition.Y -= Lift;
            try
            {
                orig(self);
            }
            finally
            {
                Main.screenPosition = camera;
            }
        }

        // На сколько кадров поднять камеру от героя, чтобы place (точка экрана, как её видно из мира) не закрывал рельеф
        internal static float ClearRise(Vector2 placeInWorld)
        {
            Vector2 home = Main.LocalPlayer.Center - new Vector2(Main.screenWidth, Main.screenHeight) / 2f;
            Vector2 place = placeInWorld - Main.screenPosition + home;
            for (float rise = Rise; rise <= RiseMax; rise += RiseStep)
            {
                if (Open(place - new Vector2(0f, rise * Main.screenHeight)))
                    return rise;
            }
            return Rise;
        }

        private static bool Open(Vector2 at)
        {
            int x = (int)(at.X / 16f), y = (int)(at.Y / 16f);
            for (int i = Math.Max(x - ClearLeft, 0); i <= Math.Min(x + ClearRight, Main.maxTilesX - 1); i++)
            {
                for (int j = Math.Max(y - ClearUp, 0); j <= Math.Min(y + ClearDown, Main.maxTilesY - 1); j++)
                {
                    Tile tile = Main.tile[i, j];
                    if (tile.HasTile || tile.WallType != WallID.None)
                        return false;
                }
            }
            return true;
        }
    }
}
