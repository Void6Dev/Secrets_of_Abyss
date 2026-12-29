using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.DataStructures;
using Terraria.GameContent;
using Terraria.ModLoader;
using SoADev.Common.Players;

namespace SoADev.Content.Items.Accessories
{
    // Горящий глаз под бонусом Кости в горле — пиксельный, как огонь Когтей: всё по сетке арт-пикселей
    // героя (2x2), цвета ступенями без плавных переходов. Глаз — искра-крестик, за ним след по
    // позициям глаза за последние тики (BoneToPickPlayer.EyeTrailAt): за искрой бело-розовое утолщение,
    // к хвосту темнеет до фиолетового, истончается и рвётся. Светится сам, освещение мира не нужно
    public class BoneToPickEyeLayer : PlayerDrawLayer
    {
        private const int ArtPixel = 2;
        private const float MaxLength = 84f;         // хвост длиннее этого (быстрый рывок) обрезается
        private const float RimFrom = 0.58f;         // кайма — только за искрой глаза: след как комета,
        private const float RimTo = 0.9f;            // точка → утолщение → тонкий хвост
        private const float BrokenBelow = 0.3f;      // холоднее этого хвост рвётся

        // От горячего к холодному: бело-розовый, розовый, маджента, фиолетовый, тёмно-фиолетовый
        internal static readonly Color[] Ramp =
        {
            new(255, 238, 255), new(255, 128, 236), new(226, 62, 226), new(148, 40, 204), new(88, 24, 140),
        };

        // MagicPixel не 1x1 — без явного источника квад тянется на всю текстуру
        private static readonly Rectangle PixelSource = new(0, 0, 1, 1);

        private static readonly Dictionary<Point, float> Core = new();
        private static readonly Dictionary<Point, float> Rim = new();

        public override Position GetDefaultPosition() => new AfterParent(PlayerDrawLayers.Head);

        public override bool GetDefaultVisibility(PlayerDrawSet drawInfo)
        {
            var bone = drawInfo.drawPlayer.GetModPlayer<BoneToPickPlayer>();
            return drawInfo.shadow == 0f && bone.EyeGlow > 0f && bone.EyeTrailCount > 0;
        }

        protected override void Draw(ref PlayerDrawSet drawInfo)
        {
            var bone = drawInfo.drawPlayer.GetModPlayer<BoneToPickPlayer>();
            float glow = bone.EyeGlow;
            Vector2 corner = (drawInfo.Position - Main.screenPosition).Floor();

            Core.Clear();
            Rim.Clear();

            // Голова следа — где глаз сейчас; дальше — где он был тик, два, ... назад
            Vector2 from = bone.Eye;
            Point head = ToCell(from, corner);
            float length = 0f;
            for (int age = 1; age < bone.EyeTrailCount; age++)
            {
                Vector2 to = bone.EyeTrailAt(age);
                float segment = Vector2.Distance(from, to);
                int steps = Math.Max(1, (int)MathF.Ceiling(segment / ArtPixel));
                bool flat = MathF.Abs(to.X - from.X) >= MathF.Abs(to.Y - from.Y);
                for (int k = 0; k <= steps; k++)
                {
                    float u = (float)k / steps;
                    float byAge = 1f - (age - 1 + u) / BoneToPickPlayer.EyeTrailTicks;
                    float byLength = 1f - (length + segment * u) / MaxLength;
                    float heat = Math.Min(byAge, byLength) * (0.45f + 0.55f * glow);
                    if (heat <= 0f)
                        break;
                    Point cell = ToCell(Vector2.Lerp(from, to, u), corner);
                    Put(Core, cell, heat);
                    if (heat > RimFrom && heat < RimTo)
                    {
                        Point side = flat ? new Point(0, 1) : new Point(1, 0);
                        Put(Rim, new Point(cell.X + side.X, cell.Y + side.Y), heat - 0.2f);
                        Put(Rim, new Point(cell.X - side.X, cell.Y - side.Y), heat - 0.2f);
                    }
                }
                length += segment;
                if (length >= MaxLength)
                    break;
                from = to;
            }

            float alpha = Math.Min(1f, glow * 1.5f);
            uint tick = Main.GameUpdateCount;
            foreach (var (cell, heat) in Rim)
            {
                if (!Core.ContainsKey(cell))
                    AddPixel(ref drawInfo, corner, cell, Shade(heat, 1) * alpha);
            }
            foreach (var (cell, heat) in Core)
            {
                // Хвост рвётся шахматкой, и разрывы бегут — как у огня Когтей, а не ровная линия
                if (heat < BrokenBelow && ((cell.X + cell.Y + (int)(tick / 3)) & 1) == 0)
                    continue;
                AddPixel(ref drawInfo, corner, cell, Shade(heat, 0) * alpha);
            }

            // Сам глаз — искра-крестик; изредка лучи вытягиваются вдвое
            Color hot = Ramp[0] * alpha;
            Color arm = Ramp[1] * alpha;
            AddPixel(ref drawInfo, corner, head, hot);
            int reach = (tick % 24) < 4 ? 2 : 1;
            for (int r = 1; r <= reach; r++)
            {
                Color c = r == 1 ? arm : Ramp[2] * alpha;
                AddPixel(ref drawInfo, corner, new Point(head.X + r, head.Y), c);
                AddPixel(ref drawInfo, corner, new Point(head.X - r, head.Y), c);
                AddPixel(ref drawInfo, corner, new Point(head.X, head.Y + r), c);
                AddPixel(ref drawInfo, corner, new Point(head.X, head.Y - r), c);
            }
        }

        private static Color Shade(float heat, int darker)
        {
            int index = heat > 0.8f ? 0 : heat > 0.6f ? 1 : heat > 0.4f ? 2 : heat > 0.2f ? 3 : 4;
            return Ramp[Math.Min(Ramp.Length - 1, index + darker)];
        }

        private static void Put(Dictionary<Point, float> map, Point cell, float heat)
        {
            if (!map.TryGetValue(cell, out float old) || old < heat)
                map[cell] = heat;
        }

        // Мировая точка → клетка сетки арт-пикселей героя (его спрайт начинается в corner)
        private static Point ToCell(Vector2 world, Vector2 corner)
        {
            Vector2 offset = world - Main.screenPosition - corner;
            return new Point((int)MathF.Floor(offset.X / ArtPixel), (int)MathF.Floor(offset.Y / ArtPixel));
        }

        private static void AddPixel(ref PlayerDrawSet drawInfo, Vector2 corner, Point cell, Color color)
        {
            Vector2 pos = corner + new Vector2(cell.X, cell.Y) * ArtPixel;
            drawInfo.DrawDataCache.Add(new DrawData(TextureAssets.MagicPixel.Value, pos, PixelSource, color, 0f,
                Vector2.Zero, new Vector2(ArtPixel), SpriteEffects.None, 0));
        }
    }
}
