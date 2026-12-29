using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace SoADev.Content.Walls
{
    // Задник комнаты Карманной пустоты — окно в космос. Сама стена — тёмная основа; космос
    // (переливы туманности, звёзды, падающие звёзды, редкое солнце) рисует поверх неё
    // PocketSpace каждый кадр. Космос чуть светит в комнату. Жильём считается.
    public class VoidMasonryWall : ModWall
    {
        public override void SetStaticDefaults()
        {
            Main.wallHouse[Type] = true;
            DustType = DustID.Shadowflame;
            HitSound = SoundID.Tink;
            AddMapEntry(new Color(22, 14, 40));
        }

        public override void ModifyLight(int i, int j, ref float r, ref float g, ref float b)
        {
            r = 0.07f;
            g = 0.05f;
            b = 0.13f;
        }
    }
}
