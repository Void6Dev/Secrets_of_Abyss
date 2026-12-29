using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using SoADev.Content.Items.Tools;

namespace SoADev.Content.NPCs.Town
{
    // Дуэт: рядом играют на Тростниковой флейте — она останавливается, поворачивается к игроку и
    // подыгрывает на своей. Что и когда играть, решает FlutePlayer; сюда приходит каждая её нота
    // (FluteNote), на сервере и у всех клиентов, поэтому пакетов не нужно
    public partial class LighthouseKeeper
    {
        private const int FluteHoldTicks = 100;   // дольше самой долгой ноты колыбельной
        private const int FluteFrame = 21;        // глаза закрыты, рука у лица
        private static readonly Vector2 FluteAt = new(8f, 34f);        // середина флейты на листе
        private static readonly Vector2 FluteNoteAt = new(6f, 18f);

        private int _fluteTicks;
        private int _fluteWith;

        // В кровавую луну поёт, у лампы занята
        public bool CanPlayFlute => _errand == Errand.None && !ClockRunning && NPC.velocity.Y == 0f;

        public Vector2 FluteNoteStart => SheetToWorld(FluteNoteAt);

        private bool PlaysFlute => _fluteTicks > 0 && CanPlayFlute;

        public void PlayFlute(int player)
        {
            _fluteTicks = FluteHoldTicks;
            _fluteWith = player;
        }

        // true — стоит и играет, ванильный ИИ в этот тик не нужен
        private bool RunFlute()
        {
            if (_fluteTicks > 0)
                _fluteTicks--;
            if (!PlaysFlute)
                return false;

            Player player = Main.player[_fluteWith];
            if (player.active && Math.Abs(player.Center.X - NPC.Center.X) > 4f)
                NPC.direction = NPC.spriteDirection = player.Center.X > NPC.Center.X ? 1 : -1;
            NPC.velocity.X = 0f;
            NPC.ai[0] = NPC.ai[1] = 0f;
            return true;
        }

        private void DrawFlute(SpriteBatch spriteBatch, Vector2 screenPos, Color drawColor)
        {
            Texture2D tex = ReedFluteLayer.HeldTexture;
            spriteBatch.Draw(tex, SheetToWorld(FluteAt) - screenPos, null, NPC.GetAlpha(drawColor), 0f, tex.Size() / 2f, 1f,
                NPC.spriteDirection == 1 ? SpriteEffects.None : SpriteEffects.FlipHorizontally, 0f);
        }
    }
}
