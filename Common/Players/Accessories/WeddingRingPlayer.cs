using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ModLoader;
using SoADev.Common.Graphics.Particles;

namespace SoADev.Common.Players
{
    // ОБРУЧАЛЬНОЕ КОЛЬЦО. Подобрал монеты — вернулось HealAmount здоровья (не чаще раза в HealCooldown,
    // иначе россыпь меди лечила бы лучше зелья) и HasteTicks бежишь быстрее. Враги, которых добил
    // владелец, роняют монет на CoinBonus больше (WeddingRingCoins)
    public class WeddingRingPlayer : AccessoryPlayer
    {
        public const float CoinBonus = 0.2f;
        private const int HealAmount = 3;
        private const int HealCooldown = 30;
        private const int HasteTicks = 180;
        private const float HasteSpeed = 1.15f;
        private const float HasteAcceleration = 1.3f;

        private static readonly Color Gold = new(255, 214, 110);

        private int _healTimer;
        private int _haste;

        public override bool OnPickup(Item item)
        {
            if (Equipped && item.IsACoin)
            {
                _haste = HasteTicks;
                if (_healTimer <= 0 && Player.statLife < Player.statLifeMax2)
                {
                    _healTimer = HealCooldown;
                    Player.Heal(HealAmount);
                }
            }
            return true;
        }

        public override void PostUpdateRunSpeeds()
        {
            if (_healTimer > 0)
                _healTimer--;
            if (!Equipped)
                _haste = 0;
            if (_haste <= 0)
                return;
            _haste--;
            Player.maxRunSpeed *= HasteSpeed;
            Player.accRunSpeed *= HasteSpeed;
            Player.runAcceleration *= HasteAcceleration;
            if (ShowVisual && Player.velocity.X != 0f && Main.rand.NextBool(6))
                SoAParticles.SpawnGlint(Player.Bottom - new Vector2(Main.rand.NextFloat(-8f, 8f), Main.rand.NextFloat(2f, 16f)),
                    Gold, Main.rand.NextFloat(5f, 9f), 14);
        }
    }

    public class WeddingRingCoins : GlobalNPC
    {
        public override bool PreKill(NPC npc)
        {
            if (npc.value > 0f && npc.lastInteraction < Main.maxPlayers
                && Main.player[npc.lastInteraction].GetModPlayer<WeddingRingPlayer>().Equipped)
                npc.value *= 1f + WeddingRingPlayer.CoinBonus;
            return true;
        }
    }
}
