using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Content.Projectiles.LiveBait;

namespace SoADev.Content.Items.Weapons
{
    // «На живца»: удочка рыбака из деревни, которая ловит не рыбу, а врагов. ЛКМ бросает крючок, пойманный враг
    // висит на леске и летает за курсором, отпустил — летит снарядом. Механика и удочка в руках — LiveBaitHook,
    // кого можно поймать и как тварь движется — HookedCaptive, тяжесть улова в руках — LiveBaitPlayer.
    // Лежит в сундуке дома рыбака (FishingVillagePass), изредка попадается в ящике прилива (TideCrate)
    public class LiveBait : ModItem
    {
        public override void SetDefaults()
        {
            Item.width = 54;
            Item.height = 52;
            Item.damage = 24;
            Item.knockBack = 6f;
            Item.DamageType = DamageClass.Melee;
            Item.useStyle = ItemUseStyleID.Shoot;
            Item.useTime = Item.useAnimation = 20;
            Item.channel = true;
            Item.noMelee = true;
            Item.noUseGraphic = true;
            Item.shoot = ModContent.ProjectileType<LiveBaitHook>();
            Item.shootSpeed = 15f;
            Item.rare = ItemRarityID.Green;
            Item.value = Item.sellPrice(gold: 1, silver: 50);
        }

        public override void ModifyShootStats(Player player, ref Vector2 position, ref Vector2 velocity, ref int type, ref int damage, ref float knockback)
            => velocity = LiveBaitHook.Lob(position, Main.MouseWorld, velocity);

        // Брошенная тварь удочку уже не занимает
        public override bool CanUseItem(Player player) => LiveBaitHook.OnRod(player) == null;
    }
}
