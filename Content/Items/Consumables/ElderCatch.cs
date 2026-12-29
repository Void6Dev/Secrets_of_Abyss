using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Audio;
using Terraria.GameContent.ItemDropRules;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Content.Items.Accessories;
using SoADev.Content.Items.Materials.FishingDrops;
using SoADev.Content.Items.Placeables;
using SoADev.Content.Items.Weapons;

namespace SoADev.Content.Items.Consumables
{
    // Улов старосты: сетчатый узел с его горба, вылетает из взрыва (DrownedElder.Swell.cs).
    // Все четыре награды сразу, в каждом мешке. Ключ от его дома падает отдельно, мимо мешка.
    // Исходник — Docs/art_sources/ElderCatch.aseprite
    public class ElderCatch : MiniBossBag
    {
        protected override Color Glow => new(255, 138, 60);
        protected override SoundStyle OpenSound => SoundID.Splash with { Pitch = -0.4f, Volume = 0.7f };

        public override void ModifyItemLoot(ItemLoot itemLoot)
        {
            itemLoot.Add(ItemDropRule.Common(ModContent.ItemType<Deadweight>()));
            itemLoot.Add(ItemDropRule.Common(ModContent.ItemType<MotherTongue>()));
            itemLoot.Add(ItemDropRule.Common(ModContent.ItemType<WarmShard>()));
            itemLoot.Add(ItemDropRule.Common(ModContent.ItemType<BloodBell>()));
            itemLoot.Add(ItemDropRule.Common(ModContent.ItemType<SunkenTackle>(), 1, 4, 8));
            itemLoot.Add(ItemDropRule.Common(ItemID.BloodMoonStarter, 4));
        }

        // С узла капает
        public override void Update(ref float gravity, ref float maxFallSpeed)
        {
            if (Main.dedServ || !Main.rand.NextBool(22))
                return;
            Dust drip = Dust.NewDustPerfect(Item.Bottom + new Vector2(Main.rand.NextFloat(-12f, 12f), -4f), DustID.Water_BloodMoon, new Vector2(0f, 0.6f));
            drip.scale = Main.rand.NextFloat(0.7f, 1f);
        }
    }
}
