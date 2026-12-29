using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics.Particles;
using SoADev.Common.Utils;
using SoADev.Common.Weapons;
using SoADev.Content.Buffs;

namespace SoADev.Content.Items.Consumables.Potions
{
    // Вивида: медовуха. Пьяный бьёт сильнее и быстрее, но хуже держит удар, и мир плывёт перед глазами.
    // Редкая и хардмодная намеренно: виноград падает только с дерплингов и гигантских летучих лисиц (1 к 40).
    // Пьют её, зажав кнопку: DrinkTicks глоток за глотком. Отпустил раньше — кружка цела, хмеля нет.
    // Поэтому Item.buffType пуст: иначе игра давала бы бафф с первого тика и по клавише быстрых баффов.
    // Статы — VividaPlayer, экран — DrunkScreenFx
    // Спрайт — деревянная кружка, мёд течёт по клёпкам, сверху гроздь винограда
    public class Vivida : BuffPotion
    {
        private const int Gulps = 5;
        private const int GulpTicks = 30;
        private const int DrinkTicks = Gulps * GulpTicks;
        private const int RaiseTicks = 16;          // кружка поднимается ко рту
        private const float LoweredTilt = 0.25f;    // наклоны: минус — к лицу
        private const float MouthTilt = -0.15f;
        private const float EmptyTilt = -0.95f;
        private const float GulpNod = 0.12f;
        private const int GulpDrops = 5;
        private const int GrapeDrops = 6;
        private static readonly Vector2 Lips = new(8f, -5f);            // от центра героя
        private static readonly Vector2 Lowered = new(-2f, 13f);        // насколько ниже кружка до подъёма
        private static readonly Vector2 Shoulder = new(-4f, -2f);
        private static readonly Vector2 MugLip = new(-5f, -3f);         // от точки, за которую игра держит спрайт
        private static readonly Vector2 MugHandle = new(-11f, 5f);
        private const float ArmReach = 10f;
        private static readonly Color GrapeColor = new(196, 80, 255);

        protected override int BuffType => ModContent.BuffType<VividaBuff>();
        protected override int BuffMinutes => 5;
        protected override Color[] DrinkColors => [new(255, 176, 30), new(238, 122, 24), new(255, 217, 58)];
        protected override Color? Shine => new Color(255, 185, 40);

        public override void SetStaticDefaults()
        {
            base.SetStaticDefaults();
            // Ванильные брызги летят всё время, пока предмет в деле, а тут капли нужны только на глотках
            ItemID.Sets.DrinkParticleColors[Type] = null;
        }

        public override void SetDefaults()
        {
            base.SetDefaults();
            Item.buffType = 0;
            Item.channel = true;
            Item.useAnimation = DrinkTicks;
            Item.UseSound = null;                   // звук свой у каждого глотка
            Item.width = 28;
            Item.height = 28;
            Item.rare = ItemRarityID.LightRed;
        }

        // Только из руки. Быстрые баффы ищут еду по длительности и хватают кружку даже с пустым buffType
        public override bool CanUseItem(Player player) => player.controlUseItem && player.HeldItem == Item;

        // Игра зовёт это каждый тик, пока кружка в руке. true — выпито: игра сама снимает одну из стопки
        public override bool? UseItem(Player player)
        {
            if (!player.channel)
            {
                player.itemAnimation = 0;
                return null;
            }

            bool empty = player.itemAnimation <= 1;
            int elapsed = player.itemAnimationMax - player.itemAnimation;
            if (!empty && (elapsed == 0 || elapsed % GulpTicks != 0))
                return null;

            SoundEngine.PlaySound(SoundID.Item3, player.Center);
            if (!empty)
            {
                GulpFx(player);
                return null;
            }

            if (player.whoAmI == Main.myPlayer)
                player.AddBuff(BuffType, Item.buffTime);
            if (!Main.dedServ && Shine is Color shine)
                DrinkFx(player, Mouth(player), shine);
            return true;
        }

        // Ванильная поза держит кружку у груди: она под маленькие бутылки. Здесь край кружки прижат к губам,
        // и вокруг него она опрокидывается по мере того, как пустеет, кивая на каждом глотке.
        // Кружка в руке отзеркалена (VividaPlayer.ModifyDrawInfo): ручка к герою, за неё он и держит.
        // Всё считается для взгляда вправо и ног вниз, зеркалит Directions
        public override void UseStyle(Player player, Rectangle heldItemFrame)
        {
            int elapsed = player.itemAnimationMax - player.itemAnimation;
            float raise = SoAEasing.SmoothStep(Math.Min(1f, elapsed / (float)RaiseTicks));
            float drunk = MathHelper.Clamp((elapsed - RaiseTicks) / (float)(DrinkTicks - RaiseTicks), 0f, 1f);
            float nod = elapsed < GulpTicks ? 0f : GulpNod * MathF.Sin(MathHelper.Pi * (elapsed % GulpTicks) / GulpTicks);
            float tilt = MathHelper.Lerp(LoweredTilt, MouthTilt, raise) + (EmptyTilt - MouthTilt) * drunk - nod;

            Vector2 mug = Lips + Lowered * (1f - raise) - MugLip.RotatedBy(tilt);
            player.itemLocation = player.MountedCenter + mug * player.Directions;
            player.itemRotation = tilt * player.direction * player.gravDir;

            Vector2 handle = mug + MugHandle.RotatedBy(tilt) - Shoulder;
            WeaponPose.Apply(player, ArmPose.FrontOnly(WeaponPose.ArmToward(handle.ToRotation()), handle.Length() / ArmReach));
        }

        private void GulpFx(Player player)
        {
            if (Main.dedServ)
                return;
            Vector2 mouth = Mouth(player);
            for (int i = 0; i < GulpDrops; i++)
            {
                Vector2 velocity = new Vector2(player.direction * Main.rand.NextFloat(0.2f, 1.4f), -Main.rand.NextFloat(0.4f, 1.4f) * player.gravDir);
                SoAParticles.SpawnBloodDrop(mouth, velocity + player.velocity * 0.5f, DrinkColors[i % DrinkColors.Length],
                    i == 0 ? 4f : 2f, Main.rand.Next(20, 32), 0.16f * player.gravDir);
            }
        }

        // Поверх мёда — брызги раздавленной виноградины
        protected override void DrinkFx(Player player, Vector2 mouth, Color shine)
        {
            base.DrinkFx(player, mouth, shine);
            for (int i = 0; i < GrapeDrops; i++)
            {
                Vector2 velocity = Main.rand.NextVector2Circular(2.6f, 1.4f) - new Vector2(0f, 2.4f * player.gravDir);
                SoAParticles.SpawnBloodDrop(mouth, velocity, GrapeColor, 4f, Main.rand.Next(24, 38), 0.2f * player.gravDir);
            }
        }

        public override void AddRecipes()
        {
            CreateRecipe()
                .AddIngredient(ItemID.Mug)
                .AddIngredient(ItemID.BottledHoney)
                .AddIngredient(ItemID.Grapes)
                .AddTile(TileID.Bottles)
                .Register();
        }
    }
}
