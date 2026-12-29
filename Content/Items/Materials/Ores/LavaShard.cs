using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using SoADev.Common.Utils;


namespace SoADev.Content.Items.Materials.Ores
{
    // Жар поднимается по трещинам камня и раздувает пламя сверху.
    // Исходник Docs/art_sources/LavaShard.aseprite (22x24 арт-пикселя, нижняя строка пустая:
    // игра срезает 2 px снизу каждого кадра). Экспорт:
    // aseprite -b Docs/art_sources/LavaShard.aseprite --scale 2 --sheet Content/Items/Materials/Ores/LavaShard.png --sheet-type vertical
    public class LavaShard : ModItem
    {
        public override void SetDefaults()
        {
            Item.width = 32;
            Item.height = 64;
            Item.scale = 1;
            Item.value = Item.buyPrice(gold: 3);
            Item.maxStack = 9999;
            Item.rare = ItemRarityID.Orange;
        }
        public override void SetStaticDefaults()    
        {
            ItemAnimations.Register(Type, frameCount: 8, ticksPerFrame: 6);
            ItemID.Sets.AnimatesAsSoul[Type] = true; // и на земле листает кадры, у каждого предмета своя фаза
        }    
    }

}
        