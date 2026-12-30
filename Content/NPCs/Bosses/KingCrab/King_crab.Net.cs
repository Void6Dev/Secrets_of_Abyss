using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using SoADev.Common.Systems;

namespace SoADev.Content.NPCs.Bosses.KingCrab
{
    // МУЛЬТИПЛЕЕР. Бой решает сервер, клиент показывает его целым: доигрывает начатую стадию до удара
    // и берёт следующую с сервера (Common/Systems/StageSync.cs). Здесь — то, что StageSync спрашивает
    // о короле, и эффекты входа в стадии, которые выбирает только сервер: раньше они играли
    // на самом сервере, где их никто не видел.
    public partial class King_crab
    {
        private const int SoftTimerSlack = 8;         // меньше — это задержка сети, а не новое событие
        private const float RigTeleportSlack = 130f;  // за тик, сверх своей скорости: риг переносим, а не тянем
        private const float ClipCatchUpMax = 2f;      // во столько тиков за тик клип нагоняет таймер

        private StageSync _sync;
        public StageSync Sync => _sync ??= new StageSync(NPC, this);

        private float _clipDebt;       // на сколько клип отстал после прыжка таймера
        private Vector2 _drawnCenter;  // где туша была нарисована тиком раньше
        private CrabState _enteredState;
        private float _enteredSub;

        #region Что знает StageSync

        float IStagedNpc.StageRate { get => _actionTempo; set => _actionTempo = value; }
        float IStagedNpc.StageStep => ActionTempo;
        bool IStagedNpc.StageTimerLast => true;
        bool IStagedNpc.StageHidden => BurrowBuried;

        bool IStagedNpc.StageEndsByEvent => State switch
        {
            CrabState.JumpCrush or CrabState.CrownPounce => SubState == 1f,
            CrabState.Burrow => SubState == BurrowSubTravel || SubState >= BurrowSubErupt,
            CrabState.SandVolley => SubState == SandSubErupt,
            CrabState.RoyalAscent => SubState == AscentSubLaunch || SubState == AscentSubFall,
            CrabState.CourtDuel => SubState >= 2f,
            CrabState.Intro => SubState == IntroSubTravel || SubState == IntroSubErupt || SubState == IntroSubTossReach,
            CrabState.OceanRage => SubState == RageSubFlank || SubState == RageSubRam,
            _ => false,
        };

        bool IStagedNpc.StageNothingToFinish => State switch
        {
            CrabState.Scuttle or CrabState.Stagger or CrabState.CrownDon => true,
            CrabState.CourtDuel => SubState == 1f,
            CrabState.OceanRage => SubState == RageSubHunt,
            _ => false,
        };

        bool IStagedNpc.StageInterrupts(float state, float subState) => (CrabState)(int)state switch
        {
            CrabState.Dying or CrabState.Phase2Transition or CrabState.CrownCall or CrabState.CrownTaken => true,
            CrabState.CrushingGrip => subState == GripSubHold || subState == GripSubEscape, // схватил или упустил
            CrabState.OceanRage => subState == RageSubCalm,
            CrabState.CrownSnatch => subState is SnatchSubClash or SnatchSubFlung, // решилось на машине носителя
            CrabState.CrownDon => subState == DonSubLift,
            CrabState.Stagger => WarShieldJustBroke && State != CrabState.CrownCall, // там щит лопается по сценарию
            _ => false,
        };

        void IStagedNpc.FinishStage()
        {
            _timerStep += Timer; // отметки, до которых таймер не дошёл, тоже пройдены
            Timer = 0f;
            RunStage(Main.player[NPC.target]);
        }

        void IStagedNpc.StageAdopted() => OnStageEntered();

        void IStagedNpc.StageSkipped(float timer) => _clipDebt += timer;

        void IStagedNpc.VelocityCorrected(Vector2 delta)
        {
            _prevRootVelocity += delta;
            _prevVelocityX += delta.X;
        }

        float IStagedNpc.MergeStageData(float local, float server) => State switch
        {
            CrabState.CrownSnatch when SubState == SnatchSubClash => server, // номер игрока, и ноль — тоже игрок
            CrabState.BubbleVolley => local,       // счёт выстрелов у каждого свой: по нему только высота щелчка
            _ => server != 0f ? server : local,    // точка прыжка, выхода, захлопа
        };

        #endregion

        #region Тик

        // Стадия сыграна, следующую назовёт сервер: пара тиков без нового движения
        private void AwaitMotion()
        {
            if (NPC.noTileCollide && !_swimming)
            {
                NPC.velocity *= 0.85f;
                return;
            }
            ApplyGravity();
            Brake();
        }

        // Клип идёт с той же скоростью, что и таймер, и нагоняет его, если тот перескочил
        private float NetClipRate(float rate)
        {
            rate *= Sync.Pace;
            if (_clipDebt <= 0f)
                return rate;
            float extra = Math.Min(_clipDebt, ClipCatchUpMax);
            _clipDebt -= extra;
            return rate + extra;
        }

        private void ReceiveMotionFlags(int dropThrough, int flags)
        {
            if (Main.netMode != NetmodeID.MultiplayerClient)
                return;
            if (dropThrough > 0 && _dropThrough <= 0)
                _dropThrough = dropThrough;
            if ((flags & 1) != 0 && !_swimLeap)
            {
                _swimLeap = true;
                _swimming = false;
            }
            _burrowSkipClaws = (flags & 2) != 0;
        }

        // Счётчик тикает и здесь: опоздавший пакет не должен заводить его заново
        private static int SoftTimer(int local, int server) => Math.Abs(local - server) <= SoftTimerSlack ? local : server;

        // Тушу перенесло сетью дальше, чем она могла пройти: лапы и усики едут с ней, а не тянутся через пол-экрана
        private void FollowTeleport()
        {
            Vector2 jump = NPC.Center - _drawnCenter;
            _drawnCenter = NPC.Center;
            float limit = RigTeleportSlack + NPC.velocity.Length();
            if (Main.netMode != NetmodeID.MultiplayerClient || !_visualsTicked || jump.LengthSquared() < limit * limit)
                return;

            if (_legs != null)
            {
                foreach (Leg leg in _legs)
                {
                    leg.Hip += jump;
                    leg.Foot += jump;
                    leg.StepFrom += jump;
                    leg.StepTo += jump;
                }
            }
            _appendagesReady = false;
            _clawTrailCount[0] = _clawTrailCount[1] = 0;
            _wakeCount = 0;
        }

        #endregion

        #region Вход в стадию

        // Одинаково в одиночной игре и на клиенте, кто бы ни сменил стадию. Только то, что решает сервер:
        // у остальных стадий вход виден из их собственного AI
        private void OnStageEntered()
        {
            CrabState from = _enteredState;
            float fromSub = _enteredSub;
            _enteredState = State;
            _enteredSub = SubState;
            _clipDebt = 0f;

            if (State == CrabState.CourtDuel && SubState is 0f or CourtSubBreach)
                _burrowSurfaceY = 0f; // кромку, куда он нырнёт, найдёт на спуске
            if (Main.dedServ)
                return;
            // Ход между ложным и настоящим выходом длится тик, клиент его проскакивал — и второй выход шёл без кочки
            if (State == CrabState.Burrow && SubState is BurrowSubFeint or BurrowSubWarn)
                _swellSpawned = false;

            CrownHandEntered(); // борьба за корону (King_crab.CrownSnatch.cs)

            switch (State)
            {
                case CrabState.SandVolley when SubState == SandSubErupt:
                    EruptFromGround(new Vector2(NPC.Center.X, SurfaceAbove(NPC.Center.X, NPC.Center.Y)), breach: true);
                    break;

                case CrabState.Burrow or CrabState.CourtDuel when InWaterBreach:
                    WaterBreachFx();
                    break;

                case CrabState.CourtDuel when SubState == CourtSubBreach:
                    EruptFromGround(new Vector2(StateData, SurfaceAbove(StateData, NPC.Center.Y)), breach: true);
                    break;

                case CrabState.CourtDuel when SubState == CourtSubReturn:
                    SoundEngine.PlaySound(CrabSounds.KingBark with { Pitch = -0.5f, Volume = 0.55f }, Main.player[NPC.target].Center);
                    break;

                case CrabState.OceanRage when SubState == RageSubGrab:
                    SoundEngine.PlaySound(CrabSounds.KingClawSwing with { Pitch = -0.3f }, NPC.Center);
                    break;

                case CrabState.OceanRage when SubState == RageSubFlank:
                    SoundEngine.PlaySound(CrabSounds.KingClawSwing with { Pitch = -0.2f }, NPC.Center);
                    SpawnSandBurst(NPC.Bottom - new Vector2(80f, 8f), 160, 12, 16, 4f, 2f, 7f);
                    SpawnRageSparks(18);
                    break;

                case CrabState.OceanRage when SubState == RageSubCalm:
                    // Игрока отпускает его же машина, а конец ярости решил сервер
                    if (Main.netMode == NetmodeID.MultiplayerClient && from == CrabState.OceanRage && fromSub == RageSubGrab)
                        ShoveReleased(Main.player[NPC.target]);
                    SoundEngine.PlaySound(CrabSounds.KingInhale with { Pitch = -0.3f }, NPC.Center);
                    break;
            }
        }

        #endregion
    }
}
