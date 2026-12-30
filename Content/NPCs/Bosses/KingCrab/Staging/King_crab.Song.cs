using System;
using Terraria;
using Terraria.ID;
using Cue = SoADev.Content.NPCs.Bosses.KingCrab.KingCrabScore.Cue;

namespace SoADev.Content.NPCs.Bosses.KingCrab
{
    // Бой и его музыка (KingCrabMusic). Почти все смены частей назначает сцена, и о них известно заранее: до рёва,
    // до выхода из-под земли и до конца волны — остаток Timer. Две начинает сам король — свиту и борьбу за корону:
    // их он придерживает до тактовой черты (AwaitBar), меньше двух секунд, и всё это время просто ходит.
    // Решает сервер; клиенту едет только счётчик _songIn.
    public partial class King_crab
    {
        private const int SongLeast = 20;           // раньше не успеть: у музыки в очереди уже лежит 0,2 с звука
        private const byte SongIdle = byte.MaxValue;

        private byte _songIn = SongIdle;            // тиков до назначенной смены; SongIdle — не назначена
        private bool _songWar;                      // назначена борьба за корону, а не свита
        private Cue _songCue;                       // что звучало тиком раньше
        private bool _songDuel;                     // свита уже вышла: без этого клиент, ждущий стадию с сервера, счёл бы бой с ней законченным

        private bool SongCalled => _songIn != SongIdle;

        // Только сервер или одиночная игра. true — черта, можно начинать; до неё атак не будет
        private bool AwaitBar(bool war)
        {
            if (!SongCalled)
            {
                _songWar = war;
                _songIn = (byte)Math.Min(KingCrabMusic.ToBar(SongLeast), SongIdle - 1);
                NPC.netUpdate = true;
            }
            if (_songIn == 0)
                return true;
            Timer = Math.Max(Timer, _songIn + 1f);
            return false;
        }

        // Каждый тик, до хода
        private void ConductSong()
        {
            if (SongCalled && _songIn > 0)
                _songIn--;
            if (State is CrabState.Phase2Transition or CrabState.CrownCall)
                _songIn = SongIdle;                 // началась
            _songDuel |= State == CrabState.CourtDuel;
            Cue cue = SongCue(out float since);
            _songCue = cue;
            KingCrabMusic.Play(cue, since);
            if (Main.dedServ)
                return;
            Music = KingCrabMusic.Slot;
            // Дальше 5000 px ваниль музыку босса не играет — и послесловие там ни к чему
            if (cue == Cue.Death && since >= 0f && Main.LocalPlayer.DistanceSQ(NPC.Center) < 5000f * 5000f)
                KingCrabMusic.KeepDeath((int)since);
        }

        // Какая часть звучит и сколько тиков прошло с её события; меньше нуля — столько до него осталось
        private Cue SongCue(out float since)
        {
            since = Timer * -1f;
            switch (State)
            {
                case CrabState.Dying:
                    since = DeathElapsed;
                    return Cue.Death;
                case CrabState.CrownTaken:
                    return Cue.Death;
                case CrabState.Intro when SubState == IntroSubTravel:
                    since = 0f;
                    return Cue.Crawl;
                case CrabState.Intro when SubState == IntroSubCrown:
                    return Cue.Arrive;
                case CrabState.Intro when SubState == IntroSubRoar:
                    return Cue.Shore;
                case CrabState.Intro:
                    since = 0f;
                    return Cue.Arrive;
                case CrabState.CrownCall:
                    since = WarCallTicks - Timer;
                    return Cue.CrownWar;
                case CrabState.Phase2Transition:
                    since = Phase2TransitionTicks - Timer;
                    return Cue.Court;
                case CrabState.CourtDuel when SubState == CourtSubReturn:
                    return Cue.Storm;
            }

            if (SongCalled)
            {
                since = -_songIn;
                return _songWar ? Cue.CrownWar : Cue.Court;
            }
            since = 0f;
            if (InCrownWar)
            {
                since = WarCallTicks;
                return Cue.CrownWar;
            }
            // Выныривает посреди боя свиты и уходит обратно — это ещё её часть
            if (State == CrabState.CourtDuel && (SubState < CourtSubReturn || SubState is CourtSubBreachWarn or CourtSubBreach))
            {
                since = Phase2TransitionTicks;
                return Cue.Court;
            }
            if (_songCue == Cue.Court && !_songDuel)
                return Cue.Court;
            return _phase2Announced ? Cue.Storm : Cue.Shore;
        }
    }
}
