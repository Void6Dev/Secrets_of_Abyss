using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics.Particles;
using SoADev.Content.Items.Materials;
using SoADev.Content.Tiles.Nature;

namespace SoADev.Common.Systems.BlackForest
{
    // Сбор синеглазки: навёл курсор на спелую гроздь (Tidekelp_tile.IsRipe) и сорвал правой кнопкой. Лоза гнётся вслед пловцу,
    // поэтому гроздь ищем там, где её рисует KelpForestRenderer, а не в клетке тайла
    public class VineBerries : ModPlayer
    {
        public const int PickMin = 2, PickMax = 3;
        private const float HoverRange = 26f, ArmRange = 96f;
        private static readonly Color JuiceColor = new(110, 210, 255);

        private static readonly List<(Point Cell, Vector2 At)> _shown = new();

        internal static void Forget() => _shown.Clear();

        internal static void Show(Point cell, Vector2 at) => _shown.Add((cell, at));

        public override void PostUpdate()
        {
            if (Main.dedServ || Player.whoAmI != Main.myPlayer || Player.dead || Player.mouseInterface || Player.CCed || _shown.Count == 0)
                return;
            foreach ((Point cell, Vector2 at) in _shown)
            {
                if (Vector2.Distance(at, Main.MouseWorld) > HoverRange || Vector2.Distance(at, Player.Center) > ArmRange || !Tidekelp_tile.IsRipe(cell.X, cell.Y))
                    continue;
                Player.noThrow = 2;
                Player.cursorItemIconEnabled = true;
                Player.cursorItemIconID = ModContent.ItemType<BlueEyedBerry>();
                if (Main.mouseRight && Main.mouseRightRelease)
                    Pick(cell, at);
                return;
            }
        }

        private void Pick(Point cell, Vector2 at)
        {
            Main.mouseRightRelease = false;
            Tidekelp_tile.SetRipe(cell.X, cell.Y, false);
            Player.QuickSpawnItem(Player.GetSource_TileInteraction(cell.X, cell.Y), ModContent.ItemType<BlueEyedBerry>(), Main.rand.Next(PickMin, PickMax + 1));
            SoundEngine.PlaySound(SoundID.Grass with { Pitch = 0.3f }, at);
            for (int i = 0; i < 8; i++)
                SoAParticles.SpawnDebris(at + Main.rand.NextVector2Circular(10f, 12f), Main.rand.NextVector2Circular(1.5f, 1.5f), JuiceColor, 2f, 40);
        }
    }
}
