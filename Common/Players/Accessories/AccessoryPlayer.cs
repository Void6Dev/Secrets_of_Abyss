using Terraria;
using Terraria.DataStructures;
using Terraria.ModLoader;

namespace SoADev.Common.Players
{
    // Основа ModPlayer'а одного аксессуара. Предмет в UpdateAccessory зовёт Equip, а в
    // ResetEffects всё сбрасывается само, так что в наследниках остаётся только механика.
    // Свой сброс наследник делает в OnResetEffects: ResetEffects закрыт, чтобы базовый
    // сброс нельзя было случайно потерять.
    public abstract class AccessoryPlayer : ModPlayer
    {
        // Аксессуар надет в этом тике
        public bool Equipped { get; private set; }

        // Надет и визуал не скрыт («глазик» в слоте)
        public bool ShowVisual { get; private set; }

        // Надетый предмет — для источника снарядов; null, если аксессуар снят
        public Item SourceItem { get; private set; }

        public void Equip(Item item, bool hideVisual)
        {
            Equipped = true;
            ShowVisual = !hideVisual;
            SourceItem = item;
        }

        // Источник для снарядов и эффектов от аксессуара
        public IEntitySource AccessorySource => SourceItem != null
            ? Player.GetSource_Accessory(SourceItem)
            : Player.GetSource_FromThis();

        public sealed override void ResetEffects()
        {
            Equipped = false;
            ShowVisual = false;
            SourceItem = null;
            OnResetEffects();
        }

        protected virtual void OnResetEffects() { }
    }
}
