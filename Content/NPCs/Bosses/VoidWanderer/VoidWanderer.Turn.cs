using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ModLoader;
using SoADev.Common.Systems.CloakArena;

namespace SoADev.Content.NPCs.Bosses
{
    // Смена частей боя под музыку: мешок накрывает, выпускает, лестница падает и прощание начинается
    // ровно на первой доле музыкальной фразы.
    //   1) Здоровье подошло к концу части (EndSoft) — удары вязнут, а ниже EndLife оно не опускается.
    //   2) Доделав атаку, он узнаёт у песни, когда начнётся следующая фраза (PlanTurn), и до неё мечется
    //      рывками: сколько влезет, столько и будет (AwaitTurn). На лестнице просто дерётся дальше.
    //      С Полярной звезды он уходит без рывков: её последняя доля и есть граница фразы (.Pole.cs).
    //   3) За TurnCall тиков о смене узнаёт музыка (_turnCalled): у неё в очереди уже лежит 0,2 с звука,
    //      а подводка к новой части начинается за такт до смены.
    // Фраза — PhraseBars такта, меньше шести секунд; перед прощанием — LastBars, меньше трёх.
    // Решает сервер. Одиночная игра слушает саму песню, сервер считает её по тикам (WandererMusic.ToPhrase).
    public partial class VoidWanderer
    {
        private const int PhraseBars = 4, LastBars = 2;
        private const int TurnCall = 108, TurnLeast = 30;
        private const int TurnShift = 90;           // песня ушла от тиков (пауза, рывок кадров) — ищем фразу заново в этих пределах
        private const int TurnBreath = 22, TurnRest = 40;   // шагает перед рывком и перед самой сменой
        private const int TurnChain = 1;            // рывков следом за первым

        // Доли здоровья: сколько до конца части можно не добивать, где удары начинают вязнуть и что от них остаётся
        private const float EndNear = 0.015f, EndSoft = 0.03f, EndGrip = 0.1f;
        private const float SpentEnd = 0.04f;       // под конец: до лестницы он доживёт
        private const float LastEnd = 0.01f, LastNear = 0.02f, LastSoft = 0.06f;    // на лестнице — доли от _startLife

        private int _turnIn;                        // тиков до смены части; 0 — не назначена
        private bool _turnCalled;                   // музыка уже знает, назад дороги нет

        // Ниже этого здоровье в этой части боя не опускается
        private float EndLife => State == EState.Ladder ? _startLife * LastEnd : NPC.lifeMax * Stage switch
        {
            EStage.Road => SwallowLife,
            EStage.Cloak => ReleaseLife,
            _ => SpentEnd,
        };

        // Какая часть боя на очереди; Walk — ещё рано. Только сервер
        private EState NextPart
        {
            get
            {
                float life = NPC.life / (float)NPC.lifeMax;
                return Stage switch
                {
                    EStage.Road => life <= SwallowLife + EndNear ? EState.Swallow : EState.Walk,
                    EStage.Cloak => life <= ReleaseLife + EndNear ? EState.Release : EState.Walk,
                    _ => _poleDone && life <= ReleaseLife ? EState.Ladder : EState.Walk,      // мимо Полярной звезды не пройти
                };
            }
        }

        private bool TurnDue => _turnCalled && _turnIn <= 0;

        private void PlanTurn()
        {
            _turnIn = WandererMusic.ToPhrase(State == EState.Ladder ? LastBars : PhraseBars, TurnCall);
            NPC.netUpdate = true;
        }

        private void ForgetTurn()
        {
            _turnIn = 0;
            _turnCalled = false;
        }

        // Каждый тик, до хода
        private void TickTurn()
        {
            if (_turnIn <= 0)
                return;
            _turnIn--;
            if (!Server || _turnCalled)
                return;
            int bars = State == EState.Ladder ? LastBars : PhraseBars;
            if (_turnIn > TurnCall)
                _turnIn = WandererMusic.ToPhrase(bars, Math.Max(TurnLeast, _turnIn - TurnShift));
            if (_turnIn > TurnCall)
                return;

            NPC.netUpdate = true;
            if (State == EState.Dash && (_chain > 0 || DashEnd - Timer >= _turnIn))
                _turnIn = WandererMusic.ToPhrase(bars, _turnIn + TurnCall);     // не добежит: следующая фраза
            else if (State != EState.Ladder && Stage == EStage.Road && !CloakArenaSystem.TryOpen(Target.Center))
                NoArena();
            else
                _turnCalled = true;
        }

        // Негде развернуть мешок (небо застроено) — бой идёт дальше без него
        private void NoArena()
        {
            ForgetTurn();
            Stage = EStage.Spent;
            NPC.netUpdate = true;
        }

        // Шагает, а часть боя уже кончилась. Только сервер
        private void AwaitTurn(Player target, EState part)
        {
            if (TurnDue || _queued != EState.Walk)      // заказанная командой атака фразы не ждёт
            {
                ChangePart(target, part);
                return;
            }
            if (_turnIn == 0)
                PlanTurn();
            int room = _turnIn - TurnRest - DashEnd;
            if (_turnCalled || room < 0 || Timer < TurnBreath || target.dead || NPC.Distance(target.Center) > CatchUpFrom)
                return;
            _chain = Math.Min(TurnChain, room / (DashLink - DashAgainStart));
            Enter(EState.Dash);
        }

        private void ChangePart(Player target, EState part)
        {
            if (part == EState.Swallow && !CloakArenaSystem.TryOpen(target.Center))
            {
                NoArena();
                return;
            }
            if (part != EState.Ladder)
                NPC.life = Math.Min(NPC.life, (int)EndLife);
            Enter(part);
        }

        // --- Удары под конец части ---

        private void HoldEnd(ref NPC.HitModifiers modifiers)
        {
            float left = NPC.life - EndLife, soft = State == EState.Ladder ? _startLife * LastSoft : NPC.lifeMax * EndSoft;
            modifiers.FinalDamage *= MathHelper.Lerp(EndGrip, 1f, Ramp(left, 0f, soft));
            modifiers.SetMaxDamage(Math.Max(1, (int)left));
        }

        // Яд и огонь идут мимо ModifyIncomingHit
        public override void UpdateLifeRegen(ref int damage)
        {
            if (NPC.lifeRegen < 0 && NPC.life <= EndLife)
                NPC.lifeRegen = 0;
        }
    }
}
