using Terraria;
using Terraria.ModLoader;

namespace SoADev.Common.Systems
{
    // Отладочные инструменты (папка Dev/, только dev-сборка — см. SoADev.csproj) забирают
    // левую кнопку себе: пока флаг стоит, игрок не бьёт и не замахивается удочкой.
    // Ставят его в обновлении мира до игроков. В обычной сборке флаг всегда false.
    public static class DevMouseCapture
    {
        public static bool Active;
    }

    public class DevMouseCapturePlayer : ModPlayer
    {
        public override void SetControls()
        {
            if (DevMouseCapture.Active && Player.whoAmI == Main.myPlayer)
            {
                Player.controlUseItem = false;
                Player.mouseInterface = true;
            }
        }

        public override bool CanUseItem(Item item) => !(DevMouseCapture.Active && Player.whoAmI == Main.myPlayer);
    }
}
