using Microsoft.Xna.Framework;
using Terraria;

namespace SoADev.Content.NPCs.Bosses
{
    // Кого и чем атака держит. Каждый клиент держит только своего игрока: зовёт WandererHoldPlayer
    public partial class VoidWanderer
    {
        // Перед самым движением игрока: последнее слово о его скорости
        internal void HoldPlayer(Player me, WandererHoldPlayer hold)
        {
            switch (State)
            {
                case EState.Stars:
                    CageHolds(me);
                    break;
                case EState.Cord when Holds(me):
                    NooseHolds(me, hold);
                    break;
                case EState.Sun:
                    FindSun()?.Drag(me);
                    break;
                case EState.Pole:
                    PoleHolds(me, hold);
                    break;
                case EState.Ladder:
                    LadderHolds(me);
                    break;
            }
        }

        // На вознесении и под Полярной звездой летают все и сколько угодно
        internal bool GivesFlight(Player player) => State == EState.Pole && Timer > 10f || Rides(player);

        // Опускается мягко: к кругу, пока лестница ещё падает с неба, и на землю — из-под погасшей Полярной звезды
        internal bool Lowers(Player player) => State == EState.Ladder && Timer <= LadderStart - 24 && NearLadder(player) || State == EState.End;

        // Едет вверх на звёздном круге: крюк за блоки внизу только стащил бы с него
        internal bool Rides(Player player) => State == EState.Ladder && Timer > LadderStart - 24 && OnLadder(player);

        // Ближайший бой, в котором этот игрок участвует
        internal static VoidWanderer Fighting(Player player)
        {
            foreach (NPC npc in Main.ActiveNPCs)
            {
                if (npc.ModNPC is VoidWanderer boss && Vector2.Distance(npc.Center, player.Center) < LoseRange)
                    return boss;
            }
            return null;
        }
    }
}
