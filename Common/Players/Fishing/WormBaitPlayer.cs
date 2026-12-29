using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.ModLoader;
using SoADev.Common.Systems.Fishing;
using SoADev.Content.NPCs.Critters;
using SoADev.Content.NPCs.Bosses;

namespace SoADev.Common.Players
{
    // Клёв на Жареного червяка: берёт его только Шлакоед и только там, где ему есть откуда вынырнуть.
    // Подсекли — ванилла сама заводит NPC у поплавка (по сети через сервер), место в лаве червь
    // находит в SettleWhereSpawned. Расход наживки — в самом предмете: у ModPlayer tML зовёт
    // CanConsumeBait, только если переопределён и ModifyCaughtFish
    public class WormBaitPlayer : ModPlayer
    {
        private static int WormType => ModContent.NPCType<LavaWorm>();

        public override void CatchFish(FishingAttempt attempt, ref int itemDrop, ref int npcSpawn,
            ref AdvancedPopupRequest sonar, ref Vector2 sonarPosition)
        {
            if (CatchOdds.Rolling || attempt.playerFishingConditions.BaitItemType != ModContent.ItemType<FriedWorm>())
                return;

            itemDrop = 0;
            npcSpawn = WormBites(attempt) ? WormType : 0;
        }

        private static bool WormBites(in FishingAttempt attempt)
            => attempt.inLava && attempt.Y > Main.UnderworldLayer && !NPC.AnyNPCs(WormType)
            && LavaPools.TrySurface(attempt.X, attempt.Y, out _);
    }
}
