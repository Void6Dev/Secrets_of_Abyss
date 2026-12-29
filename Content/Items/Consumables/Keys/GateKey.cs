using System;
using System.IO;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics;

namespace SoADev.Content.Items.Consumables.Keys
{
    // Ключ Врат — ключ первой печати (Docs/Story.md, «Печати и ключи»): кусок пелагиума,
    // вплавленный в корону Короля-краба. Первая из пяти частей целого пелагиевого ключа — его
    // бородка: три клыка вправо, светящийся зубчатый скол влево.
    // Падает с короля в любом режиме, каждому игроку свой экземпляр (DropPerPlayerRule); потерял —
    // король при следующем убийстве уронит новый. Не продаётся и не тратится.
    // В сцене смерти король его выплёвывает (King_crab.KeySpit.cs), и ключ ложится ровно туда,
    // где появится этот предмет. Лежащий ключ светит холодным светом — сцена рисует то же
    // свечение (DrawRadiance) в той же фазе (GlowSeed), поэтому подмену не видно.
    // Арт — Docs/art_sources/PelagiumKey.aseprite, метка gate (20x26, экспорт x2). Спрайт выше
    // хитбокса и стоит низом на его низе, поэтому всё свечение считается от SpriteCenter.
    public class GateKey : ModItem
    {
        public static readonly Color GlowColor = new(150, 205, 255);    // холодный свет пелагиума
        public static readonly Vector3 LightRgb = new(0.32f, 0.5f, 0.75f);

        private const int RayCount = 6;
        private const int GlintPeriod = 170;  // тиков между бликами на зубцах
        private const int GlintTicks = 22;
        private static readonly Vector2 GlintSpot = new(9f, -23f); // остриё верхнего клыка от центра спрайта
        public const int SpriteHalfHeight = 26; // спрайт 40x52
        private const int MoteInterval = 16;

        // Фаза мерцания и раскладка лучей. По умолчанию — номер предмета в мире; ключ, выпавший из
        // сцены смерти, получает фазу нарисованного ключа (номер короля), иначе в миг подмены лучи
        // перескакивают. Шлётся вместе с предметом
        public int GlowSeed = -1;

        // Центр нарисованного ключа: низ спрайта на низе хитбокса
        public static Vector2 SpriteCenter(Item item) => item.Bottom - new Vector2(0f, SpriteHalfHeight);

        // Откуда всплывает искра — от центра спрайта; сцена смерти короля берёт отсюда же
        public static Vector2 MoteOffset() => new(Main.rand.NextFloat(-14f, 14f), Main.rand.NextFloat(-14f, 18f));

        private int Seed(int whoAmI) => GlowSeed >= 0 ? GlowSeed : whoAmI;

        public override void NetSend(BinaryWriter writer) => writer.Write((short)GlowSeed);

        public override void NetReceive(BinaryReader reader) => GlowSeed = reader.ReadInt16();

        public override void SetStaticDefaults()
        {
            Item.ResearchUnlockCount = 1;
        }

        public override void SetDefaults()
        {
            Item.width = 32;
            Item.height = 32;
            Item.maxStack = 1;
            Item.rare = ItemRarityID.Blue;
            Item.value = 0; // не продаётся
        }

        // Светит сам: в тёмной пещере не теряется
        public override Color? GetAlpha(Color lightColor) => Lit(lightColor);

        public static Color Lit(Color light)
        {
            Color c = Color.Lerp(light, Color.White, 0.55f);
            c.A = 255;
            return c;
        }

        public override void PostUpdate()
        {
            Lighting.AddLight(SpriteCenter(Item), LightRgb * Pulse(Seed(Item.whoAmI)));
            if (!Main.dedServ && Main.rand.NextBool(MoteInterval))
            {
                Dust d = Dust.NewDustPerfect(SpriteCenter(Item) + MoteOffset(),
                    DustID.BlueTorch, new Vector2(Main.rand.NextFloat(-0.2f, 0.2f), Main.rand.NextFloat(-0.9f, -0.4f)));
                d.noGravity = true;
                d.scale = Main.rand.NextFloat(0.7f, 1.1f);
            }
        }

        public override bool PreDrawInWorld(SpriteBatch spriteBatch, Color lightColor, Color alphaColor,
            ref float rotation, ref float scale, int whoAmI)
        {
            DrawRadiance(SpriteCenter(Item), 1f, Seed(whoAmI));
            return true;
        }

        public override void PostDrawInWorld(SpriteBatch spriteBatch, Color lightColor, Color alphaColor, float rotation, float scale, int whoAmI)
            => DrawGlint(SpriteCenter(Item), 1f, Seed(whoAmI));

        private static float Pulse(int seed)
            => 0.85f + 0.15f * (float)Math.Sin(Main.GlobalTimeWrappedHourly * 2.1f + seed * 1.3f);

        // Свечение ключа: мягкое пятно и веер лучей вверх (в грунт свет не уходит), рисовать ДО
        // спрайта. Цвета с A = 0: в обычном батче складываются с фоном.
        // strength 0..1 — сцена смерти разгорает его от тусклого; seed — фаза, чтобы ключи
        // разных игроков не мигали в такт
        public static void DrawRadiance(Vector2 center, float strength, int seed)
        {
            if (strength <= 0.01f)
                return;
            float time = Main.GlobalTimeWrappedHourly;
            float pulse = Pulse(seed);
            Color baseColor = GlowColor * strength * pulse;

            SoAVfx.DrawTintedGlow(Main.spriteBatch, center, new Vector2(150f), SoAVfx.Additive(baseColor * 0.6f));
            SoAVfx.DrawTintedGlow(Main.spriteBatch, center, new Vector2(60f), SoAVfx.Additive(baseColor * 0.9f));

            var rand = new Terraria.Utilities.UnifiedRandom(seed * 131 + 7);
            for (int i = 0; i < RayCount; i++)
            {
                float fan = (i + rand.NextFloat(0.2f, 0.8f)) / RayCount;
                float angle = MathHelper.Lerp(-MathHelper.Pi + 0.45f, -0.45f, fan) + 0.08f * (float)Math.Sin(time * 0.7f + i * 1.9f);
                float flicker = 0.65f + 0.35f * (float)Math.Sin(time * 1.6f + i * 2.4f);
                float length = rand.NextFloat(70f, 130f);
                float width = rand.NextFloat(10f, 20f);
                Vector2 dir = angle.ToRotationVector2();
                SoAVfx.DrawTintedQuad(Main.spriteBatch, center + dir * (length * 0.5f + 4f), new Vector2(length, width), angle,
                    SoAVfx.Additive(baseColor * (0.38f * flicker)));
            }
        }

        // Блик на острие верхнего клыка — поверх спрайта, раз в несколько секунд
        public static void DrawGlint(Vector2 center, float strength, int seed)
        {
            float time = Main.GlobalTimeWrappedHourly;
            int phase = (int)(time * 60f + seed * 37) % GlintPeriod;
            if (phase < GlintTicks)
            {
                float g = (float)Math.Sin(MathHelper.Pi * phase / GlintTicks) * strength;
                Color glint = SoAVfx.Additive(Color.White * (0.8f * g));
                Vector2 at = center + GlintSpot;
                SoAVfx.DrawTintedQuad(Main.spriteBatch, at, new Vector2(22f * g, 3f), 0f, glint);
                SoAVfx.DrawTintedQuad(Main.spriteBatch, at, new Vector2(22f * g, 3f), MathHelper.PiOver2, glint);
            }
        }
    }
}
