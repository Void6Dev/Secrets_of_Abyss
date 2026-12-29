using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Content.Projectiles;

namespace SoADev.Content.Items.Weapons
{
    // Дурной глаз: вырван у чудовища Ничьего берега взрывом в пасти (DeepBeast.Choke.cs), только после Мунлорда.
    // Теперь охотится игрок. Зажатая ЛКМ — глаз светит тем же конусом, каким зверь искал самого игрока: свет жжёт и
    // держится там, куда достаёт, за блоками его нет. Кого продержал в свету — того зверь «замечает»:
    // свет краснеет, он выныривает из-за земли, кусает и уходит обратно.
    // Глаз в руках, конус и счёт света — EvilEyeHoldout, сам укус — EvilEyeBite.
    // Урон предмета — урон укуса; свет бьёт долей от него
    public class EvilEye : ModItem
    {
        private const int LitTicks = 10;

        public override void SetStaticDefaults()
        {
            ItemID.Sets.ItemNoGravity[Type] = true;     // вырван в открытой воде: не тонет в глубину, висит
            Item.ResearchUnlockCount = 1;
        }

        public override void SetDefaults()
        {
            Item.width = 30;
            Item.height = 34;
            Item.damage = 10000;
            Item.DamageType = DamageClass.Magic;
            Item.mana = 5;                              // за каждые EvilEyeHoldout.ManaTicks света
            Item.knockBack = 7f;
            Item.useTime = Item.useAnimation = LitTicks;
            Item.useStyle = ItemUseStyleID.Shoot;
            Item.channel = true;
            Item.noMelee = true;
            Item.noUseGraphic = true;                   // глаз рисует EvilEyeHoldout
            Item.rare = ItemRarityID.Red;
            Item.value = Item.sellPrice(gold: 10);
        }

        public override void HoldItem(Player player)
        {
            int type = ModContent.ProjectileType<EvilEyeHoldout>();
            if (player.whoAmI == Main.myPlayer && player.ownedProjectileCounts[type] == 0)
                Projectile.NewProjectile(player.GetSource_ItemUse(Item), player.MountedCenter, new Vector2(player.direction, 0f),
                    type, 1, 0f, player.whoAmI);
        }

        // Лежащий глаз рисует EvilEyeHoldout поверх воды: вырван он в глубине, а толща и фильтр охоты съедают всё под ними
        public override bool PreDrawInWorld(SpriteBatch spriteBatch, Color lightColor, Color alphaColor, ref float rotation, ref float scale, int whoAmI)
            => false;

        // Моргает и следит за ближайшим игроком
        internal void DrawWatching(SpriteBatch sb)
        {
            Player nearest = Main.player[Player.FindClosest(Item.position, Item.width, Item.height)];
            Vector2 at = Item.Center + new Vector2(0f, 4f * MathF.Sin(Main.GameUpdateCount * 0.05f));
            Vector2 look = (nearest.Center - at).SafeNormalize(Vector2.UnitX);
            Texture2D glow = SoAVfx.SoftGlow;
            Color halo = EvilEyeHoldout.LightColor(0f) with { A = 0 };
            float breath = 0.85f + 0.15f * MathF.Sin(Main.GameUpdateCount * 0.07f);
            sb.Draw(glow, at - Main.screenPosition, null, halo * (0.5f * breath), 0f, glow.Size() / 2f, 170f / glow.Width, SpriteEffects.None, 0f);
            bool blink = Main.GameUpdateCount % 190 < 8;
            Color light = Color.Lerp(Lighting.GetColor(at.ToTileCoordinates()), Color.White, 0.75f);
            EvilEyeHoldout.DrawEye(at, look, blink ? 1 : 3, 0f, look.X >= 0f ? 1 : -1, light);
        }

        public override void PostUpdate()
        {
            Vector3 light = EvilEyeHoldout.LightColor(0f).ToVector3() * 0.6f;
            Lighting.AddLight(Item.Center, light.X, light.Y, light.Z);
        }
    }
}
