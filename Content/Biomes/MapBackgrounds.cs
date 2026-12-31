using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ModLoader;
using SoADev.Common.Graphics.Atmosphere;
using SoADev.Common.Systems;

namespace SoADev.Content.Biomes
{
    // Фоны полноэкранной карты: картинки 115x65 в папке Map, игра растягивает их на весь экран.
    // Папка не зовётся Backgrounds намеренно: всё из таких папок tML заводит обычными задниками.
    // Карту рисуют только местному игроку, поэтому всё считается по нему
    internal static class MapBackgrounds
    {
        public const string Folder = "SoADev/Content/Biomes/Map/";

        private const int PortStartTiles = 6;      // от зеркала воды: у поверхности ещё виден берег

        // Темнее этого берег ночью не становится: под чёрным небом рисунка было бы не разобрать
        private static readonly Color ShoreNight = new(104, 110, 140);

        private static readonly string[] SeaZones = { "SunkenPort", "BlackForest", "SunkenCity", "Rift", "Abyss" };

        // Картинка Ничьего берега: над водой берег, ниже — своя у каждой зоны моря
        public static string Sea
        {
            get
            {
                Point tile = PlayerTile;
                return Folder + (Ashore(tile) ? "Shore" : SeaZones[NobodysShoreWorldData.ZoneAt(tile.X, tile.Y) - 1]);
            }
        }

        // Берег темнеет вместе с небом до ShoreNight, в порту небо видно всё хуже, с Чёрного леса оно уже ни при чём
        public static Color SeaLight
        {
            get
            {
                Point tile = PlayerTile;
                float depth = Ashore(tile) ? 0f : NobodysShoreWorldData.DepthLevelAt(tile.X, tile.Y);
                return Color.Lerp(Brightest(Main.ColorOfTheSkies, ShoreNight), Color.White, Math.Clamp(depth, 0f, 1f));
            }
        }

        private static Color Brightest(Color a, Color b) => new(Math.Max(a.R, b.R), Math.Max(a.G, b.G), Math.Max(a.B, b.B));

        private static Point PlayerTile => Main.LocalPlayer.Center.ToTileCoordinates();

        // На суше, у самой поверхности или в пещере под пляжем. Туда же берег, построенный руками: зон у него нет
        private static bool Ashore(Point tile) => NobodysShoreWorldData.ZoneAt(tile.X, tile.Y) switch
        {
            0 => true,
            1 => tile.Y < NobodysShoreWorldData.WaterTopY + PortStartTiles || !NobodysShoreWorldData.InsideFootprint(tile.X, tile.Y),
            _ => false,
        };
    }

    // Деревня на озере: там же, где виден задник болота
    public class DrownedVillageMap : ModSceneEffect
    {
        public override string MapBackground => MapBackgrounds.Folder + "DrownedVillage";
        public override SceneEffectPriority Priority => SceneEffectPriority.BiomeMedium;
        public override bool IsSceneEffectActive(Player player) => player.whoAmI == Main.myPlayer && SwampAtmosphere.Presence > 0.5f;

        // Озеро уходит ниже границы поверхности, а там игра ночью вдруг сделала бы фон светлым
        public override void MapBackgroundColor(ref Color color) => color = Main.ColorOfTheSkies;
    }

    // Камера с мерцанием: от плёнки за Вратами до озера. Она прямо под берегом, поэтому важнее его фона,
    // и светит сама: ночью картинка не темнеет
    public class ShimmerVaultMap : ModSceneEffect
    {
        public override string MapBackground => MapBackgrounds.Folder + "ShimmerVault";
        public override bool MapBackgroundFullbright => true;
        public override SceneEffectPriority Priority => SceneEffectPriority.Environment;
        public override bool IsSceneEffectActive(Player player) => ShimmerVaultSystem.Contains(player.Center);
    }

    // Лавовое озеро Шлакоеда: там же, где его задник
    public class SlagLakeMap : ModSceneEffect
    {
        public override string MapBackground => MapBackgrounds.Folder + "SlagLake";
        public override SceneEffectPriority Priority => SceneEffectPriority.Environment;
        public override bool IsSceneEffectActive(Player player) => player.whoAmI == Main.myPlayer && LavaLairBackdrop.PlayerNear;
    }
}
