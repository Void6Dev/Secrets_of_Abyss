using System;
using Terraria;
using Terraria.ModLoader;

namespace SoADev.Content.Projectiles.LiveBait
{
    // Тяжесть улова в руках: пока на крючке тварь, игрок бежит медленнее — чем тяжелее, тем сильнее.
    // Крючок сообщает вес каждый тик (Carry); перестал — через тик всё как было
    public class LiveBaitPlayer : ModPlayer
    {
        private const float LightWeight = 0.6f;     // легче этого бегу не мешает
        private const float SlowPerWeight = 0.22f;
        private const float MinPace = 0.62f;

        private float _weight;
        private int _ticks;

        public void Carry(float weight)
        {
            _weight = weight;
            _ticks = 2;
        }

        public override void PostUpdateRunSpeeds()
        {
            if (_ticks <= 0)
                return;
            _ticks--;
            float pace = Math.Clamp(1f - (_weight - LightWeight) * SlowPerWeight, MinPace, 1f);
            Player.maxRunSpeed *= pace;
            Player.accRunSpeed *= pace;
            Player.runAcceleration *= pace;
        }
    }
}
