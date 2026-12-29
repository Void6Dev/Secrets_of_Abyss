using System;
using System.Collections.Generic;
using Terraria.UI;

namespace SoADev.Common.UI
{
    public static class InterfaceLayers
    {
        // Убирает с экрана на этот кадр всё, кроме нужного. Сами слои не трогаем: ванильным игра каждый кадр
        // возвращает Active, а у модов вроде Thorium слой один на всю игру — погашенный, он пропал бы навсегда.
        // Вместо слоя встаёт пустой с тем же именем: по нему другие моды ищут своё место в списке
        public static void HideExcept(this List<GameInterfaceLayer> layers, Predicate<string> keeps)
        {
            for (int i = 0; i < layers.Count; i++)
            {
                if (!keeps(layers[i].Name))
                    layers[i] = new GameInterfaceLayer(layers[i].Name, layers[i].ScaleType) { Active = false };
            }
        }
    }
}
