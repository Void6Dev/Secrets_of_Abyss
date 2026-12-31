using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ModLoader;
using SoADev.Common.Graphics.Atmosphere;

namespace SoADev.Content.NPCs.Bosses
{
    // Сумерки последней сцены: бой начинается в полночь, а кончается часто уже на рассвете. Пока он лежит на земле, вокруг
    // синяя темнота в любое время суток, и светят только он и его звезда. Держит сцена (Hold) каждый тик.
    public class WandererDusk : ModSystem
    {
        private const float FadeIn = 1f / 80f, FadeOut = 1f / 220f;
        private static readonly Color Sky = new(24, 21, 50), Ground = new(50, 47, 88);

        private static float _dusk;
        private static bool _held;

        internal static void Hold() => _held = true;

        public override void Load()
        {
            if (!Main.dedServ)
                On_Main.DrawSunAndMoon += DimSun;
        }

        public override void ClearWorld()
        {
            _dusk = 0f;
            _held = false;
        }

        public override void PostUpdateEverything()
        {
            _dusk = MathHelper.Clamp(_dusk + (_held ? FadeIn : -FadeOut), 0f, 1f);
            _held = false;
        }

        internal static float Share => Main.gameMenu ? 0f : _dusk * _dusk * (3f - 2f * _dusk);

        public override void ModifySunLightColor(ref Color tileColor, ref Color backgroundColor)
        {
            if (Share <= 0f)
                return;
            tileColor = Color.Lerp(tileColor, Ground, Share);
            backgroundColor = Color.Lerp(backgroundColor, Sky, Share);
        }

        // Цвет солнца игра красит сама, целиком его прячут только тучи: на время рисунка их сгущаем. Луна остаётся
        private static void DimSun(On_Main.orig_DrawSunAndMoon orig, Main self, Main.SceneArea area, Color moonColor, Color sunColor, float mushroom)
        {
            if (!Main.gameMenu)
                area.bgTopY += SkyGaze.SkyDrop;         // сцена смотрит вверх: луна опускается вместе со звёздами
            float clouds = Main.cloudAlpha;
            if (Main.dayTime)
                Main.cloudAlpha = MathHelper.Max(clouds, Share);
            try
            {
                orig(self, area, moonColor, sunColor, mushroom);
            }
            finally
            {
                Main.cloudAlpha = clouds;
            }
        }
    }
}
