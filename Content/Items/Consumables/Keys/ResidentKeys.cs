using Terraria;
using Terraria.GameContent.ItemDropRules;
using Terraria.ID;
using Terraria.Localization;
using Terraria.ModLoader;
using SoADev.Common.Systems;

namespace SoADev.Content.Items.Consumables.Keys
{
    // Ключи жителей деревни на озере: каждый отпирает дом своего хозяина (VillageLockSystem) и тратится.
    // Откуда берутся: сетевязальщица — с Утонувшего жителя, рыбак — ловится в озере,
    // староста — с самого Утонувшего старосты, ныряльщик — в сундуке на дне родника
    public abstract class ResidentKey : ModItem
    {
        public abstract VillageResident Owner { get; }

        public override void SetStaticDefaults()
        {
            Item.ResearchUnlockCount = 1;
            ItemID.Sets.IsLavaImmuneRegardlessOfRarity[Type] = true;
        }

        public override void SetDefaults()
        {
            Item.width = 32;
            Item.height = 32;
            Item.maxStack = 1;
            Item.rare = ItemRarityID.Blue;
            Item.value = 0;
        }
    }

    public class NetmakerKey : ResidentKey
    {
        public override VillageResident Owner => VillageResident.Netmaker;
    }

    public class FishermanKey : ResidentKey
    {
        public override VillageResident Owner => VillageResident.Fisherman;
    }

    public class ElderKey : ResidentKey
    {
        public override VillageResident Owner => VillageResident.Elder;
    }

    public class DiverKey : ResidentKey
    {
        public override VillageResident Owner => VillageResident.Diver;
    }

    // Ключ падает с жителя, пока дом заперт и ключа ни у кого нет
    public class ResidentKeyDrop : IItemDropRuleCondition
    {
        private readonly VillageResident _owner;
        private readonly bool _spare;

        // spare — запасной путь для ключа ныряльщика, который лежит в мире в одном экземпляре (сундук):
        // потерянный ключ не должен запереть дом навсегда. Открывается, когда дома
        // сетевязальщицы и рыбака уже отперты, чтобы не обгонять обычный порядок
        public ResidentKeyDrop(VillageResident owner, bool spare = false)
        {
            _owner = owner;
            _spare = spare;
        }

        public bool CanDrop(DropAttemptInfo info)
            => VillageLockSystem.KeyWanted(_owner)
               && (!_spare || !VillageLockSystem.IsLocked(VillageResident.Netmaker)
                   && !VillageLockSystem.IsLocked(VillageResident.Fisherman));

        public bool CanShowItemDropInUI() => !_spare;

        public string GetConditionDescription() => Language.GetTextValue("Mods.SoADev.Misc.ResidentKeyDrop");
    }
}
