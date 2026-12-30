using System;
using System.Reflection;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using SoADev.Content.Tiles.Nature;
using Terraria;
using Terraria.GameContent.Drawing;
using Terraria.ID;
using Terraria.ModLoader;

namespace SoADev.Common.Graphics.Atmosphere
{
    // Плоды просоленной пальмы ночью светятся. Своего слоя свечения у кроны в игре нет, поэтому он
    // рисуется сразу после деревьев по тому же списку крон и с тем же качанием на ветру
    public class SaltPalmGlow : GlobalTile
    {
        internal const int TopFrameMin = 88, TopFrameMax = 132, FrameStep = 22;
        private const int MaxTrunk = 24;
        private const float WindSway = 0.08f;          // как в TileDrawing.DrawTrees
        private static readonly Vector3 FruitLight = new(0.10f, 0.34f, 0.34f);

        private static FieldInfo _pointsField, _countsField;
        private static Asset<Texture2D> _coastGlow, _oasisGlow;

        public override void Load()
        {
            if (Main.dedServ)
                return;

            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            _pointsField = typeof(TileDrawing).GetField("_specialPositions", flags);
            _countsField = typeof(TileDrawing).GetField("_specialsCount", flags);
            _coastGlow = ModContent.Request<Texture2D>(SaltPalm.TexturePath + "_Tops_Glow");
            _oasisGlow = ModContent.Request<Texture2D>(SaltPalm.TexturePath + "_OasisTops_Glow");
            if (_pointsField != null && _countsField != null)
                On_TileDrawing.DrawTrees += DrawFruitGlow;
        }

        public override void SetStaticDefaults() => Main.tileLighted[TileID.PalmTree] = true;

        public override void Unload()
        {
            Main.tileLighted[TileID.PalmTree] = false;
            _pointsField = _countsField = null;
            _coastGlow = _oasisGlow = null;
        }

        internal static bool IsCrown(Tile tile)
            => tile.HasTile && tile.TileType == TileID.PalmTree && tile.TileFrameX is >= TopFrameMin and <= TopFrameMax;

        // Вид пальмы решает песок под ней
        private static bool IsSaltPalm(int x, int y)
        {
            for (int k = 0; k < MaxTrunk && y < Main.maxTilesY - 10; k++, y++)
            {
                Tile tile = Main.tile[x, y];
                if (!tile.HasTile || tile.TileType != TileID.PalmTree)
                    return tile.HasTile && tile.TileType == ModContent.TileType<Tidesand_tile>();
            }
            return false;
        }

        // 0 днём, 1 ночью; на рассвете и закате плавно
        private static float Night()
        {
            const float Fade = 3600f;
            float time = (float)Main.time;
            if (Main.dayTime)
                return 0f;
            return MathHelper.Clamp(Math.Min(time, (float)Main.nightLength - time) / Fade, 0f, 1f);
        }

        // Медленное дыхание, у каждой пальмы своя фаза
        private static float Pulse(int x) => 0.82f + 0.18f * MathF.Sin(Main.GlobalTimeWrappedHourly * 1.1f + x * 1.9f);

        public override void ModifyLight(int i, int j, int type, ref float r, ref float g, ref float b)
        {
            if (type != TileID.PalmTree || Main.dayTime || !IsCrown(Main.tile[i, j]) || !IsSaltPalm(i, j))
                return;

            float power = Night() * Pulse(i);
            r = Math.Max(r, FruitLight.X * power);
            g = Math.Max(g, FruitLight.Y * power);
            b = Math.Max(b, FruitLight.Z * power);
        }

        private static void DrawFruitGlow(On_TileDrawing.orig_DrawTrees orig, TileDrawing self)
        {
            orig(self);
            float night = Night();
            if (night <= 0f || _pointsField.GetValue(self) is not Point[][] points || _countsField.GetValue(self) is not int[] counts)
                return;

            int kind = (int)TileDrawing.TileCounterType.Tree;
            for (int n = 0; n < counts[kind]; n++)
            {
                int x = points[kind][n].X, y = points[kind][n].Y;
                Tile tile = Main.tile[x, y];
                if (!IsCrown(tile) || !TileDrawing.IsVisible(tile) || !IsSaltPalm(x, y))
                    continue;

                // Размеры и сдвиги обеих крон — из TileDrawing.DrawTrees
                bool oasis = WorldGen.IsPalmOasisTree(x);
                int width = oasis ? 114 : 80, height = oasis ? 98 : 80, left = oasis ? 48 : 32, down = oasis ? 2 : 0;
                float wind = tile.WallType > WallID.None ? 0f : self.GetWindCycle(x, y, self._treeWindCounter);
                Vector2 position = new(
                    x * 16 - (int)Main.Camera.UnscaledPosition.X - left + tile.TileFrameY + width / 2 + wind * 2f,
                    y * 16 - (int)Main.Camera.UnscaledPosition.Y + 16 + down + Math.Abs(wind) * 2f);
                int frame = (tile.TileFrameX - TopFrameMin) / FrameStep;

                Main.spriteBatch.Draw((oasis ? _oasisGlow : _coastGlow).Value, position,
                    new Rectangle(frame * (width + 2), 0, width, height), Color.White * (night * Pulse(x)),
                    wind * WindSway, new Vector2(width / 2, height), 1f, SpriteEffects.None, 0f);
            }
        }
    }
}
