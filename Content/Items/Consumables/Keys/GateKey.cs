using System;
using System.IO;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using SoA.Common.Graphics;

namespace SoA.Content.Items.Consumables.Keys
{
    // Ключ Врат — ключ первой печати (Docs/Story.md, «Печати и ключи»): кусок пелагиума,
    // вплавленный в корону Короля-краба. Гладкие грани бруска влево-вверх, зубчатый скол
    // вправо-вниз — зубцы скола и есть бородка.
    // Падает с короля в любом режиме, каждому игроку свой экземпляр (DropPerPlayerRule); потерял —
    // король при следующем убийстве уронит новый. Не продаётся и не тратится.
    // В сцене смерти король его выплёвывает (King_crab.KeySpit.cs), и ключ ложится ровно туда,
    // где появится этот предмет. Лежащий ключ светит холодным светом — сцена рисует то же
    // свечение (DrawRadiance) в той же фазе (GlowSeed), поэтому подмену не видно.
    // Арт — черновик, исходник Docs/art_sources/GateKey.aseprite (16x16, экспорт x2).
    public class GateKey : ModItem
    {
        public static readonly Color GlowColor = new(150, 205, 255);    // холодный свет пелагиума
        public static readonly Vector3 LightRgb = new(0.32f, 0.5f, 0.75f);

        private const int RayCount = 6;
        private const int GlintPeriod = 170;  // тиков между бликами на зубцах
        private const int GlintTicks = 22;
        private static readonly Vector2 GlintSpot = new(9f, 3f); // зубец скола от центра спрайта
        private const int MoteInterval = 16;

        // Фаза мерцания и раскладка лучей. По умолчанию — номер предмета в мире; ключ, выпавший из
        // сцены смерти, получает фазу нарисованного ключа (номер короля), иначе в миг подмены лучи
        // перескакивают. Шлётся вместе с предметом
        public int GlowSeed = -1;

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
            Lighting.AddLight(Item.Center, LightRgb * Pulse(Seed(Item.whoAmI)));
            if (!Main.dedServ && Main.rand.NextBool(MoteInterval))
            {
                Dust d = Dust.NewDustPerfect(Item.Center + new Vector2(Main.rand.NextFloat(-10f, 10f), Main.rand.NextFloat(-6f, 8f)),
                    DustID.BlueTorch, new Vector2(Main.rand.NextFloat(-0.2f, 0.2f), Main.rand.NextFloat(-0.9f, -0.4f)));
                d.noGravity = true;
                d.scale = Main.rand.NextFloat(0.7f, 1.1f);
            }
        }

        public override bool PreDrawInWorld(SpriteBatch spriteBatch, Color lightColor, Color alphaColor,
            ref float rotation, ref float scale, int whoAmI)
        {
            // Предмет рисуется низом спрайта на низ хитбокса — центр спрайта = центр хитбокса 32x32
            DrawRadiance(Item.Center, 1f, Seed(whoAmI));
            return true;
        }

        public override void PostDrawInWorld(SpriteBatch spriteBatch, Color lightColor, Color alphaColor, float rotation, float scale, int whoAmI)
            => DrawGlint(Item.Center, 1f, Seed(whoAmI));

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

        // Блик на зубце скола — поверх спрайта, раз в несколько секунд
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
