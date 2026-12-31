using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.GameContent;
using Terraria.GameContent.Drawing;
using Terraria.Graphics;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Common.Graphics.Particles;
using SoADev.Common.Utils;
using SoADev.Content.Tiles.Nature;

namespace SoADev.Content.Tiles.Shrines
{
    // Обратный клапан: две створки поперёк хода, сходятся носом внутрь. Коснувшегося снаружи затягивает течением,
    // изнутри не выйти; держит игрока CheckValvePlayer. Сам тайл проходим, поэтому рыба, снаряды и вода его не замечают.
    //
    // Лист: стиль 0 впускает вправо, стиль 1 — влево; вниз кадры раскрытия. Состояния у створок нет: они открыты,
    // пока в них кто-то есть, и каждый клиент видит это сам
    public class CheckValve_tile : ForestPropTile, IMirroredTile
    {
        public const int Width = 2, Height = 4;
        private const int StyleWidth = Width * 18, FrameHeight = Height * 18;
        private const int OpenFrames = 5;
        private const float OpenFrom = 36f, CloseOver = 26f;    // px: за сколько до створок начинают раскрываться и за сколько смыкаются
        private const int BubbleOneIn = 16;

        private static readonly Color OwnLight = new(240, 240, 248);
        private static readonly Color BubbleColor = new(170, 205, 220);

        protected override (int Width, int Height) Tiles => (Width, Height);
        protected override Vector3 LightColor => new(0.16f, 0.18f, 0.22f);
        protected override Color MapColor => new(138, 134, 173);

        // Сюда приходят и те, кто CanKillTile не спрашивает: снаряды, другие моды
        public override void KillTile(int i, int j, ref bool fail, ref bool effectOnly, ref bool noItem) => fail = true;

        public short MirrorFrameX(short frameX)
        {
            int style = frameX / StyleWidth, column = frameX % StyleWidth / 18;
            return (short)((1 - style) * StyleWidth + (Width - 1 - column) * 18);
        }

        // Весь клапан, в который входит клетка, и сторона, куда он впускает
        public static bool TryGetAt(int i, int j, out Rectangle area, out int inward)
        {
            area = default;
            inward = 1;
            if (!WorldGen.InWorld(i, j) || !Main.tile[i, j].HasTile || Main.tile[i, j].TileType != ModContent.TileType<CheckValve_tile>())
                return false;
            Tile tile = Main.tile[i, j];
            area = new Rectangle((i - tile.TileFrameX % StyleWidth / 18) * 16, (j - tile.TileFrameY / 18) * 16, Width * 16, Height * 16);
            inward = tile.TileFrameX < StyleWidth ? 1 : -1;
            return true;
        }

        // На сколько px игрок ушёл внутрь за клапан; меньше нуля — ещё в нём или снаружи
        public static float Past(Rectangle area, int inward, Vector2 position, int width)
            => inward > 0 ? position.X - area.Right : area.Left - position.X - width;

        // Своим светом: в темноте леса створки надо увидеть раньше, чем течение
        public override bool PreDraw(int i, int j, SpriteBatch spriteBatch)
        {
            Main.instance.TilesRenderer.AddSpecialPoint(i, j, TileDrawing.TileCounterType.CustomNonSolid);
            return false;
        }

        public override void SpecialDraw(int i, int j, SpriteBatch spriteBatch)
        {
            if (!TryGetAt(i, j, out Rectangle area, out int inward))
                return;
            Tile tile = Main.tile[i, j];
            int frame = (int)MathF.Round(Openness(area, inward) * (OpenFrames - 1));
            Vector2 at = new Vector2(i, j) * 16f - Main.screenPosition.Floor();
            Lighting.GetCornerColors(i, j, out VertexColors light);
            light.TopLeftColor = Lit(light.TopLeftColor);
            light.TopRightColor = Lit(light.TopRightColor);
            light.BottomLeftColor = Lit(light.BottomLeftColor);
            light.BottomRightColor = Lit(light.BottomRightColor);

            TileBatch batch = Main.tileBatch;
            batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp, DepthStencilState.None, Main.Rasterizer, null, SoAVfx.WorldTransform);
            batch.Draw(TextureAssets.Tile[Type].Value, new Vector4(at.X, at.Y, 16f, 16f), new Rectangle(tile.TileFrameX, tile.TileFrameY + frame * FrameHeight, 16, 16), light);
            batch.End();
        }

        private static Color Lit(Color light)
            => new(Math.Max(light.R, OwnLight.R), Math.Max(light.G, OwnLight.G), Math.Max(light.B, OwnLight.B));

        private static float Openness(Rectangle area, int inward)
        {
            float open = 0f;
            foreach (Player player in Main.ActivePlayers)
            {
                if (player.dead || player.position.Y >= area.Bottom || player.position.Y + player.height <= area.Top)
                    continue;
                float past = Past(area, inward, player.position, player.width);
                float before = -past - area.Width - player.width;      // столько не дошёл
                if (before > 0f)
                    open = Math.Max(open, 1f - before / OpenFrom);
                else if (past < 0f)
                    return 1f;
                else if (player.velocity.X * inward > 1f)
                    open = Math.Max(open, 1f - past / CloseOver);
            }
            return open;
        }

        // Течение видно раньше, чем оно подхватит
        public override void NearbyEffects(int i, int j, bool closer)
        {
            if (Main.dedServ || !IsOrigin(Main.tile[i, j]) || Main.tile[i, j].LiquidAmount == 0 || !Main.rand.NextBool(BubbleOneIn)
                || !TryGetAt(i, j, out Rectangle area, out int inward))
                return;
            var at = new Vector2(area.Center.X - inward * Main.rand.NextFloat(24f, 72f), Main.rand.NextFloat(area.Top + 8f, area.Bottom - 8f));
            SoAParticles.SpawnBubble(at, new Vector2(inward * Main.rand.NextFloat(1.2f, 2.2f), 0f), Main.rand.NextFloat(2f, 4f), BubbleColor, 50);
        }
    }
}
