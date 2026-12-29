using Microsoft.Xna.Framework;
using Terraria;
using Terraria.GameContent.ItemDropRules;
using Terraria.ID;
using Terraria.Localization;
using Terraria.ModLoader;
using SoADev.Common.Systems;

namespace SoADev.Content.Items.Consumables.Keys
{
    // Ключ от каюты капитана затонувшего корабля: отпирает единственный люк в каюту
    // (SunkenShipSystem) и тратится. Пока каюта заперта, его таскает краб-воришка у корабля
    // (NPCs/Enemies/KeyThiefCrab); позже источником может стать мини-босс, условие то же.
    // Спрайт — Docs/art_sources/CaptainsKey.aseprite (экспорт --scale 2); центр штурвала — KeyThiefCrab.KeyBow
    public class CaptainsKey : ModItem
    {
        public override void SetStaticDefaults()
        {
            Item.ResearchUnlockCount = 1;
        }

        public override void SetDefaults()
        {
            Item.width = 32;
            Item.height = 32;
            Item.maxStack = 1;
            Item.rare = ItemRarityID.Blue;
            Item.value = 0;
        }

        // Лежит в тёмной воде у корабля — светит тёплым и искрит, как в клешне краба-воришки
        private static readonly Vector3 LightRgb = new(0.55f, 0.45f, 0.18f);

        public override Color? GetAlpha(Color lightColor)
        {
            Color c = Color.Lerp(lightColor, Color.White, 0.35f);
            c.A = 255;
            return c;
        }

        public override void PostUpdate()
        {
            Lighting.AddLight(Item.Center, LightRgb);
            if (!Main.dedServ && Main.rand.NextBool(14))
            {
                Dust d = Dust.NewDustPerfect(Item.Center + Main.rand.NextVector2Circular(10f, 10f), DustID.GoldCoin,
                    new Vector2(0f, -Main.rand.NextFloat(0.3f, 0.8f)));
                d.noGravity = true;
                d.scale = Main.rand.NextFloat(0.5f, 0.8f);
            }
        }

        // Ключ выпадает, только пока каюта заперта
        public class DropCondition : IItemDropRuleCondition
        {
            public bool CanDrop(DropAttemptInfo info) => SunkenShipSystem.Placed && !SunkenShipSystem.CabinUnlocked;

            public bool CanShowItemDropInUI() => true;

            public string GetConditionDescription()
                => Language.GetTextValue("Mods.SoADev.Misc.CaptainsKeyDrop");
        }
    }
}
