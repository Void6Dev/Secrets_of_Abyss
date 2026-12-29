using System;
using System.Collections.Generic;

namespace SoADev.Content.NPCs.Bosses.KingCrab
{
    // ОБУЧЕНИЕ ФАЗЫ 2. После свиты у короля сразу четыре новые атаки (три из них показываются уроком), и раньше они сыпались разом.
    // Теперь первый круг фазы 2 показывает их по одной: новая атака → знакомая → новая…
    // Новая идёт с телеграфом на 30% длиннее и без связок. Первым всегда прыжок: место
    // приземления видно и не двигается, читается без подготовки. Обучение кончается, когда
    // показаны все три (или король ушёл в агонию, или сработал предохранитель по числу атак).
    // Выбор — только сервер; флаг «эта атака — урок» шлётся по сети, от него зависит темп телеграфа.
    public partial class King_crab
    {
        private const float LessonTelegraphStretch = 1.3f;
        private const int LessonMaxAttacks = 12; // предохранитель: урок может долго не подходить по дистанции

        private static readonly CrabState[] LessonOrder =
        {
            CrabState.JumpCrush, CrabState.TideCall, CrabState.TsunamiClap,
        };
        // Захвата в уроках нет: он есть с фазы 1 и уже знаком
        // Рёва в уроках нет: ему нужны пузыри на арене, отдельно он почти не подходит и тянул бы обучение
        // до предохранителя. Он и так приходит связкой после залпа — это и есть его показ

        private readonly List<CrabState> _taught = new(); // сервер: какие атаки фазы 2 уже показаны
        private int _lessonAttacks;                        // сервер: сколько атак выбрано за обучение
        private bool _lessonAttack;                        // текущая атака показывается впервые (шлётся по сети)

        private bool Teaching => Phase2 && !Desperate && _lessonAttacks < LessonMaxAttacks
            && _taught.Count < LessonOrder.Length;

        // Выбор атаки на время обучения. false — обычный выбор по мешку
        private bool TryPickLesson(float dist, out CrabState pick)
        {
            pick = CrabState.Scuttle;
            if (!Teaching)
                return false;
            _lessonAttacks++;

            // После урока — знакомая атака, чтобы новую было с чем сравнить
            if (!_lessonAttack)
            {
                foreach (CrabState attack in LessonOrder)
                {
                    if (!_taught.Contains(attack) && AttackReady(attack, dist))
                    {
                        pick = attack;
                        return true;
                    }
                }
            }

            Span<CrabState> ready = stackalloc CrabState[Phase1Attacks.Length + LessonOrder.Length];
            int count = 0;
            foreach (CrabState attack in Phase1Attacks)
            {
                if (attack != _lastAttack && AttackReady(attack, dist))
                    ready[count++] = attack;
            }
            foreach (CrabState attack in _taught)
            {
                if (attack != _lastAttack && AttackReady(attack, dist))
                    ready[count++] = attack;
            }
            if (count == 0)
                return false;
            pick = ready[Terraria.Main.rand.Next(count)];
            return true;
        }

        // На входе в атаку: отмечаем урок до того, как атака попадёт в список показанных
        private void MarkLesson(CrabState next)
        {
            _lessonAttack = Teaching && Array.IndexOf(LessonOrder, next) >= 0 && !_taught.Contains(next);
            if (_lessonAttack)
                _taught.Add(next);
        }

        // Урок читается дольше: телеграф идёт медленнее, вместе с ним и клип
        private float LessonTelegraphScale => _lessonAttack ? 1f / LessonTelegraphStretch : 1f;
    }
}
