using Terraria.GameContent.Bestiary;
using Terraria.ModLoader;
using SoADev.Common.Config;

namespace SoADev.Common.Systems
{
    // QoL: запись бестиария обычного врага открывается целиком (статы, дропы с шансами) после
    // первого убийства, а не после 50 (порог знамени). Ваниль так уже делает для боссов (quickUnlock).
    // Провайдер CommonEnemyUICollectionInfoProvider даёт PortraitOnly и выше только при kills >= 1,
    // поэтому любое ненулевое состояние поднимаем до полного. Касается и модовых врагов: они
    // пользуются тем же провайдером. Счётчик убийств мира не меняется — выключил настройку,
    // и всё вернулось к ванильным порогам
    public class BestiaryQuickUnlock : ModSystem
    {
        public override void Load()
        {
            On_CommonEnemyUICollectionInfoProvider.GetEntryUICollectionInfo += GetEntryUICollectionInfo;
        }

        private static BestiaryUICollectionInfo GetEntryUICollectionInfo(
            On_CommonEnemyUICollectionInfoProvider.orig_GetEntryUICollectionInfo orig,
            CommonEnemyUICollectionInfoProvider self)
        {
            BestiaryUICollectionInfo info = orig(self);
            if (info.UnlockState > BestiaryEntryUnlockState.NotKnownAtAll_0
                && SoAClientConfig.Instance?.BestiaryOneKill == true)
                info.UnlockState = BestiaryEntryUnlockState.CanShowDropsWithDropRates_4;
            return info;
        }
    }
}
