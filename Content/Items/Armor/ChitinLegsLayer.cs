using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.DataStructures;
using Terraria.ModLoader;
using SoADev.Common.Players;

namespace SoADev.Content.Items.Armor
{
    // Крабьи ноги хитинового комплекта (ChitinLegsPlayer): по три с каждой стороны, за спиной персонажа.
    // Краска нагрудника действует и на них
    public class ChitinLegsLayer : PlayerDrawLayer
    {
        private const float UpperLength = 28f;     // между суставами на спрайте
        private const float LowerLength = 32f;     // до кончика когтя

        private static readonly Vector2 UpperJoint = new(4f, 5f);
        private static readonly Vector2 LowerJoint = new(4f, 5f);

        private static readonly Color Shade = new(178, 160, 190);     // средняя пара темнее, иначе ноги слипаются

        private static Asset<Texture2D> _upper;
        private static Asset<Texture2D> _lower;

        public override void Load()
        {
            _upper = ModContent.Request<Texture2D>("SoADev/Content/Items/Armor/ChitinLegUpper");
            _lower = ModContent.Request<Texture2D>("SoADev/Content/Items/Armor/ChitinLegLower");
        }

        public override void Unload() => _upper = _lower = null;

        public override Position GetDefaultPosition() => PlayerDrawLayers.BeforeFirstVanillaLayer;

        public override bool GetDefaultVisibility(PlayerDrawSet drawInfo) => drawInfo.shadow == 0f && !drawInfo.headOnlyRender
            && !Main.gameMenu && !drawInfo.drawPlayer.dead && drawInfo.drawPlayer.GetModPlayer<ChitinLegsPlayer>().Out > 0f;

        protected override void Draw(ref PlayerDrawSet drawInfo)
        {
            Player player = drawInfo.drawPlayer;
            var legs = player.GetModPlayer<ChitinLegsPlayer>();
            Vector2 center = (drawInfo.Position + player.Size / 2f - Main.screenPosition).Floor();
            if (legs.Shaking)
                center.X += Main.GameUpdateCount / 2 % 2 == 0 ? -1f : 1f;

            for (int i = 0; i < ChitinLegsPlayer.LegCount; i++)
                DrawLeg(ref drawInfo, center + legs.Hip(i), center + legs.Foot(i), ChitinLegsPlayer.Side(i), player.gravDir, legs.Out,
                    i / 2 == 1 ? Shade : Color.White);
        }

        private static void DrawLeg(ref PlayerDrawSet drawInfo, Vector2 hip, Vector2 foot, float side, float gravity, float size,
            Color tint)
        {
            float upper = UpperLength * size, lower = LowerLength * size;
            Vector2 span = foot - hip;
            float reach = MathHelper.Clamp(span.Length(), lower - upper + 1f, upper + lower - 0.5f);
            Vector2 along = span.SafeNormalize(new Vector2(side, 0f));

            // Колено — вершина треугольника бедро–голень, выбираем ту, что выше и дальше от тела
            float to = (upper * upper - lower * lower + reach * reach) / (2f * reach);
            float off = MathF.Sqrt(MathF.Max(0f, upper * upper - to * to));
            var across = new Vector2(-along.Y, along.X);
            if (Vector2.Dot(across, new Vector2(side, -gravity)) < 0f)
                across = -across;
            Vector2 knee = hip + along * to + across * off;

            Color color = drawInfo.colorArmorBody.MultiplyRGB(tint);
            AddBone(ref drawInfo, _lower.Value, LowerJoint, knee, hip + along * reach, gravity, size, color);
            AddBone(ref drawInfo, _upper.Value, UpperJoint, hip, knee, gravity, size, color);
        }

        private static void AddBone(ref PlayerDrawSet drawInfo, Texture2D texture, Vector2 joint, Vector2 from, Vector2 to,
            float gravity, float size, Color color)
        {
            // Блик сверху на обеих сторонах: слева спрайт переворачиваем
            bool flip = (to.X < from.X) != (gravity < 0f);
            if (flip)
                joint.Y = texture.Height - joint.Y;
            drawInfo.DrawDataCache.Add(new DrawData(texture, from, null, color, (to - from).ToRotation(), joint, size,
                flip ? SpriteEffects.FlipVertically : SpriteEffects.None)
            {
                shader = drawInfo.cBody
            });
        }
    }
}
