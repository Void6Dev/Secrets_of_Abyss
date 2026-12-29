using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ModLoader;
using SoADev.Common.UI;

namespace SoADev.Content.NPCs.Bosses
{
    // Темп боя. Чем меньше у него здоровья в этой части боя, тем короче передышки и длиннее связки:
    //   передышка — сколько он шагает рядом до следующей атаки (Breath);
    //   связка    — рывки подряд: проскочил, развернулся и сразу обратно (Chain);
    //   с ходу    — после атаки рывок без передышки, чем жарче, тем чаще.
    // Короче становятся только паузы. Замах, вспышка и звук перед ударом длятся столько же, сколько и в начале боя;
    // у повторного рывка замах DashWindup - DashAgainStart.
    // Решает сервер: остальные узнают об этом по сменам состояния.
    public partial class VoidWanderer
    {
        private const float BreathRoad = 56f, BreathRoadHot = 32f;
        private const float BreathCloak = 46f, BreathCloakHot = 26f;
        private const int BreathFirst = 12;         // только что появился, и имя уже ушло с экрана (.Intro.cs)
        private const int BreathRest = 64;          // после солнца: дух переводят оба
        private const int BreathSpent = 20;         // под конец: полюс и лестница идут друг за другом
        private const int BreathNone = 6;           // с ходу
        private const int DashAgainStart = 10;      // повторный рывок: 12 тиков целится и 18 держит замах
        private const float DoubleDashLife = 0.85f; // с этой доли здоровья рывков бывает два
        private const float TripleDashHeat = 0.4f;  // внутри мешка с такого накала — три

        private int _breath = BreathFirst;
        private int _chain;                         // сколько рывков осталось в связке

        // Накал: 0 в начале части боя, 1 — в её конце
        private float Heat
        {
            get
            {
                float life = NPC.life / (float)NPC.lifeMax;
                return Stage switch
                {
                    EStage.Road => Ramp(1f - life, 0f, 1f - SwallowLife),
                    EStage.Cloak => Ramp(1f - life, 1f - SwallowLife, 1f - ReleaseLife),
                    _ => 1f,
                };
            }
        }

        // Зовётся из Enter, только сервер: сколько он будет шагать после того, чем был занят
        private void PlanBreath(EState after)
        {
            if (Stage == EStage.Spent)
                _breath = BreathSpent;
            else if (after == EState.Arrive)
                _breath = IntroSlam + BossIntro.LengthTicks(IntroBrief) - ArriveTicks + BreathFirst;
            else if (after == EState.Sun)
                _breath = BreathRest;
            else if (_dashNext || after is EState.Dazed or EState.Swallow || Main.rand.NextFloat() > Heat * 0.6f)
                _breath = (int)(InCloak ? MathHelper.Lerp(BreathCloak, BreathCloakHot, Heat) : MathHelper.Lerp(BreathRoad, BreathRoadHot, Heat));
            else
                _breath = BreathNone;       // дальше по очереди рывок
        }

        // Сколько рывков последует за первым
        private void PlanChain()
        {
            _chain = 0;
            if (InCloak)
                _chain = Heat >= TripleDashHeat && Main.rand.NextBool() ? 2 : 1;
            else if (Stage == EStage.Road && NPC.life <= NPC.lifeMax * DoubleDashLife)
                _chain = 1;
        }

        // Бежит дальше: из торможения сразу в новый замах. Только сервер
        private bool ChainDash(Player target)
        {
            if (_chain <= 0 || _turnIn == 0 && NextPart != EState.Walk || target.dead || NPC.Distance(target.Center) > CatchUpFrom)
            {
                _chain = 0;
                return false;
            }
            _chain--;
            Enter(EState.Dash, DashAgainStart);
            return true;
        }
    }
}
