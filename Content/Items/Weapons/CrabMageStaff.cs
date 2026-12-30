using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Players;
using SoADev.Content.NPCs.Bosses.KingCrab;
using SoADev.Content.Projectiles;

namespace SoADev.Content.Items.Weapons
{
    // Посох краба-мага: дроп Короля-краба (1 из 3 вместе с Регалией и раковиной краба-паладина).
    // Делает то же, что маг из свиты:
    //   ЛКМ — веер из трёх пузырей, которые подтягиваются к врагам (CrabStaffBubble);
    //   зажатая ПКМ — заряд столба воды (CrabStaffCharge): под курсором кипит лужа, на отпускании
    //   из неё бьёт столб (CrabStaffGeyser), который ранит, пока стоит. Чем дольше заряд,
    //   тем шире, дольше и больнее столб; заряд подпитывается маной.
    // Оба промачивают врагов, по промокшим урон больше — в связке с Регалией.
    // Посох в руках рисует и водит CrabStaffHoldout (позы, замах, рывок, удар); ванильная
    // отрисовка предмета выключена. Эффекты (сфера, лужа, круги рун, всплески) — CrabStaffFx.
    // Спрайт — сгенерированная заглушка (pixelgen)
    public class CrabMageStaff : ModItem
    {
        private const int BubbleCount = 3;
        private const float BubbleSpread = 0.2f;          // половина веера, рад
        private const float GeyserManaMult = 2f;          // стоимость начала заряда; дальше его кормит CrabStaffCharge
        private const int MaxClimbTiles = 12;             // курсор в грунте — ищем поверхность выше
        private const float MaxGroundDrop = 30 * 16f;     // земля дальше — столб бьёт из воздуха
        private const float AirColumnDrop = 96f;

        public override void SetDefaults()
        {
            Item.damage = 18;
            Item.DamageType = DamageClass.Magic;
            Item.mana = 7;
            Item.width = 40;
            Item.height = 40;
            Item.useTime = Item.useAnimation = 22;
            Item.useStyle = ItemUseStyleID.Shoot;
            Item.noUseGraphic = true;   // посох рисует CrabStaffHoldout
            Item.noMelee = true;
            Item.knockBack = 3f;
            Item.value = Item.sellPrice(gold: 1, silver: 50);
            Item.rare = ItemRarityID.Green;
            Item.UseSound = null;   // свой звук у каждого режима
            Item.autoReuse = true;
            Item.shoot = ModContent.ProjectileType<CrabStaffBubble>();
            Item.shootSpeed = 7.5f;
        }

        public override bool AltFunctionUse(Player player) => true;

        // Посох в руках — снаряд-держатель: появляется, как только посох выбран
        public override void HoldItem(Player player)
        {
            if (player.whoAmI == Main.myPlayer && !HasHoldout(player))
                Projectile.NewProjectile(player.GetSource_ItemUse(Item), player.MountedCenter, new Vector2(player.direction, 0f),
                    ModContent.ProjectileType<CrabStaffHoldout>(), 0, 0f, player.whoAmI);
        }

        private static bool HasHoldout(Player player)
        {
            int type = ModContent.ProjectileType<CrabStaffHoldout>();
            foreach (Projectile p in Main.ActiveProjectiles)
            {
                if (p.type == type && p.owner == player.whoAmI)
                    return true;
            }
            return false;
        }

        // Пока идёт заряд, посох занят: ни пузырей, ни второго заряда.
        // ПКМ без автоповтора: одно нажатие — один заряд; после столба — перезарядка (CrabMageStaffPlayer)
        public override bool CanUseItem(Player player)
        {
            Item.autoReuse = player.altFunctionUse != 2;
            if (player.altFunctionUse == 2 && !player.GetModPlayer<CrabMageStaffPlayer>().GeyserReady)
                return false;
            return player.ownedProjectileCounts[ModContent.ProjectileType<CrabStaffCharge>()] == 0;
        }

        public override void ModifyManaCost(Player player, ref float reduce, ref float mult)
        {
            if (player.altFunctionUse == 2)
                mult *= GeyserManaMult;
        }

        public override bool Shoot(Player player, EntitySource_ItemUse_WithAmmo source, Vector2 position, Vector2 velocity, int type, int damage, float knockback)
        {
            if (player.altFunctionUse == 2)
            {
                SoundEngine.PlaySound(CrabSounds.MageCharge with { Volume = 0.4f }, player.Center);
                Vector2 ground = FindGeyserSpot(player, Main.MouseWorld);
                Projectile.NewProjectile(source, ground, Vector2.Zero, ModContent.ProjectileType<CrabStaffCharge>(), damage, knockback, player.whoAmI);
                return false;
            }

            // Залп оплачен; пузыри уйдут в миг рывка посоха (CrabStaffHoldout). Держателя нет —
            // стреляем сразу, как раньше
            var staff = player.GetModPlayer<CrabMageStaffPlayer>();
            staff.PendingVolley = true;
            staff.VolleySource = source;
            staff.VolleyDamage = damage;
            staff.VolleyKnockback = knockback;
            staff.VolleySpeed = velocity.Length();
            if (!HasHoldout(player))
            {
                Vector2 aim = velocity.SafeNormalize(Vector2.UnitX);
                SoundEngine.PlaySound(CrabStaffSounds.Cast, position);
                CrabStaffFx.VolleyFx(position, aim);
                FireVolley(player, staff, position, aim);
            }
            return false;
        }

        // Веер пузырей из точки from (сфера навершия; за стеной — от груди)
        internal static void FireVolley(Player player, CrabMageStaffPlayer staff, Vector2 from, Vector2 aim)
        {
            staff.PendingVolley = false;
            if (!Collision.CanHit(player.MountedCenter, 0, 0, from, 0, 0))
                from = player.MountedCenter;
            int type = ModContent.ProjectileType<CrabStaffBubble>();
            IEntitySource source = staff.VolleySource ?? player.GetSource_FromThis();
            for (int i = 0; i < BubbleCount; i++)
            {
                float t = BubbleCount == 1 ? 0.5f : i / (float)(BubbleCount - 1);
                float angle = MathHelper.Lerp(-BubbleSpread, BubbleSpread, t);
                // Средний пузырь чуть быстрее крайних: веер не летит ровной шеренгой
                float speed = i == BubbleCount / 2 ? 1.08f : 0.94f;
                Projectile.NewProjectile(source, from, aim.RotatedBy(angle) * staff.VolleySpeed * speed, type,
                    staff.VolleyDamage, staff.VolleyKnockback, player.whoAmI);
            }
        }

        public override void PostDrawInWorld(SpriteBatch spriteBatch, Color lightColor, Color alphaColor, float rotation, float scale, int whoAmI)
        {
            CrabStaffFx.DrawDroppedOrb(spriteBatch, Item, rotation, scale);
        }

        public override void PostUpdate()
        {
            Lighting.AddLight(Item.Center, CrabStaffFx.Water.ToVector3() * 0.25f);
        }

        internal static Vector2 FindGeyserSpot(Player player, Vector2 cursor)
        {
            // Курсор в толще стены, вверх из неё не выбраться: столб встаёт у края стены со стороны героя
            float back = cursor.X > player.Center.X ? -16f : 16f;
            for (float x = cursor.X; Math.Abs(x - player.Center.X) > 16f; x += back)
            {
                if (Buried(new Vector2(x, cursor.Y)))
                    continue;
                if (x != cursor.X)
                    cursor.X = MathF.Floor(x / 16f) * 16f + 8f;   // середина тайла: лужа не ездит за курсором внутри стены
                break;
            }
            return new Vector2(cursor.X, FindGeyserGround(cursor));
        }

        private static bool Buried(Vector2 cursor)
        {
            for (int i = 0; i <= MaxClimbTiles; i++)
                if (!WorldGen.SolidTile((int)(cursor.X / 16f), (int)(cursor.Y / 16f) - i))
                    return false;
            return true;
        }

        // Столб бьёт из грунта под курсором. Курсор в толще — поднимаемся к поверхности;
        // земли под курсором нет — столб встаёт из воздуха чуть ниже курсора
        private static float FindGeyserGround(Vector2 cursor)
        {
            int tileX = (int)(cursor.X / 16f);
            float startY = cursor.Y;
            for (int i = 0; i < MaxClimbTiles && WorldGen.SolidTile(tileX, (int)(startY / 16f)); i++)
                startY -= 16f;

            float ground = CrabMage.GroundBelow(cursor.X, startY);
            if (float.IsNaN(ground) || ground - startY > MaxGroundDrop)
                return startY + AirColumnDrop;
            return ground;
        }
    }
}
