using Terraria.ModLoader;
using SoADev.Content.Biomes;

namespace SoADev.Common.Graphics.Menu
{
    // Своя тема главного меню: выбирается внизу экрана, как у других модов. Фон рисует MenuPanorama, играет тема
    // Ничьего берега; логотип и пункты — обычные
    public class AbyssMenu : ModMenu
    {
        public override int Music => MusicLoader.GetMusicSlot(Mod, NobodysShoreBiome.MusicPath);
    }
}
