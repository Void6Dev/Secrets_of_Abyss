using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Systems.Verses;
using SoADev.Content.Tiles.Nature;

namespace SoADev.Common.Players
{
    // Воздух Чёрного леса: в столбе пузырей над пузырницей и у проснувшейся раковины дыхание быстро
    // восстанавливается, не всплывая. Дышит только свой игрок: запас воздуха ведёт его клиент
    public class BubbleShellPlayer : ModPlayer
    {
        private const int ColumnHeight = 11;           // тайлов от ракушки вверх
        private const int ColumnReach = 2;             // и в стороны
        private const float AwakeShellRangePx = 9f * 16f;
        private const int BreathPerTick = 2;           // полный запас — за полторы-две секунды
        private const int SoundEvery = 26;

        private int _soundTimer;

        public override void PostUpdate()
        {
            _soundTimer = Math.Max(0, _soundTimer - 1);
            if (Player.whoAmI != Main.myPlayer || Player.dead || !Player.wet || Player.breath >= Player.breathMax || !InBubbles())
                return;

            Player.breathCD = 0;
            Player.breath = Math.Min(Player.breathMax, Player.breath + BreathPerTick);
            if (_soundTimer > 0)
                return;
            _soundTimer = SoundEvery;
            SoundEngine.PlaySound(SoundID.Item85 with { Pitch = 0.2f, Volume = 0.35f }, Player.Center);
        }

        private bool InBubbles()
        {
            for (int i = 0; i < VerseSystem.Shells.Count; i++)
            {
                if (VerseSystem.IsAwake(i) && Player.WithinRange(VerseSystem.Shells[i].Center, AwakeShellRangePx))
                    return true;
            }

            int bubbles = ModContent.TileType<BubbleShell_tile>();
            Point head = Player.Top.ToTileCoordinates();
            for (int x = head.X - ColumnReach; x <= head.X + ColumnReach; x++)
            {
                for (int y = head.Y; y <= head.Y + ColumnHeight; y++)
                {
                    if (!WorldGen.InWorld(x, y, 1))
                        break;
                    Tile tile = Main.tile[x, y];
                    if (tile.HasTile && tile.TileType == bubbles)
                        return true;
                    if (WorldGen.SolidTile(x, y))
                        break;
                }
            }
            return false;
        }
    }
}
