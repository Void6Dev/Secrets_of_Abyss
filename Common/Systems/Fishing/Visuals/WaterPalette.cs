using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.GameContent.Liquid;
using Terraria.ID;

namespace SoADev.Common.Systems.Fishing
{
    // Цвета жидкости под поплавком — прямо из текстуры, которой игра рисует эту воду: брызги и
    // волны схватки одного цвета с озером в любом биоме, в лаве и в мёде
    public readonly record struct WaterPalette(Color Foam, Color Light, Color Mid, Color Deep, bool Molten)
    {
        // Полоса поверхности в текстуре жидкости: сверху вниз блик, кромка, толща
        private const int SurfaceRow = 1280;
        private const int SurfaceColumn = 20;
        private const int RowHeight = 16;
        private const int LavaStyle = 1;
        private const int HoneyStyle = 11;

        private static readonly WaterPalette Fallback =
            new(new Color(222, 236, 255), new Color(147, 177, 253), new Color(51, 107, 249), new Color(9, 61, 191), false);

        private static readonly Dictionary<Texture2D, WaterPalette> Known = new();

        public static void Forget() => Known.Clear();

        public static WaterPalette At(Vector2 world)
        {
            Point tile = world.ToTileCoordinates();
            int liquid = WorldGen.InWorld(tile.X, tile.Y, 2) ? Main.tile[tile.X, tile.Y].LiquidType : LiquidID.Water;
            int style = liquid switch
            {
                LiquidID.Lava => LavaStyle,
                LiquidID.Honey => HoneyStyle,
                _ => Main.waterStyle,
            };

            Asset<Texture2D>[] textures = LiquidRenderer.Instance?._liquidTextures;
            if (textures == null || style < 0 || style >= textures.Length || textures[style]?.IsLoaded != true)
                return Fallback;

            Texture2D texture = textures[style].Value;
            if (!Known.TryGetValue(texture, out WaterPalette palette))
                Known[texture] = palette = Read(texture, liquid == LiquidID.Lava);
            return palette;
        }

        private static WaterPalette Read(Texture2D texture, bool molten)
        {
            if (texture.Height < SurfaceRow + RowHeight || texture.Width <= SurfaceColumn)
                return Fallback with { Molten = molten };

            var column = new Color[RowHeight];
            texture.GetData(0, new Rectangle(SurfaceColumn, SurfaceRow, 1, RowHeight), column, 0, RowHeight);
            Color light = Solid(column[0]);
            Color foam = Color.Lerp(light, molten ? new Color(255, 244, 170) : Color.White, 0.6f);
            return new WaterPalette(foam, light, Solid(column[2]), Solid(column[8]), molten);
        }

        private static Color Solid(Color color) => new(color.R, color.G, color.B);
    }
}
