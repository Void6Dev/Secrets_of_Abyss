using SoADev.Common.Graphics.Animation;

namespace SoADev.Content.NPCs.Bosses.KingCrab
{
    // ==========================================================================================
    //  БИБЛИОТЕКА КЛИПОВ КОРОЛЯ-КРАБА — только хореография. Рантайм (выбор клипа, hit-stop,
    //  пружины, диспетчер меток) живёт в King_crab.Animation.cs.
    //
    //  Оси: rot в рад (+ = наклон/подъём вперёд по взгляду), ox/oy в px тела (+X вперёд, +Y ВНИЗ).
    //  Каналы слоёв:
    //    body       Aux = squash (+ сплющен, - вытянут);  Scale/ScaleY = прямая деформация
    //    crown      Aux = добавка свечения
    //    claw_*     Aux = раскрытие пинцера (- = перезакрытие «клац»)
    //    legs       Offset = сдвиг стойки (стопы держит IK)
    //               Aux  = добавка к FootSpread долей (0.2 = стойка шире на 20%)
    //               Aux2 = > 0.5 — шаг заблокирован (лапы больше не переставляются)
    //    eyes       Aux = сила свечения (0..1)
    //    jaw        Aux = раскрытие пасти (0..1)
    //
    //  ПРАВИЛА, по которым авторены все клипы ниже (раздел 6 аудита):
    //    • интервалы между ключами НЕРОВНЫЕ — ровная сетка читается метрономом;
    //    • любое движение вверх начинается с 1–2 тиков вниз (anticipation);
    //    • любое движение вниз кончается перелётом и возвратом (overshoot);
    //    • парные конечности разведены по времени на 3–6 тиков;
    //    • дрожь на пике — трёхтактная с затуханием амплитуды;
    //    • EaseIn на замахах, EaseOut на торможениях.
    // ==========================================================================================
    public partial class King_crab
    {
        // Длительности новых клипов, которых нет среди боевых констант
        private const int SlamRecoverClipTicks = ClawRecoverTicks; // 30
        private const int JumpLandClipTicks = RecoverTicks;        // 26
        private const int TideReleaseTicks = 22;                   // = второй вал в Desperate
        private const int BurrowEruptClipTicks = 34;
        private const int BurrowSwimClipTicks = 48;
        private const int RageHuntClipTicks = 40;
        private const int RageThrowClipTicks = 12;

        private AnimPlayer BuildAnimPlayer()
        {
            AnimPlayer player = new(new[]
                {
                    // --- Базовые клипы стейтов ---
                    BuildIdle(), BuildWalk(),
                    BuildClawSlam(), BuildSlamRecover(),
                    BuildSweepWindup(), BuildSweepDash(),
                    BuildBubbleVolley(), BuildTideCall(),
                    BuildJumpCrouch(), BuildJumpRise(), BuildJumpApex(), BuildJumpFall(), BuildJumpLand(),
                    BuildGripWindup(), BuildGripLunge(), BuildGripRecover(),
                    BuildGripHold(), BuildGripReslam(), BuildGripSmash(), BuildGripEscape(),
                    BuildRoar(), BuildRoarRelease(), BuildFeast(), BuildIntroDisplay(),
                    BuildTsunamiClap(), BuildClapRecover(),
                    BuildBurrowPrep(), BuildBurrowDive(), BuildBurrowSwim(), BuildBurrowErupt(), BuildSwimGlide(), BuildWaterDash(),
                    BuildProud(), BuildDispleased(), BuildStagger(), BuildGuardCrown(), BuildDeath(), BuildTideDeath(), BuildTideTaken(),
                    BuildRageIgnite(), BuildRageHunt(), BuildRageGrab(), BuildRageCalm(),
                    BuildSandRise(), BuildSandPeek(), BuildSandDuck(),
                    BuildAscentCrouch(), BuildAscentRise(), BuildAscentApex(),
                    // --- Один-шот реакции (аддитивны поверх базы) ---
                    BuildTurn(), BuildHurtLight(), BuildHurt(), BuildHurtHeavy(),
                    BuildRage(), BuildPhase2Transition(), BuildCrownCall(),
                    BuildCrownSnatch(), BuildCrownLunge(), BuildCrownClash(), BuildCrownFlung(),
                    BuildCrownSwipes(), BuildCrownPounce(), BuildCrownReach(), BuildCrownLift(),
                    BuildIdleTwitch(), BuildProudFlourish(),
                    BuildTideRelease(), BuildBurrowLand(), BuildRageThrow(),
                },
                LayerBody, LayerCrown, LayerClawFront, LayerClawBack, LayerLegs, LayerEyes, LayerJaw);

            player.OnEvent = OnAnimEvent; // п.1.2: метки клипов = кадрово точная косметика
            player.OutputResponse = PoseSmoothing;
            return player;
        }

        // ------------------------------------------------------------------------------------
        //  ПОКОЙ И ХОДЬБА
        // ------------------------------------------------------------------------------------

        // IDLE: вдох резче выдоха (потому и неравные интервалы), перед вдохом — микро-просадка.
        // Корона приходит в верхнюю точку на 5 тиков ПОЗЖЕ тела и перелетает её.
        // Разные периоды дыхания тела/клешней/короны клипом невыразимы (длительность одна на все
        // слои) — их доводит процедурная модуляция в UpdateBreathing().
        private static AnimClip BuildIdle() => new AnimClip("idle", 90f, loop: true)
            .Key(LayerBody, 0f)
            .Key(LayerBody, 15f, rot: 0.008f, oy: 3f, aux: 0.02f)
            .Key(LayerBody, 26f, oy: 5.5f, aux: 0.03f)                          // anticipation: просадка перед вдохом
            .Key(LayerBody, 30f, rot: 0.015f, oy: 6f, aux: 0.03f, ease: EaseMode.EaseOut)
            .Key(LayerBody, 45f, rot: -0.006f, oy: 1.5f, aux: -0.02f)           // вдох — быстрый
            .Key(LayerBody, 62f, rot: -0.015f, oy: -1.5f, aux: -0.04f)          // пик вдоха
            .Key(LayerBody, 78f, rot: 0.004f, oy: 1.5f, aux: 0.03f)             // выдох — долгий
            .Key(LayerClawFront, 0f, oy: -2f, rot: 0.03f, aux: 0.06f)
            .Key(LayerClawFront, 38f, oy: 3f, rot: -0.03f, aux: -0.03f)
            .Key(LayerClawFront, 70f, oy: -1f, rot: 0.01f, aux: 0.02f)
            .Key(LayerClawBack, 0f, oy: -1f, rot: 0.04f, aux: 0.04f)
            .Key(LayerClawBack, 31f, oy: 2f, rot: -0.015f, aux: -0.02f)         // своя фаза и амплитуда:
            .Key(LayerClawBack, 62f, oy: -2f, rot: 0.05f, aux: 0.05f)           // стойка не «пульсирует» целиком
            .Key(LayerCrown, 0f)
            .Key(LayerCrown, 35f, rot: 0.05f, oy: 2f)
            .Key(LayerCrown, 40f, rot: 0.06f, oy: 2.5f)                         // перелёт
            .Key(LayerCrown, 50f, rot: 0.05f, oy: 1.5f)
            .Key(LayerCrown, 75f, rot: -0.05f);

        // WALK: вертикального бобба в клипе НЕТ — его даёт реальная фаза походки (_gaitBob),
        // иначе корпус подпрыгивает не тогда, когда лапа отталкивается. Клип отвечает за крен,
        // клешни и корону. Интервалы неравные: фаза опоры длиннее фазы переноса.
        private static AnimClip BuildWalk() => new AnimClip("walk", 36f, loop: true)
            .Key(LayerBody, 0f, rot: -0.045f, aux: 0.06f)                        // опора
            .Key(LayerBody, 7f, rot: -0.02f, aux: -0.04f)                       // перенос
            .Key(LayerBody, 12f, rot: 0.03f)
            .Key(LayerBody, 16f, rot: 0.055f)                                   // упор: 2 тика удержания
            .Key(LayerBody, 18f, rot: 0.045f, aux: 0.06f)
            .Key(LayerBody, 25f, rot: 0.02f, aux: -0.04f)
            .Key(LayerBody, 30f, rot: -0.03f)
            .Key(LayerBody, 34f, rot: -0.055f)
            .Key(LayerClawFront, 0f, ox: 6f, rot: 0.12f, oy: -3f)
            .Key(LayerClawFront, 9f, ox: 0f, oy: 1f)                            // восьмёрка: вертикаль
            .Key(LayerClawFront, 18f, ox: -7f, rot: -0.1f, oy: 3f)              // с половинным периодом
            .Key(LayerClawFront, 21f, ox: -6f, rot: -0.09f, oy: 2f)             // overshoot назад
            .Key(LayerClawFront, 27f, ox: 0f, oy: -1f)
            .Key(LayerClawBack, 3f, ox: -6f, rot: -0.1f, oy: 3f)                // сдвиг фазы на 3 тика
            .Key(LayerClawBack, 12f, ox: 0f, oy: -1f)
            .Key(LayerClawBack, 21f, ox: 6f, rot: 0.12f, oy: -3f)
            .Key(LayerClawBack, 24f, ox: 5f, rot: 0.11f, oy: -2f)
            .Key(LayerClawBack, 30f, ox: 0f, oy: 1f)
            .Key(LayerCrown, 0f, rot: 0.1f)
            .Key(LayerCrown, 9f, rot: 0f, oy: 3f)
            .Key(LayerCrown, 18f, rot: -0.1f)
            .Key(LayerCrown, 27f, rot: 0f, oy: 3f)
            .Key(LayerLegs, 0f)
            .Key(LayerLegs, 18f, oy: 1.5f);

        // Одиночный щелчок пинцера в покое. Запускается НЕРЕГУЛЯРНО (раз в 150–300 тиков),
        // иначе читается циклом. Конверт короткий — щелчок должен быть резким.
        private static AnimClip BuildIdleTwitch() => new AnimClip("idle_twitch", 12f, loop: false)
            .Envelope(1f, 3f)
            .Key(LayerClawFront, 0f)
            .Key(LayerClawFront, 3f, aux: 0.25f, ease: EaseMode.EaseIn)
            .Key(LayerClawFront, 9f, aux: -0.05f)
            .Key(LayerClawFront, 12f);

        // ------------------------------------------------------------------------------------
        //  РАЗВОРОТ И УРОН
        // ------------------------------------------------------------------------------------

        // TURN: приподнимается ПРОТИВ будущего движения (тик 2) → двухступенчатая просадка →
        // перелёт вверх. Клешни возвращаются в стойку врозь: передняя 13, задняя 16.
        private static AnimClip BuildTurn() => new AnimClip("turn", 17f, loop: false)
            .Envelope(2f, 5f)
            .Key(LayerBody, 0f)
            .Key(LayerBody, 2f, rot: -0.04f, oy: -3f)                           // anticipation
            .Key(LayerBody, 3f, oy: 8f, scale: 0.96f, aux: 0.16f, ease: EaseMode.EaseIn)
            .Key(LayerBody, 6f, rot: 0.14f, oy: 14f, scale: 0.92f, aux: 0.25f)  // доседание
            .Key(LayerBody, 10f, oy: 3f, scale: 1.03f, aux: -0.08f)             // перелёт вверх
            .Key(LayerBody, 14f, oy: 1f, scale: 1.01f, aux: 0.02f)
            .Key(LayerBody, 17f)
            .Key(LayerClawFront, 0f)
            .Key(LayerClawFront, 5f, rot: -0.4f, oy: 16f, aux: -0.2f)
            .Key(LayerClawFront, 13f)
            .Key(LayerClawBack, 0f)
            .Key(LayerClawBack, 6f, rot: -0.4f, oy: 16f, aux: -0.2f)
            .Key(LayerClawBack, 16f)
            .Key(LayerCrown, 0f)
            .Key(LayerCrown, 6f, rot: -0.35f, oy: -7f)
            .Key(LayerCrown, 11f, rot: 0.12f, oy: 2f)                           // перелёт
            .Key(LayerCrown, 17f)
            .Key(LayerLegs, 0f)
            .Key(LayerLegs, 6f, aux: 0.18f)                                     // стойка шире: упор в развороте
            .Key(LayerLegs, 17f)
            .Event(3f, "turn_plant");

        // HURT — три градации по damageDone (см. ReactToDamage). Лёгкое попадание короля
        // почти не трогает: дёргается только корона.
        private static AnimClip BuildHurtLight() => new AnimClip("hurt_light", 8f, loop: false)
            .Envelope(1f, 3f)
            .Key(LayerBody, 0f)
            .Key(LayerBody, 2f, rot: -0.03f, ox: -1.5f, aux: 0.06f, ease: EaseMode.EaseOut)
            .Key(LayerBody, 8f)
            .Key(LayerCrown, 0f)
            .Key(LayerCrown, 2f, rot: 0.14f, oy: -5f, ease: EaseMode.EaseOut)
            .Key(LayerCrown, 5f, rot: -0.04f, oy: 1f)
            .Key(LayerCrown, 8f);

        private static AnimClip BuildHurt() => new AnimClip("hurt", 12f, loop: false)
            .Envelope(2f, 5f)                                                   // п.5.1: конверт 6/6 съедал полклипа
            .Key(LayerBody, 0f)
            .Key(LayerBody, 3f, rot: -0.1f, ox: -5f, aux: 0.18f, ease: EaseMode.EaseOut)
            .Key(LayerBody, 7f, rot: 0.05f, ox: -1f, aux: -0.05f)
            .Key(LayerBody, 12f)
            .Key(LayerClawFront, 0f)
            .Key(LayerClawFront, 3f, rot: 0.25f, ox: -4f, oy: -8f, aux: 0.3f, ease: EaseMode.EaseOut)
            .Key(LayerClawFront, 12f)
            .Key(LayerClawBack, 0f)
            .Key(LayerClawBack, 4f, rot: 0.2f, ox: -4f, oy: -6f, aux: 0.3f, ease: EaseMode.EaseOut)
            .Key(LayerClawBack, 12f)
            .Key(LayerCrown, 0f)
            .Key(LayerCrown, 3f, rot: 0.25f, oy: -8f, ease: EaseMode.EaseOut)
            .Key(LayerCrown, 8f, oy: 2f)
            .Key(LayerCrown, 12f)
            .Key(LayerJaw, 0f, aux: 0f)
            .Key(LayerJaw, 3f, aux: 0.25f)
            .Key(LayerJaw, 12f, aux: 0f);

        // Тяжёлое попадание: корпус отлетает на 22 px, три пересечения нуля, панцирь принимает
        // удар (aux 0.18). Корона сбивается и выправляется НЕ сразу — её добивает _hurtCrownTilt.
        private static AnimClip BuildHurtHeavy() => new AnimClip("hurt_heavy", 18f, loop: false)
            .Envelope(2f, 6f)
            .Key(LayerBody, 0f)
            .Key(LayerBody, 3f, rot: -0.14f, ox: -8f, aux: 0.18f, ease: EaseMode.EaseOut)
            .Key(LayerBody, 8f, rot: 0.07f, ox: -3f, aux: -0.08f)
            .Key(LayerBody, 13f, rot: -0.03f, ox: -1f, aux: 0.04f)
            .Key(LayerBody, 18f)
            .Key(LayerClawFront, 0f)
            .Key(LayerClawFront, 3f, rot: 0.42f, ox: -8f, oy: -14f, aux: 0.45f, ease: EaseMode.EaseOut)
            .Key(LayerClawFront, 10f, rot: 0.1f, oy: -3f, aux: 0.1f)
            .Key(LayerClawFront, 18f)
            .Key(LayerClawBack, 0f)
            .Key(LayerClawBack, 5f, rot: 0.38f, ox: -8f, oy: -12f, aux: 0.45f, ease: EaseMode.EaseOut)
            .Key(LayerClawBack, 12f, rot: 0.08f, oy: -2f, aux: 0.1f)
            .Key(LayerClawBack, 18f)
            .Key(LayerCrown, 0f)
            .Key(LayerCrown, 3f, rot: 0.35f, oy: -12f, ease: EaseMode.EaseOut)
            .Key(LayerCrown, 9f, rot: -0.12f, oy: 4f)
            .Key(LayerCrown, 14f, rot: 0.06f, oy: -1f)
            .Key(LayerCrown, 18f)
            .Key(LayerJaw, 0f, aux: 0f)
            .Key(LayerJaw, 3f, aux: 0.6f)
            .Key(LayerJaw, 14f, aux: 0f)
            .Key(LayerJaw, 18f, aux: 0f)
            .Event(2f, "hurt_heavy");

        // ------------------------------------------------------------------------------------
        //  СЛЭМ КЛЕШНЁЙ
        // ------------------------------------------------------------------------------------

        // Замах уводит клешню высоко над голову с распахнутым пинцером. Дуга неравномерная:
        // медленный старт (0–6), разгон (6–14), торможение у пика (20–27), трёхтактная дрожь.
        // Знак squash на замахе ОБРАТНЫЙ прежнему: замах вверх ТЯНЕТ тело, а не сплющивает.
        private static AnimClip BuildClawSlam() => new AnimClip("claw_slam", ClawWindupTicks, loop: false)
            .Key(LayerClawFront, 0f)
            .Key(LayerClawFront, 3f, rot: -0.3f, ox: 6f, oy: 14f, aux: 0.1f)            // anticipation: вниз-вперёд
            .Key(LayerClawFront, 6f, rot: 0.22f, ox: -2f, oy: -6f, aux: 0.15f, ease: EaseMode.EaseIn)
            .Key(LayerClawFront, 14f, rot: 0.6f, ox: -4f, oy: -24f, aux: 0.35f)
            .Key(LayerClawFront, 20f, rot: 0.95f, ox: -5f, oy: -38f, aux: 0.6f, ease: EaseMode.EaseOut)
            .Key(LayerClawFront, 27f, rot: 1.2f, ox: -6f, oy: -48f, aux: 0.75f)  // пик
            .Key(LayerClawFront, 31f, rot: 1.13f, ox: -4f, oy: -44f, aux: 0.75f)  // дрожь: три такта
            .Key(LayerClawFront, 35f, rot: 1.26f, ox: -7f, oy: -50f, aux: 0.75f)  // с затуханием
            .Key(LayerClawFront, 38f, rot: 1.2f, ox: -6f, oy: -48f, aux: 0.75f, ease: EaseMode.EaseIn)
            .Key(LayerClawFront, 43f, rot: -0.95f, ox: 14f, oy: 60f, aux: -0.25f)  // удар в землю: к метке клешня уже там
            .Key(LayerClawFront, 45f, rot: -0.95f, ox: 14f, oy: 60f, aux: -0.25f)
            .Key(LayerClawBack, 0f)
            .Key(LayerClawBack, 31f, rot: 0.3f, ox: -8f, oy: -8f)               // отстаёт от передней на 4 тика
            .Key(LayerClawBack, 45f, rot: 0.18f, oy: -2f)                       // на ударе балансирует ВВЕРХ
            .Key(LayerBody, 0f)
            .Key(LayerBody, 24f, rot: -0.2f, ox: -22f, oy: 2f, aux: -0.18f)    // вытянут за клешнёй
            .Key(LayerBody, 38f, rot: -0.22f, ox: -24f, oy: 2f, aux: -0.2f, ease: EaseMode.EaseIn)
            .Key(LayerBody, 45f, rot: 0.18f, ox: 16f, oy: 6f, aux: 0.38f)       // удар — панцирь сплющило
            .Key(LayerCrown, 0f)
            .Key(LayerCrown, 31f, rot: -0.16f, oy: -2f)                         // корона отстаёт от клешни
            .Key(LayerCrown, 38f, rot: -0.17f, ease: EaseMode.EaseIn)
            .Key(LayerCrown, 45f, rot: 0.16f, oy: 3f)
            .Key(LayerLegs, 0f)
            .Key(LayerLegs, 26f, ox: -9f, aux: 0.12f)
            .Key(LayerLegs, 45f, ox: 5f)
            .Key(LayerEyes, 0f)
            .Key(LayerEyes, 30f, aux: 0.4f)
            .Key(LayerJaw, 0f, aux: 0f)
            .Key(LayerJaw, 27f, aux: 0.25f)
            .Key(LayerJaw, 38f, aux: 0.32f)
            .Key(LayerJaw, 44f, aux: 0.05f)
            .Event(26f, "slam_apex")
            .Event(44f, "slam_strike");

        // Продолжение удара: клешня зарывается (перелёт), отскакивает от грунта, качается, оседает.
        // Тело проваливается ЗА рукой, потом отдача вверх. Ключи — те же, что в аудите, минус 45.
        private static AnimClip BuildSlamRecover() => new AnimClip("slam_recover", SlamRecoverClipTicks, loop: false)
            .Key(LayerClawFront, 0f, rot: -0.95f, ox: 14f, oy: 60f, aux: -0.25f)
            .Key(LayerClawFront, 2f, rot: -1.05f, ox: 18f, oy: 66f, aux: -0.3f) // перелёт: зарылась
            .Key(LayerClawFront, 6f, rot: -0.88f, ox: 12f, oy: 56f, aux: -0.2f) // отскок от грунта
            .Key(LayerClawFront, 11f, rot: -0.92f, ox: 13f, oy: 59f, aux: -0.22f)
            .Key(LayerClawFront, 17f, rot: -0.9f, ox: 12f, oy: 58f, aux: -0.2f) // осела
            .Key(LayerClawFront, 30f, ease: EaseMode.EaseOut)                    // подъём в стойку
            .Key(LayerClawBack, 0f, rot: 0.18f, oy: -2f)
            .Key(LayerClawBack, 2f, rot: 0.45f, ox: -6f, oy: -10f, aux: 0.2f)   // вскинулась противовесом
            .Key(LayerClawBack, 9f, rot: 0.24f, oy: -4f)
            .Key(LayerClawBack, 16f, rot: 0.3f, oy: -6f)
            .Key(LayerClawBack, 30f)
            .Key(LayerBody, 0f, rot: 0.18f, ox: 16f, oy: 6f, aux: 0.38f)
            .Key(LayerBody, 3f, rot: 0.18f, ox: 11f, oy: 8f, aux: 0.3f)         // провалилось за рукой
            .Key(LayerBody, 9f, rot: 0.1f, ox: 6f, oy: 2f, aux: -0.08f)         // отдача вверх, вытяжка
            .Key(LayerBody, 17f, rot: 0.13f, ox: 3f, oy: 4f, aux: 0.05f)
            .Key(LayerBody, 30f, ease: EaseMode.EaseOut)
            .Key(LayerCrown, 0f, rot: 0.16f, oy: 3f)
            .Key(LayerCrown, 3f, rot: 0.24f, oy: 6f)                            // три пересечения нуля
            .Key(LayerCrown, 9f, rot: -0.06f, oy: -2f)
            .Key(LayerCrown, 16f, rot: 0.04f, oy: 1f)
            .Key(LayerCrown, 23f)
            .Key(LayerLegs, 0f, ox: 5f)
            .Key(LayerLegs, 2f, ox: 5f, oy: 4f, aux: 0.14f)                     // просадка на лапах от отдачи
            .Key(LayerLegs, 12f, ox: 2f, oy: 1f)
            .Key(LayerLegs, 30f)
            .Key(LayerEyes, 0f, aux: 0.4f)
            .Key(LayerEyes, 30f)
            .Event(2f, "slam_settle");

        // ------------------------------------------------------------------------------------
        //  РЫВОК КЛЕШНЁЙ
        // ------------------------------------------------------------------------------------

        // Сматывание неравномерное: быстро 0–26, медленно 26–50 (взвод), 55–60 — дрожь взведённой
        // пружины. Туша откинута назад и низко, передняя клешня у груди, задняя вскинута противовесом.
        private static AnimClip BuildSweepWindup() => new AnimClip("sweep_windup", ClawSweepWindupTicks, loop: false)
            .Key(LayerClawFront, 0f)
            .Key(LayerClawFront, 8f, ox: 12f, rot: -0.1f, aux: 0.15f)           // anticipation: бросок вперёд
            .Key(LayerClawFront, 12f, rot: 0.05f, ox: 2f, aux: 0.1f, ease: EaseMode.EaseIn)
            .Key(LayerClawFront, 26f, rot: -0.26f, ox: -30f, oy: 16f, aux: -0.1f)  // кулак к груди: выстрелит оттуда
            .Key(LayerClawFront, 40f, rot: -0.4f, ox: -42f, oy: 24f, aux: -0.2f, ease: EaseMode.EaseOut)
            .Key(LayerClawFront, 50f, rot: -0.46f, ox: -48f, oy: 27f, aux: -0.25f)
            .Key(LayerClawFront, 55f, rot: -0.52f, ox: -51f, oy: 28f, aux: -0.25f) // дрожь пружины
            .Key(LayerClawFront, 58f, rot: -0.46f, ox: -47f, oy: 27f, aux: -0.25f)
            .Key(LayerClawFront, 60f, rot: -0.52f, ox: -52f, oy: 28f, aux: -0.25f)
            .Key(LayerClawBack, 0f)
            .Key(LayerClawBack, 30f, rot: 0.38f, ox: 6f, oy: -14f, aux: 0.2f)
            .Key(LayerClawBack, 50f, rot: 0.62f, ox: 14f, oy: -28f, aux: 0.45f)    // задняя вскинута противовесом
            .Key(LayerClawBack, 60f, rot: 0.68f, ox: 16f, oy: -31f, aux: 0.5f)
            .Key(LayerBody, 0f)
            .Key(LayerBody, 8f, rot: 0.05f, ox: 6f)
            .Key(LayerBody, 26f, rot: -0.1f, ox: -14f, oy: 4f, aux: 0.08f)
            .Key(LayerBody, 50f, rot: -0.2f, ox: -32f, oy: 10f, aux: 0.22f, scale: 0.98f)
            .Key(LayerBody, 58f, rot: -0.23f, ox: -35f, oy: 11f, aux: 0.28f, scale: 0.97f)
            .Key(LayerBody, 60f, rot: -0.23f, ox: -35f, oy: 11f, aux: 0.28f, scale: 0.97f)
            .Key(LayerCrown, 0f)
            .Key(LayerCrown, 50f, rot: -0.15f)
            .Key(LayerCrown, 60f, rot: -0.18f)
            .Key(LayerLegs, 0f)
            .Key(LayerLegs, 45f, ox: -16f, oy: 2f, aux: 0.18f)
            .Key(LayerLegs, 60f, ox: -19f, oy: 3f, aux: 0.22f)
            .Key(LayerEyes, 0f)
            .Key(LayerEyes, 45f, aux: 0.35f)
            .Key(LayerJaw, 0f, aux: 0f)
            .Key(LayerJaw, 45f, aux: 0.2f)
            .Key(LayerJaw, 60f, aux: 0.34f)
            .Event(ClawSweepWindupTicks * (1f - StrikeCommitShare), "sweep_coil"); // фиксация: стопы скребут грунт

        // Рывок 13 px/тик: smear-кадр на 3-м тике, клешня начинает ОТСТАВАТЬ от тела (инерция),
        // в конце тело перелетает ноль назад — иначе торможение не читается.
        private static AnimClip BuildSweepDash() => new AnimClip("sweep_dash", ClawSweepDashTicks, loop: false)
            .Key(LayerClawFront, 0f, rot: -0.85f, ox: 48f, oy: 22f, aux: -0.25f)
            .Key(LayerClawFront, 3f, rot: -0.88f, ox: 52f, oy: 22f, aux: -0.3f) // перелёт вперёд
            .Key(LayerClawFront, 8f, rot: -0.72f, ox: 40f, oy: 18f, aux: -0.2f) // отстаёт от тела
            .Key(LayerClawFront, 16f, rot: -0.45f, ox: 28f, oy: 12f, aux: -0.12f)
            .Key(LayerClawFront, 24f, rot: -0.1f, ox: 10f, oy: 4f)
            .Key(LayerClawFront, 30f)
            .Key(LayerClawBack, 0f, rot: -0.5f, ox: -10f, oy: 16f, aux: -0.25f)
            .Key(LayerClawBack, 8f, rot: -0.52f, ox: -10f, oy: 20f, aux: -0.25f)  // качание от инерции
            .Key(LayerClawBack, 18f, rot: -0.46f, ox: -9f, oy: 14f, aux: -0.2f)
            .Key(LayerClawBack, 26f, rot: -0.48f, ox: -9f, oy: 16f, aux: -0.22f)
            .Key(LayerClawBack, 30f)
            .Key(LayerBody, 0f, rot: 0.14f, ox: 8f, oy: 2f, aux: -0.2f)         // стретч по ходу движения
            .Key(LayerBody, 3f, rot: 0.15f, ox: 10f, oy: 2f, aux: -0.28f, scale: 1.06f, scaleY: 0.96f) // smear
            .Key(LayerBody, 16f, rot: 0.06f, ox: 5f, aux: -0.12f)
            .Key(LayerBody, 24f, rot: -0.03f, ox: 1f, aux: 0.04f)               // перелёт назад: торможение
            .Key(LayerBody, 30f)
            .Key(LayerCrown, 0f, rot: 0.18f, oy: 2f)
            .Key(LayerCrown, 16f, rot: 0.1f, oy: 1f)
            .Key(LayerCrown, 24f, rot: -0.06f, oy: -2f)
            .Key(LayerCrown, 30f)
            .Key(LayerEyes, 0f, aux: 0.35f)
            .Key(LayerEyes, 24f, aux: 0.2f)
            .Key(LayerEyes, 30f)
            .Key(LayerJaw, 0f, aux: 0.34f)
            .Key(LayerJaw, 30f, aux: 0f)
            .Event(1f, "sweep_release");

        // ------------------------------------------------------------------------------------
        //  ЗАЛП ПУЗЫРЕЙ
        // ------------------------------------------------------------------------------------

        // Выстрелы AI идут на тиках 11/18/25/32/39/46 — теперь щелчок пинцера есть на КАЖДОМ
        // (раньше на 18/32 клешня стояла). Перед щелчком пинцер распахивается шире, чем в момент
        // выстрела, иначе «плевка» не видно. Откат тела нарастает: шестой пузырь — выхлоп.
        private static AnimClip BuildBubbleVolley() => new AnimClip("bubble_volley", VolleyTicks, loop: false)
            .Key(LayerClawFront, 0f, ox: 8f, oy: 4f)
            .Key(LayerClawFront, 9f, ox: 9f, oy: 3f, aux: 0.5f)                 // anticipation раскрытия
            .Key(LayerClawFront, 11f, ox: 10f, oy: 2f, aux: 0.4f)
            .Key(LayerClawFront, 15f, ox: 7f, oy: 5f, aux: -0.15f)
            .Key(LayerClawFront, 18f, ox: 10f, oy: 2f, aux: 0.4f)
            .Key(LayerClawFront, 22f, ox: 7f, oy: 5f, aux: -0.15f)
            .Key(LayerClawFront, 25f, ox: 10f, oy: 2f, aux: 0.4f)
            .Key(LayerClawFront, 29f, ox: 7f, oy: 5f, aux: -0.15f)
            .Key(LayerClawFront, 32f, ox: 10f, oy: 2f, aux: 0.4f)
            .Key(LayerClawFront, 36f, ox: 7f, oy: 5f, aux: -0.15f)
            .Key(LayerClawFront, 39f, ox: 10f, oy: 2f, aux: 0.4f)
            .Key(LayerClawFront, 43f, ox: 7f, oy: 5f, aux: -0.15f)
            .Key(LayerClawFront, 46f, ox: 11f, oy: 1f, aux: 0.45f)              // шестой — самый резкий
            .Key(LayerClawBack, 0f)
            .Key(LayerClawBack, 11f, rot: 0.12f, ox: -6f, oy: -3f)              // отдача в такт
            .Key(LayerClawBack, 20f, rot: 0.15f, ox: -7f, oy: -4f)
            .Key(LayerClawBack, 25f, rot: 0.12f, ox: -4f, oy: -3f)
            .Key(LayerClawBack, 32f, rot: 0.16f, ox: -8f, oy: -5f)
            .Key(LayerClawBack, 39f, rot: 0.12f, ox: -5f, oy: -3f)
            .Key(LayerClawBack, 46f, rot: 0.18f, ox: -9f, oy: -5f)
            .Key(LayerBody, 0f)
            .Key(LayerBody, 11f, ox: -3f, rot: -0.02f)                          // эскалация отката
            .Key(LayerBody, 14f, ox: 1f)                                        // с перелётом через ноль
            .Key(LayerBody, 18f, ox: -4f, rot: -0.025f)
            .Key(LayerBody, 21f, ox: 1f)
            .Key(LayerBody, 25f, ox: -5f, rot: -0.03f)
            .Key(LayerBody, 28f, ox: 1f)
            .Key(LayerBody, 32f, ox: -6f, rot: -0.035f)
            .Key(LayerBody, 35f, ox: 1f)
            .Key(LayerBody, 39f, ox: -7f, rot: -0.04f)
            .Key(LayerBody, 42f, ox: 1f)
            .Key(LayerBody, 46f, ox: -9f, rot: -0.05f, aux: 0.2f)
            .Key(LayerCrown, 0f)
            .Key(LayerCrown, 11f, rot: -0.02f)                                  // шесть микро-кивков
            .Key(LayerCrown, 18f, rot: 0.01f)
            .Key(LayerCrown, 25f, rot: -0.02f)
            .Key(LayerCrown, 32f, rot: 0.01f)
            .Key(LayerCrown, 39f, rot: -0.02f)
            .Key(LayerCrown, 46f, rot: 0.02f)
            .Key(LayerLegs, 0f)
            .Key(LayerLegs, 11f, ox: -2f)                                       // отдача доходит до стоп
            .Key(LayerLegs, 15f)
            .Key(LayerLegs, 25f, ox: -2f)
            .Key(LayerLegs, 29f)
            .Key(LayerLegs, 39f, ox: -2f)
            .Key(LayerLegs, 46f, ox: -3f)
            .Key(LayerJaw, 9f, aux: 0.08f)
            .Key(LayerJaw, 11f, aux: 0.72f)
            .Key(LayerJaw, 14f, aux: 0.12f)
            .Key(LayerJaw, 16f, aux: 0.08f)
            .Key(LayerJaw, 18f, aux: 0.72f)
            .Key(LayerJaw, 21f, aux: 0.12f)
            .Key(LayerJaw, 23f, aux: 0.08f)
            .Key(LayerJaw, 25f, aux: 0.72f)
            .Key(LayerJaw, 28f, aux: 0.12f)
            .Key(LayerJaw, 30f, aux: 0.08f)
            .Key(LayerJaw, 32f, aux: 0.72f)
            .Key(LayerJaw, 35f, aux: 0.12f)
            .Key(LayerJaw, 37f, aux: 0.08f)
            .Key(LayerJaw, 39f, aux: 0.72f)
            .Key(LayerJaw, 42f, aux: 0.12f)
            .Key(LayerJaw, 44f, aux: 0.08f)
            .Key(LayerJaw, 46f, aux: 0.95f)
            .Event(11f, "volley_shot")
            .Event(18f, "volley_shot")
            .Event(25f, "volley_shot")
            .Event(32f, "volley_shot")
            .Event(39f, "volley_shot")
            .Event(46f, "volley_shot");

        // ------------------------------------------------------------------------------------
        //  ПРИЗЫВ ПРИЛИВА
        // ------------------------------------------------------------------------------------

        // Главный «королевский» жест. Приседает перед тем, как вздыбиться. Подъём с медленным
        // стартом и разгоном. Дрожь на пике ХАОТИЧНАЯ (не синусоида): 33/39/44/48/55.
        // Клешни разведены на 6 тиков и дрожат с разной амплитудой — иначе руки читаются
        // одним объектом.
        private static AnimClip BuildTideCall() => new AnimClip("tide_call", TideTelegraphTicks, loop: false)
            .Key(LayerClawFront, 0f)
            .Key(LayerClawFront, 8f, rot: -0.05f, oy: 4f, aux: 0.1f)            // anticipation
            .Key(LayerClawFront, 14f, rot: 0.35f, ox: -4f, oy: -12f, aux: 0.25f, ease: EaseMode.EaseIn)
            .Key(LayerClawFront, 22f, rot: 0.85f, ox: -8f, oy: -26f, aux: 0.4f)
            .Key(LayerClawFront, 28f, rot: 1.05f, ox: -10f, oy: -32f, aux: 0.45f, ease: EaseMode.EaseOut)
            .Key(LayerClawFront, 33f, rot: 1.07f, ox: -10f, oy: -34f, aux: 0.45f)
            .Key(LayerClawFront, 39f, rot: 0.98f, ox: -9f, oy: -29f, aux: 0.45f)
            .Key(LayerClawFront, 44f, rot: 1.08f, ox: -10f, oy: -35f, aux: 0.48f)
            .Key(LayerClawFront, 48f, rot: 1f, ox: -9f, oy: -31f, aux: 0.45f)
            .Key(LayerClawFront, 55f, rot: 1.1f, ox: -10f, oy: -36f, aux: 0.5f)
            .Key(LayerClawBack, 0f)
            .Key(LayerClawBack, 10f, rot: -0.04f, oy: 3f, aux: 0.08f)
            .Key(LayerClawBack, 20f, rot: 0.6f, ox: -6f, oy: -20f, aux: 0.3f, ease: EaseMode.EaseIn)
            .Key(LayerClawBack, 34f, rot: 1.04f, ox: -10f, oy: -30f, aux: 0.45f)  // догоняет с лагом 6
            .Key(LayerClawBack, 41f, rot: 1.09f, ox: -11f, oy: -33f, aux: 0.45f)  // своя амплитуда дрожи
            .Key(LayerClawBack, 47f, rot: 1.02f, ox: -10f, oy: -28f, aux: 0.45f)
            .Key(LayerClawBack, 55f, rot: 1.07f, ox: -11f, oy: -32f, aux: 0.5f)
            .Key(LayerBody, 0f)
            .Key(LayerBody, 8f, oy: 6f, aux: 0.15f)                             // присел перед подъёмом
            .Key(LayerBody, 28f, rot: -0.08f, oy: -8f, aux: -0.12f, ease: EaseMode.EaseOut)
            .Key(LayerBody, 40f, rot: -0.085f, oy: -9f, aux: -0.13f)
            .Key(LayerBody, 55f, rot: -0.09f, oy: -10f, aux: -0.14f)
            .Key(LayerCrown, 0f)
            .Key(LayerCrown, 30f, oy: -3f, aux: 0.3f)
            .Key(LayerCrown, 38f, rot: -0.1f, oy: -5f, aux: 0.45f)              // заваливается назад
            .Key(LayerCrown, 45f, rot: -0.08f, oy: -4f, aux: 0.6f)
            .Key(LayerCrown, 55f, rot: -0.12f, oy: -6f, aux: 0.5f)
            .Key(LayerLegs, 0f)
            .Key(LayerLegs, 26f, oy: -4f, aux: 0.15f)                           // на цыпочках, стойка шире
            .Key(LayerLegs, 55f, oy: -5f, aux: 0.15f)
            .Key(LayerEyes, 0f)
            .Key(LayerEyes, 30f, aux: 0.5f)
            .Key(LayerEyes, 55f, aux: 0.6f)
            .Key(LayerJaw, 0f, aux: 0f)
            .Key(LayerJaw, 28f, aux: 0.3f)
            .Key(LayerJaw, 55f, aux: 0.55f)
            .Event(28f, "tide_gather");

        // Обрушение клешней после выпуска вала — играется один-шотом поверх кроссфейда в стойку,
        // поэтому амплитуда умеренная: базовый клип в это же время сам сводит руки вниз.
        private static AnimClip BuildTideRelease() => new AnimClip("tide_release", TideReleaseTicks, loop: false)
            .Envelope(1f, 6f)
            .Key(LayerClawFront, 0f)
            .Key(LayerClawFront, 5f, rot: -0.5f, oy: 18f, aux: -0.2f, ease: EaseMode.EaseIn)
            .Key(LayerClawFront, 11f, rot: -0.12f, oy: 4f)
            .Key(LayerClawFront, 22f)
            .Key(LayerClawBack, 0f)
            .Key(LayerClawBack, 7f, rot: -0.46f, oy: 16f, aux: -0.2f, ease: EaseMode.EaseIn)
            .Key(LayerClawBack, 13f, rot: -0.1f, oy: 3f)
            .Key(LayerClawBack, 22f)
            .Key(LayerBody, 0f)
            .Key(LayerBody, 5f, rot: 0.1f, oy: 10f, aux: 0.35f, ease: EaseMode.EaseIn)  // плюхнуло
            .Key(LayerBody, 11f, rot: -0.02f, oy: -3f, aux: -0.1f)
            .Key(LayerBody, 16f, oy: 2f, aux: 0.05f)
            .Key(LayerBody, 22f)
            .Key(LayerCrown, 0f)
            .Key(LayerCrown, 5f, rot: 0.2f, oy: -8f)                            // подскочила
            .Key(LayerCrown, 12f, rot: -0.08f, oy: 3f)
            .Key(LayerCrown, 22f)
            .Key(LayerLegs, 0f)
            .Key(LayerLegs, 5f, oy: 5f, aux: 0.12f)
            .Key(LayerLegs, 22f)
            .Key(LayerJaw, 0f, aux: 0f)
            .Key(LayerJaw, 5f, aux: 0.42f)
            .Key(LayerJaw, 14f, aux: 0f)
            .Key(LayerJaw, 22f, aux: 0f);

        // ------------------------------------------------------------------------------------
        //  ПРЫЖОК
        // ------------------------------------------------------------------------------------

        // Присед: микро-подъём (anticipation) → быстрый провал → доседание → тело уже пошло
        // вверх на последнем тике, когда стейт сменится. Бёдра просели → IK согнёт колени.
        private static AnimClip BuildJumpCrouch() => new AnimClip("jump_crouch", JumpCrouchTicks, loop: false)
            .Key(LayerBody, 0f)
            .Key(LayerBody, 6f, oy: -4f, aux: -0.06f)                           // anticipation к приседу
            .Key(LayerBody, 14f, oy: 7f, aux: 0.25f, ease: EaseMode.EaseIn)     // быстрый провал
            .Key(LayerBody, 20f, oy: 10f, aux: 0.38f)
            .Key(LayerBody, 22f, oy: 10f, aux: 0.42f)
            .Key(LayerBody, 25f, oy: 8f, aux: 0.3f)                             // пружина разжимается
            .Key(LayerClawFront, 0f)
            .Key(LayerClawFront, 16f, rot: -0.5f, ox: -14f, oy: 20f, aux: -0.25f)
            .Key(LayerClawFront, 25f, rot: -0.55f, ox: -15f, oy: 22f, aux: -0.25f)
            .Key(LayerClawBack, 0f)
            .Key(LayerClawBack, 19f, rot: -0.5f, ox: -14f, oy: 20f, aux: -0.25f)
            .Key(LayerClawBack, 25f, rot: -0.54f, ox: -15f, oy: 21f, aux: -0.25f)
            .Key(LayerCrown, 0f)
            .Key(LayerCrown, 6f, oy: -3f)
            .Key(LayerCrown, 25f, oy: 7f)
            .Key(LayerLegs, 0f)
            .Key(LayerLegs, 14f, oy: 5f, aux: 0.14f)                            // колени гнутся, стопы наружу
            .Key(LayerLegs, 20f, oy: 8f, aux: 0.2f)
            .Key(LayerLegs, 25f, oy: 6f, aux: 0.2f)
            .Key(LayerEyes, 0f)
            .Key(LayerEyes, 20f, aux: 0.4f)
            .Key(LayerJaw, 0f, aux: 0f)
            .Key(LayerJaw, 20f, aux: 0.18f)
            .Key(LayerJaw, 25f, aux: 0.1f)
            .Event(14f, "jump_squat");

        // Три фазы полёта вместо одного лупа — падение начинает читаться падением.
        // Взлёт: тело вытянуто, нос задран, клешни отстают вниз-назад, корона всплывает.
        private static AnimClip BuildJumpRise() => new AnimClip("jump_rise", 30f, loop: true)
            .Key(LayerBody, 0f, rot: -0.12f, aux: -0.25f)
            .Key(LayerBody, 15f, rot: -0.1f, aux: -0.22f)
            .Key(LayerClawFront, 0f, rot: -0.8f, ox: -16f, oy: 28f, aux: -0.25f)
            .Key(LayerClawFront, 15f, rot: -0.78f, ox: -15f, oy: 26f, aux: -0.25f)
            .Key(LayerClawBack, 0f, rot: -0.82f, ox: -16f, oy: 30f, aux: -0.25f)
            .Key(LayerClawBack, 18f, rot: -0.79f, ox: -15f, oy: 27f, aux: -0.25f)
            .Key(LayerCrown, 0f, oy: -6f)
            .Key(LayerCrown, 15f, oy: -5f);

        // Апекс: тело выравнивается, клешни РАСКРЫВАЮТСЯ — краб группируется перед падением.
        private static AnimClip BuildJumpApex() => new AnimClip("jump_apex", 24f, loop: true)
            .Key(LayerBody, 0f, aux: -0.05f)
            .Key(LayerBody, 12f, rot: 0.02f, aux: 0f)
            .Key(LayerClawFront, 0f, rot: -0.5f, ox: -6f, oy: 18f, aux: 0.2f)
            .Key(LayerClawFront, 12f, rot: -0.45f, ox: -4f, oy: 16f, aux: 0.25f)
            .Key(LayerClawBack, 0f, rot: -0.52f, ox: -7f, oy: 19f, aux: 0.2f)
            .Key(LayerClawBack, 14f, rot: -0.47f, ox: -5f, oy: 17f, aux: 0.25f)
            .Key(LayerCrown, 0f, oy: -3f)
            .Key(LayerCrown, 12f, oy: -2f);

        // Падение: тело сплющено по вертикали, нос опущен, клешни выброшены вперёд-вниз
        // (готовятся принять удар), корона прижата.
        private static AnimClip BuildJumpFall() => new AnimClip("jump_fall", 26f, loop: true)
            .Key(LayerBody, 0f, rot: 0.16f, aux: 0.15f)
            .Key(LayerBody, 13f, rot: 0.14f, aux: 0.12f)
            .Key(LayerClawFront, 0f, rot: -0.9f, ox: 20f, oy: 34f, aux: 0f)
            .Key(LayerClawFront, 13f, rot: -0.86f, ox: 18f, oy: 32f, aux: 0.05f)
            .Key(LayerClawBack, 0f, rot: -0.86f, ox: 14f, oy: 32f, aux: 0f)
            .Key(LayerClawBack, 15f, rot: -0.82f, ox: 12f, oy: 30f, aux: 0.05f)
            .Key(LayerCrown, 0f, oy: 5f)
            .Key(LayerCrown, 13f, oy: 4f)
            .Key(LayerJaw, 0f, aux: 0.22f)
            .Key(LayerJaw, 13f, aux: 0.28f);

        // Приземление: ЧЕТЫРЕ пересечения нуля — вот что превращает приземление в приземление.
        // _squashImpact даёт только один экспоненциальный спад, клип кладёт поверх пружину.
        private static AnimClip BuildJumpLand() => new AnimClip("jump_land", JumpLandClipTicks, loop: false)
            .Key(LayerBody, 0f, oy: 14f, aux: 0.55f)                            // максимальный сквош
            .Key(LayerBody, 4f, oy: -4f, aux: -0.12f, ease: EaseMode.EaseOut)   // отскок
            .Key(LayerBody, 9f, oy: 4f, aux: 0.18f)                             // вторая просадка
            .Key(LayerBody, 15f, oy: -1f, aux: -0.04f)
            .Key(LayerBody, 22f, oy: 1f, aux: 0.05f)
            .Key(LayerBody, 26f)
            .Key(LayerClawFront, 0f, rot: -1.1f, ox: 30f, oy: 46f, aux: -0.1f)  // распластаны наружу
            .Key(LayerClawFront, 5f, rot: -0.7f, ox: 20f, oy: 30f, aux: 0.1f)
            .Key(LayerClawFront, 12f, rot: -0.34f, ox: 10f, oy: 14f)
            .Key(LayerClawFront, 26f)
            .Key(LayerClawBack, 0f, rot: -1.06f, ox: 26f, oy: 44f, aux: -0.1f)
            .Key(LayerClawBack, 8f, rot: -0.62f, ox: 16f, oy: 26f, aux: 0.1f)
            .Key(LayerClawBack, 15f, rot: -0.3f, ox: 8f, oy: 12f)
            .Key(LayerClawBack, 26f)
            .Key(LayerCrown, 0f, oy: 8f)                                        // вдавлена
            .Key(LayerCrown, 4f, oy: -10f, rot: 0.2f)                           // подлетает
            .Key(LayerCrown, 10f, oy: 3f, rot: -0.06f)
            .Key(LayerCrown, 17f, oy: -1f, rot: 0.02f)
            .Key(LayerCrown, 26f)
            .Key(LayerLegs, 0f, oy: 8f, aux: 0.2f)                              // лапы подламываются
            .Key(LayerLegs, 6f, oy: 4f, aux: 0.16f)
            .Key(LayerLegs, 14f, oy: 1f, aux: 0.06f)
            .Key(LayerLegs, 26f)
            .Key(LayerJaw, 0f, aux: 0.5f)
            .Key(LayerJaw, 5f, aux: 0.12f)
            .Key(LayerJaw, 26f, aux: 0f)
            .Event(1f, "jump_impact");

        // ------------------------------------------------------------------------------------
        //  ЗАХЛОП КЛЕШНЁЙ
        // ------------------------------------------------------------------------------------

        // Изготовка: клешня тянется к игроку, дважды щёлкает (13 и 23), потом отводится и дрожит перед
        // выпадом. Глаз разгорается НЕРОВНО — так страшнее, чем ровное свечение.
        private static AnimClip BuildGripWindup() => new AnimClip("grip_windup", GripWindupTicks, loop: false)
            .Key(LayerClawFront, 0f)
            .Key(LayerClawFront, 3f, rot: 0.15f, ox: -8f, aux: 0.1f)            // anticipation назад
            .Key(LayerClawFront, 9f, rot: -0.5f, ox: 34f, oy: 10f, aux: 0.75f, ease: EaseMode.EaseOut) // тянется к игроку
            .Key(LayerClawFront, 11f, rot: -0.52f, ox: 37f, oy: 11f, aux: 0.75f, ease: EaseMode.EaseIn)
            .Key(LayerClawFront, 13f, rot: -0.56f, ox: 40f, oy: 12f, aux: -0.3f) // щёлк
            .Key(LayerClawFront, 19f, rot: -0.46f, ox: 32f, oy: 8f, aux: 0.75f)
            .Key(LayerClawFront, 21f, rot: -0.48f, ox: 34f, oy: 9f, aux: 0.75f, ease: EaseMode.EaseIn)
            .Key(LayerClawFront, 23f, rot: -0.56f, ox: 41f, oy: 12f, aux: -0.3f) // щёлк
            .Key(LayerClawFront, 28f, rot: -0.4f, ox: 28f, oy: 6f, aux: 0.3f, ease: EaseMode.EaseIn)
            .Key(LayerClawFront, 40f, rot: 0.62f, ox: -28f, oy: -14f, aux: 0.75f, ease: EaseMode.EaseOut) // распахнут и отведён
            .Key(LayerClawFront, 45f, rot: 0.72f, ox: -32f, oy: -17f, aux: 0.75f)  // дрожь: три такта
            .Key(LayerClawFront, 47f, rot: 0.64f, ox: -30f, oy: -15f, aux: 0.78f)
            .Key(LayerClawFront, 50f, rot: 0.7f, ox: -33f, oy: -17f, aux: 0.8f)
            .Key(LayerClawBack, 0f)
            .Key(LayerClawBack, 40f, rot: -0.2f, ox: -14f, oy: 10f)               // задняя поджата к панцирю
            .Key(LayerClawBack, 50f, rot: -0.26f, ox: -17f, oy: 12f)
            .Key(LayerBody, 0f)
            .Key(LayerBody, 12f, rot: 0.05f, ox: 6f, oy: 2f)
            .Key(LayerBody, 24f, rot: 0.07f, ox: 9f, oy: 4f, aux: 0.1f)          // крадётся к жертве
            .Key(LayerBody, 42f, rot: 0.04f, ox: -10f, oy: 9f, aux: 0.24f)       // и приседает перед выпадом
            .Key(LayerBody, 50f, rot: 0.03f, ox: -14f, oy: 10f, aux: 0.28f, scale: 0.99f)
            .Key(LayerCrown, 0f)
            .Key(LayerCrown, 24f, rot: 0.08f)
            .Key(LayerCrown, 42f, rot: -0.06f)
            .Key(LayerLegs, 0f)
            .Key(LayerLegs, 40f, ox: -8f, oy: 2f, aux: 0.2f)
            .Key(LayerEyes, 0f)
            .Key(LayerEyes, 35f, aux: 0.5f)                                     // мигание: разгорается неровно
            .Key(LayerEyes, 38f, aux: 0.25f)
            .Key(LayerEyes, 42f, aux: 0.7f)
            .Key(LayerEyes, 50f, aux: 0.9f)
            .Key(LayerJaw, 0f, aux: 0f)
            .Key(LayerJaw, 42f, aux: 0.3f)
            .Key(LayerJaw, 50f, aux: 0.42f)
            .Event(13f, "grip_test")
            .Event(23f, "grip_test");

        // Выпад: пинцер ПЕРЕЗАКРЫВАЕТСЯ сильнее нормы и отдаёт назад — это и даёт «клац»
        // вместо «сомкнулось». Метка grip_snap на 17-м тике, в кадр пика.
        private static AnimClip BuildGripLunge() => new AnimClip("grip_lunge", GripLungeTicks, loop: false)
            .Key(LayerClawFront, 0f, rot: -0.75f, ox: 44f, oy: 16f, aux: 0.75f)
            .Key(LayerClawFront, 6f, rot: -0.75f, ox: 45f, oy: 16f, aux: 0.7f)  // почти не двигается: напряжение
            .Key(LayerClawFront, 13f, rot: -0.75f, ox: 45f, oy: 16f, aux: 0.45f, ease: EaseMode.EaseIn)
            .Key(LayerClawFront, 16f, rot: -0.76f, ox: 44f, oy: 16f, aux: -0.3f)  // перезакрытие
            .Key(LayerClawFront, 18f, rot: -0.75f, ox: 44f, oy: 16f, aux: -0.25f) // отдача пинцера
            .Key(LayerClawBack, 0f, rot: -0.4f, ox: -10f, oy: 12f, aux: -0.25f)
            .Key(LayerClawBack, 18f, rot: -0.44f, ox: -11f, oy: 14f, aux: -0.25f)
            .Key(LayerBody, 0f, rot: 0.07f, ox: 12f, aux: -0.1f)
            .Key(LayerBody, 16f, rot: 0.04f, ox: 8f, aux: 0.08f)
            .Key(LayerBody, 18f, rot: 0.03f, ox: 7f, aux: 0.05f)
            .Key(LayerCrown, 0f, rot: 0.16f)
            .Key(LayerCrown, 18f, rot: 0.06f)
            .Key(LayerEyes, 0f, aux: 0.9f)
            .Key(LayerEyes, 18f, aux: 0.6f)
            .Key(LayerJaw, 0f, aux: 0.42f)
            .Key(LayerJaw, 16f, aux: 0.08f)
            .Key(LayerJaw, 18f, aux: 0f)
            .Event(17f, "grip_snap");

        // Отход: 6 тиков вибрации клешни после удара — интерполяция ключами такую частоту
        // съест, поэтому дрожь тут крупная (5/7/9/11), а мелкую добавляет _clawShake.
        private static AnimClip BuildGripRecover() => new AnimClip("grip_recover", RecoverTicks, loop: false)
            .Key(LayerClawFront, 0f, rot: -0.75f, ox: 44f, oy: 16f, aux: -0.25f)
            .Key(LayerClawFront, 5f, rot: -0.74f, ox: 42f, oy: 16f, aux: -0.22f)
            .Key(LayerClawFront, 7f, rot: -0.76f, ox: 46f, oy: 17f, aux: -0.25f)
            .Key(LayerClawFront, 9f, rot: -0.74f, ox: 43f, oy: 16f, aux: -0.22f)
            .Key(LayerClawFront, 11f, rot: -0.75f, ox: 45f, oy: 16f, aux: -0.24f)
            .Key(LayerClawFront, 14f, rot: -0.4f, ox: 28f, oy: 12f, aux: -0.1f) // подбирается
            .Key(LayerClawFront, 20f, rot: -0.16f, ox: 12f, oy: 6f)
            .Key(LayerClawFront, 26f)
            .Key(LayerClawBack, 0f, rot: -0.44f, ox: -11f, oy: 14f, aux: -0.25f)
            .Key(LayerClawBack, 8f, rot: -0.3f, ox: -8f, oy: 8f, aux: -0.1f)
            .Key(LayerClawBack, 26f)
            .Key(LayerBody, 0f, rot: 0.03f, ox: 7f, aux: 0.05f)
            .Key(LayerBody, 6f, rot: 0.05f, ox: 6f, aux: 0.12f)
            .Key(LayerBody, 20f, rot: -0.06f, ox: -4f, aux: -0.06f)             // отдача назад
            .Key(LayerBody, 26f)
            .Key(LayerCrown, 0f, rot: 0.06f)
            .Key(LayerCrown, 6f, rot: 0.1f, oy: 2f)
            .Key(LayerCrown, 16f, rot: -0.05f, oy: -2f)
            .Key(LayerCrown, 26f)
            .Key(LayerEyes, 0f, aux: 0.6f)
            .Key(LayerEyes, 26f);

        // ------------------------------------------------------------------------------------
        //  ЗАХВАТ (Т8): хват → подъём → тряска над головой → замах → удар игроком об землю
        // ------------------------------------------------------------------------------------

        // Удержание, GripHoldTicks = 120 (2 с — столько нужно, чтобы успеть нажать подсказки). Игрок висит
        // в пинцере (King_crab.Grip.cs), поэтому клешня обязана двигаться как рука с грузом: сперва
        // ПРОСЕДАЕТ под весом (0–12), рывок вверх с упором лап (12–30), над головой тяжело трясёт жертву
        // неровными тактами (30–80), дожимает, уходит в замах за спину с дрожью (80–112) и бьёт дугой через верх
        // далеко перед мордой за 8 тиков — игрок должен удариться о грунт на виду, а не под панцирем.
        // Лапы стоят (aux2 = 1): ноги упёрлись, а не переминаются. Удар — первый кадр grip_smash
        private static AnimClip BuildGripHold() => new AnimClip("grip_hold", GripHoldTicks, loop: false)
            .Key(LayerClawFront, 0f, rot: -0.75f, ox: 44f, oy: 16f, aux: -0.3f)
            .Key(LayerClawFront, 3f, rot: -0.79f, ox: 47f, oy: 19f, aux: -0.45f)    // хруст: дожал
            .Key(LayerClawFront, 6f, rot: -0.72f, ox: 42f, oy: 21f, aux: -0.3f)
            .Key(LayerClawFront, 12f, rot: -0.64f, ox: 36f, oy: 30f, aux: -0.33f, ease: EaseMode.EaseIn) // просел под весом
            .Key(LayerClawFront, 19f, rot: 0.05f, ox: 10f, oy: -16f, aux: -0.3f)    // рывок вверх
            .Key(LayerClawFront, 25f, rot: 0.85f, ox: -26f, oy: -66f, aux: -0.3f, ease: EaseMode.EaseOut)
            .Key(LayerClawFront, 30f, rot: 1.25f, ox: -44f, oy: -86f, aux: -0.32f)  // над головой
            .Key(LayerClawFront, 35.3f, rot: 1.33f, ox: -49f, oy: -91f, aux: -0.32f)  // перелёт
            .Key(LayerClawFront, 42.5f, rot: 1.16f, ox: -34f, oy: -82f, aux: -0.3f)   // трясёт: вперёд
            .Key(LayerClawFront, 49.6f, rot: 1.38f, ox: -56f, oy: -90f, aux: -0.34f)  // назад
            .Key(LayerClawFront, 55f, rot: 1.19f, ox: -37f, oy: -83f, aux: -0.3f)
            .Key(LayerClawFront, 63.9f, rot: 1.36f, ox: -53f, oy: -90f, aux: -0.34f)
            .Key(LayerClawFront, 69.2f, rot: 1.22f, ox: -40f, oy: -85f, aux: -0.3f)
            .Key(LayerClawFront, 79.9f, rot: 1.3f, ox: -46f, oy: -88f, aux: -0.46f)   // дожим
            .Key(LayerClawFront, 87f, rot: 1.26f, ox: -44f, oy: -86f, aux: -0.3f)
            .Key(LayerClawFront, 97.7f, rot: 1.55f, ox: -66f, oy: -96f, aux: -0.34f, ease: EaseMode.EaseIn) // замах за спину
            .Key(LayerClawFront, 103.1f, rot: 1.61f, ox: -70f, oy: -98f, aux: -0.34f)  // дрожь: три такта
            .Key(LayerClawFront, 106.7f, rot: 1.53f, ox: -65f, oy: -95f, aux: -0.34f)
            .Key(LayerClawFront, 112f, rot: 1.6f, ox: -69f, oy: -98f, aux: -0.34f, ease: EaseMode.EaseIn)
            .Key(LayerClawFront, 117f, rot: 0.2f, ox: 40f, oy: -30f, aux: -0.36f)    // дуга через верх
            .Key(LayerClawFront, 120f, rot: -1.0f, ox: 64f, oy: 62f, aux: -0.38f)    // удар — далеко перед мордой
            .Key(LayerClawBack, 0f, rot: -0.1f, ox: 2f, oy: 4f)
            .Key(LayerClawBack, 10f, rot: 0.18f, ox: -4f, oy: -4f, aux: 0.2f)
            .Key(LayerClawBack, 26f, rot: 0.55f, ox: -10f, oy: -16f, aux: 0.45f)  // поднята противовесом и угрозой
            .Key(LayerClawBack, 47.8f, rot: 0.64f, ox: -12f, oy: -19f, aux: 0.55f)
            .Key(LayerClawBack, 76.3f, rot: 0.58f, ox: -11f, oy: -17f, aux: 0.5f)
            .Key(LayerClawBack, 112f, rot: 0.72f, ox: -13f, oy: -21f, aux: 0.62f)
            .Key(LayerClawBack, 120f, rot: 0.15f, oy: -2f)                       // на ударе балансирует
            .Key(LayerBody, 0f, rot: 0.04f, ox: 8f, aux: 0.06f)
            .Key(LayerBody, 4f, rot: 0.08f, ox: 11f, oy: 2f, aux: 0.14f)          // дёрнуло хватом
            .Key(LayerBody, 12f, rot: 0.07f, ox: 7f, oy: 5f, aux: 0.2f, ease: EaseMode.EaseIn) // присел под весом
            .Key(LayerBody, 21f, rot: -0.05f, ox: -5f, oy: -3f, aux: -0.14f)     // рывок: вытянулся вверх
            .Key(LayerBody, 30f, rot: -0.07f, ox: -7f, oy: -1f, aux: -0.06f)
            .Key(LayerBody, 42.5f, rot: -0.05f, ox: -4f, aux: -0.03f)
            .Key(LayerBody, 49.6f, rot: -0.08f, ox: -8f, aux: -0.08f)
            .Key(LayerBody, 63.9f, rot: -0.07f, ox: -7f, aux: -0.07f)
            .Key(LayerBody, 79.9f, rot: -0.06f, ox: -6f, oy: 1f, aux: 0.04f)
            .Key(LayerBody, 112f, rot: -0.13f, ox: -15f, oy: 2f, aux: -0.18f, ease: EaseMode.EaseIn) // откинулся в замахе
            .Key(LayerBody, 120f, rot: 0.18f, ox: 20f, oy: 6f, aux: 0.4f)          // удар — сплющило
            .Key(LayerCrown, 0f, rot: 0.06f)
            .Key(LayerCrown, 6f, rot: 0.13f, oy: 2f)
            .Key(LayerCrown, 24f, rot: -0.1f, oy: -3f)
            .Key(LayerCrown, 35.3f, rot: -0.02f)
            .Key(LayerCrown, 49.6f, rot: -0.1f)
            .Key(LayerCrown, 63.9f, rot: -0.03f)
            .Key(LayerCrown, 112f, rot: -0.18f, oy: -2f)
            .Key(LayerCrown, 120f, rot: 0.18f, oy: 3f)
            .Key(LayerLegs, 0f, oy: 3f, aux: 0.1f, aux2: 1f)
            .Key(LayerLegs, 12f, oy: 7f, aux: 0.2f, aux2: 1f)                   // упёрся
            .Key(LayerLegs, 22f, ox: -6f, aux: 0.2f, aux2: 1f)
            .Key(LayerLegs, 112f, ox: -6f, oy: 1f, aux: 0.22f, aux2: 1f)
            .Key(LayerLegs, 120f, ox: 5f, oy: 4f, aux: 0.14f, aux2: 1f)
            .Key(LayerEyes, 0f, aux: 1f)
            .Key(LayerEyes, 30f, aux: 0.75f)
            .Key(LayerEyes, 42.5f, aux: 1f)
            .Key(LayerEyes, 90.6f, aux: 0.6f)
            .Key(LayerEyes, 101.3f, aux: 1f)
            .Key(LayerEyes, 120f, aux: 0.7f)
            .Key(LayerJaw, 0f, aux: 0.4f)
            .Key(LayerJaw, 6f, aux: 0.12f)
            .Key(LayerJaw, 21f, aux: 0.55f)                                      // кряхтит на рывке
            .Key(LayerJaw, 30f, aux: 0.25f)
            .Key(LayerJaw, 69.2f, aux: 0.4f)
            .Key(LayerJaw, 90.6f, aux: 0.2f)
            .Key(LayerJaw, 112f, aux: 0.65f)                                      // рык перед ударом
            .Key(LayerJaw, 120f, aux: 0.05f)
            .Event(0.5f, "grip_catch")
            .Event(16f, "grip_heave")
            .Event(42.5f, "grip_shake")
            .Event(55f, "grip_shake")
            .Event(69.2f, "grip_shake")
            .Event(79.9f, "grip_squeeze")
            .Event(94.2f, "grip_raise")
            .Event(112f, "grip_swing");

        // Повторный удар, GripReslamTicks = 56 (фаза 2 и агония). Начинается в позе удара: клешня
        // зарылась, отскок, рывком выдирает игрока из грунта прямо вверх, через голову в замах
        // с дрожью — и снова вниз. Быстрее первого подъёма: король вошёл в раж
        private static AnimClip BuildGripReslam() => new AnimClip("grip_reslam", GripReslamTicks, loop: false)
            .Key(LayerClawFront, 0f, rot: -1.0f, ox: 64f, oy: 62f, aux: -0.38f)
            .Key(LayerClawFront, 2f, rot: -1.07f, ox: 66f, oy: 66f, aux: -0.42f)  // зарылась
            .Key(LayerClawFront, 6f, rot: -0.92f, ox: 62f, oy: 58f, aux: -0.34f)  // отскок
            .Key(LayerClawFront, 10f, rot: -0.97f, ox: 63f, oy: 62f, aux: -0.36f, ease: EaseMode.EaseIn) // упёрся
            .Key(LayerClawFront, 17f, rot: 0.55f, ox: -8f, oy: -58f, aux: -0.32f, ease: EaseMode.EaseOut) // рванул вверх
            .Key(LayerClawFront, 27f, rot: 1.38f, ox: -52f, oy: -92f, aux: -0.34f)  // через голову
            .Key(LayerClawFront, 37f, rot: 1.58f, ox: -68f, oy: -97f, aux: -0.34f)  // замах: три такта дрожи
            .Key(LayerClawFront, 41f, rot: 1.5f, ox: -63f, oy: -94f, aux: -0.34f)
            .Key(LayerClawFront, 47f, rot: 1.6f, ox: -69f, oy: -98f, aux: -0.34f, ease: EaseMode.EaseIn)
            .Key(LayerClawFront, 53f, rot: 0.2f, ox: 40f, oy: -30f, aux: -0.36f)    // дуга через верх
            .Key(LayerClawFront, 56f, rot: -1.0f, ox: 64f, oy: 62f, aux: -0.38f)    // удар
            .Key(LayerClawBack, 0f, rot: 0.15f, oy: -2f)
            .Key(LayerClawBack, 4f, rot: 0.45f, ox: -6f, oy: -10f, aux: 0.2f)
            .Key(LayerClawBack, 23f, rot: 0.6f, ox: -11f, oy: -17f, aux: 0.5f)
            .Key(LayerClawBack, 49f, rot: 0.72f, ox: -13f, oy: -21f, aux: 0.62f)
            .Key(LayerClawBack, 56f, rot: 0.15f, oy: -2f)
            .Key(LayerBody, 0f, rot: 0.18f, ox: 20f, oy: 6f, aux: 0.4f)
            .Key(LayerBody, 3f, rot: 0.18f, ox: 15f, oy: 9f, aux: 0.3f)          // провалилось за рукой
            .Key(LayerBody, 10f, rot: 0.12f, ox: 10f, oy: 5f, aux: 0.12f, ease: EaseMode.EaseIn)
            .Key(LayerBody, 19f, rot: -0.06f, ox: -6f, oy: -3f, aux: -0.14f)     // рывок вверх
            .Key(LayerBody, 47f, rot: -0.13f, ox: -15f, oy: 2f, aux: -0.18f, ease: EaseMode.EaseIn)
            .Key(LayerBody, 56f, rot: 0.18f, ox: 20f, oy: 6f, aux: 0.4f)
            .Key(LayerCrown, 0f, rot: 0.18f, oy: 3f)
            .Key(LayerCrown, 3f, rot: 0.26f, oy: 6f)
            .Key(LayerCrown, 12f, rot: -0.06f, oy: -2f)
            .Key(LayerCrown, 47f, rot: -0.18f, oy: -2f)
            .Key(LayerCrown, 56f, rot: 0.18f, oy: 3f)
            .Key(LayerLegs, 0f, ox: 5f, oy: 4f, aux: 0.14f, aux2: 1f)
            .Key(LayerLegs, 3f, ox: 5f, oy: 7f, aux: 0.17f, aux2: 1f)
            .Key(LayerLegs, 19f, ox: -4f, aux: 0.2f, aux2: 1f)
            .Key(LayerLegs, 47f, ox: -6f, oy: 1f, aux: 0.22f, aux2: 1f)
            .Key(LayerLegs, 56f, ox: 5f, oy: 4f, aux: 0.14f, aux2: 1f)
            .Key(LayerEyes, 0f, aux: 0.7f)
            .Key(LayerEyes, 35f, aux: 1f)
            .Key(LayerEyes, 56f, aux: 0.8f)
            .Key(LayerJaw, 0f, aux: 0.05f)
            .Key(LayerJaw, 16f, aux: 0.55f)                                      // кряхтит на рывке
            .Key(LayerJaw, 35f, aux: 0.3f)
            .Key(LayerJaw, 49f, aux: 0.7f)                                       // рык перед ударом
            .Key(LayerJaw, 56f, aux: 0.05f)
            .Event(0.5f, "grip_slam")
            .Event(11f, "grip_wrench")
            .Event(49f, "grip_swing");

        // Удар и выход из грунта, GripSmashTicks = 40. Клешня зарывается, отскакивает, держится
        // в грунте (рывок на 18 — застряла), на 21 выдирается с комьями и раскрывается: отпустила
        private static AnimClip BuildGripSmash() => new AnimClip("grip_smash", GripSmashTicks, loop: false)
            .Key(LayerClawFront, 0f, rot: -1.0f, ox: 64f, oy: 62f, aux: -0.38f)
            .Key(LayerClawFront, 2f, rot: -1.08f, ox: 67f, oy: 67f, aux: -0.42f)  // зарылась
            .Key(LayerClawFront, 6f, rot: -0.92f, ox: 62f, oy: 58f, aux: -0.3f)   // отскок
            .Key(LayerClawFront, 10f, rot: -0.97f, ox: 63f, oy: 61f, aux: -0.32f)
            .Key(LayerClawFront, 15f, rot: -0.95f, ox: 63f, oy: 60f, aux: -0.3f)
            .Key(LayerClawFront, 18f, rot: -0.99f, ox: 65f, oy: 63f, aux: -0.3f, ease: EaseMode.EaseIn) // тянет — застряла
            .Key(LayerClawFront, 21f, rot: -0.5f, ox: 40f, oy: 34f, aux: 0.15f, ease: EaseMode.EaseOut) // выдрал, разжал
            .Key(LayerClawFront, 29f, rot: -0.12f, ox: 14f, oy: 8f, aux: 0.2f)
            .Key(LayerClawFront, 40f)
            .Key(LayerClawBack, 0f, rot: 0.15f, oy: -2f)
            .Key(LayerClawBack, 3f, rot: 0.45f, ox: -6f, oy: -10f, aux: 0.2f)
            .Key(LayerClawBack, 12f, rot: 0.25f, oy: -4f)
            .Key(LayerClawBack, 40f)
            .Key(LayerBody, 0f, rot: 0.2f, ox: 18f, oy: 6f, aux: 0.4f)
            .Key(LayerBody, 3f, rot: 0.2f, ox: 13f, oy: 9f, aux: 0.3f)          // провалилось за рукой
            .Key(LayerBody, 9f, rot: 0.12f, ox: 8f, oy: 3f, aux: -0.06f)
            .Key(LayerBody, 18f, rot: 0.15f, ox: 9f, oy: 5f, aux: 0.08f, ease: EaseMode.EaseIn)
            .Key(LayerBody, 22f, rot: 0.01f, ox: -1f, oy: -2f, aux: -0.12f)      // рывок назад вместе с клешнёй
            .Key(LayerBody, 40f, ease: EaseMode.EaseOut)
            .Key(LayerCrown, 0f, rot: 0.18f, oy: 3f)
            .Key(LayerCrown, 3f, rot: 0.26f, oy: 6f)
            .Key(LayerCrown, 9f, rot: -0.06f, oy: -2f)
            .Key(LayerCrown, 16f, rot: 0.04f, oy: 1f)
            .Key(LayerCrown, 23f, rot: -0.08f)
            .Key(LayerCrown, 32f)
            .Key(LayerLegs, 0f, ox: 5f, oy: 4f, aux: 0.14f, aux2: 1f)
            .Key(LayerLegs, 3f, ox: 5f, oy: 7f, aux: 0.17f, aux2: 1f)
            .Key(LayerLegs, 20f, ox: 3f, oy: 2f, aux: 0.1f, aux2: 1f)
            .Key(LayerLegs, 30f)
            .Key(LayerEyes, 0f, aux: 0.7f)
            .Key(LayerEyes, 40f)
            .Key(LayerJaw, 0f, aux: 0.05f)
            .Key(LayerJaw, 21f, aux: 0.4f)
            .Key(LayerJaw, 40f, aux: 0f)
            .Event(0.5f, "grip_slam")
            .Event(3f, "slam_settle")
            .Event(21f, "grip_wrench");

        // Вырвался, GripEscapeTicks = 34. Начинается откуда угодно (фейд 7): пинцер щёлкает по
        // пустому месту, король отшатывается, раскрывает клешню — «где?» — щёлкает ещё раз
        // и трясёт ей с досады
        private static AnimClip BuildGripEscape() => new AnimClip("grip_escape", GripEscapeTicks, loop: false)
            .Key(LayerClawFront, 2f, rot: 0.12f, ox: 12f, oy: -8f, aux: -0.45f)  // щёлк впустую
            .Key(LayerClawFront, 7f, rot: 0.28f, ox: 0f, oy: -16f, aux: 0.45f)   // раскрыл: где?
            .Key(LayerClawFront, 10f, rot: 0.22f, ox: 4f, oy: -14f, aux: -0.4f, ease: EaseMode.EaseIn) // ещё щелчок
            .Key(LayerClawFront, 15f, rot: 0.18f, ox: 8f, oy: -8f, aux: 0.15f)
            .Key(LayerClawFront, 19f, rot: 0.04f, ox: 14f, oy: -4f, aux: 0.1f)   // трясёт с досады
            .Key(LayerClawFront, 23f, rot: 0.22f, ox: 2f, oy: -10f, aux: 0.2f)
            .Key(LayerClawFront, 34f)
            .Key(LayerClawBack, 0f)
            .Key(LayerClawBack, 4f, rot: 0.5f, ox: -8f, oy: -12f, aux: 0.5f)
            .Key(LayerClawBack, 18f, rot: 0.3f, ox: -4f, oy: -6f, aux: 0.3f)
            .Key(LayerClawBack, 34f)
            .Key(LayerBody, 0f, rot: -0.04f)
            .Key(LayerBody, 3f, rot: -0.13f, ox: -15f, oy: -2f, aux: -0.15f, ease: EaseMode.EaseOut) // отшатнулся
            .Key(LayerBody, 10f, rot: 0.04f, ox: -4f, oy: 1f, aux: 0.1f)
            .Key(LayerBody, 20f, rot: -0.03f, ox: -2f)
            .Key(LayerBody, 34f)
            .Key(LayerCrown, 0f)
            .Key(LayerCrown, 3f, rot: -0.2f, oy: -4f)
            .Key(LayerCrown, 10f, rot: 0.1f, oy: 1f)
            .Key(LayerCrown, 18f, rot: -0.04f)
            .Key(LayerCrown, 34f)
            .Key(LayerLegs, 0f)
            .Key(LayerLegs, 3f, ox: -8f, aux: 0.12f)
            .Key(LayerLegs, 34f)
            .Key(LayerEyes, 0f, aux: 1f)
            .Key(LayerEyes, 4f, aux: 0.3f)                                       // мигнул
            .Key(LayerEyes, 7f, aux: 1f)
            .Key(LayerEyes, 34f, aux: 0.3f)
            .Key(LayerJaw, 0f, aux: 0.2f)
            .Key(LayerJaw, 4f, aux: 0.7f)
            .Key(LayerJaw, 16f, aux: 0.3f)
            .Key(LayerJaw, 34f, aux: 0f)
            .Event(0.5f, "grip_escape");

        // ------------------------------------------------------------------------------------
        //  РЁВ
        // ------------------------------------------------------------------------------------

        // Вдох (0–14): тело СЖИМАЕТСЯ, клешни поджимаются, глаза почти гаснут — на метке
        // roar_inhale пыль втягивается к морде. Дальше разгон 14→30→38→45 с дрожью на пике.
        private static AnimClip BuildRoar() => new AnimClip("roar", RoarWindupTicks, loop: false)
            .Key(LayerClawFront, 0f)
            .Key(LayerClawFront, 14f, rot: -0.3f, oy: 12f, aux: -0.2f)          // поджались на вдохе
            .Key(LayerClawFront, 30f, rot: 0.9f, ox: -10f, oy: -24f, aux: 0.6f, ease: EaseMode.EaseOut)
            .Key(LayerClawFront, 38f, rot: 1.08f, ox: -12f, oy: -29f, aux: 0.75f)
            .Key(LayerClawFront, 42f, rot: 1.04f, ox: -11f, oy: -27f, aux: 0.75f)
            .Key(LayerClawFront, 45f, rot: 1.1f, ox: -12f, oy: -30f, aux: 0.78f)
            .Key(LayerClawBack, 0f)
            .Key(LayerClawBack, 14f, rot: -0.28f, oy: 11f, aux: -0.2f)
            .Key(LayerClawBack, 33f, rot: 0.92f, ox: -10f, oy: -22f, aux: 0.6f, ease: EaseMode.EaseOut)
            .Key(LayerClawBack, 40f, rot: 1.06f, ox: -12f, oy: -26f, aux: 0.75f)
            .Key(LayerClawBack, 45f, rot: 1.12f, ox: -12f, oy: -28f, aux: 0.78f)
            .Key(LayerBody, 0f)
            .Key(LayerBody, 14f, oy: 6f, aux: 0.2f)                             // вдох: сжался
            .Key(LayerBody, 30f, rot: -0.14f, oy: -11f, aux: -0.12f, ease: EaseMode.EaseOut)
            .Key(LayerBody, 38f, rot: -0.155f, oy: -13f, aux: -0.14f)
            .Key(LayerBody, 42f, rot: -0.15f, oy: -12.5f, aux: -0.14f)
            .Key(LayerBody, 45f, rot: -0.16f, oy: -14f, aux: -0.15f)
            .Key(LayerCrown, 0f)
            .Key(LayerCrown, 14f, oy: 3f)
            .Key(LayerCrown, 38f, oy: -4f, aux: 0.3f)
            .Key(LayerCrown, 45f, oy: -5f, aux: 0.35f)
            .Key(LayerLegs, 0f)
            .Key(LayerLegs, 14f, oy: -2f)
            .Key(LayerLegs, 38f, oy: 5f, aux: 0.18f)                            // упёрлись, стойка шире
            .Key(LayerLegs, 45f, oy: 5f, aux: 0.2f)
            .Key(LayerEyes, 0f)
            .Key(LayerEyes, 12f, aux: -0.1f)                                    // погасли на вдохе
            .Key(LayerEyes, 30f, aux: 0.6f)
            .Key(LayerEyes, 45f, aux: 1f)
            .Key(LayerJaw, 0f, aux: 0f)
            .Key(LayerJaw, 14f, aux: 0.05f)
            .Key(LayerJaw, 30f, aux: 0.6f)
            .Key(LayerJaw, 38f, aux: 0.92f)
            .Key(LayerJaw, 45f, aux: 1f)
            .Event(8f, "roar_inhale")
            .Event(44f, "roar_peak");

        // Выпуск: тело выбрасывается ВПЕРЁД, клешни хлещут вниз, корона чуть не слетает.
        // Глаза дают вспышку с перебором (1.3 клампится, но при склейке даёт плато).
        private static AnimClip BuildRoarRelease() => new AnimClip("roar_release", RecoverTicks, loop: false)
            .Key(LayerBody, 0f, rot: -0.16f, oy: -14f, aux: -0.15f)
            .Key(LayerBody, 3f, rot: 0.16f, ox: 14f, oy: -2f, aux: 0.1f, ease: EaseMode.EaseIn)
            .Key(LayerBody, 8f, rot: 0.2f, ox: 10f, oy: 10f, aux: 0.3f)         // перелёт вниз
            .Key(LayerBody, 14f, rot: -0.05f, ox: 2f, oy: -3f, aux: -0.08f)     // отдача назад
            .Key(LayerBody, 20f, rot: 0.04f, oy: 2f, aux: 0.04f)                // оседание
            .Key(LayerBody, 26f)
            .Key(LayerClawFront, 0f, rot: 1.1f, ox: -12f, oy: -30f, aux: 0.78f)
            .Key(LayerClawFront, 4f, rot: -0.5f, ox: 18f, oy: 24f, aux: 0.1f, ease: EaseMode.EaseIn)
            .Key(LayerClawFront, 9f, rot: -0.66f, ox: 22f, oy: 32f, aux: -0.05f)
            .Key(LayerClawFront, 16f, rot: -0.28f, ox: 10f, oy: 14f)
            .Key(LayerClawFront, 26f)
            .Key(LayerClawBack, 0f, rot: 1.12f, ox: -12f, oy: -28f, aux: 0.78f)
            .Key(LayerClawBack, 6f, rot: -0.44f, ox: 14f, oy: 22f, aux: 0.1f, ease: EaseMode.EaseIn)
            .Key(LayerClawBack, 12f, rot: -0.6f, ox: 18f, oy: 28f, aux: -0.05f)
            .Key(LayerClawBack, 19f, rot: -0.24f, ox: 8f, oy: 12f)
            .Key(LayerClawBack, 26f)
            .Key(LayerCrown, 0f, oy: -5f, aux: 0.35f)
            .Key(LayerCrown, 4f, rot: -0.3f, oy: -8f, aux: 0.5f)                // чуть не слетела
            .Key(LayerCrown, 11f, rot: 0.14f, oy: 4f, aux: 0.3f)
            .Key(LayerCrown, 18f, rot: -0.05f, oy: -1f, aux: 0.15f)
            .Key(LayerCrown, 26f)
            .Key(LayerLegs, 0f, oy: 5f, aux: 0.2f)
            .Key(LayerLegs, 8f, oy: 8f, aux: 0.22f)
            .Key(LayerLegs, 18f, oy: 2f, aux: 0.08f)
            .Key(LayerLegs, 26f)
            .Key(LayerEyes, 0f, aux: 1f)
            .Key(LayerEyes, 3f, aux: 1.3f)                                      // вспышка с перебором
            .Key(LayerEyes, 26f, aux: 0.5f)
            .Key(LayerJaw, 0f, aux: 1f)
            .Key(LayerJaw, 4f, aux: 1f)
            .Key(LayerJaw, 14f, aux: 0.7f)
            .Key(LayerJaw, 26f, aux: 0f)
            .Event(1f, "roar_release");

        // ДЕМОНСТРАЦИЯ при первом появлении: шире стойка, панцирь ходит, клешни поочерёдно
        // вверх — щелчок, щелчок — топот, снова в полный рост. Заканчивается близко к гордой
        // стойке, чтобы рёв начинался без рывка
        private static AnimClip BuildIntroDisplay() => new AnimClip("intro_display", IntroDisplayTicks, loop: false)
            .Key(LayerBody, 0f, rot: -0.06f, oy: -8f, aux: -0.18f)
            .Key(LayerBody, 7f, rot: 0.05f, oy: 6f, aux: 0.2f)                  // anticipation: присел
            .Key(LayerBody, 18f, rot: -0.12f, oy: -12f, aux: -0.18f, ease: EaseMode.EaseOut) // поднялся
            .Key(LayerBody, 26f, rot: -0.1f, oy: -13f, aux: -0.2f)
            .Key(LayerBody, 32f, rot: -0.02f, oy: -6f, aux: 0.04f)              // панцирь пошёл вниз
            .Key(LayerBody, 40f, rot: -0.14f, oy: -14f, aux: -0.22f)            // и снова вверх
            .Key(LayerBody, 49f, rot: 0.08f, oy: 7f, aux: 0.28f, ease: EaseMode.EaseIn) // топот, шире
            .Key(LayerBody, 56f, rot: -0.1f, oy: -11f, aux: -0.16f)
            .Key(LayerBody, 66f, rot: -0.08f, oy: -10f, aux: -0.18f)
            .Key(LayerBody, IntroDisplayTicks, rot: -0.06f, oy: -8f, aux: -0.18f)
            .Key(LayerClawFront, 0f, rot: 0.5f, ox: -6f, oy: -12f, aux: 0.35f)
            .Key(LayerClawFront, 8f, rot: 0.2f, ox: 2f, oy: 10f, aux: 0.1f)     // anticipation вниз
            .Key(LayerClawFront, 20f, rot: 1.1f, ox: -10f, oy: -30f, aux: 0.75f, ease: EaseMode.EaseOut) // вверх
            .Key(LayerClawFront, 25f, rot: 1.16f, ox: -11f, oy: -33f, aux: -0.25f, ease: EaseMode.EaseIn) // клац
            .Key(LayerClawFront, 30f, rot: 1.1f, ox: -10f, oy: -31f, aux: 0.7f)
            .Key(LayerClawFront, 35f, rot: 1.14f, ox: -10f, oy: -33f, aux: -0.25f, ease: EaseMode.EaseIn) // клац
            .Key(LayerClawFront, 46f, rot: 0.9f, ox: -6f, oy: -22f, aux: 0.5f)
            .Key(LayerClawFront, 58f, rot: 1f, ox: -8f, oy: -26f, aux: 0.7f)
            .Key(LayerClawFront, IntroDisplayTicks, rot: 0.5f, ox: -6f, oy: -12f, aux: 0.35f)
            .Key(LayerClawBack, 0f, rot: 0.55f, ox: -6f, oy: -15f, aux: 0.35f)
            .Key(LayerClawBack, 13f, rot: 0.2f, ox: 2f, oy: 8f, aux: 0.1f)
            .Key(LayerClawBack, 26f, rot: 1.12f, ox: -10f, oy: -28f, aux: 0.75f, ease: EaseMode.EaseOut)
            .Key(LayerClawBack, 31f, rot: 1.18f, ox: -11f, oy: -31f, aux: -0.25f, ease: EaseMode.EaseIn) // клац
            .Key(LayerClawBack, 36f, rot: 1.12f, ox: -10f, oy: -29f, aux: 0.7f)
            .Key(LayerClawBack, 41f, rot: 1.16f, ox: -10f, oy: -31f, aux: -0.25f, ease: EaseMode.EaseIn) // клац
            .Key(LayerClawBack, 52f, rot: 0.92f, ox: -6f, oy: -20f, aux: 0.5f)
            .Key(LayerClawBack, 62f, rot: 1.02f, ox: -8f, oy: -25f, aux: 0.7f)
            .Key(LayerClawBack, IntroDisplayTicks, rot: 0.55f, ox: -6f, oy: -15f, aux: 0.35f)
            .Key(LayerCrown, 0f, oy: -2f)
            .Key(LayerCrown, 18f, rot: -0.05f, oy: -5f, aux: 0.3f)
            .Key(LayerCrown, 49f, rot: 0.07f, oy: 3f, aux: 0.2f)
            .Key(LayerCrown, 60f, rot: -0.04f, oy: -4f, aux: 0.5f)              // блик под самый рёв
            .Key(LayerCrown, IntroDisplayTicks, oy: -2f, aux: 0.15f)
            .Key(LayerLegs, 0f)
            .Key(LayerLegs, 18f, oy: 3f, aux: 0.2f)
            .Key(LayerLegs, 49f, oy: 7f, aux: 0.3f)
            .Key(LayerLegs, 60f, oy: 3f, aux: 0.2f)
            .Key(LayerLegs, IntroDisplayTicks, aux: 0.1f)
            .Key(LayerEyes, 0f, aux: 0.2f)
            .Key(LayerEyes, 20f, aux: 0.8f)
            .Key(LayerEyes, 49f, aux: 0.5f)
            .Key(LayerEyes, 66f, aux: 1f)
            .Key(LayerEyes, IntroDisplayTicks, aux: 0.8f)
            .Key(LayerJaw, 0f, aux: 0.05f)
            .Key(LayerJaw, 22f, aux: 0.35f)
            .Key(LayerJaw, 49f, aux: 0.1f)
            .Key(LayerJaw, IntroDisplayTicks, aux: 0.1f)
            .Event(3f, "display_shake")
            .Event(25f, "display_snap")
            .Event(31f, "display_snap")
            .Event(35f, "display_snap")
            .Event(41f, "display_snap")
            .Event(49f, "display_stomp");

        // ЛАКОМСТВО (King_crab.Feast.cs): замах назад → клешня в чашу, пинцер раскрыт → клац →
        // подъём над головой → подброс → пасть ловит → два жевка → хруст → довольно раздувается.
        // Положение передней клешни на хвате задаёт IK (FeastReach), клип даёт только наклон
        // и раскрытие пинцера; к подбросу IK отпускает, и клешню задирают ключи ниже
        private static AnimClip BuildFeast() => new AnimClip("feast", FeastTicks, loop: false)
            .Key(LayerBody, 0f, rot: -0.06f, oy: -8f, aux: -0.18f)              // из гордой стойки
            .Key(LayerBody, 6f, rot: -0.1f, oy: -10f, aux: -0.2f)               // anticipation: подался назад
            .Key(LayerBody, 26f, rot: 0.12f, ox: 12f, oy: 8f, aux: 0.08f, ease: EaseMode.EaseOut) // склонился к чаше
            .Key(LayerBody, 34f, rot: 0.14f, ox: 13f, oy: 10f, aux: 0.1f)
            .Key(LayerBody, 38f, rot: 0.12f, ox: 12f, oy: 8f, aux: 0.08f)
            .Key(LayerBody, 52f, rot: -0.04f, ox: 2f, oy: -4f, aux: -0.06f)
            .Key(LayerBody, FeastTossTick, rot: -0.14f, oy: -12f, aux: -0.14f, ease: EaseMode.EaseOut) // задрал морду
            .Key(LayerBody, 74f, rot: -0.16f, oy: -13f, aux: -0.16f)
            .Key(LayerBody, FeastChompTick, rot: 0.05f, oy: 4f, aux: 0.24f, ease: EaseMode.EaseIn) // поймал: плюх
            .Key(LayerBody, 80f, rot: -0.02f, oy: -2f, aux: -0.05f)
            .Key(LayerBody, 85f, oy: 1f, aux: 0.04f)
            .Key(LayerBody, FeastChewTick, oy: 3f, aux: 0.18f)                  // жевок
            .Key(LayerBody, 92f, oy: -1f, aux: -0.04f)
            .Key(LayerBody, FeastCrunchTick, rot: 0.04f, oy: 5f, aux: 0.26f, ease: EaseMode.EaseIn) // хруст
            .Key(LayerBody, 103f, rot: -0.05f, oy: -6f, aux: -0.12f)            // перелёт вверх
            .Key(LayerBody, 112f, rot: -0.07f, oy: -10f, aux: -0.2f)            // смакует, раздулся
            .Key(LayerBody, FeastTicks, rot: -0.06f, oy: -8f, aux: -0.18f)
            .Key(LayerClawFront, 0f, rot: 0.5f, ox: -6f, oy: -12f, aux: 0.35f)
            .Key(LayerClawFront, 6f, rot: 0.6f, ox: -14f, oy: -18f, aux: 0.2f, ease: EaseMode.EaseOut)
            .Key(LayerClawFront, 22f, rot: -0.25f, ox: 10f, oy: 20f, aux: 0.75f) // раскрыл пинцер над чашей
            .Key(LayerClawFront, 30f, rot: -0.35f, ox: 10f, oy: 22f, aux: 0.8f)
            .Key(LayerClawFront, FeastGrabTick, rot: -0.32f, ox: 10f, oy: 22f, aux: -0.25f, ease: EaseMode.EaseIn) // клац
            .Key(LayerClawFront, 38f, rot: -0.3f, ox: 10f, oy: 22f, aux: -0.1f)
            .Key(LayerClawFront, FeastLiftStart, rot: -0.3f, ox: 10f, oy: 22f, aux: -0.1f)
            .Key(LayerClawFront, 56f, rot: 0.8f, ox: -8f, oy: -46f, aux: -0.1f, ease: EaseMode.EaseOut)
            .Key(LayerClawFront, 60f, rot: 0.95f, ox: -6f, oy: -52f, aux: -0.12f) // замах подброса
            .Key(LayerClawFront, FeastTossTick, rot: 1.15f, ox: -2f, oy: -56f, aux: 0.7f, ease: EaseMode.EaseIn) // щелчком раскрыл
            .Key(LayerClawFront, 70f, rot: 0.7f, ox: -6f, oy: -30f, aux: 0.3f)
            .Key(LayerClawFront, 90f, rot: 0.5f, ox: -6f, oy: -14f, aux: 0.3f)
            .Key(LayerClawFront, FeastTicks, rot: 0.5f, ox: -6f, oy: -12f, aux: 0.35f)
            .Key(LayerClawBack, 0f, rot: 0.55f, ox: -6f, oy: -15f, aux: 0.35f)
            .Key(LayerClawBack, 26f, rot: 0.3f, ox: 4f, oy: -4f, aux: 0.2f)     // упёрлась, пока передняя тянется
            .Key(LayerClawBack, 66f, rot: 0.6f, ox: -4f, oy: -14f, aux: 0.4f)   // тоже приподнялась ловить
            .Key(LayerClawBack, 80f, rot: 0.45f, ox: -4f, oy: -8f, aux: 0.25f)
            .Key(LayerClawBack, FeastTicks, rot: 0.55f, ox: -6f, oy: -15f, aux: 0.35f)
            .Key(LayerCrown, 0f, oy: -2f)
            .Key(LayerCrown, FeastGrabTick, rot: 0.06f, oy: 2f)
            .Key(LayerCrown, FeastTossTick, rot: -0.08f, oy: -4f)
            .Key(LayerCrown, FeastChompTick, rot: 0.08f, oy: 3f)
            .Key(LayerCrown, FeastCrunchTick, rot: 0.06f, oy: 3f)
            .Key(LayerCrown, 112f, oy: -4f, aux: 0.4f)                          // довольна и корона
            .Key(LayerCrown, FeastTicks, oy: -2f, aux: 0.1f)
            .Key(LayerLegs, 0f)
            .Key(LayerLegs, 26f, oy: 3f, aux: 0.15f)                            // шире стойка: тянется вперёд
            .Key(LayerLegs, FeastLiftStart, oy: 2f, aux: 0.1f)
            .Key(LayerLegs, FeastChompTick, oy: 3f, aux: 0.05f)
            .Key(LayerLegs, FeastCrunchTick, oy: 4f, aux: 0.05f)
            .Key(LayerLegs, 112f)
            .Key(LayerEyes, 0f, aux: 0.2f)
            .Key(LayerEyes, 20f, aux: 0.6f)                                     // загорелись при виде лакомства
            .Key(LayerEyes, FeastGrabTick, aux: 0.8f)
            .Key(LayerEyes, FeastTossTick, aux: 0.5f)
            .Key(LayerEyes, FeastChompTick, aux: 0.15f)                         // зажмурился на глотке
            .Key(LayerEyes, FeastCrunchTick, aux: 0.3f)
            .Key(LayerEyes, 106f, aux: 1f)                                      // блаженство
            .Key(LayerEyes, FeastTicks, aux: 0.4f)
            .Key(LayerJaw, FeastChompTick - 7f, aux: 0.95f)
            .Key(LayerJaw, FeastChompTick, aux: 0.03f)
            .Key(LayerJaw, FeastChewTick - 4f, aux: 0.5f)
            .Key(LayerJaw, FeastChewTick, aux: 0.02f)
            .Key(LayerJaw, FeastCrunchTick - 4f, aux: 0.62f)
            .Key(LayerJaw, FeastCrunchTick, aux: 0f)
            .Key(LayerJaw, 112f, aux: 0.2f)
            .Key(LayerJaw, FeastTicks, aux: 0f)
            .Event(FeastGrabTick, "feast_grab")
            .Event(FeastTossTick, "feast_toss")
            .Event(FeastChompTick, "feast_chomp")
            .Event(FeastChewTick, "feast_chew")
            .Event(FeastCrunchTick, "feast_crunch");

        // ------------------------------------------------------------------------------------
        //  ХЛОПОК ОБЕИМИ КЛЕШНЯМИ
        // ------------------------------------------------------------------------------------

        // Развод больше НЕ симметричный: раньше claw_front и claw_back имели идентичные ключи —
        // самый заметный признак дешёвой анимации. Разведены на 4 тика и 0.08 рад, сходятся
        // в одну точку только в момент столкновения. Раньше клешни встречались на 52-м тике, а волны
        // и вспышка вылетали на 47-м, ещё из распахнутых: хлопка не было видно. ox < 0 — к середине туши
        private static AnimClip BuildTsunamiClap() => new AnimClip("tsunami_clap", TsunamiWindupTicks, loop: false)
            .Key(LayerClawFront, 0f)
            .Key(LayerClawFront, 4f, rot: -0.12f, ox: -8f, oy: 6f)                // anticipation: внутрь
            .Key(LayerClawFront, 14f, rot: 0.35f, ox: 8f, oy: -8f, aux: 0.3f, ease: EaseMode.EaseIn)
            .Key(LayerClawFront, 28f, rot: 0.8f, ox: 28f, oy: -20f, aux: 0.55f)
            .Key(LayerClawFront, 36f, rot: 1f, ox: 36f, oy: -27f, aux: 0.7f)
            .Key(LayerClawFront, 40f, rot: 1.12f, ox: 42f, oy: -31f, aux: 0.8f)   // перелёт ШИРЕ, чем надо
            .Key(LayerClawFront, 41f, rot: 1.1f, ox: 41f, oy: -30f, aux: 0.75f, ease: EaseMode.EaseIn)
            .Key(LayerClawFront, 45f, rot: -1.06f, ox: -22f, oy: 38f, aux: -0.3f)  // сошлись: к метке клешни уже вместе
            .Key(LayerClawFront, 55f, rot: -1.02f, ox: -19f, oy: 37f, aux: -0.25f)
            .Key(LayerClawBack, 0f)
            .Key(LayerClawBack, 6f, rot: -0.08f, ox: -6f, oy: 4f)
            .Key(LayerClawBack, 18f, rot: 0.32f, ox: 6f, oy: -7f, aux: 0.3f, ease: EaseMode.EaseIn)
            .Key(LayerClawBack, 31f, rot: 0.62f, ox: 24f, oy: -18f, aux: 0.5f)
            .Key(LayerClawBack, 39f, rot: 0.8f, ox: 34f, oy: -25f, aux: 0.7f)
            .Key(LayerClawBack, 41f, rot: 0.86f, ox: 38f, oy: -28f, aux: 0.8f, ease: EaseMode.EaseIn)
            .Key(LayerClawBack, 45f, rot: -1.5f, ox: -22f, oy: 34f, aux: -0.3f)
            .Key(LayerClawBack, 55f, rot: -1.46f, ox: -19f, oy: 33f, aux: -0.25f)
            .Key(LayerBody, 0f)
            .Key(LayerBody, 26f, rot: -0.05f, oy: -6f, aux: -0.14f)
            .Key(LayerBody, 41f, rot: -0.08f, oy: -12f, aux: -0.24f, ease: EaseMode.EaseIn) // набрал воздуха, вытянулся
            .Key(LayerBody, 46f, rot: 0.06f, oy: 5f, aux: 0.34f)
            .Key(LayerBody, 55f, rot: 0.06f, oy: 4f, aux: 0.3f)
            .Key(LayerCrown, 0f)
            .Key(LayerCrown, 41f, oy: -4f, ease: EaseMode.EaseIn)
            .Key(LayerCrown, 47f, oy: 3f, rot: 0.12f)
            .Key(LayerCrown, 55f, oy: 3f, rot: 0.12f)
            .Key(LayerLegs, 0f)
            .Key(LayerLegs, 40f, oy: -2f, aux: 0.1f)
            .Key(LayerLegs, 47f, oy: 6f, aux: 0.18f)                            // вдавливает в грунт
            .Key(LayerLegs, 55f, oy: 6f, aux: 0.18f)
            .Key(LayerEyes, 0f)
            .Key(LayerEyes, 40f, aux: 0.4f)
            .Key(LayerEyes, 55f, aux: 0.6f)
            .Key(LayerJaw, 0f, aux: 0f)
            .Key(LayerJaw, 40f, aux: 0.5f)
            .Key(LayerJaw, 47f, aux: 0.1f)
            .Key(LayerJaw, 55f, aux: 0.1f)
            .Event(38f, "clap_apex")
            .Event(47f, "clap_release");

        private static AnimClip BuildClapRecover() => new AnimClip("clap_recover", RecoverTicks, loop: false)
            .Key(LayerClawFront, 0f, rot: -1.06f, ox: -22f, oy: 38f, aux: -0.3f)
            .Key(LayerClawFront, 2f, rot: -1.02f, ox: -20f, oy: 37f, aux: -0.25f) // держат миг столкновения
            .Key(LayerClawFront, 6f, rot: -0.5f, ox: 14f, oy: 16f, aux: 0.25f)   // разлетаются от отдачи
            .Key(LayerClawFront, 10f, rot: -0.62f, ox: 8f, oy: 20f, aux: 0.05f)  // вибрация
            .Key(LayerClawFront, 13f, rot: -0.54f, ox: 12f, oy: 17f, aux: 0.08f)
            .Key(LayerClawFront, 19f, rot: -0.26f, ox: 6f, oy: 8f)               // подъём в стойку
            .Key(LayerClawFront, 26f)
            .Key(LayerClawBack, 0f, rot: -1.5f, ox: -22f, oy: 34f, aux: -0.3f)
            .Key(LayerClawBack, 3f, rot: -1.44f, ox: -20f, oy: 33f, aux: -0.25f)
            .Key(LayerClawBack, 8f, rot: -0.62f, ox: 12f, oy: 14f, aux: 0.25f)
            .Key(LayerClawBack, 12f, rot: -0.74f, ox: 7f, oy: 17f, aux: 0.05f)
            .Key(LayerClawBack, 15f, rot: -0.66f, ox: 10f, oy: 15f, aux: 0.08f)
            .Key(LayerClawBack, 21f, rot: -0.28f, ox: 5f, oy: 6f)
            .Key(LayerClawBack, 26f)
            .Key(LayerBody, 0f, rot: 0.08f, oy: 4f, aux: 0.35f)
            .Key(LayerBody, 4f, rot: 0.02f, oy: -6f, aux: -0.15f, ease: EaseMode.EaseOut) // подбросило
            .Key(LayerBody, 10f, rot: 0.04f, oy: 3f, aux: 0.14f)
            .Key(LayerBody, 17f, rot: -0.01f, oy: -1f, aux: -0.04f)
            .Key(LayerBody, 26f)
            .Key(LayerCrown, 0f, oy: 3f, rot: 0.12f)
            .Key(LayerCrown, 4f, oy: -9f, rot: -0.16f)                          // подскок и два перелёта
            .Key(LayerCrown, 11f, oy: 3f, rot: 0.08f)
            .Key(LayerCrown, 18f, oy: -1f, rot: -0.03f)
            .Key(LayerCrown, 26f)
            .Key(LayerLegs, 0f, oy: 6f, aux: 0.18f)
            .Key(LayerLegs, 8f, oy: 3f, aux: 0.12f)
            .Key(LayerLegs, 26f)
            .Key(LayerEyes, 0f, aux: 0.6f)
            .Key(LayerEyes, 26f);

        // ------------------------------------------------------------------------------------
        //  ПОДКОП: ТРИ КЛИПА ВМЕСТО СТАТИЧНОГО «TUCKED»
        // ------------------------------------------------------------------------------------

        // Ныряет РУКАМИ: клешни вбиваются в грунт вперёд-вниз, гребут назад, тело идёт носом вниз.
        private static AnimClip BuildBurrowDive() => new AnimClip("burrow_dive", BurrowSinkTicks, loop: false)
            .Key(LayerClawFront, 0f)
            .Key(LayerClawFront, 4f, rot: -1f, ox: 24f, oy: 40f, aux: 0.3f, ease: EaseMode.EaseIn)
            .Key(LayerClawFront, 10f, rot: -0.85f, ox: -8f, oy: 34f, aux: -0.1f) // гребок назад
            .Key(LayerClawFront, 16f, rot: -0.78f, ox: -12f, oy: 31f, aux: -0.25f)
            .Key(LayerClawFront, 22f, rot: -0.75f, ox: -12f, oy: 30f, aux: -0.25f)
            .Key(LayerClawBack, 0f)
            .Key(LayerClawBack, 6f, rot: -0.95f, ox: 20f, oy: 38f, aux: 0.3f, ease: EaseMode.EaseIn)
            .Key(LayerClawBack, 13f, rot: -0.84f, ox: -6f, oy: 33f, aux: -0.1f)
            .Key(LayerClawBack, 22f, rot: -0.75f, ox: -12f, oy: 30f, aux: -0.25f)
            .Key(LayerBody, 0f)
            .Key(LayerBody, 4f, rot: -0.04f, oy: -3f, aux: -0.08f)              // anticipation
            .Key(LayerBody, 10f, rot: 0.2f, oy: 6f, aux: 0.2f, ease: EaseMode.EaseIn)
            .Key(LayerBody, 22f, rot: 0.14f, oy: 4f, aux: 0.15f)
            .Key(LayerCrown, 0f)
            .Key(LayerCrown, 10f, rot: 0.2f, oy: 4f)
            .Key(LayerLegs, 0f)
            .Key(LayerLegs, 10f, oy: 4f, aux: 0.15f)
            .Key(LayerLegs, 22f, oy: 6f, aux: 0.1f, aux2: 1f)                   // лапы больше не шагают
            .Event(4f, "burrow_dig");

        // Под землёй король ГРЕБЁТ: клешни попеременно (фазы 0 и 24), тело волнообразно кренится.
        // Игрок этого не видит — но метки гребков задают РИТМ пыли на поверхности.
        // ПЛАВАНИЕ (King_crab.Swim.cs): туша идёт короной вперёд, гребут лапы, а клешни
        // прижаты к телу назад — обтекаемо, как у Latcher. Лёгкое покачивание, чтобы не застыли
        private static AnimClip BuildSwimGlide() => new AnimClip("swim_glide", 44f, loop: true)
            .Key(LayerBody, 0f, oy: -2f)
            .Key(LayerBody, 22f, rot: 0.02f, oy: 1f)
            .Key(LayerBody, 44f, oy: -2f)
            .Key(LayerClawFront, 0f, rot: -0.7f, ox: -18f, oy: 34f, aux: -0.1f)
            .Key(LayerClawFront, 20f, rot: -0.62f, ox: -16f, oy: 30f, aux: 0f)
            .Key(LayerClawFront, 44f, rot: -0.7f, ox: -18f, oy: 34f, aux: -0.1f)
            .Key(LayerClawBack, 4f, rot: -0.72f, ox: -18f, oy: 36f, aux: -0.1f)
            .Key(LayerClawBack, 26f, rot: -0.64f, ox: -16f, oy: 31f, aux: 0f)
            .Key(LayerClawBack, 44f, rot: -0.72f, ox: -18f, oy: 36f, aux: -0.1f)
            .Key(LayerCrown, 0f)
            .Key(LayerCrown, 22f, rot: -0.04f, oy: 1f)
            .Key(LayerCrown, 44f)
            .Key(LayerEyes, 0f, aux: 0.3f);

        private static AnimClip BuildBurrowSwim() => new AnimClip("burrow_swim", BurrowSwimClipTicks, loop: true)
            .Key(LayerClawFront, 0f, rot: -0.55f, ox: 12f, oy: 26f, aux: -0.1f)
            .Key(LayerClawFront, 12f, rot: -0.8f, ox: -14f, oy: 32f, aux: -0.25f)
            .Key(LayerClawFront, 24f, rot: -0.75f, ox: -12f, oy: 30f, aux: -0.2f)
            .Key(LayerClawFront, 36f, rot: -0.6f, ox: 6f, oy: 27f, aux: -0.15f)
            .Key(LayerClawBack, 0f, rot: -0.78f, ox: -13f, oy: 31f, aux: -0.25f)
            .Key(LayerClawBack, 12f, rot: -0.62f, ox: 4f, oy: 27f, aux: -0.15f)
            .Key(LayerClawBack, 24f, rot: -0.55f, ox: 12f, oy: 26f, aux: -0.1f)
            .Key(LayerClawBack, 36f, rot: -0.8f, ox: -14f, oy: 32f, aux: -0.25f)
            .Key(LayerBody, 0f, rot: 0.06f, aux: 0.1f)
            .Key(LayerBody, 16f, rot: -0.06f, aux: 0.05f)
            .Key(LayerBody, 32f, rot: 0.04f, aux: 0.12f)
            .Key(LayerLegs, 0f, oy: 6f, aux2: 1f)
            .Event(2f, "burrow_stroke")
            .Event(26f, "burrow_stroke");

        // Вылет: краб РАСКРЫВАЕТСЯ как взрыв, корона взлетает, потом группируется к падению.
        private static AnimClip BuildBurrowErupt() => new AnimClip("burrow_erupt", BurrowEruptClipTicks, loop: false)
            .Key(LayerClawFront, 0f, rot: -0.78f, ox: -13f, oy: 31f, aux: -0.25f)
            .Key(LayerClawFront, 3f, rot: 0.9f, ox: -14f, oy: -30f, aux: 0.8f, ease: EaseMode.EaseOut)
            .Key(LayerClawFront, 10f, rot: 1.05f, ox: -16f, oy: -34f, aux: 0.85f)
            .Key(LayerClawFront, 20f, rot: 0.2f, ox: -6f, oy: -6f, aux: 0.3f)
            .Key(LayerClawFront, 34f, rot: -0.9f, ox: 20f, oy: 34f, aux: 0f)    // стык с jump_fall
            .Key(LayerClawBack, 0f, rot: -0.78f, ox: -13f, oy: 31f, aux: -0.25f)
            .Key(LayerClawBack, 5f, rot: 0.86f, ox: -14f, oy: -28f, aux: 0.8f, ease: EaseMode.EaseOut)
            .Key(LayerClawBack, 12f, rot: 1f, ox: -16f, oy: -32f, aux: 0.85f)
            .Key(LayerClawBack, 22f, rot: 0.16f, ox: -6f, oy: -4f, aux: 0.3f)
            .Key(LayerClawBack, 34f, rot: -0.86f, ox: 14f, oy: 32f, aux: 0f)
            .Key(LayerBody, 0f, rot: 0.14f, oy: 4f, aux: 0.15f)
            .Key(LayerBody, 3f, rot: -0.14f, oy: -8f, aux: -0.3f, ease: EaseMode.EaseOut)
            .Key(LayerBody, 12f, rot: -0.1f, oy: -5f, aux: -0.24f)
            .Key(LayerBody, 22f, rot: 0.04f, aux: -0.05f)
            .Key(LayerBody, 34f, rot: 0.16f, aux: 0.15f)
            .Key(LayerCrown, 0f, oy: 2f)
            .Key(LayerCrown, 10f, oy: -10f, aux: 0.4f)
            .Key(LayerCrown, 22f, oy: -3f, aux: 0.15f)
            .Key(LayerCrown, 34f, oy: 5f)
            .Key(LayerLegs, 0f, oy: 6f, aux2: 1f)
            .Key(LayerLegs, 10f, oy: -4f, aux: 0.2f, aux2: 1f)
            .Key(LayerLegs, 34f, aux2: 1f)
            .Key(LayerEyes, 0f, aux: 0.3f)
            .Key(LayerEyes, 8f, aux: 0.8f)
            .Key(LayerEyes, 34f, aux: 0.4f)
            .Key(LayerJaw, 0f, aux: 0.2f)
            .Key(LayerJaw, 8f, aux: 0.72f)
            .Key(LayerJaw, 34f, aux: 0.2f)
            .Event(1f, "burrow_out");

        // Рывок сквозь воду: тело вытянуто, клешни прижаты назад, корону придавило, пасть закрыта —
        // раскроется burrow_erupt уже над водой. После 14 тиков держит позу до поверхности
        private static AnimClip BuildWaterDash() => new AnimClip("water_dash", 14f, loop: false)
            .Key(LayerBody, 0f, rot: 0.08f, oy: 6f, aux: 0.18f)
            .Key(LayerBody, 3f, rot: -0.1f, oy: -10f, aux: -0.4f, ease: EaseMode.EaseOut)
            .Key(LayerBody, 14f, rot: -0.06f, oy: -4f, aux: -0.3f)
            .Key(LayerClawFront, 0f, rot: -0.78f, ox: -13f, oy: 31f, aux: -0.25f)
            .Key(LayerClawFront, 4f, rot: -1f, ox: -20f, oy: 40f, aux: -0.3f, ease: EaseMode.EaseOut)
            .Key(LayerClawFront, 14f, rot: -0.92f, ox: -18f, oy: 36f, aux: -0.25f)
            .Key(LayerClawBack, 0f, rot: -0.78f, ox: -13f, oy: 31f, aux: -0.25f)
            .Key(LayerClawBack, 6f, rot: -1f, ox: -20f, oy: 40f, aux: -0.3f, ease: EaseMode.EaseOut)
            .Key(LayerClawBack, 14f, rot: -0.92f, ox: -18f, oy: 36f, aux: -0.25f)
            .Key(LayerCrown, 0f, oy: 2f)
            .Key(LayerCrown, 4f, rot: -0.1f, oy: 6f)
            .Key(LayerCrown, 14f, rot: -0.05f, oy: 3f)
            .Key(LayerLegs, 0f, oy: 6f, aux2: 1f)
            .Key(LayerLegs, 14f, aux2: 1f)
            .Key(LayerEyes, 0f, aux: 0.6f)
            .Key(LayerEyes, 14f, aux: 1f)
            .Key(LayerJaw, 0f, aux: 0.1f)
            .Key(LayerJaw, 14f, aux: 0.1f);

        // Посадка после вылета/подкопа — один-шот, чтобы не удлинять боевую стадию.
        private static AnimClip BuildBurrowLand() => new AnimClip("burrow_land", RecoverTicks, loop: false)
            .Envelope(1f, 6f)
            .Key(LayerBody, 0f)
            .Key(LayerBody, 3f, oy: 12f, aux: 0.45f, ease: EaseMode.EaseIn)
            .Key(LayerBody, 8f, oy: -4f, aux: -0.12f)
            .Key(LayerBody, 14f, oy: 3f, aux: 0.12f)
            .Key(LayerBody, 20f, oy: -1f, aux: -0.03f)
            .Key(LayerBody, 26f)
            .Key(LayerClawFront, 0f)
            .Key(LayerClawFront, 3f, rot: -0.3f, ox: 12f, oy: 18f, aux: -0.1f)
            .Key(LayerClawFront, 12f, rot: -0.08f, ox: 3f, oy: 4f)
            .Key(LayerClawFront, 26f)
            .Key(LayerClawBack, 0f)
            .Key(LayerClawBack, 5f, rot: -0.28f, ox: 10f, oy: 16f, aux: -0.1f)
            .Key(LayerClawBack, 14f, rot: -0.06f, ox: 2f, oy: 3f)
            .Key(LayerClawBack, 26f)
            .Key(LayerCrown, 0f)
            .Key(LayerCrown, 3f, oy: 7f)
            .Key(LayerCrown, 9f, oy: -8f, rot: 0.16f)
            .Key(LayerCrown, 16f, oy: 2f, rot: -0.04f)
            .Key(LayerCrown, 26f)
            .Key(LayerLegs, 0f)
            .Key(LayerLegs, 4f, oy: 7f, aux: 0.2f)
            .Key(LayerLegs, 14f, oy: 2f, aux: 0.08f)
            .Key(LayerLegs, 26f);

        // ------------------------------------------------------------------------------------
        //  НАСТРОЕНЧЕСКИЕ ПОЗЫ
        // ------------------------------------------------------------------------------------

        // «Гордая поза»: третий ключ со сдвигом фазы, чтобы дыхание не было симметричной
        // синусоидой. Корона живёт своим ритмом (её период доводит UpdateBreathing).
        private static AnimClip BuildProud() => new AnimClip("proud", 100f, loop: true)
            .Key(LayerBody, 0f, rot: -0.06f, oy: -8f, aux: -0.18f)
            .Key(LayerBody, 42f, rot: -0.05f, oy: -10f, aux: -0.2f)
            .Key(LayerBody, 66f, rot: -0.045f, oy: -11f, aux: -0.18f)
            .Key(LayerClawFront, 0f, rot: 0.5f, ox: -6f, oy: -12f, aux: 0.35f)
            .Key(LayerClawFront, 44f, rot: 0.55f, ox: -6f, oy: -15f, aux: 0.38f)
            .Key(LayerClawFront, 72f, rot: 0.52f, ox: -6f, oy: -13f, aux: 0.35f)
            .Key(LayerClawBack, 0f, rot: 0.55f, ox: -6f, oy: -15f, aux: 0.35f)
            .Key(LayerClawBack, 38f, rot: 0.5f, ox: -6f, oy: -12f, aux: 0.32f)
            .Key(LayerClawBack, 64f, rot: 0.56f, ox: -6f, oy: -16f, aux: 0.36f)
            .Key(LayerCrown, 0f, oy: -2f)
            .Key(LayerCrown, 50f, rot: 0.03f, oy: -4f)
            .Key(LayerEyes, 0f, aux: 0.15f)
            .Key(LayerEyes, 50f, aux: 0.25f)
            .Key(LayerJaw, 0f, aux: 0.05f)
            .Key(LayerJaw, 50f, aux: 0.08f);

        // Одиночный жест раз в ~4 секунды: щелчок пинцером и доворот корпуса к игроку.
        private static AnimClip BuildProudFlourish() => new AnimClip("proud_flourish", 44f, loop: false)
            .Envelope(4f, 8f)
            .Key(LayerBody, 0f)
            .Key(LayerBody, 12f, rot: 0.05f, ease: EaseMode.EaseOut)
            .Key(LayerBody, 30f, rot: 0.04f)
            .Key(LayerBody, 44f)
            .Key(LayerClawFront, 0f)
            .Key(LayerClawFront, 10f, rot: 0.14f, oy: -6f, aux: 0.4f)
            .Key(LayerClawFront, 14f, aux: -0.15f, rot: 0.1f, oy: -4f)          // клац
            .Key(LayerClawFront, 22f, rot: 0.12f, oy: -5f, aux: 0.3f)
            .Key(LayerClawFront, 26f, aux: -0.1f, rot: 0.09f)
            .Key(LayerClawFront, 44f)
            .Key(LayerCrown, 0f)
            .Key(LayerCrown, 14f, rot: 0.06f, oy: -2f)
            .Key(LayerCrown, 44f);

        // «Недовольство»: на 28–30 тике голова уже НАЧИНАЕТ подниматься, чтобы кроссфейд
        // в стойку подхватил начатое движение, а не дёрнул из мёртвой позы.
        private static AnimClip BuildDispleased() => new AnimClip("displeased", SulkTicks, loop: false)
            .Key(LayerBody, 0f)
            .Key(LayerBody, 14f, rot: 0.13f, oy: 9f, aux: 0.25f, ease: EaseMode.EaseOut)
            .Key(LayerBody, 26f, rot: 0.14f, oy: 10f, aux: 0.25f)
            .Key(LayerBody, 30f, rot: 0.11f, oy: 7f, aux: 0.2f)                 // начало подъёма
            .Key(LayerClawFront, 0f)
            .Key(LayerClawFront, 14f, rot: -0.85f, ox: 2f, oy: 42f, aux: -0.25f)
            .Key(LayerClawFront, 30f, rot: -0.8f, ox: 2f, oy: 39f, aux: -0.22f)
            .Key(LayerClawBack, 0f)
            .Key(LayerClawBack, 17f, rot: -0.85f, ox: 2f, oy: 42f, aux: -0.25f)
            .Key(LayerClawBack, 30f, rot: -0.82f, ox: 2f, oy: 40f, aux: -0.24f)
            .Key(LayerCrown, 0f)
            .Key(LayerCrown, 16f, rot: 0.22f, ox: 7f, oy: 5f)
            .Key(LayerCrown, 30f, rot: 0.23f, ox: 8f, oy: 5f)
            .Key(LayerJaw, 0f, aux: 0f)
            .Key(LayerJaw, 14f, aux: 0.26f)
            .Key(LayerJaw, 30f, aux: 0.1f)
            .Event(14f, "sulk_sigh");

        // ОГЛУШЕНИЕ (King_crab.Stagger.cs): туша плюхается, клешни падают на песок раскрытыми,
        // корона съезжает набок; дальше — ватное покачивание, пока король не очнётся.
        // Длина = самое долгое оглушение; короткое просто обрывается кроссфейдом в стойку
        private static AnimClip BuildStagger() => new AnimClip("stagger", StaggerTicksFullHealth, loop: false)
            .Key(LayerBody, 0f)
            .Key(LayerBody, 4f, rot: 0.10f, oy: 10f, aux: 0.35f, ease: EaseMode.EaseIn)   // плюх
            .Key(LayerBody, 10f, rot: 0.16f, oy: 14f, aux: 0.24f)
            .Key(LayerBody, 30f, rot: 0.12f, ox: -4f, oy: 13f, aux: 0.2f)                 // ватное покачивание
            .Key(LayerBody, 52f, rot: 0.17f, ox: 4f, oy: 15f, aux: 0.24f)
            .Key(LayerBody, 74f, rot: 0.12f, ox: -4f, oy: 13f, aux: 0.2f)
            .Key(LayerBody, 96f, rot: 0.17f, ox: 4f, oy: 15f, aux: 0.24f)
            .Key(LayerBody, 116f, rot: 0.13f, ox: -2f, oy: 13f, aux: 0.2f)
            .Key(LayerBody, StaggerTicksFullHealth, rot: 0.08f, oy: 8f, aux: 0.12f)        // начинает подниматься
            .Key(LayerClawFront, 0f)
            .Key(LayerClawFront, 5f, rot: -0.9f, ox: 6f, oy: 46f, aux: 0.5f, ease: EaseMode.EaseIn) // клешня в песок
            .Key(LayerClawFront, 9f, rot: -0.82f, ox: 5f, oy: 42f, aux: 0.42f)          // отскок
            .Key(LayerClawFront, 40f, rot: -0.88f, ox: 4f, oy: 46f, aux: 0.5f)
            .Key(LayerClawFront, 80f, rot: -0.84f, ox: 4f, oy: 44f, aux: 0.4f)
            .Key(LayerClawFront, StaggerTicksFullHealth, rot: -0.6f, ox: 2f, oy: 32f, aux: 0.3f)
            .Key(LayerClawBack, 0f)
            .Key(LayerClawBack, 8f, rot: -0.9f, ox: 6f, oy: 46f, aux: 0.5f, ease: EaseMode.EaseIn)
            .Key(LayerClawBack, 12f, rot: -0.82f, ox: 5f, oy: 42f, aux: 0.42f)
            .Key(LayerClawBack, 46f, rot: -0.87f, ox: 4f, oy: 45f, aux: 0.48f)
            .Key(LayerClawBack, 88f, rot: -0.85f, ox: 4f, oy: 44f, aux: 0.42f)
            .Key(LayerClawBack, StaggerTicksFullHealth, rot: -0.62f, ox: 2f, oy: 33f, aux: 0.3f)
            .Key(LayerCrown, 0f)
            .Key(LayerCrown, 6f, rot: 0.28f, ox: 8f, oy: 6f)                              // корона съехала
            .Key(LayerCrown, 40f, rot: 0.22f, ox: 7f, oy: 5f)
            .Key(LayerCrown, 70f, rot: 0.30f, ox: 8f, oy: 6f)
            .Key(LayerCrown, 100f, rot: 0.24f, ox: 7f, oy: 5f)
            .Key(LayerCrown, StaggerTicksFullHealth, rot: 0.15f, ox: 4f, oy: 3f)
            .Key(LayerLegs, 0f)
            .Key(LayerLegs, 5f, oy: 6f, aux: 0.25f)                                       // лапы разъехались
            .Key(LayerLegs, StaggerTicksFullHealth, oy: 4f, aux: 0.15f)
            .Key(LayerEyes, 0f)
            .Key(LayerEyes, StaggerTicksFullHealth)
            .Key(LayerJaw, 0f, aux: 0f)
            .Key(LayerJaw, 4f, aux: 0.55f)
            .Key(LayerJaw, 30f, aux: 0.4f)
            .Key(LayerJaw, StaggerTicksFullHealth, aux: 0.25f)
            .Event(2f, "stagger_start")
            .Event(14f, "sulk_sigh");

        // «Забота о короне» — 40 тиков = CrownCareTicks (было 25, и 15 тиков поза стояла).
        // Фазы: 0–10 вскидывание, 10–26 удержание с микро-поправками, 26–40 опускание.
        private static AnimClip BuildGuardCrown() => new AnimClip("guard_crown", CrownCareTicks, loop: false)
            .Key(LayerClawBack, 0f)
            .Key(LayerClawBack, 10f, rot: 1.2f, ox: -14f, oy: -30f, ease: EaseMode.EaseOut)
            .Key(LayerClawBack, 14f, rot: 1.22f, ox: -14f, oy: -31f)            // подправляет корону
            .Key(LayerClawBack, 20f, rot: 1.18f, ox: -12f, oy: -29f)
            .Key(LayerClawBack, 26f, rot: 1.21f, ox: -15f, oy: -31f)
            .Key(LayerClawBack, 40f, rot: 0.2f, ox: -2f, oy: -4f, ease: EaseMode.EaseIn)
            .Key(LayerClawFront, 0f)
            .Key(LayerClawFront, 12f, ox: 8f, oy: -6f, aux: 0.3f)
            .Key(LayerClawFront, 30f, ox: 7f, oy: -5f, aux: 0.28f)
            .Key(LayerClawFront, 40f)
            .Key(LayerBody, 0f)
            .Key(LayerBody, 12f, rot: 0.08f, ox: -7f, oy: 5f, ease: EaseMode.EaseOut)
            .Key(LayerBody, 28f, rot: 0.09f, ox: -8f, oy: 6f)
            .Key(LayerBody, 40f, rot: 0.03f, ox: -3f, oy: 2f)
            .Key(LayerLegs, 0f)
            .Key(LayerLegs, 14f, ox: -6f, aux: 0.08f)
            .Key(LayerLegs, 40f);

        // ------------------------------------------------------------------------------------
        //  ЯРОСТЬ ОТ УРОНА
        // ------------------------------------------------------------------------------------

        // Лучший клип набора: три пересечения нуля. Метка rage_slam теперь ПОТРЕБЛЯЕТСЯ —
        // пыль, кольцо и звук уходят в кадр удара клешнёй, а не в момент получения урона.
        private static AnimClip BuildRage() => new AnimClip("rage", 26f, loop: false)
            .Envelope(2f, 6f)
            .Key(LayerBody, 0f)
            .Key(LayerBody, 7f, rot: -0.14f, oy: -14f, aux: -0.14f, ease: EaseMode.EaseOut)
            .Key(LayerBody, 12f, rot: -0.13f, oy: -12f, aux: -0.12f)
            .Key(LayerBody, 16f, rot: 0.14f, oy: 6f, aux: 0.3f, ease: EaseMode.EaseIn)
            .Key(LayerBody, 20f, oy: 2f, aux: -0.05f)
            .Key(LayerBody, 26f)
            .Key(LayerClawFront, 0f)
            .Key(LayerClawFront, 7f, rot: 0.9f, ox: -10f, oy: -24f, aux: 0.6f)
            .Key(LayerClawFront, 16f, rot: -1.1f, ox: 26f, oy: 44f, aux: -0.35f, ease: EaseMode.EaseIn)
            .Key(LayerClawFront, 19f, rot: -1.16f, ox: 28f, oy: 48f, aux: -0.35f)  // перелёт
            .Key(LayerClawFront, 26f)
            .Key(LayerClawBack, 0f)
            .Key(LayerClawBack, 9f, rot: 0.5f, ox: -8f, oy: -12f, aux: 0.4f)
            .Key(LayerClawBack, 17f, rot: 0.62f, ox: -9f, oy: -16f, aux: 0.45f) // балансирует вверх
            .Key(LayerClawBack, 26f)
            .Key(LayerCrown, 0f)
            .Key(LayerCrown, 8f, rot: -0.14f, oy: -5f)
            .Key(LayerCrown, 17f, rot: 0.16f, oy: 3f)
            .Key(LayerCrown, 22f, rot: -0.05f, oy: -1f)
            .Key(LayerCrown, 26f)
            .Key(LayerLegs, 0f)
            .Key(LayerLegs, 16f, oy: 5f, aux: 0.16f)
            .Key(LayerLegs, 26f)
            .Key(LayerEyes, 0f, aux: 1f)
            .Key(LayerEyes, 20f, aux: 1f)
            .Key(LayerEyes, 26f, aux: 0.4f)
            .Key(LayerJaw, 0f, aux: 0.4f)
            .Key(LayerJaw, 16f, aux: 0.9f)
            .Key(LayerJaw, 26f, aux: 0f)
            .Event(16f, "rage_slam");

        // ------------------------------------------------------------------------------------
        //  «ЯРОСТЬ ОКЕАНА» — СВОИ ПОЗЫ ВМЕСТО ПЕРЕИСПОЛЬЗОВАННЫХ БОЕВЫХ
        // ------------------------------------------------------------------------------------

        // Разгорание: не позирует, а УПИРАЕТСЯ — клешни вбиты в грунт, всю тушу трясёт.
        private static AnimClip BuildRageIgnite() => new AnimClip("rage_ignite", RageIgniteTicks, loop: false)
            .Key(LayerBody, 0f)
            .Key(LayerBody, 6f, rot: 0.1f, oy: 6f, aux: 0.22f, ease: EaseMode.EaseIn)
            .Key(LayerBody, 13f, rot: 0.08f, oy: 7f, ox: -3f, aux: 0.2f)        // тряска туши
            .Key(LayerBody, 19f, rot: 0.11f, oy: 6f, ox: 3f, aux: 0.24f)
            .Key(LayerBody, 25f, rot: 0.07f, oy: 8f, ox: -2f, aux: 0.2f)
            .Key(LayerBody, 31f, rot: 0.1f, oy: 6f, ox: 2f, aux: 0.24f)
            .Key(LayerBody, 38f, rot: -0.06f, oy: -4f, aux: -0.1f, ease: EaseMode.EaseOut)
            .Key(LayerBody, 45f, rot: -0.1f, oy: -8f, aux: -0.16f)
            .Key(LayerClawFront, 0f)
            .Key(LayerClawFront, 6f, rot: -0.95f, ox: 26f, oy: 42f, aux: -0.2f, ease: EaseMode.EaseIn)
            .Key(LayerClawFront, 20f, rot: -0.98f, ox: 28f, oy: 44f, aux: -0.25f)
            .Key(LayerClawFront, 32f, rot: -0.94f, ox: 26f, oy: 42f, aux: -0.2f)
            .Key(LayerClawFront, 45f, rot: -0.2f, ox: 8f, oy: 10f, aux: 0.3f)
            .Key(LayerClawBack, 0f)
            .Key(LayerClawBack, 9f, rot: -0.92f, ox: 22f, oy: 40f, aux: -0.2f, ease: EaseMode.EaseIn)
            .Key(LayerClawBack, 24f, rot: -0.96f, ox: 24f, oy: 43f, aux: -0.25f)
            .Key(LayerClawBack, 36f, rot: -0.9f, ox: 22f, oy: 40f, aux: -0.2f)
            .Key(LayerClawBack, 45f, rot: -0.16f, ox: 6f, oy: 9f, aux: 0.3f)
            .Key(LayerCrown, 0f)
            .Key(LayerCrown, 12f, rot: 0.14f, oy: 3f)
            .Key(LayerCrown, 22f, rot: -0.12f, oy: 2f)
            .Key(LayerCrown, 32f, rot: 0.1f, oy: 3f)
            .Key(LayerCrown, 45f, rot: -0.06f, oy: -4f, aux: 0.4f)
            .Key(LayerLegs, 0f)
            .Key(LayerLegs, 10f, oy: 6f, aux: 0.2f)
            .Key(LayerLegs, 45f, oy: 4f, aux: 0.25f)
            .Key(LayerEyes, 0f, aux: 0.4f)
            .Key(LayerEyes, 45f, aux: 1f)
            .Key(LayerJaw, 0f, aux: 0.1f)
            .Key(LayerJaw, 13f, aux: 0.3f)
            .Key(LayerJaw, 25f, aux: 0.4f)
            .Key(LayerJaw, 38f, aux: 0.95f)
            .Key(LayerJaw, 45f, aux: 1f)
            .Event(6f, "rage_beat")
            .Event(19f, "rage_beat")
            .Event(31f, "rage_beat")
            .Event(44f, "rage_flare");

        // Перед нырком король РОЕТ: клешни по очереди загребают песок и швыряют его назад, тело качает
        private static AnimClip BuildBurrowPrep() => new AnimClip("burrow_prep", BurrowPrepTicks, loop: false)
            .Key(LayerBody, 0f)
            .Key(LayerBody, 5f, rot: -0.05f, oy: -3f, aux: -0.06f)
            .Key(LayerBody, 9f, rot: 0.1f, oy: 6f, aux: 0.2f, ease: EaseMode.EaseIn)
            .Key(LayerBody, 13f, rot: -0.02f, oy: 3f, aux: 0.08f)
            .Key(LayerBody, 16f, rot: 0.12f, oy: 8f, aux: 0.24f, ease: EaseMode.EaseIn)
            .Key(LayerBody, 20f, oy: 5f, aux: 0.12f)
            .Key(LayerBody, 26f, rot: 0.16f, oy: 10f, aux: 0.3f, ease: EaseMode.EaseIn)
            .Key(LayerClawFront, 0f)
            .Key(LayerClawFront, 4f, rot: 0.25f, ox: 6f, oy: -8f, aux: 0.4f)
            .Key(LayerClawFront, 8f, rot: -0.85f, ox: 18f, oy: 40f, aux: 0.35f, ease: EaseMode.EaseIn)
            .Key(LayerClawFront, 13f, rot: -0.7f, ox: -14f, oy: 34f, aux: -0.1f)
            .Key(LayerClawFront, 18f, rot: 0.1f, ox: 4f, oy: 6f, aux: 0.4f)
            .Key(LayerClawFront, 22f, rot: -0.9f, ox: 20f, oy: 42f, aux: 0.3f, ease: EaseMode.EaseIn)
            .Key(LayerClawFront, 26f, rot: -0.8f, ox: 6f, oy: 38f)
            .Key(LayerClawBack, 0f)
            .Key(LayerClawBack, 9f, rot: 0.2f, ox: 4f, oy: -6f, aux: 0.35f)
            .Key(LayerClawBack, 15f, rot: -0.85f, ox: 16f, oy: 40f, aux: 0.3f, ease: EaseMode.EaseIn)
            .Key(LayerClawBack, 20f, rot: -0.7f, ox: -12f, oy: 34f, aux: -0.1f)
            .Key(LayerClawBack, 26f, rot: -0.7f, ox: -6f, oy: 34f, aux: -0.1f)
            .Key(LayerCrown, 0f)
            .Key(LayerCrown, 9f, rot: 0.1f, oy: 3f)
            .Key(LayerCrown, 16f, rot: -0.1f, oy: 4f)
            .Key(LayerCrown, 26f, rot: 0.14f, oy: 6f)
            .Key(LayerLegs, 0f)
            .Key(LayerLegs, 9f, oy: 5f, aux: 0.18f)
            .Key(LayerLegs, 26f, oy: 8f, aux: 0.24f)
            .Key(LayerEyes, 0f)
            .Key(LayerEyes, 16f, aux: 0.4f)
            .Key(LayerJaw, 0f, aux: 0f)
            .Key(LayerJaw, 16f, aux: 0.22f)
            .Key(LayerJaw, 26f, aux: 0.1f)
            .Event(8f, "burrow_scoop")
            .Event(15f, "burrow_scoop")
            .Event(22f, "burrow_scoop");

        // Ярость отпускает: тяжёлый выдох всем телом, пар из пасти, клешни опускаются
        private static AnimClip BuildRageCalm() => new AnimClip("rage_calm", RageCalmTicks, loop: false)
            .Key(LayerBody, 0f, rot: 0.06f, oy: 6f, aux: 0.14f)
            .Key(LayerBody, 8f, rot: -0.06f, oy: -4f, aux: -0.14f)
            .Key(LayerBody, 16f, rot: 0.14f, oy: 14f, aux: 0.3f, ease: EaseMode.EaseIn)
            .Key(LayerBody, 28f, rot: 0.06f, oy: 7f, aux: 0.12f)
            .Key(LayerBody, 40f)
            .Key(LayerClawFront, 0f, rot: -0.5f, ox: 26f, oy: 18f, aux: 0.3f)
            .Key(LayerClawFront, 12f, rot: -0.9f, ox: 14f, oy: 44f, aux: 0.25f, ease: EaseMode.EaseIn)
            .Key(LayerClawFront, 28f, rot: -0.5f, ox: 6f, oy: 24f, aux: 0.1f)
            .Key(LayerClawFront, 40f)
            .Key(LayerClawBack, 0f, rot: -0.34f, ox: 14f, oy: 20f, aux: 0.25f)
            .Key(LayerClawBack, 16f, rot: -0.86f, ox: 12f, oy: 42f, aux: 0.2f, ease: EaseMode.EaseIn)
            .Key(LayerClawBack, 32f, rot: -0.4f, ox: 4f, oy: 20f, aux: 0.1f)
            .Key(LayerClawBack, 40f)
            .Key(LayerCrown, 0f, rot: 0.06f, oy: 2f, aux: 0.3f)
            .Key(LayerCrown, 16f, rot: 0.12f, oy: 6f, aux: 0.1f)
            .Key(LayerCrown, 40f)
            .Key(LayerLegs, 0f, oy: 5f, aux: 0.25f)
            .Key(LayerLegs, 16f, oy: 8f, aux: 0.3f)
            .Key(LayerLegs, 40f)
            .Key(LayerEyes, 0f, aux: 1f)
            .Key(LayerEyes, 16f, aux: 0.45f)
            .Key(LayerEyes, 40f)
            .Key(LayerJaw, 0f, aux: 0.3f)
            .Key(LayerJaw, 8f, aux: 0.1f)
            .Key(LayerJaw, 15f, aux: 0.75f)
            .Key(LayerJaw, 28f, aux: 0.3f)
            .Key(LayerJaw, 40f, aux: 0f)
            .Event(15f, "rage_steam")
            .Event(27f, "rage_steam");

        // Походка ярости: ниже, шире, клешни выставлены вперёд. Раньше в ярости король
        // ходил тем же walk, что и на прогулке.
        private static AnimClip BuildRageHunt() => new AnimClip("rage_hunt", RageHuntClipTicks, loop: true)
            .Key(LayerBody, 0f, rot: 0.06f, oy: 6f, aux: 0.14f)
            .Key(LayerBody, 8f, rot: 0.1f, oy: 5f, aux: 0.08f)
            .Key(LayerBody, 20f, rot: 0.06f, oy: 7f, aux: 0.16f)
            .Key(LayerBody, 28f, rot: 0.02f, oy: 5f, aux: 0.08f)
            .Key(LayerClawFront, 0f, rot: -0.5f, ox: 26f, oy: 18f, aux: 0.3f)
            .Key(LayerClawFront, 14f, rot: -0.42f, ox: 30f, oy: 14f, aux: 0.4f)
            .Key(LayerClawFront, 28f, rot: -0.52f, ox: 24f, oy: 19f, aux: 0.28f)
            .Key(LayerClawBack, 0f, rot: -0.34f, ox: 14f, oy: 20f, aux: 0.25f)
            .Key(LayerClawBack, 18f, rot: -0.44f, ox: 20f, oy: 16f, aux: 0.35f)
            .Key(LayerClawBack, 32f, rot: -0.32f, ox: 13f, oy: 21f, aux: 0.22f)
            .Key(LayerCrown, 0f, rot: 0.06f, oy: 2f, aux: 0.3f)
            .Key(LayerCrown, 20f, rot: -0.06f, oy: 3f, aux: 0.4f)
            .Key(LayerLegs, 0f, oy: 5f, aux: 0.25f)
            .Key(LayerEyes, 0f, aux: 1f)
            .Key(LayerJaw, 0f, aux: 0.36f)
            .Key(LayerJaw, 20f, aux: 0.55f);

        // Удержание: пинцер СДАВЛИВАЕТ импульсами каждые ~8 тиков, тело подтягивает жертву
        // к морде, вторая клешня угрожающе поднята. Раньше здесь 27 тиков стоял grip_lunge.
        private static AnimClip BuildRageGrab() => new AnimClip("rage_grab", RageGrabHoldTicks, loop: false)
            .Key(LayerClawFront, 0f, rot: -0.75f, ox: 44f, oy: 16f, aux: 0.3f)
            .Key(LayerClawFront, 4f, rot: -0.76f, ox: 42f, oy: 16f, aux: -0.25f, ease: EaseMode.EaseIn)
            .Key(LayerClawFront, 10f, rot: -0.74f, ox: 40f, oy: 15f, aux: -0.1f)
            .Key(LayerClawFront, 14f, rot: -0.76f, ox: 38f, oy: 15f, aux: -0.35f, ease: EaseMode.EaseIn)
            .Key(LayerClawFront, 20f, rot: -0.74f, ox: 37f, oy: 14f, aux: -0.15f)
            .Key(LayerClawFront, 24f, rot: -0.77f, ox: 35f, oy: 14f, aux: -0.35f, ease: EaseMode.EaseIn)
            .Key(LayerClawFront, 31f, rot: -0.74f, ox: 34f, oy: 13f, aux: -0.15f)
            .Key(LayerClawFront, 36f, rot: -0.78f, ox: 32f, oy: 13f, aux: -0.4f, ease: EaseMode.EaseIn)
            .Key(LayerClawFront, 45f, rot: -0.75f, ox: 32f, oy: 13f, aux: -0.2f)
            .Key(LayerClawBack, 0f, rot: 0.6f, ox: -10f, oy: -14f, aux: 0.5f)   // угрожающе поднята
            .Key(LayerClawBack, 16f, rot: 0.72f, ox: -12f, oy: -19f, aux: 0.6f)
            .Key(LayerClawBack, 30f, rot: 0.64f, ox: -11f, oy: -16f, aux: 0.55f)
            .Key(LayerClawBack, 45f, rot: 0.76f, ox: -12f, oy: -20f, aux: 0.65f)
            .Key(LayerBody, 0f, rot: 0.06f, ox: 8f, aux: 0.08f)
            .Key(LayerBody, 14f, rot: 0.02f, ox: 2f, aux: 0.14f)                // подтягивает к морде
            .Key(LayerBody, 24f, rot: -0.02f, ox: -2f, aux: 0.1f)
            .Key(LayerBody, 36f, rot: -0.06f, ox: -5f, aux: 0.16f)
            .Key(LayerBody, 45f, rot: -0.05f, ox: -5f, aux: 0.12f)
            .Key(LayerCrown, 0f, rot: 0.1f, aux: 0.4f)
            .Key(LayerCrown, 18f, rot: -0.05f, oy: -3f, aux: 0.5f)
            .Key(LayerCrown, 36f, rot: 0.06f, aux: 0.45f)
            .Key(LayerLegs, 0f, oy: 4f, aux: 0.22f)
            .Key(LayerEyes, 0f, aux: 1f)
            .Key(LayerJaw, 0f, aux: 0.5f)
            .Key(LayerJaw, 20f, aux: 0.42f)
            .Key(LayerJaw, 45f, aux: 0.6f)
            .Event(4f, "rage_squeeze")
            .Event(14f, "rage_squeeze")
            .Event(24f, "rage_squeeze")
            .Event(36f, "rage_squeeze");

        // Бросок: замах через плечо → выброс → перелёт руки. Один-шот в момент выпуска,
        // раньше игрок улетал, а краб стоял в позе захвата.
        private static AnimClip BuildRageThrow() => new AnimClip("rage_throw", RageThrowClipTicks, loop: false)
            .Envelope(1f, 3f)
            .Key(LayerClawFront, 0f)
            .Key(LayerClawFront, 2f, rot: 0.5f, ox: -18f, oy: -14f, ease: EaseMode.EaseIn)  // замах
            .Key(LayerClawFront, 6f, rot: -0.6f, ox: 22f, oy: 10f, aux: 0.5f)   // выброс
            .Key(LayerClawFront, 8f, rot: -0.7f, ox: 26f, oy: 14f, aux: 0.6f)   // перелёт руки
            .Key(LayerClawFront, 12f)
            .Key(LayerBody, 0f)
            .Key(LayerBody, 2f, rot: -0.1f, ox: -8f, aux: -0.1f)
            .Key(LayerBody, 6f, rot: 0.14f, ox: 10f, aux: 0.2f, ease: EaseMode.EaseIn)
            .Key(LayerBody, 12f)
            .Key(LayerCrown, 0f)
            .Key(LayerCrown, 6f, rot: 0.2f, oy: 4f)
            .Key(LayerCrown, 12f)
            .Key(LayerJaw, 0f, aux: 0.3f)
            .Key(LayerJaw, 6f, aux: 0.85f)
            .Key(LayerJaw, 12f, aux: 0f);

        // ------------------------------------------------------------------------------------
        //  СМЕРТЬ
        // ------------------------------------------------------------------------------------

        // Клип идёт по часам сцены (DeathElapsed), тик клипа = тик сцены: раскладка — в
        // King_crab.Cinematics.cs («СМЕРТЬ: РАСКЛАДКА»). Меток в клипе нет: эффекты вешает
        // UpdateDeathScene по тем же часам, поэтому поза и звук не расходятся.
        // Король к этому мигу лежит (collapsed), клип начинается с той же позы.
        //   0–48    молния: тушу подбрасывает, клешни разлетаются, дрожь (её добавляют пружины рига);
        //   48–62   обмяк и лежит; корона в это время в воздухе;
        //   62–106  приподнимается на звон короны, задней клешнёй щупает макушку — короны нет;
        //   108–132 тянется передней клешнёй к короне у ног игрока;
        //   134–172 давится дважды, запрокидывается и выплёвывает ключ;
        //   172–226 дышит, смотрит на ключ; 226–238 падает и больше не встаёт.
        private const float DeathLieRot = 0.18f;
        private const float DeathLieY = 33f;

        private static AnimClip BuildDeath() => DeathScene(LightningDeathOpening(new AnimClip("death", DyingTicks, loop: false)));

        // Та же сцена, но последний удар — большая волна (King_crab.TideTaken.cs)
        private static AnimClip BuildTideDeath() => DeathScene(TideDeathOpening(new AnimClip("death_tide", DyingTicks, loop: false)));

        private static AnimClip LightningDeathOpening(AnimClip clip) => clip
            .Key(LayerBody, 0f, rot: 0.16f, oy: 32f, aux: 0.42f, scale: 0.97f)
            .Key(LayerBody, 4f, rot: 0.16f, oy: 32f, aux: 0.42f, scale: 0.97f, ease: EaseMode.EaseOut)
            .Key(LayerBody, 9f, rot: -0.06f, oy: 23f, aux: -0.22f)                // разряд подбросил: лёжа, на лапы не встаёт
            .Key(LayerBody, 40f, rot: 0.05f, oy: 26f, ease: EaseMode.EaseIn)
            .Key(LayerBody, 48f, rot: 0.2f, oy: 34f, aux: 0.5f, scale: 0.97f)     // обмяк, упал
            .Key(LayerBody, 53f, rot: 0.17f, oy: 31f, aux: 0.38f, scale: 0.97f)
            .Key(LayerClawFront, 0f, rot: -1.22f, ox: 30f, oy: 50f, aux: -0.2f)
            .Key(LayerClawFront, 4f, rot: -1.22f, ox: 30f, oy: 50f, aux: -0.2f, ease: EaseMode.EaseOut)
            .Key(LayerClawFront, 9f, rot: 0.5f, ox: 6f, oy: -14f, aux: 0.9f)      // разряд раскинул клешни
            .Key(LayerClawFront, 24f, rot: 0.35f, ox: 10f, oy: -6f, aux: 0.7f)
            .Key(LayerClawFront, 40f, rot: 0.1f, ox: 14f, oy: 6f, aux: 0.5f, ease: EaseMode.EaseIn)
            .Key(LayerClawFront, 48f, rot: -1.2f, ox: 30f, oy: 50f, aux: -0.2f)
            .Key(LayerClawBack, 0f, rot: -1.2f, ox: 30f, oy: 50f, aux: -0.2f)
            .Key(LayerClawBack, 4f, rot: -1.2f, ox: 30f, oy: 50f, aux: -0.2f, ease: EaseMode.EaseOut)
            .Key(LayerClawBack, 9f, rot: 0.6f, ox: -4f, oy: -18f, aux: 0.9f)
            .Key(LayerClawBack, 22f, rot: 0.45f, oy: -10f, aux: 0.75f)
            .Key(LayerClawBack, 40f, rot: 0.15f, ox: 8f, oy: 4f, aux: 0.5f, ease: EaseMode.EaseIn)
            .Key(LayerClawBack, 50f, rot: -1.2f, ox: 30f, oy: 50f, aux: -0.2f)
            .Key(LayerLegs, 0f, ox: 10f, oy: 12f, aux: 0.65f, aux2: 1f)
            .Key(LayerLegs, 9f, ox: 6f, oy: 4f, aux: 0.8f, aux2: 1f)
            .Key(LayerLegs, 48f, ox: 10f, oy: 12f, aux: 0.65f, aux2: 1f)
            .Key(LayerEyes, 0f, aux: 1f)
            .Key(LayerEyes, 40f, aux: 0.9f)
            .Key(LayerEyes, 50f, aux: 0.12f)                                    // без сознания
            .Key(LayerJaw, 0f, aux: 0.9f)
            .Key(LayerJaw, 9f, aux: 1.1f)
            .Key(LayerJaw, 40f, aux: 0.9f)
            .Key(LayerJaw, 50f, aux: 0.7f);

        private static AnimClip DeathScene(AnimClip clip) => clip
            .Key(LayerBody, 62f, rot: DeathLieRot, oy: DeathLieY, aux: 0.44f, scale: 0.97f, ease: EaseMode.EaseOut)
            .Key(LayerBody, 80f, rot: 0.1f, oy: 21f, aux: 0.08f)                  // приподнялся — едва, на дрожащих лапах
            .Key(LayerBody, 86f, rot: 0.11f, oy: 23f)                             // хлопок по макушке
            .Key(LayerBody, 90f, rot: 0.1f, oy: 21f)
            .Key(LayerBody, 95f, rot: 0.11f, oy: 23f)                             // второй
            .Key(LayerBody, 100f, rot: 0.1f, oy: 21f)
            .Key(LayerBody, 108f, rot: 0.13f, ox: 8f, oy: 21f)                    // подался к короне
            .Key(LayerBody, 130f, rot: 0.16f, ox: 14f, oy: 23f, ease: EaseMode.EaseIn)
            .Key(LayerBody, 134f, rot: -0.08f, ox: -12f, oy: 14f, aux: -0.2f, scale: 1.03f) // давится: дёрнуло назад и вверх
            .Key(LayerBody, 141f, rot: 0.14f, ox: 6f, oy: 25f, aux: 0.25f)        // согнуло
            .Key(LayerBody, 146f, rot: 0.12f, ox: 4f, oy: 24f, aux: 0.15f, ease: EaseMode.EaseIn)
            .Key(LayerBody, 150f, rot: -0.12f, ox: -16f, oy: 10f, aux: -0.28f, scale: 1.05f) // давится сильнее
            .Key(LayerBody, 157f, rot: 0.16f, ox: 6f, oy: 26f, aux: 0.3f)
            .Key(LayerBody, 162f, rot: 0.12f, ox: 2f, oy: 24f, aux: 0.15f)
            .Key(LayerBody, 169f, rot: -0.26f, ox: -22f, oy: 6f, aux: -0.3f, scale: 1.06f, ease: EaseMode.EaseIn) // запрокинулся, раздулся
            .Key(LayerBody, 172f, rot: 0.26f, ox: 26f, oy: 26f, aux: 0.4f, scale: 0.96f)  // плевок: всем телом вперёд
            .Key(LayerBody, 180f, rot: 0.17f, ox: 12f, oy: 23f, aux: 0.12f)
            .Key(LayerBody, 200f, rot: 0.14f, ox: 4f, oy: 24f, aux: 0.18f)        // дышит
            .Key(LayerBody, 212f, rot: 0.13f, ox: 2f, oy: 22f, aux: 0.08f)
            .Key(LayerBody, 226f, rot: 0.16f, oy: 26f, aux: 0.2f, ease: EaseMode.EaseIn)
            .Key(LayerBody, 238f, rot: 0.28f, oy: 35f, aux: 0.55f, scale: 0.96f)  // упал
            .Key(LayerBody, 243f, rot: 0.25f, oy: 31f, aux: 0.38f, scale: 0.97f)
            .Key(LayerBody, 250f, rot: 0.28f, oy: 34f, aux: 0.42f, scale: 0.96f)
            .Key(LayerBody, DyingTicks, rot: 0.28f, oy: 34f, aux: 0.42f, scale: 0.96f)
            // Передняя клешня: ею он тянется к короне
            .Key(LayerClawFront, 62f, rot: -1.2f, ox: 30f, oy: 50f, aux: -0.2f)
            .Key(LayerClawFront, 80f, rot: -0.9f, ox: 26f, oy: 40f, aux: -0.1f)   // упёрся
            .Key(LayerClawFront, 104f, rot: -0.9f, ox: 26f, oy: 40f, aux: -0.1f)
            .Key(LayerClawFront, 118f, rot: 0.05f, ox: 50f, oy: 4f, aux: 0.7f)    // тянется: клешня на весу, раскрыта
            .Key(LayerClawFront, 124f, rot: 0.12f, ox: 54f, oy: 0f, aux: 0.75f)
            .Key(LayerClawFront, 130f, rot: 0.02f, ox: 52f, oy: 6f, aux: 0.6f, ease: EaseMode.EaseIn)
            .Key(LayerClawFront, 134f, rot: -0.8f, ox: 30f, oy: 28f, aux: 0.1f)
            .Key(LayerClawFront, 146f, rot: -0.6f, ox: 40f, oy: 18f, aux: 0.4f, ease: EaseMode.EaseIn)
            .Key(LayerClawFront, 150f, rot: -1f, ox: 28f, oy: 40f)
            .Key(LayerClawFront, 169f, rot: -1.05f, ox: 24f, oy: 42f, ease: EaseMode.EaseIn)
            .Key(LayerClawFront, 172f, rot: -1.25f, ox: 34f, oy: 50f, aux: 0.3f)
            .Key(LayerClawFront, 200f, rot: -1.2f, ox: 32f, oy: 50f)
            .Key(LayerClawFront, 226f, rot: -1f, ox: 38f, oy: 44f, aux: 0.3f, ease: EaseMode.EaseIn) // последний раз тянется
            .Key(LayerClawFront, 238f, rot: -1.22f, ox: 30f, oy: 50f, aux: -0.2f)
            .Key(LayerClawFront, DyingTicks, rot: -1.22f, ox: 30f, oy: 50f, aux: -0.2f)
            // Задняя клешня: ею он всегда придерживал корону (guard_crown) — ею же её ищет
            .Key(LayerClawBack, 66f, rot: -1.2f, ox: 30f, oy: 50f, aux: -0.2f, ease: EaseMode.EaseOut)
            .Key(LayerClawBack, 83f, rot: 1.7f, ox: -70f, oy: -46f, aux: 0.3f)    // к макушке
            .Key(LayerClawBack, 86f, rot: 1.8f, ox: -72f, oy: -36f, aux: 0.1f)    // хлоп
            .Key(LayerClawBack, 90f, rot: 1.7f, ox: -70f, oy: -46f, aux: 0.35f)
            .Key(LayerClawBack, 95f, rot: 1.8f, ox: -72f, oy: -35f, aux: 0.1f)    // хлоп
            .Key(LayerClawBack, 99f, rot: 1.7f, ox: -70f, oy: -45f, aux: 0.4f)
            .Key(LayerClawBack, 108f, rot: 1.65f, ox: -66f, oy: -44f, aux: 0.5f)  // замер: пусто
            .Key(LayerClawBack, 126f, rot: -0.4f, ox: 10f, oy: 20f)
            .Key(LayerClawBack, 134f, rot: -1f, ox: 26f, oy: 44f, aux: -0.1f)
            .Key(LayerClawBack, 169f, rot: -1f, ox: 26f, oy: 44f, aux: -0.1f, ease: EaseMode.EaseIn)
            .Key(LayerClawBack, 172f, rot: -1.25f, ox: 32f, oy: 52f, aux: 0.2f)
            .Key(LayerClawBack, 238f, rot: -1.2f, ox: 30f, oy: 50f, aux: -0.2f)
            .Key(LayerClawBack, DyingTicks, rot: -1.2f, ox: 30f, oy: 50f, aux: -0.2f)
            .Key(LayerLegs, 62f, ox: 10f, oy: 12f, aux: 0.65f, aux2: 1f)
            .Key(LayerLegs, 80f, ox: 6f, oy: 8f, aux: 0.5f, aux2: 1f)
            .Key(LayerLegs, 226f, ox: 6f, oy: 8f, aux: 0.5f, aux2: 1f)
            .Key(LayerLegs, 238f, ox: 10f, oy: 12f, aux: 0.7f, aux2: 1f)
            .Key(LayerLegs, DyingTicks, ox: 10f, oy: 12f, aux: 0.7f, aux2: 1f)
            .Key(LayerEyes, 62f, aux: 0.12f)
            .Key(LayerEyes, 68f, aux: 0.8f)                                     // очнулся на звон
            .Key(LayerEyes, 106f, aux: 1f)                                      // понял
            .Key(LayerEyes, 132f, aux: 0.7f)
            .Key(LayerEyes, 134f, aux: 0.3f)
            .Key(LayerEyes, 142f, aux: 0.6f)
            .Key(LayerEyes, 150f, aux: 0.25f)
            .Key(LayerEyes, 169f, aux: 1f)
            .Key(LayerEyes, 176f, aux: 0.6f)
            .Key(LayerEyes, 212f, aux: 0.45f)
            .Key(LayerEyes, 234f, aux: 0.2f)
            .Key(LayerEyes, 244f, aux: 0.5f)                                    // последняя искра
            .Key(LayerEyes, 254f, aux: 0.06f)
            .Key(LayerEyes, 268f, aux: 0f)
            .Key(LayerEyes, DyingTicks, aux: 0f)
            .Key(LayerJaw, 62f, aux: 0.6f)
            .Key(LayerJaw, 80f, aux: 0.35f)
            .Key(LayerJaw, 106f, aux: 0.55f)                                    // челюсть отвисла
            .Key(LayerJaw, 130f, aux: 0.4f, ease: EaseMode.EaseIn)
            .Key(LayerJaw, 134f, aux: 0f)                                       // сжал пасть
            .Key(LayerJaw, 142f, aux: 0.25f)
            .Key(LayerJaw, 147f, aux: 0.2f, ease: EaseMode.EaseIn)
            .Key(LayerJaw, 150f, aux: 0f)
            .Key(LayerJaw, 160f, aux: 0.1f)
            .Key(LayerJaw, 169f, aux: 0f, ease: EaseMode.EaseIn)
            .Key(LayerJaw, 172f, aux: 1.15f)                                    // плевок
            .Key(LayerJaw, 180f, aux: 0.85f)
            .Key(LayerJaw, 200f, aux: 0.7f)
            .Key(LayerJaw, 212f, aux: 0.55f)
            .Key(LayerJaw, 226f, aux: 0.7f)
            .Key(LayerJaw, 238f, aux: 0.9f)
            .Key(LayerJaw, DyingTicks, aux: 0.9f);

        // ------------------------------------------------------------------------------------
        //  ПЕРЕХОД В ФАЗУ 2
        // ------------------------------------------------------------------------------------

        private static AnimClip BuildPhase2Transition() => new AnimClip("phase2_transition", 130f, loop: false)
            .Envelope(4f, 14f)
            .Key(LayerBody, 0f)
            .Key(LayerBody, 10f, rot: 0.06f, oy: 6f, ox: -3f)
            .Key(LayerBody, 20f, rot: -0.06f, oy: 7f, ox: 3f)
            .Key(LayerBody, 30f, rot: 0.07f, oy: 8f, ox: -3f)
            .Key(LayerBody, 40f, rot: -0.06f, oy: 8f, ox: 3f)
            .Key(LayerBody, 50f, rot: 0.05f, oy: 7f, ox: -2f)
            .Key(LayerBody, 60f, rot: -0.04f, oy: 6f)
            .Key(LayerBody, 85f, rot: -0.15f, oy: -20f, aux: -0.2f, ease: EaseMode.EaseOut) // вздыбился
            .Key(LayerBody, 108f, rot: -0.12f, oy: -16f, aux: -0.15f)
            .Key(LayerBody, 130f)
            .Key(LayerClawFront, 0f, rot: -0.4f, ox: -8f, oy: 12f, aux: -0.2f)  // сжат в тряске
            .Key(LayerClawFront, 60f, rot: -0.35f, ox: -7f, oy: 10f, aux: -0.15f)
            .Key(LayerClawFront, 85f, rot: 1.1f, ox: -14f, oy: -28f, aux: 0.75f, ease: EaseMode.EaseOut)
            .Key(LayerClawFront, 110f, rot: 1f, ox: -12f, oy: -25f, aux: 0.6f)
            .Key(LayerClawFront, 130f)
            .Key(LayerClawBack, 0f, rot: -0.4f, ox: -8f, oy: 12f, aux: -0.2f)
            .Key(LayerClawBack, 60f, rot: -0.35f, ox: -7f, oy: 10f, aux: -0.15f)
            .Key(LayerClawBack, 89f, rot: 1.1f, ox: -14f, oy: -26f, aux: 0.75f, ease: EaseMode.EaseOut)
            .Key(LayerClawBack, 113f, rot: 1f, ox: -12f, oy: -23f, aux: 0.6f)
            .Key(LayerClawBack, 130f)
            .Key(LayerCrown, 0f)
            .Key(LayerCrown, 12f, rot: 0.12f)
            .Key(LayerCrown, 24f, rot: -0.12f)
            .Key(LayerCrown, 36f, rot: 0.11f)
            .Key(LayerCrown, 48f, rot: -0.1f)
            .Key(LayerCrown, 60f, rot: -0.08f, aux: 0.2f)
            .Key(LayerCrown, 85f, rot: 0f, oy: -6f, aux: 0.8f)
            .Key(LayerCrown, 110f, aux: 0.55f)
            .Key(LayerCrown, 130f, aux: 0.3f)
            .Key(LayerEyes, 0f)
            .Key(LayerEyes, 40f, aux: 0.15f)
            .Key(LayerEyes, 52f, aux: 0.05f)                                    // мигнул и погас
            .Key(LayerEyes, 66f, aux: 0.65f)
            .Key(LayerEyes, 85f, aux: 1f)
            .Key(LayerEyes, 130f, aux: 0.6f)
            .Key(LayerLegs, 0f)
            .Key(LayerLegs, 60f, oy: 3f, aux: 0.1f)
            .Key(LayerLegs, 85f, oy: -5f, aux: 0.22f)
            .Key(LayerLegs, 130f)
            .Key(LayerJaw, 0f, aux: 0.1f)
            .Key(LayerJaw, 60f, aux: 0.2f)
            .Key(LayerJaw, 77f, aux: 0.05f)
            .Key(LayerJaw, 85f, aux: 1f)
            .Key(LayerJaw, 108f, aux: 0.9f)
            .Key(LayerJaw, 130f, aux: 0.1f)
            .Event(6f, "p2_quake")
            .Event(24f, "p2_quake")
            .Event(42f, "p2_quake")
            .Event(60f, "p2_ignite")
            .Event(77f, "p2_hush")                                              // обрыв эмбиента перед ударом
            .Event(85f, "p2_roar");

        // ------------------------------------------------------------------------------------
        //  БОРЬБА ЗА КОРОНУ: АТАКИ КЛЕШНЁЙ (King_crab.CrownSnatch.cs)
        //  К самой короне переднюю клешню доводит IK (CrownReach); клип даёт замах, наклон и пинцер
        // ------------------------------------------------------------------------------------

        // Хватка: клешня манит — раскрывается вперёд, уходит далеко назад и вверх, замирает.
        // Точка выбрана на 26-м тике (SnatchCommitTicks), блик — тогда же
        private static AnimClip BuildCrownSnatch() => new AnimClip("crown_snatch", SnatchWindupTicks, loop: false)
            .Key(LayerClawFront, 0f)
            .Key(LayerClawFront, 7f, rot: 0.1f, ox: 26f, oy: -12f, aux: 0.7f, ease: EaseMode.EaseOut)
            .Key(LayerClawFront, 11f, rot: 0.06f, ox: 30f, oy: -10f, aux: -0.25f)
            .Key(LayerClawFront, 24f, rot: 1.0f, ox: -38f, oy: -44f, aux: 0.7f, ease: EaseMode.EaseOut)
            .Key(LayerClawFront, 30f, rot: 1.08f, ox: -43f, oy: -48f, aux: 0.85f)
            .Key(LayerClawFront, 33f, rot: 1.02f, ox: -40f, oy: -45f, aux: 0.8f)
            .Key(LayerClawFront, 38f, rot: 1.12f, ox: -45f, oy: -49f, aux: 0.9f)
            .Key(LayerClawBack, 0f)
            .Key(LayerClawBack, 24f, rot: -0.35f, ox: -8f, oy: 14f, aux: 0.1f)
            .Key(LayerClawBack, 38f, rot: -0.42f, ox: -10f, oy: 16f)
            .Key(LayerBody, 0f)
            .Key(LayerBody, 8f, rot: 0.05f, ox: 6f, oy: 2f)
            .Key(LayerBody, 24f, rot: -0.12f, ox: -14f, oy: 7f, aux: 0.18f, ease: EaseMode.EaseOut)
            .Key(LayerBody, 38f, rot: -0.15f, ox: -18f, oy: 10f, aux: 0.26f)
            .Key(LayerCrown, 0f)
            .Key(LayerCrown, 38f, rot: -0.1f)
            .Key(LayerLegs, 0f)
            .Key(LayerLegs, 24f, ox: -8f, oy: 3f, aux: 0.2f)
            .Key(LayerLegs, 38f, ox: -10f, oy: 5f, aux: 0.24f)
            .Key(LayerEyes, 0f)
            .Key(LayerEyes, 20f, aux: 0.4f)
            .Key(LayerEyes, 26f, aux: 1f)
            .Key(LayerEyes, 38f, aux: 0.85f)
            .Key(LayerJaw, 0f, aux: 0f)
            .Key(LayerJaw, 38f, aux: 0.45f)
            .Event(11f, "grip_test");

        // Выпад: рука выстреливает раньше туши, пинцер смыкается в последний миг
        private static AnimClip BuildCrownLunge() => new AnimClip("crown_lunge", SnatchLungeTicks, loop: false)
            .Key(LayerClawFront, 0f, rot: 0.5f, ox: 10f, oy: -30f, aux: 0.9f)
            .Key(LayerClawFront, 8f, rot: 0.1f, ox: 50f, oy: -16f, aux: 0.9f)
            .Key(LayerClawFront, 15f, rot: 0f, ox: 54f, oy: -12f, aux: 0.6f, ease: EaseMode.EaseIn)
            .Key(LayerClawFront, 19f, rot: -0.05f, ox: 54f, oy: -10f, aux: -0.4f)
            .Key(LayerClawFront, 20f, rot: -0.04f, ox: 53f, oy: -10f, aux: -0.3f)
            .Key(LayerClawBack, 0f, rot: -0.5f, ox: -14f, oy: 16f, aux: 0.2f)
            .Key(LayerClawBack, 20f, rot: -0.6f, ox: -20f, oy: 14f, aux: 0.1f)
            .Key(LayerBody, 0f, rot: 0.06f, ox: 8f, aux: -0.14f)
            .Key(LayerBody, 8f, rot: 0.14f, ox: 16f, oy: -2f, aux: -0.24f)
            .Key(LayerBody, 20f, rot: 0.1f, ox: 12f, aux: 0.04f)
            .Key(LayerCrown, 0f, rot: 0.16f)
            .Key(LayerCrown, 20f, rot: 0.05f)
            .Key(LayerEyes, 0f, aux: 1f)
            .Key(LayerEyes, 20f, aux: 0.7f)
            .Key(LayerJaw, 0f, aux: 0.7f)
            .Key(LayerJaw, 20f, aux: 0.2f)
            .Event(18f, "grip_snap");

        // Схватка: тянет корону на себя рывками — упёрся лапами, откинулся, снова подался вперёд
        private static AnimClip BuildCrownClash() => new AnimClip("crown_clash", 44f, loop: true)
            .Key(LayerClawFront, 0f, rot: 0.05f, ox: 40f, oy: -14f, aux: -0.3f)
            .Key(LayerClawFront, 13f, rot: 0.16f, ox: 34f, oy: -18f, aux: -0.38f)
            .Key(LayerClawFront, 28f, rot: -0.02f, ox: 42f, oy: -12f, aux: -0.28f)
            .Key(LayerClawBack, 0f, rot: 0.35f, ox: -16f, oy: -6f, aux: 0.5f)
            .Key(LayerClawBack, 16f, rot: 0.62f, ox: -22f, oy: -16f, aux: 0.1f)
            .Key(LayerClawBack, 31f, rot: 0.3f, ox: -14f, oy: -4f, aux: 0.6f)
            .Key(LayerBody, 0f, rot: 0.03f, ox: 2f, oy: 6f, aux: 0.1f)
            .Key(LayerBody, 12f, rot: -0.13f, ox: -14f, oy: 10f, aux: 0.2f, ease: EaseMode.EaseOut)
            .Key(LayerBody, 17f, rot: -0.1f, ox: -11f, oy: 9f, aux: 0.16f)
            .Key(LayerBody, 22f, rot: -0.14f, ox: -15f, oy: 11f, aux: 0.2f)
            .Key(LayerBody, 33f, rot: 0.05f, ox: 4f, oy: 5f, aux: 0.06f)
            .Key(LayerCrown, 0f)
            .Key(LayerLegs, 0f, ox: -4f, oy: 5f, aux: 0.24f, aux2: 1f)
            .Key(LayerLegs, 16f, ox: -8f, oy: 8f, aux: 0.28f, aux2: 1f)
            .Key(LayerEyes, 0f, aux: 1f)
            .Key(LayerEyes, 20f, aux: 0.75f)
            .Key(LayerJaw, 0f, aux: 0.25f)
            .Key(LayerJaw, 12f, aux: 0.7f)
            .Key(LayerJaw, 24f, aux: 0.35f);

        // Пересилили: клешню отбросило за голову, король сел назад, трясёт клешнёй
        private static AnimClip BuildCrownFlung() => new AnimClip("crown_flung", ClashFlungTicks, loop: false)
            .Key(LayerClawFront, 0f, rot: 0.5f, ox: 10f, oy: -30f, aux: 0.7f)
            .Key(LayerClawFront, 5f, rot: 1.35f, ox: -46f, oy: -56f, aux: 0.95f, ease: EaseMode.EaseOut)
            .Key(LayerClawFront, 12f, rot: 1.2f, ox: -40f, oy: -46f, aux: 0.8f)
            .Key(LayerClawFront, 24f, rot: -0.7f, ox: 4f, oy: 40f, aux: 0.5f, ease: EaseMode.EaseIn)
            .Key(LayerClawFront, 29f, rot: -0.58f, ox: 2f, oy: 34f, aux: 0.4f)
            .Key(LayerClawFront, 36f, rot: -0.72f, ox: 8f, oy: 36f, aux: 0.45f)
            .Key(LayerClawFront, 41f, rot: -0.5f, ox: -4f, oy: 30f, aux: 0.3f)
            .Key(LayerClawFront, 58f)
            .Key(LayerClawBack, 0f, rot: 0.3f, ox: -8f, oy: -6f, aux: 0.4f)
            .Key(LayerClawBack, 8f, rot: 0.8f, ox: -16f, oy: -24f, aux: 0.7f)
            .Key(LayerClawBack, 27f, rot: -0.7f, ox: 4f, oy: 38f, aux: 0.4f, ease: EaseMode.EaseIn)
            .Key(LayerClawBack, 44f, rot: -0.55f, ox: 2f, oy: 28f, aux: 0.3f)
            .Key(LayerClawBack, 58f)
            .Key(LayerBody, 0f, rot: -0.1f, ox: -10f)
            .Key(LayerBody, 5f, rot: -0.28f, ox: -26f, oy: -8f, aux: -0.22f, ease: EaseMode.EaseOut)
            .Key(LayerBody, 14f, rot: -0.2f, ox: -18f, oy: 2f)
            .Key(LayerBody, 24f, rot: 0.1f, ox: -4f, oy: 14f, aux: 0.32f, ease: EaseMode.EaseIn)
            .Key(LayerBody, 34f, rot: 0.07f, oy: 10f, aux: 0.18f)
            .Key(LayerBody, 58f)
            .Key(LayerCrown, 0f)
            .Key(LayerLegs, 0f, ox: -6f, aux: 0.2f)
            .Key(LayerLegs, 24f, oy: 6f, aux: 0.24f)
            .Key(LayerLegs, 58f)
            .Key(LayerEyes, 0f, aux: 1f)
            .Key(LayerEyes, 6f, aux: 0.1f)
            .Key(LayerEyes, 58f, aux: 0.3f)
            .Key(LayerJaw, 0f, aux: 0.8f)
            .Key(LayerJaw, 24f, aux: 0.5f)
            .Key(LayerJaw, 58f, aux: 0f)
            .Event(25f, "sulk_sigh");

        // Три маха, удары — на SwipeTicks. Сверху вниз, обратным ходом снизу вверх, и последний —
        // с длинного замаха
        private static AnimClip BuildCrownSwipes() => new AnimClip("crown_swipes", SwipesTicks, loop: false)
            .Key(LayerClawFront, 0f)
            .Key(LayerClawFront, 14f, rot: 1.05f, ox: -30f, oy: -42f, aux: 0.6f, ease: EaseMode.EaseOut)
            .Key(LayerClawFront, 22f, rot: 1.15f, ox: -34f, oy: -46f, aux: 0.75f)
            .Key(LayerClawFront, 28f, rot: -0.1f, ox: 50f, oy: -8f, aux: -0.3f, ease: EaseMode.EaseIn)
            .Key(LayerClawFront, 33f, rot: -0.8f, ox: 34f, oy: 26f, aux: -0.2f)
            .Key(LayerClawFront, 44f, rot: -0.95f, ox: 2f, oy: 34f, aux: 0.6f, ease: EaseMode.EaseOut)
            .Key(LayerClawFront, 52f, rot: 0.15f, ox: 52f, oy: -16f, aux: -0.3f, ease: EaseMode.EaseIn)
            .Key(LayerClawFront, 57f, rot: 0.9f, ox: 26f, oy: -46f, aux: 0.1f)
            .Key(LayerClawFront, 68f, rot: 1.25f, ox: -40f, oy: -52f, aux: 0.8f, ease: EaseMode.EaseOut)
            .Key(LayerClawFront, 74f, rot: 1.32f, ox: -45f, oy: -54f, aux: 0.9f)
            .Key(LayerClawFront, 80f, rot: -0.15f, ox: 56f, oy: -6f, aux: -0.4f, ease: EaseMode.EaseIn)
            .Key(LayerClawFront, 86f, rot: -0.95f, ox: 38f, oy: 34f, aux: -0.2f)
            .Key(LayerClawFront, 94f, rot: -0.5f, ox: 18f, oy: 20f)
            .Key(LayerClawFront, 104f)
            .Key(LayerClawBack, 0f)
            .Key(LayerClawBack, 20f, rot: -0.3f, ox: -8f, oy: 10f)
            .Key(LayerClawBack, 31f, rot: 0.3f, ox: -14f, oy: -10f, aux: 0.3f)
            .Key(LayerClawBack, 55f, rot: -0.35f, ox: -8f, oy: 12f)
            .Key(LayerClawBack, 83f, rot: 0.45f, ox: -18f, oy: -16f, aux: 0.4f)
            .Key(LayerClawBack, 104f)
            .Key(LayerBody, 0f)
            .Key(LayerBody, 21f, rot: -0.09f, ox: -10f, oy: 4f, aux: 0.1f)
            .Key(LayerBody, 29f, rot: 0.12f, ox: 14f, oy: 3f, aux: -0.12f, ease: EaseMode.EaseIn)
            .Key(LayerBody, 44f, rot: 0.05f, ox: -2f, oy: 8f, aux: 0.12f)
            .Key(LayerBody, 53f, rot: -0.02f, ox: 14f, oy: -4f, aux: -0.14f, ease: EaseMode.EaseIn)
            .Key(LayerBody, 73f, rot: -0.14f, ox: -14f, oy: 6f, aux: 0.18f)
            .Key(LayerBody, 81f, rot: 0.17f, ox: 18f, oy: 5f, aux: -0.16f, ease: EaseMode.EaseIn)
            .Key(LayerBody, 92f, rot: 0.08f, ox: 6f, oy: 6f, aux: 0.12f)
            .Key(LayerBody, 104f)
            .Key(LayerCrown, 0f)
            .Key(LayerLegs, 0f)
            .Key(LayerLegs, 73f, ox: -6f, oy: 3f, aux: 0.14f)
            .Key(LayerLegs, 104f)
            .Key(LayerEyes, 0f)
            .Key(LayerEyes, 20f, aux: 0.8f)
            .Key(LayerEyes, 80f, aux: 1f)
            .Key(LayerEyes, 104f, aux: 0.2f)
            .Key(LayerJaw, 0f, aux: 0f)
            .Key(LayerJaw, 28f, aux: 0.5f)
            .Key(LayerJaw, 52f, aux: 0.4f)
            .Key(LayerJaw, 80f, aux: 0.7f)
            .Key(LayerJaw, 104f, aux: 0f);

        // Летит клешнёй вперёд
        private static AnimClip BuildCrownPounce() => new AnimClip("crown_pounce", 28f, loop: true)
            .Key(LayerBody, 0f, rot: 0.1f, ox: 8f, aux: -0.2f)
            .Key(LayerBody, 14f, rot: 0.13f, ox: 10f, aux: -0.16f)
            .Key(LayerClawFront, 0f, rot: 0f, ox: 50f, oy: -6f, aux: 0.8f)
            .Key(LayerClawFront, 14f, rot: -0.06f, ox: 53f, oy: -3f, aux: 0.9f)
            .Key(LayerClawBack, 0f, rot: -0.7f, ox: -18f, oy: 22f, aux: 0.1f)
            .Key(LayerClawBack, 16f, rot: -0.76f, ox: -20f, oy: 25f, aux: 0.1f)
            .Key(LayerCrown, 0f)
            .Key(LayerEyes, 0f, aux: 1f)
            .Key(LayerJaw, 0f, aux: 0.6f);

        // Наклоняется к короне на песке и берёт её
        private static AnimClip BuildCrownReach() => new AnimClip("crown_reach", DonReachTicks, loop: false)
            .Key(LayerClawFront, 0f, aux: 0.2f)
            .Key(LayerClawFront, 5f, rot: -0.2f, ox: 10f, aux: 0.8f)
            .Key(LayerClawFront, 14f, rot: -0.75f, ox: 34f, oy: 34f, aux: 0.8f, ease: EaseMode.EaseIn)
            .Key(LayerClawFront, 18f, rot: -0.78f, ox: 34f, oy: 36f, aux: -0.1f)
            .Key(LayerClawBack, 0f)
            .Key(LayerClawBack, 18f, rot: 0.3f, ox: -10f, oy: -6f, aux: 0.2f)
            .Key(LayerBody, 0f)
            .Key(LayerBody, 14f, rot: 0.16f, ox: 12f, oy: 8f, aux: 0.14f, ease: EaseMode.EaseOut)
            .Key(LayerBody, 18f, rot: 0.18f, ox: 13f, oy: 9f, aux: 0.18f)
            .Key(LayerLegs, 0f)
            .Key(LayerLegs, 18f, ox: 5f, oy: 5f, aux: 0.14f)
            .Key(LayerEyes, 0f, aux: 0.3f)
            .Key(LayerEyes, 18f, aux: 0.8f)
            .Key(LayerJaw, 0f, aux: 0f)
            .Key(LayerJaw, 18f, aux: 0.3f);

        // Вскидывает корону над собой (0,45 длины), любуется и опускает на темя — по часам CarryCrown
        private static AnimClip BuildCrownLift() => new AnimClip("crown_lift", DonLiftTicks, loop: false)
            .Key(LayerClawFront, 0f, rot: -0.7f, ox: 34f, oy: 30f, aux: -0.12f)
            .Key(LayerClawFront, 24f, rot: 1.0f, ox: 10f, oy: -70f, aux: -0.12f, ease: EaseMode.EaseOut)
            .Key(LayerClawFront, 33f, rot: 1.06f, ox: 10f, oy: -72f, aux: -0.12f)
            .Key(LayerClawFront, 50f, rot: 1.3f, ox: -10f, oy: -60f, aux: -0.1f)
            .Key(LayerClawFront, 54f, rot: 1.1f, ox: -6f, oy: -50f, aux: 0.5f)
            .Key(LayerClawBack, 0f, rot: 0.2f, ox: -8f)
            .Key(LayerClawBack, 24f, rot: 0.9f, ox: -10f, oy: -28f, aux: 0.5f, ease: EaseMode.EaseOut)
            .Key(LayerClawBack, 54f, rot: 0.4f, ox: -6f, oy: -10f, aux: 0.2f)
            .Key(LayerBody, 0f, rot: 0.16f, ox: 12f, oy: 8f, aux: 0.16f)
            .Key(LayerBody, 22f, rot: -0.1f, ox: -4f, oy: -8f, aux: -0.18f, ease: EaseMode.EaseOut)
            .Key(LayerBody, 34f, rot: -0.08f, ox: -4f, oy: -6f, aux: -0.14f)
            .Key(LayerBody, 50f, rot: 0.02f, oy: 5f, aux: 0.12f)
            .Key(LayerBody, 54f, oy: 7f, aux: 0.16f)
            .Key(LayerLegs, 0f, oy: 4f, aux: 0.1f)
            .Key(LayerLegs, 24f, oy: -3f)
            .Key(LayerLegs, 54f, oy: 4f, aux: 0.1f)
            .Key(LayerEyes, 0f, aux: 0.8f)
            .Key(LayerEyes, 26f, aux: 1f)
            .Key(LayerEyes, 54f, aux: 0.6f)
            .Key(LayerJaw, 0f, aux: 0.3f)
            .Key(LayerJaw, 26f, aux: 0.75f)
            .Key(LayerJaw, 54f, aux: 0.1f);

        // ------------------------------------------------------------------------------------
        //  ВСТУПЛЕНИЕ БОРЬБЫ ЗА КОРОНУ (King_crab.CrownCall.cs)
        // ------------------------------------------------------------------------------------

        // Осел (0–44): клешни упали на песок, корона съехала, глаза гаснут. Поднимается вместе с водой,
        // клешни к небу; на тишине замирает на пике. Дальше — молния и клип stagger
        private static AnimClip BuildCrownCall() => new AnimClip("crown_call", WarCallTicks, loop: false)
            .Envelope(4f, 6f)
            .Key(LayerBody, 0f)
            .Key(LayerBody, 7f, rot: 0.1f, oy: 13f, aux: 0.34f, ease: EaseMode.EaseIn)      // рухнул
            .Key(LayerBody, 13f, rot: 0.08f, oy: 10f, aux: 0.2f)
            .Key(LayerBody, 28f, rot: 0.13f, oy: 14f, aux: 0.28f)
            .Key(LayerBody, 44f, rot: 0.11f, oy: 13f, aux: 0.22f)
            .Key(LayerBody, 76f, rot: 0f, oy: 2f, aux: 0.05f)                               // вода поднимает его
            .Key(LayerBody, 112f, rot: -0.12f, oy: -14f, aux: -0.12f, ease: EaseMode.EaseOut)
            .Key(LayerBody, 150f, rot: -0.19f, oy: -24f, aux: -0.2f)
            .Key(LayerBody, 158f, rot: -0.175f, oy: -22f, aux: -0.17f)
            .Key(LayerBody, 166f, rot: -0.2f, oy: -25f, aux: -0.2f)
            .Key(LayerBody, CallHushTick, rot: -0.2f, oy: -26f, aux: -0.2f)
            .Key(LayerBody, OrbThrowTick, rot: -0.3f, oy: -20f, aux: -0.08f, ease: EaseMode.EaseOut) // замах
            .Key(LayerBody, WarCallTicks, rot: -0.02f, oy: -34f, aux: -0.3f, ease: EaseMode.EaseIn)  // бросает
            .Key(LayerClawFront, 0f)
            .Key(LayerClawFront, 8f, rot: -0.8f, ox: 6f, oy: 42f, aux: 0.4f, ease: EaseMode.EaseIn)
            .Key(LayerClawFront, 14f, rot: -0.72f, ox: 5f, oy: 38f, aux: 0.3f)
            .Key(LayerClawFront, 44f, rot: -0.78f, ox: 5f, oy: 41f, aux: 0.25f)
            .Key(LayerClawFront, 80f, rot: -0.15f, ox: 2f, oy: 0f, aux: 0.2f)
            .Key(LayerClawFront, 118f, rot: -0.4f, ox: 8f, oy: -58f, aux: 0.5f, ease: EaseMode.EaseOut) // клешни под шаром
            .Key(LayerClawFront, 150f, rot: -0.5f, ox: 12f, oy: -76f, aux: 0.8f)
            .Key(LayerClawFront, 160f, rot: -0.46f, ox: 13f, oy: -73f, aux: 0.72f)
            .Key(LayerClawFront, CallHushTick, rot: -0.52f, ox: 14f, oy: -78f, aux: 0.9f)
            .Key(LayerClawFront, OrbThrowTick, rot: -0.2f, ox: -16f, oy: -66f, aux: 1f, ease: EaseMode.EaseOut)
            .Key(LayerClawFront, WarCallTicks, rot: -0.7f, ox: 34f, oy: -84f, aux: 0.7f, ease: EaseMode.EaseIn)
            .Key(LayerClawBack, 0f)
            .Key(LayerClawBack, 11f, rot: -0.8f, ox: 6f, oy: 42f, aux: 0.4f, ease: EaseMode.EaseIn)
            .Key(LayerClawBack, 17f, rot: -0.72f, ox: 5f, oy: 38f, aux: 0.3f)
            .Key(LayerClawBack, 50f, rot: -0.78f, ox: 5f, oy: 41f, aux: 0.25f)
            .Key(LayerClawBack, 86f, rot: -0.15f, ox: 2f, oy: 0f, aux: 0.2f)
            .Key(LayerClawBack, 124f, rot: -0.55f, ox: 8f, oy: -58f, aux: 0.5f, ease: EaseMode.EaseOut)
            .Key(LayerClawBack, 154f, rot: -0.65f, ox: 12f, oy: -74f, aux: 0.8f)
            .Key(LayerClawBack, CallHushTick, rot: -0.68f, ox: 14f, oy: -76f, aux: 0.9f)
            .Key(LayerClawBack, OrbThrowTick, rot: -0.9f, ox: 34f, oy: -62f, aux: 1f, ease: EaseMode.EaseOut)
            .Key(LayerClawBack, WarCallTicks, rot: -0.4f, ox: -12f, oy: -88f, aux: 0.7f, ease: EaseMode.EaseIn)
            .Key(LayerCrown, 0f)
            .Key(LayerCrown, 9f, rot: 0.3f, ox: 7f, oy: 5f)                                 // съехала
            .Key(LayerCrown, 44f, rot: 0.26f, ox: 7f, oy: 5f)
            .Key(LayerCrown, 100f, rot: 0.04f, oy: -2f, aux: 0.35f)                         // вода ставит её ровно
            .Key(LayerCrown, 150f, oy: -6f, aux: 0.8f)
            .Key(LayerCrown, CallHushTick, oy: -10f, aux: 1f)                               // приподнялась над головой
            .Key(LayerCrown, WarCallTicks, oy: -14f, aux: 1f)
            .Key(LayerLegs, 0f)
            .Key(LayerLegs, 8f, oy: 7f, aux: 0.24f)
            .Key(LayerLegs, 44f, oy: 6f, aux: 0.2f)
            .Key(LayerLegs, 118f, oy: 3f, aux: 0.16f)
            .Key(LayerLegs, WarCallTicks, oy: 5f, aux: 0.22f)
            .Key(LayerEyes, 0f)
            .Key(LayerEyes, 14f, aux: -0.1f)                                                // погасли
            .Key(LayerEyes, 46f, aux: -0.1f)
            .Key(LayerEyes, 66f, aux: 0.6f)
            .Key(LayerEyes, 150f, aux: 1f)
            .Key(LayerEyes, WarCallTicks, aux: 1.3f)
            .Key(LayerJaw, 0f, aux: 0.1f)
            .Key(LayerJaw, 10f, aux: 0.5f)                                                  // тяжело дышит
            .Key(LayerJaw, 24f, aux: 0.15f)
            .Key(LayerJaw, 38f, aux: 0.4f)
            .Key(LayerJaw, 60f, aux: 0.05f)
            .Key(LayerJaw, 118f, aux: 0.6f)
            .Key(LayerJaw, 150f, aux: 1f)
            .Key(LayerJaw, WarCallTicks, aux: 1f)
            .Event(7f, "call_slump")
            .Event(48f, "call_pulse")
            .Event(76f, "call_pulse")
            .Event(100f, "call_pulse")
            .Event(120f, "call_pulse")
            .Event(136f, "call_pulse")
            .Event(149f, "call_pulse")
            .Event(160f, "call_pulse")
            .Event(CallHushTick, "call_hush");

        // ------------------------------------------------------------------------------------
        //  ПОДЗЕМНЫЙ ЗАЛП (Т5): выныривает по плечи, озирается, щёлкает — и обратно
        // ------------------------------------------------------------------------------------
        //  Туша ниже кромки грунта срезается, поэтому клешни здесь — «руки на кромке»: пинцеры
        //  подняты и лежат на песке по бокам головы. Все три клипа сходятся с burrow_swim
        //  (клешни прижаты вниз-назад), чтобы под песком не было скачка позы.

        // Выныривает: сжатый — пружиной вверх с перелётом, клешни выбрасываются на кромку,
        // задняя на 3 тика позже. Корона отстаёт и подскакивает
        private static AnimClip BuildSandRise() => new AnimClip("sand_rise", SandRiseTicks, loop: false)
            .Key(LayerBody, 0f, rot: 0.12f, oy: 10f, aux: 0.2f)
            .Key(LayerBody, 4f, rot: -0.08f, oy: -4f, aux: -0.22f, ease: EaseMode.EaseOut)
            .Key(LayerBody, 7f, rot: -0.1f, oy: -8f, aux: -0.25f)                 // перелёт вверх
            .Key(LayerBody, 10f, rot: 0.03f, oy: 2f, aux: 0.08f)                  // осел
            .Key(LayerBody, 12f)
            .Key(LayerClawFront, 0f, rot: -0.78f, ox: -13f, oy: 31f, aux: -0.25f)
            .Key(LayerClawFront, 5f, rot: 0.7f, ox: -4f, oy: -22f, aux: 0.5f, ease: EaseMode.EaseOut)
            .Key(LayerClawFront, 9f, rot: 0.4f, ox: -6f, oy: -10f, aux: 0.15f)    // легла на кромку
            .Key(LayerClawFront, 12f, rot: 0.45f, ox: -6f, oy: -14f, aux: 0.2f)
            .Key(LayerClawBack, 0f, rot: -0.78f, ox: -13f, oy: 31f, aux: -0.25f)
            .Key(LayerClawBack, 3f, rot: -0.4f, ox: -10f, oy: 20f, aux: -0.1f)
            .Key(LayerClawBack, 8f, rot: 0.72f, ox: -8f, oy: -20f, aux: 0.5f, ease: EaseMode.EaseOut)
            .Key(LayerClawBack, 12f, rot: 0.5f, ox: -10f, oy: -12f, aux: 0.15f)
            .Key(LayerCrown, 0f, oy: 4f)
            .Key(LayerCrown, 5f, oy: -2f)
            .Key(LayerCrown, 8f, rot: 0.12f, oy: -9f)                             // подскочила
            .Key(LayerCrown, 12f, rot: -0.03f, oy: -2f)
            .Key(LayerLegs, 0f, oy: 6f, aux2: 1f)
            .Key(LayerLegs, 12f, oy: 6f, aux2: 1f)
            .Key(LayerEyes, 0f, aux: 0.2f)
            .Key(LayerEyes, 6f, aux: 0.7f)
            .Key(LayerEyes, 12f, aux: 0.5f)
            .Key(LayerJaw, 0f, aux: 0.1f)
            .Key(LayerJaw, 5f, aux: 0.45f)
            .Key(LayerJaw, 12f, aux: 0.1f)
            .Event(2f, "peek_emerge");

        // Выглянул: вглядывается вперёд, откидывается, снова вперёд — и ЗАМЕЧАЕТ игрока: глаза
        // вспыхивают, шипит, клешни поднимаются и щёлкают (задняя на 3 тика позже). Под конец
        // приседает — anticipation перед нырком
        private static AnimClip BuildSandPeek() => new AnimClip("sand_peek", SandPeekTicks, loop: false)
            .Key(LayerBody, 0f)
            .Key(LayerBody, 8f, rot: 0.04f, ox: 4f)                               // вглядывается
            .Key(LayerBody, 16f, rot: -0.03f, ox: -3f)                            // откинулся
            .Key(LayerBody, 22f, rot: 0.02f, ox: 2f)
            .Key(LayerBody, 28f, rot: 0.05f, ox: 5f, oy: -2f, ease: EaseMode.EaseOut) // заметил
            .Key(LayerBody, 36f, rot: 0.06f, ox: 6f, oy: -3f, aux: -0.06f)
            .Key(LayerBody, 39f, ox: 2f, oy: 1f, aux: 0.08f)                      // отдача щелчка
            .Key(LayerBody, 44f, rot: 0.02f)
            .Key(LayerBody, 52f, rot: 0.06f, oy: 5f, aux: 0.15f)                  // присел перед нырком
            .Key(LayerClawFront, 0f, rot: 0.45f, ox: -6f, oy: -14f, aux: 0.2f)
            .Key(LayerClawFront, 10f, rot: 0.5f, ox: -4f, oy: -16f, aux: 0.3f)
            .Key(LayerClawFront, 20f, rot: 0.42f, ox: -7f, oy: -13f, aux: 0.18f)
            .Key(LayerClawFront, 30f, rot: 0.55f, ox: -2f, oy: -20f, aux: 0.6f, ease: EaseMode.EaseIn)
            .Key(LayerClawFront, 36f, rot: 0.6f, oy: -22f, aux: 0.75f)
            .Key(LayerClawFront, 38f, rot: 0.5f, ox: 2f, oy: -18f, aux: -0.12f)  // КЛАЦ
            .Key(LayerClawFront, 42f, rot: 0.48f, ox: -2f, oy: -16f, aux: 0.05f)
            .Key(LayerClawFront, 52f, rot: 0.3f, ox: -8f, oy: -6f)
            .Key(LayerClawBack, 0f, rot: 0.5f, ox: -10f, oy: -12f, aux: 0.15f)
            .Key(LayerClawBack, 13f, rot: 0.46f, ox: -11f, oy: -11f, aux: 0.2f)
            .Key(LayerClawBack, 24f, rot: 0.52f, ox: -9f, oy: -13f, aux: 0.15f)
            .Key(LayerClawBack, 33f, rot: 0.6f, ox: -6f, oy: -18f, aux: 0.6f, ease: EaseMode.EaseIn)
            .Key(LayerClawBack, 39f, rot: 0.62f, ox: -5f, oy: -19f, aux: 0.7f)
            .Key(LayerClawBack, 41f, rot: 0.5f, ox: -6f, oy: -15f, aux: -0.1f)   // клац с отставанием
            .Key(LayerClawBack, 52f, rot: 0.32f, ox: -11f, oy: -6f)
            .Key(LayerCrown, 0f, oy: -2f)
            .Key(LayerCrown, 9f, rot: 0.05f, oy: -2f)
            .Key(LayerCrown, 18f, rot: -0.05f, oy: -1f)
            .Key(LayerCrown, 28f, rot: 0.03f, oy: -4f, aux: 0.2f)
            .Key(LayerCrown, 38f, rot: -0.08f, oy: -1f)                           // дёрнулась на щелчке
            .Key(LayerCrown, 44f, rot: 0.02f)
            .Key(LayerCrown, 52f, oy: 2f)
            .Key(LayerLegs, 0f, oy: 6f, aux2: 1f)
            .Key(LayerLegs, 52f, oy: 6f, aux2: 1f)
            .Key(LayerEyes, 0f, aux: 0.5f)
            .Key(LayerEyes, 12f, aux: 0.35f)
            .Key(LayerEyes, 26f, aux: 0.4f)
            .Key(LayerEyes, 30f, aux: 0.95f)                                      // увидел
            .Key(LayerEyes, 40f, aux: 0.8f)
            .Key(LayerEyes, 52f, aux: 0.6f)
            .Key(LayerJaw, 0f, aux: 0.1f)
            .Key(LayerJaw, 26f, aux: 0.05f)
            .Key(LayerJaw, 30f, aux: 0.55f)                                       // шипит
            .Key(LayerJaw, 36f, aux: 0.4f)
            .Key(LayerJaw, 38f, aux: 0.1f)
            .Key(LayerJaw, 52f, aux: 0.05f)
            .Event(38f, "peek_snap");

        // Ныряет: подскок (anticipation) → резко вниз, клешни поджимаются под тушу
        private static AnimClip BuildSandDuck() => new AnimClip("sand_duck", SandDuckTicks, loop: false)
            .Key(LayerBody, 0f, rot: 0.06f, oy: 5f, aux: 0.15f)
            .Key(LayerBody, 2f, rot: -0.02f, oy: -3f, aux: -0.1f)
            .Key(LayerBody, 6f, rot: 0.18f, oy: 12f, aux: 0.3f, ease: EaseMode.EaseIn)
            .Key(LayerBody, 14f, rot: 0.14f, oy: 6f, aux: 0.15f)
            .Key(LayerClawFront, 0f, rot: 0.3f, ox: -8f, oy: -6f)
            .Key(LayerClawFront, 2f, rot: 0.42f, ox: -6f, oy: -12f, aux: 0.2f)
            .Key(LayerClawFront, 7f, rot: -0.7f, ox: -12f, oy: 28f, aux: -0.25f, ease: EaseMode.EaseIn)
            .Key(LayerClawFront, 14f, rot: -0.78f, ox: -13f, oy: 31f, aux: -0.25f)
            .Key(LayerClawBack, 0f, rot: 0.32f, ox: -11f, oy: -6f)
            .Key(LayerClawBack, 4f, rot: 0.4f, ox: -10f, oy: -10f, aux: 0.15f)
            .Key(LayerClawBack, 9f, rot: -0.7f, ox: -12f, oy: 28f, aux: -0.25f, ease: EaseMode.EaseIn)
            .Key(LayerClawBack, 14f, rot: -0.78f, ox: -13f, oy: 31f, aux: -0.25f)
            .Key(LayerCrown, 0f, oy: 2f)
            .Key(LayerCrown, 3f, rot: -0.06f, oy: -5f)
            .Key(LayerCrown, 8f, rot: 0.1f, oy: 6f)
            .Key(LayerCrown, 14f, oy: 4f)
            .Key(LayerLegs, 0f, oy: 6f, aux2: 1f)
            .Key(LayerLegs, 14f, oy: 6f, aux2: 1f)
            .Key(LayerEyes, 0f, aux: 0.6f)
            .Key(LayerEyes, 14f, aux: 0.2f)
            .Event(2f, "peek_duck");

        // ------------------------------------------------------------------------------------
        //  КОРОЛЕВСКИЙ ВЗЛЁТ (Т13)
        // ------------------------------------------------------------------------------------

        // Присед-пружина: короткий подъём (anticipation) → долгое сжатие с EaseIn, клешни уходят
        // вниз-назад, как стабилизаторы ракеты (задняя на 4 тика позже). Корона поднимается и
        // разгорается. На пике сжатия — трёхтактная дрожь с затуханием, на последнем тике пружина
        // уже пошла вверх
        private static AnimClip BuildAscentCrouch() => new AnimClip("ascent_crouch", AscentCrouchTicks, loop: false)
            .Key(LayerBody, 0f)
            .Key(LayerBody, 5f, rot: -0.03f, oy: -4f, aux: -0.06f)
            .Key(LayerBody, 16f, rot: 0.06f, oy: 9f, aux: 0.3f, ease: EaseMode.EaseIn)
            .Key(LayerBody, 30f, rot: 0.05f, oy: 14f, aux: 0.42f)
            .Key(LayerBody, 44f, rot: 0.05f, oy: 16f, aux: 0.48f)
            .Key(LayerBody, 50f, rot: 0.06f, oy: 15f, aux: 0.45f)                // дрожь: три такта
            .Key(LayerBody, 54f, rot: 0.045f, oy: 16.5f, aux: 0.5f)
            .Key(LayerBody, 57f, rot: 0.05f, oy: 16f, aux: 0.48f)
            .Key(LayerBody, 60f, rot: 0.02f, oy: 12f, aux: 0.38f)                // пружина отпускает
            .Key(LayerClawFront, 0f)
            .Key(LayerClawFront, 6f, rot: 0.15f, ox: 6f, oy: -6f, aux: 0.3f)
            .Key(LayerClawFront, 18f, rot: -0.85f, ox: -16f, oy: 30f, aux: -0.2f, ease: EaseMode.EaseIn)
            .Key(LayerClawFront, 40f, rot: -0.95f, ox: -18f, oy: 34f, aux: -0.3f)
            .Key(LayerClawFront, 50f, rot: -0.92f, ox: -17f, oy: 33f, aux: -0.3f)
            .Key(LayerClawFront, 54f, rot: -0.97f, ox: -19f, oy: 35f, aux: -0.3f)
            .Key(LayerClawFront, 60f, rot: -0.95f, ox: -18f, oy: 34f, aux: -0.3f)
            .Key(LayerClawBack, 0f)
            .Key(LayerClawBack, 9f, rot: 0.12f, ox: 4f, oy: -5f, aux: 0.25f)
            .Key(LayerClawBack, 22f, rot: -0.85f, ox: -16f, oy: 31f, aux: -0.2f, ease: EaseMode.EaseIn)
            .Key(LayerClawBack, 44f, rot: -0.93f, ox: -18f, oy: 34f, aux: -0.3f)
            .Key(LayerClawBack, 52f, rot: -0.97f, ox: -19f, oy: 35f, aux: -0.3f)
            .Key(LayerClawBack, 56f, rot: -0.9f, ox: -17f, oy: 33f, aux: -0.3f)
            .Key(LayerClawBack, 60f, rot: -0.94f, ox: -18f, oy: 34f, aux: -0.3f)
            .Key(LayerCrown, 0f)
            .Key(LayerCrown, 6f, oy: -3f, aux: 0.2f)
            .Key(LayerCrown, 20f, rot: 0.03f, oy: -5f, aux: 0.5f)
            .Key(LayerCrown, 36f, rot: -0.02f, oy: -7f, aux: 0.8f)
            .Key(LayerCrown, 50f, rot: 0.04f, oy: -8f, aux: 1f)
            .Key(LayerCrown, 55f, rot: -0.04f, oy: -7f, aux: 1f)
            .Key(LayerCrown, 60f, oy: -9f, aux: 1f)
            .Key(LayerLegs, 0f)
            .Key(LayerLegs, 16f, oy: 6f, aux: 0.2f)
            .Key(LayerLegs, 30f, oy: 9f, aux: 0.28f)
            .Key(LayerLegs, 60f, oy: 10f, aux: 0.3f)
            .Key(LayerEyes, 0f, aux: 0.1f)
            .Key(LayerEyes, 8f, aux: 0.6f)                                        // корона вспыхнула
            .Key(LayerEyes, 30f, aux: 0.5f)
            .Key(LayerEyes, 50f, aux: 0.85f)
            .Key(LayerEyes, 60f, aux: 1f)
            .Key(LayerJaw, 0f, aux: 0f)
            .Key(LayerJaw, 8f, aux: 0.3f)
            .Key(LayerJaw, 14f, aux: 0.05f)                                       // стиснул
            .Key(LayerJaw, 52f, aux: 0.08f)
            .Key(LayerJaw, 60f, aux: 0.35f)
            .Event(7f, "ascent_kindle");

        // Взлёт: рывок вытягивает тело, клешни прижаты стабилизаторами, корону придавило
        // ускорением. Не луп — метка выстрела струи одна; после 30 тиков держит позу
        private static AnimClip BuildAscentRise() => new AnimClip("ascent_rise", 30f, loop: false)
            .Key(LayerBody, 0f, rot: -0.06f, oy: -10f, aux: -0.4f, ease: EaseMode.EaseOut)
            .Key(LayerBody, 4f, rot: -0.1f, oy: -6f, aux: -0.35f)
            .Key(LayerBody, 12f, rot: -0.08f, aux: -0.3f)
            .Key(LayerBody, 22f, rot: -0.06f, aux: -0.22f)
            .Key(LayerBody, 30f, rot: -0.04f, aux: -0.15f)
            .Key(LayerClawFront, 0f, rot: -0.95f, ox: -18f, oy: 34f, aux: -0.3f)
            .Key(LayerClawFront, 3f, rot: -1f, ox: -20f, oy: 38f, aux: -0.3f)
            .Key(LayerClawFront, 14f, rot: -0.9f, ox: -18f, oy: 34f, aux: -0.25f)
            .Key(LayerClawFront, 30f, rot: -0.75f, ox: -14f, oy: 28f, aux: -0.1f)
            .Key(LayerClawBack, 0f, rot: -0.94f, ox: -18f, oy: 34f, aux: -0.3f)
            .Key(LayerClawBack, 5f, rot: -1f, ox: -20f, oy: 38f, aux: -0.3f)
            .Key(LayerClawBack, 16f, rot: -0.9f, ox: -18f, oy: 34f, aux: -0.25f)
            .Key(LayerClawBack, 30f, rot: -0.76f, ox: -15f, oy: 29f, aux: -0.1f)
            .Key(LayerCrown, 0f, rot: -0.1f, oy: 6f, aux: 1f)
            .Key(LayerCrown, 6f, rot: -0.12f, oy: 3f, aux: 0.7f)
            .Key(LayerCrown, 20f, rot: -0.06f, oy: 1f, aux: 0.4f)
            .Key(LayerCrown, 30f, oy: -2f, aux: 0.3f)
            .Key(LayerLegs, 0f, aux2: 1f)
            .Key(LayerLegs, 30f, aux2: 1f)
            .Key(LayerEyes, 0f, aux: 1f)
            .Key(LayerEyes, 30f, aux: 0.8f)
            .Key(LayerJaw, 0f, aux: 0.6f)
            .Key(LayerJaw, 8f, aux: 0.25f)
            .Key(LayerJaw, 30f, aux: 0.15f)
            .Event(1f, "ascent_launch");

        // Вершина: раскрывается звездой (грудь вперёд, клешни вверх-наружу, пинцеры настежь),
        // на 9-м тике — веер из пасти и клешней: отдача, корону подбрасывает. Дальше
        // группируется и переходит в позу падения (стык с jump_fall)
        private static AnimClip BuildAscentApex() => new AnimClip("ascent_apex", AscentApexTicks, loop: false)
            .Key(LayerBody, 0f, rot: -0.04f, aux: -0.15f)
            .Key(LayerBody, 5f, rot: -0.12f, oy: -6f, aux: -0.2f, ease: EaseMode.EaseOut)
            .Key(LayerBody, 8f, rot: -0.14f, oy: -7f, aux: -0.22f)
            .Key(LayerBody, 10f, rot: 0.08f, oy: 3f, aux: 0.15f)                  // отдача выстрела
            .Key(LayerBody, 14f, rot: 0.02f, aux: 0.02f)
            .Key(LayerBody, 20f, rot: 0.1f, aux: 0.1f)
            .Key(LayerBody, 24f, rot: 0.14f, aux: 0.14f)
            .Key(LayerClawFront, 0f, rot: -0.75f, ox: -14f, oy: 28f, aux: -0.1f)
            .Key(LayerClawFront, 5f, rot: 0.95f, ox: -12f, oy: -30f, aux: 0.85f, ease: EaseMode.EaseOut)
            .Key(LayerClawFront, 8f, rot: 1.05f, ox: -14f, oy: -34f, aux: 0.9f)
            .Key(LayerClawFront, 10f, rot: 0.85f, ox: -10f, oy: -26f, aux: 0.55f)
            .Key(LayerClawFront, 16f, rot: 0.4f, ox: -2f, oy: -10f, aux: 0.3f)
            .Key(LayerClawFront, 24f, rot: -0.85f, ox: 18f, oy: 32f)
            .Key(LayerClawBack, 0f, rot: -0.76f, ox: -15f, oy: 29f, aux: -0.1f)
            .Key(LayerClawBack, 7f, rot: 0.92f, ox: -12f, oy: -28f, aux: 0.85f, ease: EaseMode.EaseOut)
            .Key(LayerClawBack, 9f, rot: 1f, ox: -14f, oy: -32f, aux: 0.9f)
            .Key(LayerClawBack, 12f, rot: 0.8f, ox: -10f, oy: -24f, aux: 0.55f)
            .Key(LayerClawBack, 18f, rot: 0.35f, ox: -2f, oy: -8f, aux: 0.3f)
            .Key(LayerClawBack, 24f, rot: -0.82f, ox: 12f, oy: 30f)
            .Key(LayerCrown, 0f, oy: -2f, aux: 0.3f)
            .Key(LayerCrown, 6f, rot: -0.1f, oy: -8f, aux: 0.4f)
            .Key(LayerCrown, 10f, rot: 0.12f, oy: 2f, aux: 0.2f)                 // подбросило отдачей
            .Key(LayerCrown, 16f, rot: -0.04f, oy: -2f)
            .Key(LayerCrown, 24f, oy: 4f)
            .Key(LayerLegs, 0f, aux: 0.25f, aux2: 1f)
            .Key(LayerLegs, 24f, aux2: 1f)
            .Key(LayerEyes, 0f, aux: 0.8f)
            .Key(LayerEyes, 8f, aux: 1f)
            .Key(LayerEyes, 10f, aux: 1.3f)
            .Key(LayerEyes, 24f, aux: 0.6f)
            .Key(LayerJaw, 0f, aux: 0.2f)
            .Key(LayerJaw, 7f, aux: 0.5f)
            .Key(LayerJaw, 9f, aux: 0.95f)
            .Key(LayerJaw, 13f, aux: 0.6f)
            .Key(LayerJaw, 24f, aux: 0.25f)
            .Event(AscentVolleyTick, "ascent_volley");
    }
}
