using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.ModLoader;
using Terraria.GameContent;
using ReLogic.Utilities;
using Terraria.Audio;
using Terraria.ID;
using SoADev.Common.Graphics;
using SoADev.Common.Graphics.Animation;
using SoADev.Content.Projectiles;

namespace SoADev.Content.NPCs.Bosses.KingCrab
{
    // Рантайм кейфреймовой анимации Короля-краба. Сами клипы — в King_crab.Clips.cs.
    //
    // Здесь живёт всё, что клипами не выражается:
    //   • выбор базового клипа по стейту И ПОДСТАДИИ (recover-стадии больше не держат
    //     замороженный кадр);
    //   • hit-stop как ПАУЗА ПРОИГРЫВАНИЯ (NPC.velocity и Timer не трогаются — иначе
    //     рассинхрон позиции в мультиплеере);
    //   • диспетчер меток клипов: звук/пыль/тряска ровно в кадр удара;
    //   • вторичная физика — пружина короны, крен тела от ускорения, отставание запястий;
    //   • дыхание с периодами, не совпадающими ни с одним клипом;
    //   • цвет глаз от типа угрозы и взгляд, следящий за игроком.
    //
    // Чистая косметика: тикается в PreDraw на клиентах из синхронизированного состояния,
    // по сети ничего не шлёт и ai[] не тратит.
    public partial class King_crab
    {
        private const string LayerBody = "body";            // Aux = поза squash & stretch (-1..1)
        private const string LayerCrown = "crown";          // Aux = добавка свечения
        private const string LayerClawFront = "claw_front";  // активная клешня; Aux = раскрытие пинцера
        private const string LayerClawBack = "claw_back";
        private const string LayerLegs = "legs";            // Offset = сдвиг стойки; Aux = ширина; Aux2 = стоп шагов
        private const string LayerEyes = "eyes";            // Aux = сила свечения (0..1)
        private const string LayerJaw = "jaw";              // Aux = раскрытие пасти (0..1)

        private const float AnimIntensity = 1f;   // общий множитель силы всех клипов (крути тут)
        private const int HurtClipCooldown = 20;  // не дёргаем «hurt» чаще, чем раз в треть секунды
        // Итоговая поза догоняет цель с этой долей за тик: гасит скачки на стыках клипов,
        // которые не закрывает кроссфейд. 1 — выключено; меньше 0.4 — вялые удары
        private const float PoseSmoothing = 0.55f;

        // ---------- РАЗВОРОТ ----------
        // Настоящий поворот корпуса — в King_crab.Physique.cs (YawRaw)

        // ---------- HIT-STOP ----------
        private const int HitStopCap = 10;        // предохранитель: дольше поза стоять не должна

        // ---------- ВТОРИЧНАЯ ФИЗИКА ----------
        private const float CrownSpringK = 0.28f;      // жёсткость пружины короны
        private const float CrownSpringDamp = 0.22f;   // и её демпфирование
        private const float CrownSpringDrive = 0.02f;  // вклад горизонтального ускорения тела
        private const float CrownSpringMax = 0.3f;     // предел отклонения (рад)
        private const float CrownSpeedSway = 0.06f;    // доп. мотание короны от скорости хода
        private const int ClawShakeTicks = 6;          // дрожь клешни после тяжёлого удара
        private const float ClawShakeAmp = 2.5f;
        private const int HurtCrownTiltTicks = 20;     // сбитая корона выправляется не сразу
        private const float HurtCrownTiltAmount = 0.35f;

        // ---------- ДЫХАНИЕ ----------
        // Периоды нарочно взаимно непериодичные и не равные длине ни одного клипа:
        // рисунок движения не повторяется точно, и стойка перестаёт читаться циклом.
        private const float BreathBodyPeriod = 77f;
        private const float BreathClawPeriod = 76f;
        private const float BreathCrownPeriod = 113f;
        private const float BreathBodyAmp = 0.008f;    // сознательно незаметно, подсознательно заметно

        // ---------- НЕРЕГУЛЯРНЫЕ ЖЕСТЫ ----------
        private const int IdleTwitchMin = 150;
        private const int IdleTwitchMax = 300;
        private const int ProudFlourishMin = 200;
        private const int ProudFlourishMax = 300;

        // ---------- ПОРОГИ ВЫБОРА КЛИПА ----------
        private const float WalkClipEnterSpeed = 0.75f; // гистерезис: на одном пороге клип дёргался
        private const float WalkClipExitSpeed = 0.3f;   // туда-обратно каждые пару тиков

        private AnimPlayer _anim;
        private int _lastLife;
        private int _lastSpriteDir;
        private int _prevRageTimer;
        private int _hurtClipCooldown;
        private int _lastHurtAmount;   // сколько сняли последним попаданием — выбор градации hurt
        private int _animHitStop;      // тиков, на которые поза замерла

        // Ключ стадии: пока он не меняется, Play() на том же имени — no-op (и это правильно).
        // Как только меняется — клип перезапускается, даже если имя то же (второй вал TideCall).
        private int _stageKey;
        private bool _walkClipActive;

        private float _eyesGlow;       // итог тика: база от фазы/ярости + канал Aux слоя eyes
        private Color _eyesColor = new(255, 75, 30);
        private Vector2 _eyesLook;

        private float _crownSpring;
        private float _crownSpringVel;
        private float _prevVelocityX;
        private float _bodyAccelX;
        private int _clawShake;
        private int _hurtCrownTilt;

        private float _breathBody;
        private float _breathClaw;
        private float _breathCrown;
        private float _calmness;       // 1 — король ничем не занят, 0 — в атаке

        private int _idleTwitchTimer;
        private int _proudFlourishTimer;
        private int _p2QuakeStep;      // номер толчка в тряске перехода: гул нарастает
        private bool _desperateSeen;   // такт агонии уже отыгран
        private float _phase2Aura;     // 0..1: аура фазы 2 разгорается, а не вспыхивает скачком
        private float _crownGaze;      // доворот корпуса к упавшей короне
        private float _prevSquash;     // для скрипа панциря на резких сменах деформации
        private int _creakCooldown;

        // --- Публичное API для боевой логики ---

        // Ручной запуск клипа: once = реакция поверх базы, иначе смена базового клипа
        public void PlayClip(string name, bool once = false)
        {
            _anim ??= BuildAnimPlayer();
            if (once)
                _anim.PlayOnce(name);
            else
                _anim.Play(name);
        }

        // Полл метки времени из клипа. Основной путь теперь — колбэк OnAnimEvent,
        // полл остался для боевых мест, которым удобнее спросить самим.
        public bool ConsumeAnimEvent(string name) => _anim?.ConsumeEvent(name) ?? false;

        // Заморозка позы на N тиков. Только скорость проигрывания анимации на клиенте:
        // детерминирована от синхронизированного Timer, SendExtraAI трогать не нужно.
        private void HitStop(int ticks)
        {
            if (Main.dedServ)
                return;
            _animHitStop = Math.Min(HitStopCap, Math.Max(_animHitStop, ticks));
            // Тяжёлый удар толкает и зум — короткий наезд в такт стоп-кадру
            if (ticks >= 4 && LocalPlayerInFight())
                CameraFocusFx.ZoomPunch(ticks * ZoomPunchPerHitStop);
        }

        // Стоп-кадр от удара ИГРОКА. Timer атаки его не ждёт, и клип приходил к концу замаха позже AI:
        // метка удара (пыль, вспышка, тряска) не успевала сработать. Если метка ещё впереди, клип потом
        // нагоняет Timer, а в последние тики стадии, когда нагонять уже некогда, поза не замирает
        private const float ReactionStopGuard = 14f;

        private void ReactionHitStop(int ticks)
        {
            if (Main.dedServ)
                return;
            if (ClipMarkAhead())
            {
                if (Timer <= ReactionStopGuard)
                    return;
                _clipDebt += ticks * BaseClipRate * Sync.Pace;
            }
            HitStop(ticks);
        }

        private bool ClipMarkAhead()
        {
            if (_anim.Current is not { Loop: false } clip)
                return false;
            foreach ((float time, string _) in clip.Events)
            {
                if (time > _anim.Time)
                    return true;
            }
            return false;
        }

        // --- Тик анимации (первым делом в PreDraw) ---

        private void UpdateAnimation()
        {
            _anim ??= BuildAnimPlayer();
            if (Main.gamePaused)
                return;

            // Стоп-кадр лаборатории рига (только dev-сборка): замирает вся анимация, вместе с пружинами
            bool frozen = false;
            DevAnimFreeze(ref frozen);
            if (frozen)
                return;

            UpdateAnimTimers();
            TriggerAnimReactions();

            // Hit-stop: поза стоит, но всё остальное (таймеры, пружины, частицы) продолжает жить
            if (_animHitStop > 0)
            {
                _animHitStop--;
            }
            else
            {
                string clip = DesiredBaseClip();
                bool stageChanged = RefreshStageKey();
                float rate = ClipRate(); // клип атаки идёт в темпе её Timer'а — удар в кадр удара; смерть — замедленно
                DevAnimOverride(ref clip, ref stageChanged, ref rate); // поза из лаборатории рига (dev-сборка)
                _anim.Play(clip, restart: stageChanged, fade: ClipFade(clip));
                _anim.Update(rate);
            }

            UpdateBreathing();
            UpdateRageBody();
            UpdatePhysique();
            UpdateCrownSpring();
            UpdateEyes();
            UpdateTelegraphHum();
        }

        // Низкочастотный гул под КАЖДЫМ телеграфом длиннее 40 тиков: подсознательно сообщает
        // «сейчас будет тяжело» и громкостью работает индикатором прогресса.
        // Петля, а не очередь: раньше это был одиночный Item21 раз в 14 тиков — бульканье
        // вместо гула. Пока нет своего набора звуков — дрон напряжения из эмбиента Бездны
        // (на пляже он не звучит, не спорит)
        private static readonly SoundStyle TelegraphHum = new("SoADev/Assets/Sounds/Tide/TideAbyss")
        {
            IsLooped = true, Pitch = -0.45f, MaxInstances = 1,
        };
        private const float HumMaxVolume = 0.55f;
        private const float HumFade = 1f / 12f;

        private SlotId _humSlot = SlotId.Invalid;
        private float _humLevel;
        private float _humTarget;
        private float _humProgress;

        private void UpdateTelegraphHum()
        {
            if (Main.dedServ)
                return;

            bool longTelegraph = State switch
            {
                CrabState.ClawSweep => SubState == 0f,
                CrabState.CrushingGrip => SubState == 0f,
                CrabState.TideCall => true,
                CrabState.TsunamiClap => SubState == 0f,
                CrabState.RoyalRoar => true,
                CrabState.ClawSlam => SubState == 0f,
                CrabState.Burrow => SubState == BurrowSubPrep,
                CrabState.SandVolley => SubState == 0f,
                CrabState.RoyalAscent => SubState == AscentSubCrouch,
                _ => false,
            };

            if (longTelegraph)
            {
                _humProgress = MathHelper.Clamp(1f - Timer / Math.Max(1f, AttackDuration(State)), 0f, 1f);
            }
            _humTarget = longTelegraph ? 0.25f + 0.75f * _humProgress : 0f;
            _humLevel = _humLevel < _humTarget ? Math.Min(_humLevel + HumFade, _humTarget)
                                               : Math.Max(_humLevel - HumFade, _humTarget);

            if (_humLevel > 0.001f && !SoundEngine.TryGetActiveSound(_humSlot, out _))
                _humSlot = SoundEngine.PlaySound(TelegraphHum, NPC.Center, KeepHum);
        }

        // Громкость и высота — каждый кадр из колбэка; гул нарастает и чуть поднимается к развязке
        private bool KeepHum(ActiveSound sound)
        {
            sound.Position = NPC.Center;
            sound.Volume = _humLevel * HumMaxVolume;
            sound.Pitch = TelegraphHum.Pitch + 0.25f * _humProgress;
            return _humLevel > 0.001f && NPC.active && !Main.gameMenu;
        }

        // Тинт, виньетка, десатурация — полноэкранных фильтров, меняющих яркость кадра, у босса
        // НЕТ намеренно: бой должен идти на неизменно светлом экране. Единственное исключение —
        // волна-преломление RoarShockwaveFx на самых тяжёлых ударах (ScreenWave в
        // King_crab.Particles.cs): она только сдвигает пиксели кадра, не затемняя его.

        private void UpdateAnimTimers()
        {
            if (_hurtClipCooldown > 0) _hurtClipCooldown--;
            _stepVisualLift *= StepVisualDecay;
            if (_clawShake > 0) _clawShake--;
            if (_hurtCrownTilt > 0) _hurtCrownTilt--;
            if (_idleTwitchTimer > 0) _idleTwitchTimer--;
            if (_proudFlourishTimer > 0) _proudFlourishTimer--;

            if (_creakCooldown > 0) _creakCooldown--;

            _bodyAccelX = NPC.velocity.X - _prevVelocityX;
            _prevVelocityX = NPC.velocity.X;

            // Аура фазы 2 разгорается 40 тиков: раньше Phase2 переключался мгновенно по HP,
            // и аура вспыхивала скачком посреди боя
            _phase2Aura = MathHelper.Clamp(_phase2Aura + (Phase2 ? 1f / 40f : -1f / 40f), 0f, 1f);

            // Король следит за своей короной: пока она лежит на песке, корпус доворачивается к ней
            float gazeTarget = 0f;
            if (_crownMode == CrownMode.Landed)
                gazeTarget = MathHelper.Clamp((_crownPos.X - NPC.Center.X) / 400f, -1f, 1f) * 0.05f;
            _crownGaze = MathHelper.Lerp(_crownGaze, gazeTarget, 0.05f);

            // Скрип панциря на резкой смене деформации — редкий и тихий
            float squashDelta = Math.Abs(_bodySquash - _prevSquash);
            _prevSquash = _bodySquash;
            if (squashDelta > 0.12f && _creakCooldown <= 0 && !Main.dedServ && Main.rand.NextBool(3))
            {
                _creakCooldown = 45;
                SoundEngine.PlaySound(SoundID.Item50 with { Volume = 0.18f, Pitch = -0.9f }, NPC.Center);
            }

            // «Спокойствие» гасит идловую мелочёвку в атаках: дыхание клешней и короны
            bool calm = State == CrabState.Scuttle && _rageTimer <= 0;
            _calmness = MathHelper.Lerp(_calmness, calm ? 1f : 0f, 0.08f);
        }

        // Реакции — детерминированно из синхронизированного состояния, без своего неткода
        private void TriggerAnimReactions()
        {
            if (_lastSpriteDir != 0 && NPC.spriteDirection != _lastSpriteDir && State != CrabState.Dying)
                OnTurnAround();
            _lastSpriteDir = NPC.spriteDirection;

            // phase2_transition теперь БАЗОВЫЙ клип стейта Phase2Transition, а не реакция
            // поверх боевого: бой на это время встаёт на паузу (см. BeginPhase2Transition)

            if (_rageTimer > 0 && _prevRageTimer <= 0)
                _anim.PlayOnce("rage");

            // Агония (25%) раньше отмечалась только погодой. Теперь — такт без паузы боя:
            // корона копит заряд, в неё бьёт молния — вздрагивает, корона вспыхивает и сбивается, рёв
            if (Desperate && !_desperateSeen && State is not (CrabState.Dying or CrabState.Intro))
            {
                _desperateSeen = true;
                BeginAgonyCharge(); // такт отыграет вместе с молнией (King_crab.CrownRod.cs)
            }
            _prevRageTimer = _rageTimer;

            // Градация урона: попадание на 5 и на 44 больше не выглядят одинаково
            if (_lastLife > 0 && NPC.life < _lastLife && _hurtClipCooldown <= 0
                && State != CrabState.Dying && _rageTimer <= 0
                && !_anim.IsPlaying("roar_release")) // рёв не обрываем: его волна и пыль висят на метке клипа
            {
                int taken = Math.Max(_lastHurtAmount, _lastLife - NPC.life);
                if (taken >= CrownCareDamage)
                {
                    _anim.PlayOnce("hurt_heavy");
                    _hurtCrownTilt = HurtCrownTiltTicks;
                    _clawShake = ClawShakeTicks;
                }
                else if (taken >= CrownCareDamage / 3)
                {
                    _anim.PlayOnce("hurt");
                }
                else
                {
                    _anim.PlayOnce("hurt_light");
                }
                _hurtClipCooldown = HurtClipCooldown;
            }
            _lastLife = NPC.life;
            _lastHurtAmount = 0;

            // Нерегулярные жесты: щелчок пинцера в покое и «королевский флориш» в гордой позе.
            // Именно нерегулярность — иначе оба читаются циклом.
            if (_calmness > 0.6f && Math.Abs(NPC.velocity.X) < 0.5f)
            {
                if (_idleTwitchTimer <= 0)
                {
                    _idleTwitchTimer = Main.rand.Next(IdleTwitchMin, IdleTwitchMax);
                    if (!_proudPose)
                        _anim.PlayOnce("idle_twitch");
                }
                if (_proudPose && _proudFlourishTimer <= 0)
                {
                    _proudFlourishTimer = Main.rand.Next(ProudFlourishMin, ProudFlourishMax);
                    _anim.PlayOnce("proud_flourish");
                }
            }
        }

        // Ключ стадии для рестарта клипа. StateData включаем ТОЛЬКО для TideCall: там он
        // отмечает второй вал в агонии. В BubbleVolley тот же слот считает выстрелы —
        // клип рестартовал бы на каждом.
        private bool RefreshStageKey()
        {
            int extra = State == CrabState.TideCall ? (int)StateData : 0;
            int key = ((int)State * 397 + (int)(SubState * 8f)) * 31 + extra;
            if (key == _stageKey)
                return false;
            _stageKey = key;
            return true;
        }

        // Длина кроссфейда по ПАРЕ (откуда → куда): после тяжёлого удара поза отпускает
        // медленно, продолжение удара блендить почти не нужно, быстрый выпад — резко.
        // Самые короткие фейды (3 тика) читались рывком — нижняя граница поднята; вес
        // выпадам теперь дают hit-stop и сглаживание позы, а не обрыв перехода
        private float ClipFade(string to)
        {
            if (to is "death" or "death_tide")
                return 6f; // лежал — клип начинается с той же позы; стоял — удар валит его сразу
            // Захват: пинцер смыкается на игроке сразу; удар об землю начинается с той же позы,
            // которой кончается удержание; вырывание — откуда угодно, поэтому мягче
            if (to is "grip_hold" or "crown_clash" or "crown_lift" or "crown_flung")
                return 4f;
            if (to is "grip_smash" or "grip_reslam")
                return 3f;
            if (to == "grip_escape")
                return 7f;
            if (IsRecoverClip(to))
                return 6f;
            if (to is "sweep_dash" or "grip_lunge" or "crown_lunge" or "crown_reach" or "burrow_erupt" or "ascent_rise" or "sand_rise" or "water_dash")
                return 5f;
            if (to is "sand_duck")
                return 4f;
            if (to is "sand_peek" or "ascent_apex")
                return 8f;
            if (to is "jump_rise" or "jump_apex" or "jump_fall" or "burrow_dive" or "burrow_swim")
                return 9f;
            // В замах входим быстро: при фейде 14 тиков упреждение в первых тиках клипа шло с весом
            // 12% — от замаха оставалось только движение вверх, начала движения никто не видел
            if (IsWindupClip(to))
                return 7f;

            string from = _anim.CurrentClip;
            if (IsRecoverClip(from))
                return 22f;
            if (from is "sweep_dash" or "grip_lunge")
                return 9f;
            return 14f;
        }

        private static bool IsRecoverClip(string name) => name
            is "slam_recover" or "grip_recover" or "clap_recover" or "jump_land" or "roar_release"
            or "grip_smash" or "grip_escape" or "crown_flung";

        private static bool IsWindupClip(string name) => name
            is "claw_slam" or "sweep_windup" or "grip_windup" or "bubble_volley" or "tide_call" or "roar"
            or "tsunami_clap" or "jump_crouch" or "burrow_prep" or "rage_ignite" or "ascent_crouch"
            or "crown_snatch" or "crown_swipes";

        // Ноги ходят по пройденному пути, и ритм корпуса и клешней обязан идти с ними:
        // раньше цикл walk крутился одинаково и на 1 px/тик, и на 7
        private float ClipRate()
        {
            // Смерть: клип идёт по часам сцены. Отстал (стоп-кадр до удара, сеть) — догоняет,
            // назад не идёт
            if (State == CrabState.Dying && _anim.CurrentClip is "death" or "death_tide")
                return MathHelper.Clamp(DeathElapsed - _anim.Time, 0f, 4f);
            if (State == CrabState.CrownTaken && _anim.CurrentClip == "tide_taken")
                return MathHelper.Clamp(TakenAge - _anim.Time, 0f, 4f);
            // Удержание: удар об землю наносит AI на конце стадии, клип обязан прийти туда же.
            // Стоп-кадр хвата его задерживает — после него клип догоняет Timer
            if (InGripHold && _anim.CurrentClip is "grip_hold" or "grip_reslam")
                return MathHelper.Clamp(GripStageTicks - Timer - _anim.Time, 0f, 2.5f);
            if (_anim.CurrentClip != "walk")
                return NetClipRate(BaseClipRate);
            return MathHelper.Lerp(0.45f, 1.5f, MathHelper.Clamp(Math.Abs(NPC.velocity.X) / FullSpeed, 0f, 1f));
        }

        // Маппинг стейта AI И ПОДСТАДИИ → клип. Каждая recover-стадия получила свой клип:
        // раньше на них держался последний ключ атакующего клипа (до 30 тиков статуи).
        private string DesiredBaseClip()
        {
            if (InVictory)
                return VictoryStanding && !PassingThroughTiles ? "proud" : "burrow_dive";
            switch (State)
            {
                case CrabState.Dying:
                    return TideDeath ? "death_tide" : "death";
                case CrabState.Intro:
                    // Под песком гребёт, наружу — раскрытием и фазами полёта, приземлился — рёв
                    if (SubState < IntroSubErupt)
                        return "burrow_swim";
                    if (SubState < IntroSubStand)
                        return BurrowMaxAir - Timer < BurrowEruptClipTicks ? "burrow_erupt" : AirborneClip();
                    if (SubState == IntroSubFeast)
                        return "feast";
                    if (SubState == IntroSubDisplay)
                        return "intro_display";
                    if (InIntroToss)
                        return IntroTossClip();
                    if (SubState < IntroSubRoar)
                        return "proud"; // выпрямился во весь рост перед рёвом
                    return "roar";
                case CrabState.Phase2Transition:
                    return "phase2_transition";
                case CrabState.Stagger:
                    return "stagger";
                case CrabState.CrownCall:
                case CrabState.CrownDon:
                case CrabState.CrownTaken:
                case CrabState.CrownSnatch:
                case CrabState.CrownSwipes:
                case CrabState.CrownPounce:
                    return CrownWarClip();
                case CrabState.ClawSlam:
                    return SubState == 0f ? "claw_slam" : "slam_recover";
                case CrabState.ClawSweep:
                    return SubState == 0f ? "sweep_windup" : "sweep_dash";
                case CrabState.BubbleVolley:
                    return "bubble_volley";
                case CrabState.TideCall:
                    return "tide_call";
                case CrabState.JumpCrush:
                    return SubState == 0f ? "jump_crouch"
                        : SubState == 1f ? AirborneClip() : "jump_land";
                case CrabState.CrushingGrip:
                    return SubState switch
                    {
                        0f => "grip_windup",
                        1f => "grip_lunge",
                        GripSubHold => "grip_hold",
                        GripSubSmash => "grip_smash",
                        GripSubEscape => "grip_escape",
                        GripSubReslam or GripSubReslamLast => "grip_reslam",
                        _ => "grip_recover",
                    };
                case CrabState.RoyalRoar:
                    return "roar";
                case CrabState.TsunamiClap:
                    return SubState == 0f ? "tsunami_clap" : "clap_recover";
                case CrabState.Burrow:
                    return SubState switch
                    {
                        BurrowSubPrep => "burrow_prep",
                        BurrowSubSink => "burrow_dive",
                        BurrowSubTravel or BurrowSubClaws or BurrowSubFeint or BurrowSubWarn => "burrow_swim",
                        BurrowSubDash => "water_dash",
                        BurrowSubBreach => BreachMaxTicks - Timer < BurrowEruptClipTicks ? "burrow_erupt" : AirborneClip(),
                        // Вылет: сначала раскрытие, дальше обычные фазы полёта
                        _ => BurrowMaxAir - Timer < BurrowEruptClipTicks ? "burrow_erupt" : AirborneClip(),
                    };
                case CrabState.SandVolley:
                    return SubState switch
                    {
                        0f => "burrow_prep",
                        SandSubSink => "burrow_dive",
                        SandSubLurk => "burrow_swim",
                        SandSubRise => "sand_rise",
                        SandSubPeek => "sand_peek",
                        SandSubDuck => "sand_duck",
                        _ => BurrowMaxAir - Timer < BurrowEruptClipTicks ? "burrow_erupt" : AirborneClip(),
                    };
                case CrabState.RoyalAscent:
                    return SubState switch
                    {
                        AscentSubCrouch => "ascent_crouch",
                        AscentSubLaunch => "ascent_rise",
                        AscentSubApex => "ascent_apex",
                        AscentSubFall => "jump_fall",
                        _ => "jump_land",
                    };
                case CrabState.CourtDuel:
                    // Присед → нырок → гребёт под землёй → вылет: как подкоп, а не исчезновение
                    return SubState == 0f ? "burrow_prep"
                        : SubState < 1f ? "burrow_dive"
                        : SubState < 2f ? "burrow_swim"
                        : InWaterDash ? "water_dash"
                        : InWaterBreach ? (BreachMaxTicks - Timer < BurrowEruptClipTicks ? "burrow_erupt" : AirborneClip())
                        : CourtEruptElapsed() < BurrowEruptClipTicks ? "burrow_erupt" : AirborneClip();
                case CrabState.OceanRage:
                    return SubState switch
                    {
                        RageSubIgnite => "rage_ignite",
                        RageSubCharge => "sweep_windup",  // скрутился пружиной перед тараном
                        RageSubRam => "sweep_dash",       // лёг в таран
                        RageSubGrab => "rage_grab",
                        RageSubFlank => AirborneClip(),
                        RageSubCalm => "rage_calm",
                        _ => "rage_hunt",
                    };
                case CrabState.Scuttle:
                    if (_swimming)
                        return "swim_glide"; // клешни прижаты по ходу, гребут лапы
                    if (_sulkTimer > 0)
                        return "displeased";
                    if (_crownCareTimer > 0)
                        return "guard_crown";
                    if (_proudPose)
                        return "proud";
                    return WalkOrIdle();
                default:
                    return WalkOrIdle();
            }
        }

        private float CourtEruptElapsed() => BurrowMaxAir - Timer;

        // Три фазы полёта вместо одного лупа: подъём / зависание / падение
        private string AirborneClip() => NPC.velocity.Y < -4f ? "jump_rise"
            : NPC.velocity.Y > 4f ? "jump_fall" : "jump_apex";

        // Порог с гистерезисом: на одиночном пороге 0.5 клип дёргался туда-обратно
        private string WalkOrIdle()
        {
            float speed = Math.Abs(NPC.velocity.X);
            if (_walkClipActive && speed < WalkClipExitSpeed)
                _walkClipActive = false;
            else if (!_walkClipActive && speed > WalkClipEnterSpeed)
                _walkClipActive = true;
            return _walkClipActive ? "walk" : "idle";
        }

        // --- Вторичная физика ---

        // Демпфированный угловой осциллятор: на вход идёт горизонтальное ускорение тела
        // и плюха панциря. Корона перестаёт быть приклеенной наклейкой.
        private void UpdateCrownSpring()
        {
            float drive = -_bodyAccelX * 60f * CrownSpringDrive - _squashImpact * 0.35f;
            _crownSpringVel += -CrownSpringK * _crownSpring - CrownSpringDamp * _crownSpringVel + drive;
            _crownSpringVel = MathHelper.Clamp(_crownSpringVel, -0.35f, 0.35f);
            _crownSpring = MathHelper.Clamp(_crownSpring + _crownSpringVel, -CrownSpringMax, CrownSpringMax);
        }

        private void UpdateBreathing()
        {
            float t = Main.GameUpdateCount;
            _breathBody = (float)Math.Sin(t * MathHelper.TwoPi / BreathBodyPeriod);
            _breathClaw = (float)Math.Sin(t * MathHelper.TwoPi / BreathClawPeriod + 1.7f);
            _breathCrown = (float)Math.Sin(t * MathHelper.TwoPi / BreathCrownPeriod + 0.6f);
        }

        // --- Глаза ---

        private void UpdateEyes()
        {
            // В смерти глаза ведёт только клип: гаснут, вспыхивают и гаснут совсем
            float baseGlow = State == CrabState.Dying ? 0f : _rageTimer > 0 ? 1f : Desperate ? 0.6f : Phase2 ? 0.35f : 0f;

            // Реакция на замах игрока: держит атаку рядом — глаза чуть ярче.
            // Спорно по читаемости, но именно такие мелочи создают репутацию.
            Player watched = Main.player[NPC.target];
            if (watched is { active: true, dead: false } && watched.controlUseItem
                && NPC.Distance(watched.Center) < MeleeRange)
                baseGlow += 0.12f;

            _eyesGlow = MathHelper.Clamp(baseGlow + AnimPose(LayerEyes).Aux, 0f, 1f);

            // Цветовой код по типу угрозы: один цвет глаз = один тип атаки. Читается за три
            // боя и работает даже периферийным зрением.
            Color target = State switch
            {
                CrabState.TideCall or CrabState.BubbleVolley or CrabState.TsunamiClap => new Color(110, 190, 255),
                CrabState.RoyalRoar or CrabState.RoyalAscent
                    or CrabState.CrownSnatch or CrabState.CrownSwipes or CrabState.CrownPounce
                    or CrabState.CrownDon => new Color(255, 200, 90), // корона и приказ — золото
                CrabState.OceanRage => new Color(255, 45, 25),
                CrabState.CrushingGrip when GripCommitted && !_swimming => PearlPink, // сигнал захвата: глаза в цвет вспышки
                CrabState.ClawSlam or CrabState.ClawSweep or CrabState.CrushingGrip
                    or CrabState.JumpCrush => new Color(255, 75, 30),
                _ => new Color(255, 110, 50),
            };
            _eyesColor = Color.Lerp(_eyesColor, target, 1f / 8f);

            // Зрачок смещается к игроку — мгновенно оживляет морду. По X ограничен знаком
            // взгляда, чтобы глаз не «уезжал» за затылок.
            Player look = Main.player[NPC.target];
            if (look is { active: true, dead: false })
            {
                Vector2 dir = (look.Center - AnimatedFacingToWorld(new Vector2(0f, -15f) * NPC.scale))
                    .SafeNormalize(Vector2.Zero);
                float forward = VisualDir;
                dir.X = MathHelper.Clamp(dir.X * forward, -0.25f, 1f) * forward;
                _eyesLook = Vector2.Lerp(_eyesLook, dir * 4f, 0.12f);
            }
        }

        // --- Интеграция с ригом (зовётся из Legs/Claws/Crown) ---

        private LayerPose AnimPose(string layer)
        {
            LayerPose p = _anim?.Pose(layer) ?? LayerPose.Identity;
            return AnimIntensity == 1f ? p : LayerPose.Faded(p, AnimIntensity);
        }

        // «Лицевой» знак: +X в клипах = вперёд по взгляду (та же логика, что у клешней)
        private float AnimDirSign => VisualDir;

        // Центр тела со смещением клипа — единая точка крепления панциря/бёдер/плеч/короны.
        // _gaitBob подмешивает оседание корпуса в РЕАЛЬНУЮ фазу походки: раньше клип
        // подпрыгивал в своём ритме (36 тиков), а лапы шагали в своём (12→6) — отсюда
        // и брался эффект «плывёт, а не идёт».
        private Vector2 AnimatedBodyCenter()
        {
            LayerPose p = AnimPose(LayerBody);
            return NPC.Center - new Vector2(0f, BodyLift - _gaitBob * GaitBobHeight - _stepVisualLift)
                + new Vector2(p.Offset.X * YawRaw, p.Offset.Y + _rageHeat * RageStanceDrop).RotatedBy(NPC.rotation) * NPC.scale
                + _chassis.Value;
        }

        private float AnimatedBodyRotation()
            => NPC.rotation + AnimPose(LayerBody).Rotation * YawRaw + _roll.Value + _crownGaze;

        // Анимированный вариант FacingToWorld — ТОЛЬКО для отрисовки.
        // Боевой FacingToWorld (зона короны, глаза для пыли) остаётся без смещений клипов.
        private Vector2 AnimatedFacingToWorld(Vector2 forwardOffset)
        {
            float fx = forwardOffset.X * YawRaw;
            return AnimatedBodyCenter() + new Vector2(fx, forwardOffset.Y).RotatedBy(AnimatedBodyRotation());
        }

        // Глаза: щели под бровями, открываются по мере угрозы (_eyesGlow), цвет — тип атаки. Горят сами,
        // ночь их не гасит. KingCrabEyes.png — 3 раскрытия по 3 слоя: веко, цвет, раскалённая середина;
        // лист вырезан из King_crab.png по кромке бровей, поэтому рисуется теми же строками, что панцирь
        private const int EyesFrameHeight = 38;
        private const int EyesTop = 34;           // верх листа на спрайте туши
        private const int EyesHalfWidth = 60;
        private const int EyesPupilRow = 18;      // где на листе зрачки: середины щелей
        private static readonly float[] EyesPupilX = { -35f, 21f }; // от середины спрайта: морда на нём смещена влево
        private static readonly Color EyesLid = new(28, 4, 6);
        private Asset<Texture2D> _eyesSheet;

        private int EyesOpen() => _eyesGlow < 0.12f ? 0 : _eyesGlow < 0.4f ? 1 : _eyesGlow < 0.75f ? 2 : 3;

        private void DrawEyesGlow(SpriteBatch spriteBatch)
        {
            if (EnsureParts())
                return; // глаза на стебельках рисует DrawEyeStalks (King_crab.Parts.cs)
            int open = EyesOpen();
            if (open == 0)
                return;
            if ((State == CrabState.Burrow || State == CrabState.CourtDuel) && SubState >= 1f && SubState < 2f)
                return; // под землёй не видно

            _eyesSheet ??= ModContent.Request<Texture2D>("SoADev/Content/NPCs/Bosses/KingCrab/KingCrabEyes", AssetRequestMode.ImmediateLoad);
            Texture2D sheet = _eyesSheet.Value;
            BodySpriteTransform(out Vector2 center, out float rotation, out Vector2 scale);
            float bodyHeight = TextureAssets.Npc[Type].Value.Height / (float)Math.Max(1, Main.npcFrameCount[Type]);
            bool clip = GroundClipLine(out float clipY);
            Color hot = Color.Lerp(_eyesColor, Color.White, 0.5f);
            for (int layer = 0; layer < 3; layer++)
            {
                Color color = layer == 0 ? EyesLid : layer == 1 ? _eyesColor : hot;
                int top = ((open - 1) * 3 + layer) * EyesFrameHeight;
                for (int row = 0; row < EyesFrameHeight; row += ShellStripPx)
                {
                    float y = EyesTop + row;
                    ShellRow((y + ShellStripPx * 0.5f) / bodyHeight, out float dx, out float bulge);
                    Vector2 at = center + new Vector2(dx, (y - bodyHeight * 0.5f) * scale.Y).RotatedBy(rotation);
                    if (clip && at.Y > clipY - 2f)
                        break; // ушли за кромку грунта — не светят сквозь песок
                    Rectangle src = new(0, top + row, sheet.Width, Math.Min(ShellStripPx, EyesFrameHeight - row));
                    Main.EntitySpriteDraw(sheet, at - Main.screenPosition, src, color, rotation, new Vector2(EyesHalfWidth, 0f),
                        new Vector2(scale.X * bulge, scale.Y), BodyFlip, 0);
                }
            }

            // Зрачки ходят за игроком: тёмная черта в арт-пиксель, поверх раскалённой середины
            if (open < 2)
                return;
            Texture2D px = TextureAssets.MagicPixel.Value;
            Vector2 look = new(MathF.Round(_eyesLook.X * 1.5f / 2f) * 2f, 0f);
            float mirror = BodyFlip == SpriteEffects.None ? 1f : -1f;
            foreach (float x in EyesPupilX)
            {
                float y = EyesTop + EyesPupilRow;
                ShellRow(y / bodyHeight, out float dx, out _);
                Vector2 local = new Vector2(mirror * x * scale.X + dx, (y - bodyHeight * 0.5f) * scale.Y) + look;
                Vector2 at = center + local.RotatedBy(rotation) - Main.screenPosition;
                spriteBatch.Draw(px, at, new Rectangle(0, 0, 1, 1), EyesLid, rotation, new Vector2(0.5f),
                    new Vector2(2f, open == 3 ? 8f : 4f) * NPC.scale, SpriteEffects.None, 0f);
            }
        }
    }
}
