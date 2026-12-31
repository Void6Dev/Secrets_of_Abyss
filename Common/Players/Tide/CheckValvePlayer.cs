using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Content.Tiles.Shrines;

namespace SoADev.Common.Players
{
    // Держит игрока в обратном клапане (CheckValve_tile). Правится уже пройденный за тик путь, а не скорость до него:
    // рывок, крюк и струя сапог пишут скорость каждый по-своему. Считает только владелец, остальные получают его место.
    // Телепорт клапан не замечает
    public class CheckValvePlayer : ModPlayer
    {
        private const float Pull = 0.7f, PullSpeed = 4.5f;     // сильнее ласт: коснулся — уже внутри
        private const float TeleportPx = 8 * 16f;

        private Vector2 _last;
        private bool _inside;

        public override void PostUpdate()
        {
            if (Player.whoAmI != Main.myPlayer)
                return;
            Vector2 last = _last;
            _last = Player.position;
            if (Player.dead || Vector2.DistanceSquared(last, Player.position) > TeleportPx * TeleportPx || !TryFind(last, out Rectangle area, out int inward))
            {
                _inside = false;
                return;
            }

            if (CheckValve_tile.Past(area, inward, last, Player.width) >= 0f)
            {
                if (CheckValve_tile.Past(area, inward, Player.position, Player.width) < 0f)
                {
                    Player.position.X = inward > 0 ? area.Right : area.Left - Player.width;
                    Player.velocity.X = 0f;
                    _last = Player.position;
                }
                if (_inside) // створки сомкнулись за спиной
                    SoundEngine.PlaySound(SoundID.Item85 with { Pitch = -0.9f, Volume = 0.45f }, area.Center.ToVector2());
                _inside = false;
                return;
            }

            if (!_inside)
                SoundEngine.PlaySound(SoundID.Item85 with { Pitch = -0.6f, Volume = 0.7f }, area.Center.ToVector2());
            _inside = true;
            float speed = Math.Max(Player.velocity.X * inward, 0f);
            Player.velocity.X = inward * Math.Max(speed, Math.Min(speed + Pull, PullSpeed));
        }

        // Клапан на пути этого тика, вместе с тем, которого игрок касается краем
        private bool TryFind(Vector2 last, out Rectangle area, out int inward)
        {
            int left = (int)(Math.Min(last.X, Player.position.X) - 1f) / 16, right = (int)(Math.Max(last.X, Player.position.X) + Player.width) / 16;
            int top = (int)Player.position.Y / 16, bottom = (int)(Player.position.Y + Player.height - 1f) / 16;
            for (int x = left; x <= right; x++)
                for (int y = top; y <= bottom; y++)
                    if (CheckValve_tile.TryGetAt(x, y, out area, out inward))
                        return true;
            area = default;
            inward = 1;
            return false;
        }
    }
}
