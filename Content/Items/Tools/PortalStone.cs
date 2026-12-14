using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ModLoader;
using SoA.Common.Graphics;
using SoA.Common.Graphics.Particles;
using SoA.Common.Utils;
using SoA.Content.Items.Materials.MonsterDrops;

namespace SoA.Content.Items.Tools
{
    // Портальный камень: бесконечное Зелье червоточины. Пока он у игрока — в инвентаре, свинье-копилке,
    // сейфе, Кузнице защитника или Бездонном мешке, — карта даёт телепорт к игрокам команды
    // и не тратит зелье. Хранилища игрока известны всем клиентам, так что и вид телепорта у всех.
    // Ванильные Player.HasUnityPotion/TakeUnityPotion — единственное место, где карта проверяет
    // и списывает зелье.
    // Вид: в дыре камня крутятся два рукава червоточины (8 кадров, листает ваниль везде). На земле
    // рукава светятся своим цветом в темноте, вокруг — фиолетовый ореол.
    // Телепорт с камнем (ваниль шлёт его всем клиентам стилем RecallPotion, а инвентарь игрока
    // известен всем) — на месте ухода и прихода схлопывается и раскрывается фиолетовое кольцо.
    // Спрайт — Docs/art_sources/PortalStone.aseprite, 8 кадров
    // (экспорт: aseprite -b PortalStone.aseprite --scale 2 --sheet PortalStone.png --sheet-type vertical)
    public class PortalStone : ModItem
    {
        private const int WormholePotions = 10;
        private const int DarkLumens = 5;
        private const int FrameCount = 8;
        private const int FrameTicks = 5;
        private const float RingSize = 70f;

        private static readonly Vector3 LightRgb = new(0.3f, 0.12f, 0.5f);
        private static readonly Color HaloColor = new(150, 90, 255);
        private static readonly Color PortalCore = new(214, 176, 255);
        private static readonly Color PortalRim = new(140, 76, 232);

        public override void Load()
        {
            On_Player.HasUnityPotion += HasUnityPotion;
            On_Player.TakeUnityPotion += TakeUnityPotion;
            On_Player.Teleport += TeleportWithFx;
        }

        public override void SetStaticDefaults()
        {
            ItemAnimations.Register(Type, FrameCount, FrameTicks);
            ItemID.Sets.AnimatesAsSoul[Type] = true; // и на земле листает кадры
        }

        public override void SetDefaults()
        {
            Item.width = 24;
            Item.height = 24;
            Item.maxStack = 1;
            Item.value = Item.sellPrice(gold: 2);
            Item.rare = ItemRarityID.Orange;
        }

        public override void AddRecipes()
        {
            CreateRecipe()
                .AddIngredient(ItemID.WormholePotion, WormholePotions)
                .AddIngredient(ModContent.ItemType<DarkLumen>(), DarkLumens)
                .AddTile(TileID.Anvils)
                .Register();
        }

        // ---------- бесконечная червоточина ----------

        private static bool HasUnityPotion(On_Player.orig_HasUnityPotion orig, Player self)
            => HasStone(self) || orig(self);

        private static void TakeUnityPotion(On_Player.orig_TakeUnityPotion orig, Player self)
        {
            if (!HasStone(self))
                orig(self);
        }

        private static bool HasStone(Player player)
            => player.HasItemInAnyInventory(ModContent.ItemType<PortalStone>());

        private static void TeleportWithFx(On_Player.orig_Teleport orig, Player self, Vector2 newPos, int style, int extraInfo)
        {
            Vector2 from = self.Center;
            orig(self, newPos, style, extraInfo);
            if (Main.dedServ || style != TeleportationStyleID.RecallPotion || !HasStone(self))
                return;
            PortalFx(from, closing: true);
            PortalFx(self.Center, closing: false);
        }

        // closing — портал на месте ухода втягивает искры; на месте прихода — выбрасывает
        private static void PortalFx(Vector2 at, bool closing)
        {
            SoAImpactFx.Arc(at, RingSize, PortalCore, PortalRim, 18, reverse: closing);
            SoAParticles.SpawnGlow(at, Vector2.Zero, HaloColor, 20f, closing ? 4f : 60f, 24);
            for (int i = 0; i < 14; i++)
            {
                Vector2 dir = Main.rand.NextVector2Unit();
                float distance = Main.rand.NextFloat(20f, 34f);
                Vector2 start = closing ? at + dir * distance : at;
                Vector2 velocity = closing ? -dir * distance / 14f : dir * Main.rand.NextFloat(2f, 4f);
                Dust spark = Dust.NewDustPerfect(start, DustID.Shadowflame, velocity, 0, default, Main.rand.NextFloat(1f, 1.4f));
                spark.noGravity = true;
            }
            Lighting.AddLight(at, LightRgb * 2f);
        }

        // ---------- вид на земле ----------

        public override void PostUpdate()
        {
            Lighting.AddLight(Item.Center, LightRgb);
        }

        public override void PostDrawInWorld(SpriteBatch spriteBatch, Color lightColor, Color alphaColor, float rotation, float scale, int whoAmI)
        {
            Texture2D tex = TextureAssets.Item[Type].Value;
            Texture2D mask = RuntimeGlowMask.Get(tex, "portal", IsPortalGlow);
            if (mask == null)
                return;
            Rectangle frame = ItemAnimations.WorldFrame(Type, tex, whoAmI);
            // Маска добавляет ровно то, что отняла темнота: днём спрайт как есть, в пещере рукава
            // светятся своим цветом, а не выбеливаются
            float dark = 1f - (lightColor.R + lightColor.G + lightColor.B) / 765f;
            // Как в Main.DrawItem: кадр стоит низом на низ хитбокса, по X по центру
            Vector2 center = Item.position - Main.screenPosition + new Vector2(Item.width / 2f, Item.height - frame.Height / 2f);
            float pulse = 0.85f + 0.15f * (float)System.Math.Sin(Main.GlobalTimeWrappedHourly * 3f);

            Texture2D soft = SoAVfx.SoftGlow;
            spriteBatch.Draw(soft, center, null, SoAVfx.Additive(HaloColor) * ((0.08f + 0.2f * dark) * pulse),
                0f, soft.Size() / 2f, 40f * scale / soft.Width, SpriteEffects.None, 0f);
            spriteBatch.Draw(mask, center, frame, Color.White * (0.9f * dark), rotation, frame.Size() / 2f, scale, SpriteEffects.None, 0f);
        }

        // Светятся рукава и ядро червоточины — яркие фиолетовые пиксели, камень — нет
        private static bool IsPortalGlow(Color c) => c.B >= 220 && c.R >= 120 && c.R > c.G;
    }
}
