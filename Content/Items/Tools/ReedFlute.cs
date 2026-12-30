using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Common.Players;
using SoADev.Common.Weapons;
using SoADev.Content.Projectiles;

namespace SoADev.Content.Items.Tools
{
    // Тростниковая флейта из лавки смотрительницы. Держишь кнопку — герой играет, рядом с маяком она
    // подыгрывает (FlutePlayer). Только музыка, пользы никакой
    public class ReedFlute : ModItem
    {
        protected const int NoteTicks = 18;

        public override void SetStaticDefaults() => Item.ResearchUnlockCount = 1;

        public override void SetDefaults()
        {
            Item.width = 34;
            Item.height = 34;
            Item.useTime = Item.useAnimation = NoteTicks;
            Item.useStyle = ItemUseStyleID.HoldUp;
            Item.autoReuse = true;
            Item.noUseGraphic = true;   // в руках её рисует ReedFluteLayer
            Item.noMelee = true;
            Item.shoot = ModContent.ProjectileType<FluteNote>();
            Item.shootSpeed = 1f;
            Item.rare = ItemRarityID.Blue;
            Item.value = Item.buyPrice(gold: 5);
        }

        public override bool CanUseItem(Player player)
        {
            if (player.whoAmI == Main.myPlayer)
                player.ChangeDir(Main.MouseWorld.X >= player.Center.X ? 1 : -1);
            return true;
        }

        public override bool Shoot(Player player, EntitySource_ItemUse_WithAmmo source, Vector2 position, Vector2 velocity, int type, int damage, float knockback)
        {
            player.GetModPlayer<FlutePlayer>().Play(source, type);
            return false;
        }

        // Обе руки у губ, как у раковины краба-паладина
        public override void UseItemFrame(Player player) => WeaponPose.Apply(player, ArmPose.Both(-1.6f, -1.9f, 0.75f, 0.5f));
    }

    public class ReedFluteLayer : PlayerDrawLayer
    {
        // Срез флейты в спрайте 16x16 и рот героя от центра хитбокса, взгляд вправо
        private static readonly Vector2 Lip = new(2f, 2f);
        private static readonly Vector2 Mouth = new(6f, -5f);

        public override Position GetDefaultPosition() => new BeforeParent(PlayerDrawLayers.ArmOverItem);

        public override bool GetDefaultVisibility(PlayerDrawSet drawInfo)
        {
            Player player = drawInfo.drawPlayer;
            return !player.dead && !player.frozen && player.itemAnimation > 0 && player.HeldItem.ModItem is ReedFlute;
        }

        // Тростниковая: с ней же выходит смотрительница
        public static Texture2D HeldTexture => ModContent.Request<Texture2D>("SoADev/Content/Items/Tools/ReedFlute_Held").Value;

        protected override void Draw(ref PlayerDrawSet drawInfo)
        {
            Player player = drawInfo.drawPlayer;
            Texture2D tex = ModContent.Request<Texture2D>(player.HeldItem.ModItem.Texture + "_Held").Value;
            Vector2 world = drawInfo.Position + player.Size / 2f + Mouth * new Vector2(player.direction, player.gravDir);
            Vector2 screen = SoAVfx.OnPlayerGrid(world - Main.screenPosition, drawInfo.Position);
            Vector2 origin = Lip;
            SpriteEffects effects = SpriteEffects.None;
            if (player.direction == -1)
            {
                effects |= SpriteEffects.FlipHorizontally;
                origin.X = tex.Width - origin.X;
            }
            if (player.gravDir == -1f)
            {
                effects |= SpriteEffects.FlipVertically;
                origin.Y = tex.Height - origin.Y;
            }
            Color light = Lighting.GetColor((world / 16f).ToPoint()) * (1f - drawInfo.shadow);
            SoAVfx.AddPlayerDraw(ref drawInfo, tex, screen, light, 0f, origin, Vector2.One, effects);
        }
    }
}
