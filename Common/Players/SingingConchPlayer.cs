using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Audio;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Content.Items.Weapons;

namespace SoADev.Common.Players
{
    // Поющая раковина: прицел, вдох и задержка дыхания.
    // Зажатая ЛКМ держит раковину у губ (SingingConch.UseStyle), здесь копится вдох. Ступени — каждые
    // StageTicks, полный за FullChargeTicks. Держал дольше BreathLimitTicks — удушье как у утопления
    // и тёмная виньетка по краям (BreathVignette). Ванильный запас воздуха не трогаем
    public class SingingConchPlayer : ModPlayer
    {
        public const int StageTicks = 55;
        public const int MaxStage = 3;
        public const int FullChargeTicks = StageTicks * MaxStage;   // 2,75 секунды
        public const int BreathLimitTicks = 35 * 60;

        // Как у ванильного утопления: −2 жизни раз в 7 тиков
        private const int SuffocateEvery = 7;
        private const int SuffocateDamage = 2;

        // Куда дуть. Игра для поднятого предмета (HoldUp) каждый тик обнуляет itemRotation до UseStyle,
        // поэтому прицел живёт здесь, а SingingConch.UseStyle возвращает его в itemRotation.
        // Угол без зеркала: вниз — положительный при любом направлении героя
        public float Aim;
        // Последний прицел, разосланный остальным (только у владельца)
        public float SentAim;

        // Тики вдоха в текущем использовании; 0 — не держит
        public int HoldTicks;

        // Ступень, с которой отпустили; живёт до конца использования
        public int ReleasedStage;

        private bool _heldThisTick;
        private int _suffocateTimer;

        public int Stage => Math.Min(HoldTicks / StageTicks, MaxStage);
        public bool Charging => HoldTicks > 0;
        public bool Suffocating => HoldTicks >= BreathLimitTicks;

        public void BeginUse()
        {
            HoldTicks = 0;
            ReleasedStage = 0;
        }

        // Ещё тик у губ. Возвращает true, если в этот тик взята новая ступень
        public bool Hold()
        {
            int before = Stage;
            HoldTicks++;
            _heldThisTick = true;
            return Stage > before;
        }

        public int Release()
        {
            ReleasedStage = Stage;
            HoldTicks = 0;
            return ReleasedStage;
        }

        // Новый прицел приходит в itemRotation: у владельца из Shoot, у остальных из сетевого
        // ShotAnimationAndSound. Забираем его до того, как игра обнулит поле
        public override bool PreItemCheck()
        {
            if (Player.itemAnimation > 0 && Player.itemRotation != 0f && Player.HeldItem.ModItem is SingingConch)
                Aim = Player.itemRotation;
            return true;
        }

        public override void PostUpdate()
        {
            // Использование оборвалось не отпусканием (смерть, сменили предмет) — вдох сброшен
            if (!_heldThisTick)
                HoldTicks = 0;
            _heldThisTick = false;

            if (Player.whoAmI == Main.myPlayer && Charging)
                HoldBreath();
        }

        // Свой таймер, ванильный запас воздуха не трогаем: пузырьки над головой мешали.
        // Кончился вдох — удушье как у утопления
        private void HoldBreath()
        {
            if (!Suffocating)
                return;

            if (HoldTicks == BreathLimitTicks)
                SoundEngine.PlaySound(SoundID.Drown, Player.Center);

            // Уже тонет по-ванильному — второй раз не бьём
            if (Player.breath <= 0 && Collision.DrownCollision(Player.position, Player.width, Player.height, Player.gravDir))
                return;

            Player.lifeRegenTime = 0f;
            if (++_suffocateTimer < SuffocateEvery)
                return;

            _suffocateTimer = 0;
            Player.statLife -= SuffocateDamage;
            if (Player.statLife <= 0)
            {
                Player.statLife = 0;
                Player.KillMe(PlayerDeathReason.ByOther(1), 10.0, 0);
            }
        }

        public override void OnRespawn()
        {
            HoldTicks = 0;
            ReleasedStage = 0;
        }
    }
}
