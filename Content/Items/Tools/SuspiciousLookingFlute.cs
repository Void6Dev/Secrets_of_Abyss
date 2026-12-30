using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.ModLoader;
using SoADev.Common.Players;
using SoADev.Common.Systems.Verses;
using SoADev.Common.Utils;
using SoADev.Content.Projectiles;

namespace SoADev.Content.Items.Tools
{
    // Секретная сестра Тростниковой флейты: вместо нот вылетают амогусы (SuspiciousNote), и курсора она
    // не слушает — играет свою песню, пока держишь кнопку (SuspiciousSong, FlutePlayer.PlaySong). Смотрительница
    // ей подыгрывает, а у алтаря Чёрного леса и она ведёт куплет. Изредка лежит в ящике прилива (TideCrate);
    // что в ней такого, в подсказке не говорится
    public class SuspiciousLookingFlute : ReedFlute
    {
        public override void SetDefaults()
        {
            base.SetDefaults();
            Item.shoot = ModContent.ProjectileType<SuspiciousNote>();
        }

        // Взмах длится ровно ноту песни: следующая начнётся вовремя
        public override bool CanUseItem(Player player)
        {
            if (player.whoAmI == Main.myPlayer)
            {
                Item.useTime = Item.useAnimation = VerseSong.AltarListens(player)
                    ? NoteTicks
                    : SuspiciousSong.Notes[player.GetModPlayer<FlutePlayer>().SongNote].Ticks;
            }
            return base.CanUseItem(player);
        }

        public override bool Shoot(Player player, EntitySource_ItemUse_WithAmmo source, Vector2 position, Vector2 velocity, int type, int damage, float knockback)
        {
            FlutePlayer flute = player.GetModPlayer<FlutePlayer>();
            if (VerseSong.AltarListens(player))
                flute.Play(source, type);
            else
                flute.PlaySong(source, type);
            return false;
        }
    }
}
