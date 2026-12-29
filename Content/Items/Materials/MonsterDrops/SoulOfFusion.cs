using System;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Common.Utils;

namespace SoADev.Content.Items.Materials.MonsterDrops
{
    // «Душа слияния» — одна штука со Стены плоти (в эксперте — в её мешке, см. SoulOfFusionDrop).
    // Нужна для объединения особо сильных аксессуаров.
    //
    // Две души вокруг одной звезды. Покой — 4 кадра SoulOfFusion.png: языки пламени дышат.
    // Раз в несколько секунд — слияние (SoulOfFusion_Merge.png, 17 поз сеткой 6x3):
    // душа расплетается на фиолетовую и розовую кометы, они закручиваются к звезде и сшибаются
    // вспышкой. Кадров мало нарочно: с 50 кадрами движение было слишком гладким для пиксель-арта,
    // поэтому ореол и свет тоже шагают по кадрам, а не скользят между ними.
    // Только что выпавшая душа начинает сразу с комет — рождается на глазах.
    // Исходники: Docs/art_sources/SoulOfFusion.aseprite и SoulOfFusion_Merge.aseprite. Экспорт:
    // aseprite -b SoulOfFusion.aseprite --scale 2 --sheet SoulOfFusion.png --sheet-type vertical
    // aseprite -b SoulOfFusion_Merge.aseprite --scale 2 --sheet SoulOfFusion_Merge.png --sheet-type rows --sheet-columns 6
    public class SoulOfFusion : ModItem
    {
        private const int IdleFrames = 4;
        private const int IdleFrameTicks = 8;
        private const int IdleLoops = 9;        // сколько раз покой прокрутится между слияниями
        private const int RestTicks = IdleFrames * IdleFrameTicks * IdleLoops;

        // Сколько тиков держится каждая поза слияния: расплетение, разгон комет, вспышка
        private static readonly int[] MergeHold = { 6, 5, 5, 7, 6, 6, 5, 5, 4, 4, 3, 4, 4, 4, 5, 5, 6 };
        private static readonly int MergeTicks = MergeHold.Sum();
        private const int MergeColumns = 6;
        private const int MergeRows = 3;
        private const int CometsFrame = 3;      // отсюда кометы уже летят по орбите
        private const int BurstFrame = 11;      // удар
        private static readonly int CometsTick = MergeHold.Take(CometsFrame).Sum();

        // От центра кадра покоя до звезды: она ниже середины рисунка. В слиянии звезда в центре ячейки
        private static readonly Vector2 StarOffset = new(0f, 7f);
        private const float OrbitRadius = 19f;

        private static readonly Color Violet = new(138, 70, 252);
        private static readonly Color Pink = new(252, 79, 201);

        private static Asset<Texture2D> _merge;

        public override void SetStaticDefaults()
        {
            ItemAnimations.Register(Type, IdleFrames, IdleFrameTicks);
            ItemID.Sets.AnimatesAsSoul[Type] = true;
            ItemID.Sets.ItemNoGravity[Type] = true;
        }

        public override void SetDefaults()
        {
            Item.width = 22;
            Item.height = 22;
            Item.maxStack = 9999;
            Item.value = Item.sellPrice(gold: 2);
            Item.rare = ItemRarityID.LightRed;
        }

        public override void Unload() => _merge = null;

        // Душа светит сама, темнота её не гасит. Непрозрачно: у рисунка тёмный контур
        public override Color? GetAlpha(Color lightColor) => Color.White;

        public override void PostUpdate()
        {
            Moment now = WorldMoment(Item);
            Vector2 star = Item.Center + StarOffset;
            Lighting.AddLight(star - now.Arm, Violet.ToVector3() * (0.35f * now.Glow));
            Lighting.AddLight(star + now.Arm, Pink.ToVector3() * (0.35f * now.Glow));
        }

        public override bool PreDrawInWorld(SpriteBatch spriteBatch, Color lightColor, Color alphaColor, ref float rotation, ref float scale, int whoAmI)
        {
            // Как в Main.DrawItem: кадр стоит низом на низ хитбокса, по X по центру
            Rectangle frame = IdleFrame(0);
            Vector2 center = Item.position - Main.screenPosition + new Vector2(Item.width / 2f, Item.height - frame.Height / 2f);
            float dark = 1f - (lightColor.R + lightColor.G + lightColor.B) / 765f;
            DrawSoul(spriteBatch, center.Floor(), WorldMoment(Item), alphaColor, rotation, scale, 0.12f + 0.2f * dark);
            return false;
        }

        public override bool PreDrawInInventory(SpriteBatch spriteBatch, Vector2 position, Rectangle frame, Color drawColor, Color itemColor, Vector2 origin, float scale)
        {
            DrawSoul(spriteBatch, position, new Moment((int)Main.timeForVisualEffects), drawColor, 0f, scale, 0.1f);
            return false;
        }

        private static Moment WorldMoment(Item item) => new(item.timeSinceItemSpawned + CometsTick);

        // Что показывать в этот тик: цикл «слияние → покой»
        private readonly struct Moment
        {
            public readonly int Merge = -1;     // кадр слияния, −1 — покой
            public readonly int Idle;           // кадр покоя
            public readonly Vector2 Arm;        // от звезды к розовой душе; фиолетовая напротив
            public readonly float Glow = 1f;    // яркость ореола и света

            public Moment(int ticks)
            {
                int t = ticks % (MergeTicks + RestTicks);
                if (t >= MergeTicks)
                {
                    Idle = (t - MergeTicks) / IdleFrameTicks % IdleFrames;
                    Arm = new Vector2(6f, 0f);
                    return;
                }

                Merge = 0;
                while (t >= MergeHold[Merge])
                    t -= MergeHold[Merge++];

                if (Merge < CometsFrame)
                {
                    float open = (Merge + 1f) / (CometsFrame + 1f);
                    Arm = new Vector2(MathHelper.Lerp(6f, OrbitRadius, open), 0f);
                    Glow = 1f - 0.25f * open;
                }
                else if (Merge < BurstFrame)
                {
                    // Та же орбита, по которой нарисованы кометы: чем ближе к звезде, тем быстрее
                    float spin = (Merge - CometsFrame) / (float)(BurstFrame - CometsFrame);
                    float angle = -MathHelper.TwoPi * (0.62f * spin + 0.88f * MathF.Pow(spin, 2.6f));
                    Arm = angle.ToRotationVector2() * (OrbitRadius * (1f - MathF.Pow(MathHelper.SmoothStep(0f, 1f, spin), 1.25f)));
                    Glow = 0.75f + 0.75f * spin * spin;
                }
                else
                {
                    float fade = (Merge - BurstFrame) / (float)(MergeHold.Length - BurstFrame);
                    Arm = new Vector2(6f * fade, 0f);
                    Glow = 1f + 1.8f * (1f - fade) * (1f - fade);
                }
            }
        }

        private void DrawSoul(SpriteBatch spriteBatch, Vector2 center, Moment now, Color color, float rotation, float scale, float halo)
        {
            Vector2 star = center + StarOffset.RotatedBy(rotation) * scale;
            Vector2 arm = now.Arm.RotatedBy(rotation) * scale;
            float fade = color.A / 255f;

            // Два ореола идут вместе с душами и сливаются в один на ударе
            Texture2D soft = SoAVfx.SoftGlow;
            float size = 60f * scale / soft.Width * MathHelper.Lerp(0.8f, 1f, now.Glow / 2f);
            spriteBatch.Draw(soft, star - arm, null, SoAVfx.Additive(Violet) * (halo * now.Glow * fade), 0f, soft.Size() / 2f, size, SpriteEffects.None, 0f);
            spriteBatch.Draw(soft, star + arm, null, SoAVfx.Additive(Pink) * (halo * now.Glow * fade), 0f, soft.Size() / 2f, size, SpriteEffects.None, 0f);

            if (now.Merge < 0)
            {
                Rectangle idle = IdleFrame(now.Idle);
                spriteBatch.Draw(TextureAssets.Item[Type].Value, center, idle, color, rotation, idle.Size() / 2f, scale, SpriteEffects.None, 0f);
                return;
            }

            _merge ??= ModContent.Request<Texture2D>(Texture + "_Merge", AssetRequestMode.ImmediateLoad);
            Rectangle cell = _merge.Value.Frame(MergeColumns, MergeRows, now.Merge % MergeColumns, now.Merge / MergeColumns);
            // Звезда — арт-пиксель 2x2 сразу за серединой ячейки, поэтому центр сдвинут на 1 px
            spriteBatch.Draw(_merge.Value, star, cell, color, rotation, cell.Size() / 2f + Vector2.One, scale, SpriteEffects.None, 0f);
        }

        // Нижние 2 px каждого кадра пустые: их срезает и ванильная анимация (DrawAnimationVertical)
        private Rectangle IdleFrame(int index)
        {
            Texture2D sheet = TextureAssets.Item[Type].Value;
            int height = sheet.Height / IdleFrames;
            return new Rectangle(0, height * index, sheet.Width, height - 2);
        }
    }
}
