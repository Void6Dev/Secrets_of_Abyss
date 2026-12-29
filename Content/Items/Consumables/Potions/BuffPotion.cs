using Terraria;

namespace SoADev.Content.Items.Consumables.Potions
{
    // Зелье, которое даёт бафф на время, — как у ванильных
    public abstract class BuffPotion : PotionItem
    {
        protected abstract int BuffType { get; }
        protected abstract int BuffMinutes { get; }

        public override void SetDefaults()
        {
            base.SetDefaults();
            Item.value = Item.sellPrice(silver: 2);
            Item.buffType = BuffType;
            Item.buffTime = BuffMinutes * 60 * 60;
        }
    }
}
