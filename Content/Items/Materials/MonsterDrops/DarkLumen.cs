using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Common.Utils;

namespace SoADev.Content.Items.Materials.MonsterDrops
{
    // Тёмный люминофор: светящаяся слизь медузы-тени, материал для света.
    // Спрайт — комок слизи с каплей рядом: светлый серп слева сверху, тень уходит вправо к капле.
    // 10 кадров по 6 тиков: искра поднимается сквозь тёмное ядро, выходит из края справа сверху
    // спорой и улетает, а серп в такт «дышит». Исходник Docs/art_sources/DarkLumen.aseprite
    // (14x15 арт-пикселей, нижняя строка пустая: игра срезает 2 px снизу каждого кадра). Экспорт:
    // aseprite -b Docs/art_sources/DarkLumen.aseprite --scale 2 --sheet Content/Items/Materials/MonsterDrops/DarkLumen.png --sheet-type vertical
    // На земле светлые пиксели светятся сами (маска из спрайта), вокруг комка мягкий ореол
    public class DarkLumen : ModItem
    {
        private const int FrameCount = 10;
        private const int FrameTicks = 6;

        // Яркость свечения по кадрам: тусклее, пока искра на дне, ярче, когда она выходит наружу
        private static readonly float[] Breath = { 0.7f, 0.85f, 0.85f, 0.85f, 1f, 1f, 1.1f, 0.85f, 0.85f, 0.7f };
        private static readonly Color HaloColor = new(150, 90, 255);
        private static readonly Vector3 LightRgb = new(0.25f, 0.1f, 0.45f);
        // Центр комка от центра кадра: справа от него капля, сверху место для спор
        private static readonly Vector2 GlobOffset = new(-2f, 4f);

        private static Texture2D _glowMask, _glowSource;

        public override void SetStaticDefaults()
        {
            ItemAnimations.Register(Type, FrameCount, FrameTicks);
            ItemID.Sets.AnimatesAsSoul[Type] = true; // и на земле листает кадры, у каждого предмета своя фаза
        }

        public override void SetDefaults()
        {
            Item.width = 16;
            Item.height = 16;
            Item.maxStack = 9999;
            Item.value = 150;
            Item.rare = ItemRarityID.Blue;
            Item.material = true;
        }

        public override void PostUpdate()
        {
            Lighting.AddLight(Item.Center, LightRgb * Breath[Main.itemFrameCounter[Item.whoAmI] / FrameTicks % FrameCount]);
        }

        public override void PostDrawInWorld(SpriteBatch spriteBatch, Color lightColor, Color alphaColor, float rotation, float scale, int whoAmI)
        {
            Texture2D tex = TextureAssets.Item[Type].Value;
            Texture2D mask = GlowMask(tex);
            if (mask == null)
                return;
            Rectangle frame = ItemAnimations.WorldFrame(Type, tex, whoAmI);
            float breath = Breath[frame.Y / (tex.Height / FrameCount) % FrameCount];
            // Маска добавляет ровно то, что отняла темнота: днём спрайт как есть, в пещере серп
            // светится своим цветом, а не выбеливается
            float dark = 1f - (lightColor.R + lightColor.G + lightColor.B) / 765f;
            // Как в Main.DrawItem: кадр стоит низом на низ хитбокса, по X по центру
            Vector2 center = Item.position - Main.screenPosition + new Vector2(Item.width / 2f, Item.height - frame.Height / 2f);

            Texture2D soft = SoAVfx.SoftGlow;
            spriteBatch.Draw(soft, center + GlobOffset.RotatedBy(rotation) * scale, null,
                SoAVfx.Additive(HaloColor) * ((0.08f + 0.18f * dark) * breath),
                0f, soft.Size() / 2f, 34f * scale / soft.Width, SpriteEffects.None, 0f);
            spriteBatch.Draw(mask, center, frame, Color.White * (0.9f * dark * breath), rotation, frame.Size() / 2f, scale, SpriteEffects.None, 0f);
        }

        // Светятся только светлые пиксели (серп, капля, искры), тёмное ядро остаётся тёмным.
        // Маска пересобирается, если спрайт сменили
        private static Texture2D GlowMask(Texture2D tex)
        {
            if (tex == null)
                return null;
            if (_glowSource == tex && _glowMask is { IsDisposed: false })
                return _glowMask;
            Color[] px = new Color[tex.Width * tex.Height];
            tex.GetData(px);
            for (int i = 0; i < px.Length; i++)
            {
                Color c = px[i];
                bool lit = c.A > 0 && c.R + c.G + c.B >= 420;
                px[i] = lit ? new Color(c.R, c.G, c.B, 0) : Color.Transparent; // A = 0 — ложится аддитивно
            }
            _glowMask = new Texture2D(Main.graphics.GraphicsDevice, tex.Width, tex.Height);
            _glowMask.SetData(px);
            _glowSource = tex;
            return _glowMask;
        }

        public override void Unload()
        {
            _glowMask = null;
            _glowSource = null;
        }
    }
}
