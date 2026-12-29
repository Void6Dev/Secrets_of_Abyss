using System;
using Terraria;
using Terraria.ModLoader;
using SoADev.Content.Buffs;
using SoADev.Content.Items.Weapons;

namespace SoADev.Content.Projectiles
{
    // Общее для всех паладинов одного хозяина: в какую сторону идёт строй, общий шаг марша
    // и перезарядка «Боевого рога» (ПКМ раковины). Строй обновляется у всех клиентов из синхронных
    // скорости и направления хозяина, поэтому у всех одинаковый.
    // Перезарядка — дебафф HornWinded (таймер в панели баффов); в последние полсекунды к герою
    // стягиваются капли, в конце — вспышка готовности (CrabPaladinConchFx.HornReady)
    public class CrabPaladinPlayer : ModPlayer
    {
        public const int HornCooldownTicks = 15 * 60;

        // Куда идёт строй: паладины стоят и шагают с другой стороны, за спиной
        public int MarchDir = 1;
        // Общий счётчик шага: все крабы в строю переставляют ноги в такт
        public double MarchCounter;
        // Рог готов: над головой всплывает раковина (CrabPaladinHornReadyLayer)
        public const int ReadyFlashTicks = 42;
        public int ReadyFlash;

        private int _turnTicks;
        private bool _wasWinded;
        private const float MovingSpeed = 1f;
        private const int TurnWhileMoving = 18;   // столько идёт в другую сторону — строй разворачивается
        private const int TurnWhileStanding = 75; // стоит лицом в другую сторону — тоже, но не от каждого выстрела

        public bool HornReady => !Player.HasBuff<HornWinded>();

        public void StartHornCooldown() => Player.AddBuff(ModContent.BuffType<HornWinded>(), HornCooldownTicks);

        public override void PostUpdate()
        {
            if (ReadyFlash > 0)
                ReadyFlash--;
            UpdateHornCooldown();

            float vx = Player.velocity.X;
            bool moving = Math.Abs(vx) > MovingSpeed;
            int wanted = moving ? Math.Sign(vx) : Player.direction;
            if (wanted != MarchDir)
            {
                _turnTicks++;
                if (_turnTicks > (moving ? TurnWhileMoving : TurnWhileStanding))
                {
                    MarchDir = wanted;
                    _turnTicks = 0;
                }
            }
            else
            {
                _turnTicks = 0;
            }

            MarchCounter += Math.Abs(vx) / CrabPaladinMinion.WalkAnimSpeed;
        }

        private void UpdateHornCooldown()
        {
            int index = Player.FindBuffIndex(ModContent.BuffType<HornWinded>());
            bool winded = index >= 0;
            if (winded)
                CrabPaladinConchFx.Recharging(Player, Player.buffTime[index]);
            // Дебафф снялся сам (истёк), а не со смертью
            else if (_wasWinded && !Player.dead)
                CrabPaladinConchFx.HornReady(Player);
            _wasWinded = winded;
        }
    }
}
