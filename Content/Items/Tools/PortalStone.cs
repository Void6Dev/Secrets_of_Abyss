using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.Localization;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Common.Graphics.Particles;
using SoADev.Common.Players;
using SoADev.Common.Utils;
using SoADev.Content.Items.Materials.MonsterDrops;

namespace SoADev.Content.Items.Tools
{
    // Портальный камень: бесконечное Зелье червоточины. Пока он у игрока — в инвентаре, свинье-копилке,
    // сейфе, Кузнице защитника или Бездонном мешке, — карта даёт телепорт к игрокам команды
    // и не тратит зелье. Хранилища игрока известны всем клиентам, так что и вид телепорта у всех.
    // Ванильные Player.HasUnityPotion/TakeUnityPotion — единственное место, где карта проверяет
    // и списывает зелье.
    // Для одиночки — свой портал: правая кнопка открывает его там, где стоит игрок, левая (или
    // значок на карте) возвращает к нему. Портал один, новый закрывает прежний. Состояние, перенос
    // перезарядки и сеть — PortalStonePlayer, вид портала и карта — PortalStoneView,
    // перезарядка на иконке — PortalStoneCharge.
    // Вид: в дыре камня крутятся два рукава червоточины (8 кадров, листает ваниль везде). На земле
    // рукава светятся своим цветом в темноте, вокруг — фиолетовый ореол.
    // Телепорт с камнем (ваниль шлёт его всем клиентам стилем RecallPotion, а инвентарь игрока
    // известен всем) — на месте ухода разрыв схлопывается, на месте прихода раскрывается (PortalRiftFx).
    // Спрайт — Docs/art_sources/PortalStone.aseprite, 8 кадров
    // (экспорт: aseprite -b PortalStone.aseprite --scale 2 --sheet PortalStone.png --sheet-type vertical)
    public class PortalStone : ModItem
    {
        private const int WormholePotions = 10;
        private const int DarkLumens = 5;
        public const int FrameCount = 8;
        private const int FrameTicks = 5;
        private const int UseTicks = PortalRiftFx.FullTicks * 2;   // перенос на середине взмаха, когда воронка раскрылась
        private const int RefuseCooldown = 40;

        private static readonly Vector3 LightRgb = new(0.3f, 0.12f, 0.5f);
        private static readonly Color HaloColor = new(150, 90, 255);
        private static readonly Color PortalRim = new(140, 76, 232);

        private static uint lastRefuse;
        private static bool ownTeleport;           // идёт телепорт с камнем: ванильную пыль не сыпать

        public override void Load()
        {
            On_Player.HasUnityPotion += HasUnityPotion;
            On_Player.TakeUnityPotion += TakeUnityPotion;
            On_Player.Teleport += TeleportWithFx;
            On_Main.TeleportEffect += KeepOnlySound;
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
            Item.useStyle = ItemUseStyleID.HoldUp;
            Item.useTime = Item.useAnimation = UseTicks;
            Item.useTurn = true;
        }

        public override void AddRecipes()
        {
            CreateRecipe()
                .AddIngredient(ItemID.WormholePotion, WormholePotions)
                .AddIngredient(ModContent.ItemType<DarkLumen>(), DarkLumens)
                .AddTile(TileID.Anvils)
                .Register();
        }

        // ---------- свой портал ----------

        public override bool AltFunctionUse(Player player) => true;

        public override bool CanUseItem(Player player)
        {
            var portal = player.GetModPlayer<PortalStonePlayer>();
            if (player.altFunctionUse == 2 ? portal.OpenReady : portal.PortalHere && portal.TeleportReady)
                return true;
            if (player.whoAmI == Main.myPlayer)
                Refuse(player);
            return false;
        }

        public override bool? UseItem(Player player)
        {
            if (player.altFunctionUse != 2)
            {
                PortalRiftFx.WindUp(player);
            }
            else if (player.whoAmI == Main.myPlayer)
            {
                SoundEngine.PlaySound(SoundID.Item8, player.Center);
                player.GetModPlayer<PortalStonePlayer>().OpenPortal();
            }
            return true;
        }

        public override void UseStyle(Player player, Rectangle heldItemFrame)
        {
            if (player.altFunctionUse == 2 || player.whoAmI != Main.myPlayer)
                return;
            if (player.itemAnimation == player.itemAnimationMax / 2)
                player.GetModPlayer<PortalStonePlayer>().ReturnToPortal();
        }

        // Портала в этом мире нет или камень перезаряжается — он вздрагивает над головой
        private static void Refuse(Player player)
        {
            if (Main.GameUpdateCount - lastRefuse < RefuseCooldown)
                return;
            lastRefuse = Main.GameUpdateCount;
            SoundEngine.PlaySound(SoundID.Grab with { Pitch = -0.5f, Volume = 0.7f }, player.Center);
            WorldIconPing.ShowItem(player.Center - new Vector2(0f, (player.height / 2f + 22f) * player.gravDir), ModContent.ItemType<PortalStone>(), glow: PortalRim);
        }

        // Перезарядка видна на самой иконке, словами — только на карте
        public override void PostDrawInInventory(SpriteBatch spriteBatch, Vector2 position, Rectangle frame, Color drawColor,
            Color itemColor, Vector2 origin, float scale)
        {
            if (Main.gameMenu)
                return;
            var portal = Main.LocalPlayer.GetModPlayer<PortalStonePlayer>();
            PortalStoneCharge.Draw(spriteBatch, TextureAssets.Item[Type].Value, position - origin * scale, scale, drawColor.A / 255f,
                portal.TeleportCharge, portal.OpenCharge, portal.TeleportFlash, portal.OpenFlash);
        }

        public static string TeleportCooldownText(int ticks)
        {
            int seconds = (ticks + 59) / 60;
            return Language.GetTextValue("Mods.SoADev.Misc.PortalStone.TeleportCooldown", $"{seconds / 60}:{seconds % 60:00}");
        }

        // ---------- бесконечная червоточина ----------

        // Пока камень перезаряжается, карта работает как без него: тратит настоящее зелье, если оно есть
        private static bool StoneReady(Player player)
            => HasStone(player) && player.GetModPlayer<PortalStonePlayer>().TeleportReady;

        private static bool HasUnityPotion(On_Player.orig_HasUnityPotion orig, Player self)
            => StoneReady(self) || orig(self);

        private static void TakeUnityPotion(On_Player.orig_TakeUnityPotion orig, Player self)
        {
            if (StoneReady(self))
                self.GetModPlayer<PortalStonePlayer>().StartTeleportCooldown();
            else
                orig(self);
        }

        public static bool HasStone(Player player)
            => player.HasItemInAnyInventory(ModContent.ItemType<PortalStone>());

        private static void TeleportWithFx(On_Player.orig_Teleport orig, Player self, Vector2 newPos, int style, int extraInfo)
        {
            if (Main.dedServ || style != TeleportationStyleID.RecallPotion || !HasStone(self))
            {
                orig(self, newPos, style, extraInfo);
                return;
            }

            Vector2 from = PortalRiftFx.CenterFor(self);
            ownTeleport = true;
            try
            {
                orig(self, newPos, style, extraInfo);
            }
            finally
            {
                ownTeleport = false;
            }

            PortalRiftFx.Close(from, fromFull: PortalRiftFx.EndWindUp(self.whoAmI));
            if (self.GetModPlayer<PortalStonePlayer>() is var portal && portal.TryKick())
                PortalRiftFx.Open(portal.PortalCenter, fromFull: true);
            else
                PortalRiftFx.Open(PortalRiftFx.CenterFor(self));
        }

        // Ванильная голубая пыль Зелья возврата спорит с фиолетовым разрывом: от неё остаётся только звук
        private static void KeepOnlySound(On_Main.orig_TeleportEffect orig, Rectangle effectRect, int style, int extraInfo,
            float dustCountMult, TeleportationSide side, Vector2 otherPosition)
        {
            if (ownTeleport)
                SoundEngine.PlaySound(SoundID.Item6, effectRect.Center.ToVector2());
            else
                orig(effectRect, style, extraInfo, dustCountMult, side, otherPosition);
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
