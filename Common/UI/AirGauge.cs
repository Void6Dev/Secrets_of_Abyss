using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.ModLoader;

namespace SoADev.Common.UI
{
    // Запас воздуха: один пузырь над головой, воздух в нём убывает сверху вниз. Стоит вместо ванильного ряда:
    // там пузырь на каждые 20 единиц, и костюм ныряльщика растягивал его до двух рядов по десять.
    // На исходе воздуха стекло мигает красным, чем меньше осталось — тем чаще
    public class AirGauge : ModSystem
    {
        private const float HeadGap = 18f;              // над головой, выше нимба Венка русалки
        private const float LowShare = 1f / 3f;
        private const float FadeInPerTick = 1f / 8f;
        private const float FadeOutPerTick = 1f / 20f;
        private const float RefillPerTick = 1f / 15f;   // глоток воздуха наполняет пузырь на глазах, а не рывком
        private const float SlowBlink = 1f / 44f;       // миганий за тик
        private const float FastBlink = 1f / 14f;
        private const float RedShare = 0.6f;            // доля мигания, когда стекло красное

        // Кадры листа сверху вниз
        private const int Frames = 5;
        private const int Empty = 0, Air = 1, Surface = 2, Glass = 3, RedGlass = 4;

        // Нутро пузыря в кадре, в арт-пикселях
        private const int Cell = 2;
        private const int InnerTop = 2;
        private const int InnerRows = 10;

        // Ванильное место, пока открыто окно настроек или бестиарий
        private const int BelowOptions = 236;
        private const int AboveScreenBottom = 64;

        private static Asset<Texture2D> _sheet;
        private static float _shown;
        private static float _level = 1f;
        private static float _blink;

        public override void Load()
        {
            if (Main.dedServ)
                return;
            _sheet = ModContent.Request<Texture2D>("SoADev/Assets/Textures/UI/AirBubble");
            On_Main.DrawInterface_Resources_Breath += DrawInstead;
        }

        public override void Unload() => _sheet = null;

        public override void ClearWorld() => _shown = 0f;

        public override void PostUpdateEverything()
        {
            if (Main.dedServ)
                return;

            Player player = Main.LocalPlayer;
            if (player.dead || player.ghost)
            {
                _shown = 0f;
                return;
            }

            float level = MathHelper.Clamp(player.breath / (float)player.breathMax, 0f, 1f);
            _level = _shown <= 0f ? level : Math.Min(level, _level + RefillPerTick);
            _shown = _level < 1f ? Math.Min(1f, _shown + FadeInPerTick) : Math.Max(0f, _shown - FadeOutPerTick);
            _blink = _level < LowShare ? (_blink + MathHelper.Lerp(FastBlink, SlowBlink, _level / LowShare)) % 1f : 0f;
        }

        private static void DrawInstead(On_Main.orig_DrawInterface_Resources_Breath orig)
        {
            Player player = Main.LocalPlayer;
            // Тот же метод рисует и огонь защиты от лавы: в самой лаве он важнее воздуха, а вне её виден при полном запасе
            bool inLava = player.lavaWet && player.lavaTime < player.lavaMax;
            if (inLava || player.breath >= player.breathMax)
                orig();
            if (!inLava && _shown > 0f)
                Draw(Main.spriteBatch, Place(player));
        }

        // Середина нижнего края пузыря в координатах интерфейса
        private static Vector2 Place(Player player)
        {
            if (Main.InGameUI.IsVisible)
                return new Vector2(Main.screenWidth / 2, Main.screenHeight - AboveScreenBottom);
            if (Main.ingameOptionsWindow)
                return new Vector2(Main.screenWidth / 2, Main.screenHeight / 2 + BelowOptions);

            // При перевёрнутой гравитации голова у нижнего края героя, а экран отражён
            Vector2 head = player.gravDir > 0f ? player.Top : player.Bottom;
            head.Y += player.gfxOffY - HeadGap * player.gravDir;
            return Vector2.Transform(head - Main.screenPosition, Main.GameViewMatrix.TransformationMatrix) / Main.UIScale;
        }

        private static void Draw(SpriteBatch sb, Vector2 at)
        {
            Texture2D sheet = _sheet.Value;
            int height = sheet.Height / Frames;
            Vector2 corner = (at - new Vector2(sheet.Width / 2f, height)).Floor();

            int filled = (int)MathF.Ceiling(_level * InnerRows);
            int surface = (InnerTop + InnerRows - filled) * Cell;

            Part(Empty, 0, height);
            if (filled > 0)
                Part(Air, filled == InnerRows ? 0 : surface, height);
            if (filled > 0 && filled < InnerRows)
                Part(Surface, surface, surface + Cell);
            Part(_level < LowShare && _blink < RedShare ? RedGlass : Glass, 0, height);

            void Part(int frame, int top, int bottom)
                => sb.Draw(sheet, corner + new Vector2(0f, top), new Rectangle(0, frame * height + top, sheet.Width, bottom - top), Color.White * _shown);
        }
    }
}
