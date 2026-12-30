using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using SoADev.Common.Graphics;
using SoADev.Common.Graphics.Particles;

namespace SoADev.Content.NPCs.Bosses.KingCrab
{
    // ==========================================================================================
    //  ДИСПЕТЧЕР МЕТОК КЛИПОВ.
    //
    //  Раньше метки времени были авторены, но не потреблялись: `ConsumeAnimEvent` вызывался
    //  ровно один раз на весь бой. Вся инфраструктура «звук/пыль/тряска ровно в кадр удара»
    //  простаивала, поэтому 130-тиковый переход в фазу 2 шёл вообще без звука.
    //
    //  Правило: на метки вешается ТОЛЬКО КЛИЕНТСКАЯ КОСМЕТИКА. Боевые решения по-прежнему
    //  принимает синхронизированный Timer, поэтому кадрово точный импакт не стоит ни одного
    //  байта по сети. Диспетчер зовётся из AnimPlayer.OnEvent, а тот тикается в PreDraw —
    //  на выделенном сервере он не крутится вовсе.
    // ==========================================================================================
    public partial class King_crab
    {
        private void OnAnimEvent(string name)
        {
            if (Main.dedServ)
                return;

            switch (name)
            {
                // ---------- Разворот и урон ----------
                case "turn_plant": OnTurnPlant(); break;
                case "hurt_heavy": ReactionHitStop(3); break;

                // ---------- Слэм клешнёй ----------
                case "slam_apex": OnSlamApex(); break;
                case "slam_strike": OnSlamStrike(); break;
                case "slam_settle": OnSlamSettle(); break;

                // ---------- Рывок ----------
                case "sweep_coil": OnSweepCoil(); break;
                case "sweep_release": OnSweepRelease(); break;

                // ---------- Залп ----------
                case "volley_shot": OnVolleyShot(); break;

                // ---------- Прилив ----------
                case "tide_gather": OnTideGather(); break;

                // ---------- Прыжок ----------
                case "jump_squat": OnJumpSquat(); break;
                case "jump_impact": OnJumpImpactFrame(); break;

                // ---------- Захлоп ----------
                case "grip_test": OnGripTest(); break;
                case "grip_snap": OnGripSnap(); break;
                case "grip_catch": OnGripCatch(); break;
                case "grip_squeeze": OnGripSqueeze(); break;
                case "grip_heave": OnGripHeave(); break;
                case "grip_shake": OnGripShake(); break;
                case "grip_raise": OnGripRaise(); break;
                case "grip_swing": OnGripSwing(); break;
                case "grip_slam": OnGripSlam(); break;
                case "grip_wrench": OnGripWrench(); break;
                case "grip_escape": OnGripEscape(); break;

                // ---------- Рёв ----------
                case "roar_inhale": OnRoarInhale(); break;
                case "roar_peak": HitStop(4); break;
                case "roar_release": OnRoarRelease(); break;

                // ---------- Демонстрация ----------
                case "display_shake": OnDisplayShake(); break;
                case "display_snap": OnDisplaySnap(); break;
                case "display_stomp": OnDisplayStomp(); break;

                // ---------- Лакомство ----------
                case "feast_grab": OnFeastGrab(); break;
                case "feast_toss": OnFeastToss(); break;
                case "feast_chomp": OnFeastChomp(); break;
                case "feast_chew": OnFeastChew(); break;
                case "feast_crunch": OnFeastCrunch(); break;

                // ---------- Хлопок ----------
                case "clap_apex": OnClapApex(); break;
                case "clap_release": OnClapReleaseFrame(); break;

                // ---------- Подкоп ----------
                case "burrow_scoop": OnBurrowScoop(); break;
                case "burrow_dig": OnBurrowDig(); break;
                case "burrow_stroke": OnBurrowStroke(); break;
                case "burrow_out": OnBurrowOut(); break;

                // ---------- Подземный залп ----------
                case "peek_emerge": OnPeekEmerge(); break;
                case "peek_snap": OnPeekSnap(); break;
                case "peek_duck": OnPeekDuck(); break;

                // ---------- Королевский взлёт ----------
                case "ascent_kindle": OnAscentKindle(); break;
                case "ascent_launch": OnAscentLaunch(); break;
                case "ascent_volley": OnAscentVolley(); break;

                // ---------- Настроение ----------
                case "sulk_sigh": OnSulkSigh(); break;
                case "stagger_start": OnStaggerStart(); break;
                case "rage_slam": OnRageSlam(); break;
                case "rage_squeeze": OnRageSqueeze(); break;
                case "rage_beat": OnRageHeartBeat(); break;
                case "rage_flare": OnRageFlare(); break;
                case "rage_steam": OnRageSteam(); break;

                // ---------- Переход в фазу 2 ----------
                case "p2_quake": OnPhase2Quake(); break;
                case "p2_ignite": OnPhase2Ignite(); break;
                case "p2_hush": OnPhase2Hush(); break;
                case "p2_roar": OnPhase2Roar(); break;

                // ---------- Вступление борьбы за корону ----------
                case "call_slump": OnCallSlump(); break;
                case "call_pulse": OnCallPulse(); break;
                case "call_hush": OnCallHush(); break;
            }
        }

        // ------------------------------------------------------------------------------------
        //  ДЕМОНСТРАЦИЯ
        // ------------------------------------------------------------------------------------

        private void OnDisplayShake()
        {
            SpawnSandBurst(NPC.Center - new Vector2(100f, 50f), 200, 50, 6, 1.5f, -2f, 0.5f); // песок слетает с панциря
            SoundEngine.PlaySound(CrabSounds.ShellEmerge with { Volume = 0.5f, Pitch = -0.2f }, NPC.Center);
        }

        // Щелчок клешни: пинцер блестит, хитиновый стук
        private void OnDisplaySnap()
        {
            SoundEngine.PlaySound(CrabSounds.KingClawSnap, NPC.Center);
            HitStop(2);
            for (int i = 0; i < _clawGripWorld.Length; i++)
                SoAParticles.SpawnGlint(_clawGripWorld[i], new Color(255, 230, 170), Main.rand.NextFloat(4f, 7f), 10);
            ScreenPunch(1.5f, 7, Vector2.UnitY);
        }

        private void OnDisplayStomp()
        {
            Feel(Tier.Medium, Vector2.UnitY);
            SoundEngine.PlaySound(CrabSounds.KingSlam with { Volume = 0.6f, Pitch = 0.15f }, NPC.Bottom);
            SandImpact(NPC.Bottom, Tier.Medium);
            CrackSurface(NPC.Bottom + new Vector2(NPC.spriteDirection * 80f, 0f), 1, WarnCrackLife);
        }

        // ------------------------------------------------------------------------------------
        //  РАЗВОРОТ
        // ------------------------------------------------------------------------------------

        private void OnTurnPlant()
        {
            Feel(Tier.Tap, Vector2.UnitY);
            ScreenRumble(0.5f);
            SoundEngine.PlaySound(SoundID.Item14 with { Volume = 0.25f, Pitch = -0.55f }, NPC.Center);

            // Пыль из-под двух опорных ног, а не из абстрактного центра
            if (_legs == null)
                return;
            for (int s = 0; s < 2; s++)
            {
                Vector2 foot = _legs[s].Foot;
                SoAParticles.SpawnCloud(foot - new Vector2(0f, 12f), new Vector2((s == 0 ? -1f : 1f) * 1.4f, -0.2f), GroundColor(foot), 2, 0.85f, 26);
                SpawnSandBurst(foot - new Vector2(24f, 8f), 48, 10, 3, 2.5f, 1f, 4f);
            }
        }

        // ------------------------------------------------------------------------------------
        //  СЛЭМ
        // ------------------------------------------------------------------------------------

        // ТАКТ 1 — ПОДГОТОВКА. На пике замаха грунт под точкой удара отзывается раньше удара:
        // песчинки срываются с земли и тянутся к острию, вокруг клешни стягивается кольцо,
        // на острие разгорается жар. Откуда придёт удар и что он будет тяжёлым, видно заранее
        private void OnSlamApex()
        {
            Vector2 claw = _clawFrame[0].Spike;
            Vector2 ground = ClawGroundPoint(0);
            Color pale = Color.Lerp(DustTone(ground), Color.White, 0.3f);
            for (int i = 0; i < 26; i++)
            {
                int delay = 1 + i / 2;
                ScheduleFx(delay, () =>
                {
                    Vector2 tip = _clawFrame[0].Spike;
                    Vector2 from = new(ground.X + Main.rand.NextFloatDirection() * 150f, ground.Y - Main.rand.NextFloat(2f, 26f));
                    Vector2 to = tip - from;
                    float ticks = Main.rand.NextFloat(12f, 18f);
                    SoAParticles.SpawnGrain(from, to / ticks, pale, (int)ticks, 0f);
                });
            }
            // Кольцо сжатия: стягивается к острию и белеет
            SoAImpactFx.Shock(claw, 190f, ChitinCore, HotCore, 16, reverse: true);
            ScheduleFx(13, () =>
            {
                Vector2 tip = _clawFrame[0].Spike;
                SoAParticles.SpawnGlint(tip, new Color(255, 226, 170), 150f, 12, () => _clawFrame[0].Spike); // блик на острие в высшей точке
                SoAParticles.SpawnGlow(tip, Vector2.Zero, HotRim * 0.7f, 30f, 96f, 14);
            });
            // Грунт под будущим ударом подрагивает: камешки подпрыгивают
            HopStones(ground, 4, 3.4f);
            ScheduleFx(8, () => HopStones(ground, 4, 4.2f));
            SoundEngine.PlaySound(CrabSounds.KingClawSwing with { Volume = 0.6f, Pitch = -0.2f }, NPC.Center);
        }

        // ТАКТ 2 — УДАР: 2–3 тика белого, выброс, вал пыли, разлом с горячими трещинами
        private void OnSlamStrike()
        {
            // Эффекты там, где клешня действительно ударила: боевая точка волн стоит ближе к туше
            Vector2 impact = ClawGroundPoint(0);

            Feel(Tier.Heavy, Vector2.UnitY); // удар идёт В ЗЕМЛЮ, значит и камеру бьёт вниз
            ShockBody(new Vector2(0f, 2.2f), 0f);
            SandImpact(impact, Tier.Heavy, NPC.spriteDirection * 0.7f);
            ImpactLight(impact, ImpactLightColor, 2.2f);
            ScreenWave(impact, 0.35f, 26f);

            // Второй фронт с задержкой: удар отдаётся в грунте
            ScheduleFx(4, () => SoAImpactFx.Shock(impact, 520f, HotCore, HotRim, 16, half: true));
            // Звук слоями: удар → треск камня → шорох осыпающегося песка
            ScheduleFx(4, () => SoundEngine.PlaySound(SoundID.Dig with { Pitch = -0.8f, Volume = 0.7f }, impact));
            ScheduleFx(8, () => SoundEngine.PlaySound(SoundID.Item13 with { Pitch = -0.4f, Volume = 0.45f }, impact));
        }

        // ТАКТ 3 — ЗАТУХАНИЕ: клешня дрожит в грунте, с неё сыплется песок, пыль ещё висит
        private void OnSlamSettle()
        {
            Vector2 impact = ClawGroundPoint(0);
            _clawShake = ClawShakeTicks;
            Color pale = Color.Lerp(DustTone(impact), Color.White, 0.3f);
            for (int i = 0; i < 4; i++)
            {
                ScheduleFx(6 + i * 7, () =>
                {
                    Vector2 tip = _clawFrame[0].Spike;
                    for (int g = 0; g < 5; g++)
                        SoAParticles.SpawnGrain(tip + new Vector2(Main.rand.NextFloatDirection() * 26f, -Main.rand.NextFloat(0f, 40f)),
                            new Vector2(Main.rand.NextFloatDirection() * 0.8f, Main.rand.NextFloat(0.5f, 2f)), pale, Main.rand.Next(26, 40));
                });
            }
            ScheduleFx(18, () => SoAImpactFx.Dust(impact, 300f, 20f, DustTone(impact), DustShade(impact), 70));
        }

        // ------------------------------------------------------------------------------------
        //  РЫВОК
        // ------------------------------------------------------------------------------------

        // Взвод: стопы скребут грунт — краб упирается. Раньше пыль была только во время рывка.
        private void OnSweepCoil()
        {
            if (_legs == null)
                return;
            foreach (Leg leg in _legs)
            {
                Color dust = DustTone(leg.Foot);
                for (int i = 0; i < 3; i++)
                    SoAParticles.SpawnGrain(leg.Foot + new Vector2(0f, -2f), new Vector2(-NPC.spriteDirection * Main.rand.NextFloat(1f, 3.5f), -Main.rand.NextFloat(0.4f, 2.4f)), dust, Main.rand.Next(16, 28));
                if (Main.rand.NextBool())
                    SoAParticles.SpawnCloud(leg.Foot - new Vector2(0f, 10f), new Vector2(-NPC.spriteDirection * 1.2f, -0.2f), dust, 2, 0.85f, 24);
            }
            // Зафиксировал направление: блик на когте и кольцо стягивается к клешне
            Vector2 tip = _clawFrame[0].Tip;
            SoAParticles.SpawnGlint(tip, new Color(210, 235, 255), 130f, 12, () => _clawFrame[0].Tip);
            SoAImpactFx.Shock(tip, 150f, ChitinCore, FoamRim, 12, reverse: true);
            SoundEngine.PlaySound(SoundID.Item13 with { Volume = 0.4f, Pitch = -0.6f }, NPC.Center);
        }

        // Пробует пинцер вхолостую: два щелчка — и ясно, что сейчас будет хватать, а не бить
        private void OnGripTest()
        {
            Vector2 tip = _clawFrame[0].Tip;
            SoAParticles.SpawnGlint(tip, new Color(255, 200, 235), 70f, 8, () => _clawFrame[0].Tip);
            SoundEngine.PlaySound(CrabSounds.KingClawSnap with { Volume = 0.35f, Pitch = 0.35f }, tip);
        }

        private void OnSweepRelease()
        {
            Vector2 forward = new(NPC.spriteDirection, 0f);
            Feel(Tier.Light, forward);
            HitStop(2);
            ScreenPunch(4f, 12, forward);
            // Срыв с места: искра на клешне, грунт позади отдаёт валом пыли
            SoAImpactFx.Burst(_clawFrame[0].Wrist, 150f, ChitinCore, FoamRim, 8, anchor: () => _clawFrame[0].Wrist);
            Vector2 back = NPC.Bottom - forward * 70f;
            SandImpact(back, Tier.Medium, -NPC.spriteDirection, hot: false);
        }

        // ------------------------------------------------------------------------------------
        //  ЗАЛП
        // ------------------------------------------------------------------------------------

        // Перед каждым выстрелом у пинцера вскипает вода: капли стягиваются к дулу, свечение
        // нарастает к моменту выстрела. Зовётся из AI каждый тик залпа, только картинка
        private void VolleyChargeFx()
        {
            if (Main.dedServ)
                return;
            float elapsed = VolleyTicks - Timer;
            float next = float.MaxValue;
            foreach (float shotTick in VolleyShotTicks)
            {
                if (shotTick > elapsed)
                {
                    next = shotTick;
                    break;
                }
            }
            if (next == float.MaxValue)
                return;
            float lead = MathHelper.Clamp(1f - (next - elapsed) / 7f, 0f, 1f); // 0 — только что выстрелил, 1 — сейчас выстрелит
            Vector2 muzzle = FacingToWorld(new Vector2(150f, -30f));
            if (EveryTicks(2))
            {
                Vector2 from = muzzle + Main.rand.NextVector2CircularEdge(46f, 40f);
                SoAParticles.SpawnDroplet(from, (muzzle - from) / 7f, FoamRim * Main.rand.NextFloat(0.7f, 1f), Main.rand.NextBool(3) ? 4f : 2f, 7);
            }
            if (EveryTicks(3))
                SoAParticles.SpawnGlow(muzzle, Vector2.Zero, FoamRim * (0.25f + 0.45f * lead), 22f + 30f * lead, 14f, 6);
            SoAParticles.AddLight(muzzle, FoamRim, 0.4f + 0.6f * lead, 2);
        }

        // Выстрел: пенная звезда из дула, брызги отдачи веером назад и нарастающий откат —
        // шестой пузырь должен ощущаться как выхлоп, а не как первый
        private void OnVolleyShot()
        {
            bool last = _anim.Time >= VolleyShotTicks[^1]; // по клипу: счёт выстрелов в AI отстаёт от метки на тик
            Vector2 muzzle = FacingToWorld(new Vector2(150f, -30f));
            Vector2 forward = new(NPC.spriteDirection, -0.2f);

            Feel(last ? Tier.Light : Tier.Tap, -forward);
            SoAImpactFx.Burst(muzzle + forward * 10f, last ? 124f : 84f, FoamCore, FoamRim, last ? 9 : 7);
            SoAImpactFx.Shock(muzzle, last ? 190f : 110f, FoamCore, FoamRim, last ? 14 : 10, velocity: forward * 1.5f);
            WaterImpact(muzzle, Tier.Light, forward, 0.42f);
            // Отдача: брызги веером назад, от дула к туше
            for (int i = 0; i < (last ? 12 : 6); i++)
            {
                Vector2 velocity = (-forward).RotatedBy(Main.rand.NextFloatDirection() * 0.7f) * Main.rand.NextFloat(2f, 6f) + new Vector2(0f, -1.5f);
                SoAParticles.SpawnDroplet(muzzle, velocity, FoamRim * Main.rand.NextFloat(0.6f, 1f), 2f, Main.rand.Next(18, 30));
            }
            ImpactLight(muzzle, TideLightColor, last ? 1.6f : 1f, last ? 10 : 7);
            ShockBody(new Vector2(-NPC.spriteDirection * (last ? 2.2f : 0.9f), 0f), 0f); // отдача нарастает к шестому

            // Капли срываются с пинцера между выстрелами
            ScheduleFx(4, () => SoAParticles.SpawnDroplet(muzzle + new Vector2(0f, 6f), new Vector2(0f, 1.4f), WaterSprayColor * 0.8f));

            // Стоит в воде — всплеск под ним на каждом выстреле
            if (Collision.WetCollision(NPC.position, NPC.width, NPC.height))
                WaterImpact(NPC.Bottom - new Vector2(0f, 10f), Tier.Tap, -Vector2.UnitY, 0.5f);
        }

        // ------------------------------------------------------------------------------------
        //  ПРИЛИВ
        // ------------------------------------------------------------------------------------

        // Вода начинает собираться ПО ВСЕЙ ШИРИНЕ арены, а не только под боссом:
        // раньше жест короля не был связан с результатом визуально никак
        private void OnTideGather()
        {
            for (int i = 0; i < 26; i++)
            {
                float x = NPC.Center.X + Main.rand.NextFloat(-TideWallStartDist, TideWallStartDist);
                float ground = FindGroundY(x, NPC.Bottom.Y - 200f, 600f, true);
                if (float.IsNaN(ground))
                    continue;
                SoAParticles.SpawnDroplet(new Vector2(x, ground - 2f), new Vector2(Main.rand.NextFloatDirection() * 0.6f, -Main.rand.NextFloat(4f, 9f)),
                    WaterSprayColor * Main.rand.NextFloat(0.6f, 1f), Main.rand.NextBool(3) ? 4f : 2f, Main.rand.Next(26, 44));
            }
            for (int claw = 0; claw < 2; claw++)
            {
                int side = claw;
                SoAParticles.SpawnGlint(_clawFrame[side].Tip, new Color(170, 225, 255), 110f, 16, () => _clawFrame[side].Tip);
            }
            ScreenRumble(1.4f);
            SoundEngine.PlaySound(CrabSounds.KingInhale with { Volume = 0.6f, Pitch = -0.2f }, NPC.Center);
        }

        // ------------------------------------------------------------------------------------
        //  ПРЫЖОК
        // ------------------------------------------------------------------------------------

        // Пыль НА ПРИСЕДЕ, а не только на толчке: песок сдувается из-под краба кольцом наружу
        private void OnJumpSquat()
        {
            Color dust = DustTone(NPC.Bottom);
            for (int side = -1; side <= 1; side += 2)
            {
                Vector2 at = NPC.Bottom + new Vector2(side * 60f, -6f);
                for (int i = 0; i < 8; i++)
                {
                    SoAParticles.SpawnGrain(at, new Vector2(side * Main.rand.NextFloat(1.5f, 5.5f), -Main.rand.NextFloat(0.3f, 2f)), dust, Main.rand.Next(20, 34));
                }
                SoAParticles.SpawnCloud(at - new Vector2(0f, 12f), new Vector2(side * 2f, -0.2f), dust, 2, 0.85f, 28);
            }
            // Туша проседает: воздух из-под неё выдавливает низкий вал пыли
            SoAImpactFx.Dust(NPC.Bottom, 380f, 30f, dust, DustShade(NPC.Bottom), 34);
            HitStop(3); // пауза перед взлётом — классика
        }

        // Пока король падает, воздух под ним уже давит на грунт: песок разбегается из точки
        // посадки тем сильнее, чем он ближе. Тень на тайлы не кладём (грунт не затемняем)
        private void JumpDescentFx()
        {
            if (Main.dedServ || NPC.velocity.Y <= 2f || !EveryTicks(2))
                return;
            float ground = FindGroundY(NPC.Center.X, NPC.Bottom.Y, 700f, true);
            if (float.IsNaN(ground))
                return;
            float near = 1f - MathHelper.Clamp((ground - NPC.Bottom.Y) / 420f, 0f, 1f);
            if (near <= 0.05f)
                return;
            float landX = NPC.Center.X + NPC.velocity.X * 6f;
            Color dust = DustTone(new Vector2(landX, ground));
            int count = 1 + (int)(4f * near);
            for (int i = 0; i < count; i++)
            {
                float side = Main.rand.NextBool() ? 1f : -1f;
                Vector2 at = new(landX + side * Main.rand.NextFloat(10f, 120f), ground - 3f);
                SoAParticles.SpawnGrain(at, new Vector2(side * Main.rand.NextFloat(2f, 4f + 6f * near), -Main.rand.NextFloat(0.2f, 1.6f)), dust, Main.rand.Next(12, 22));
            }
            if (near > 0.5f && EveryTicks(4))
                SoAParticles.SpawnCloud(new Vector2(landX + Main.rand.NextFloatDirection() * 110f, ground - 12f),
                    new Vector2(Main.rand.NextFloatDirection() * 2.4f, -0.2f), dust, 2, 0.7f, 20);
        }

        // КУЛЬМИНАЦИЯ: кадр удара, двойное кольцо, стена пыли во весь рост туши, блоки и долгая взвесь
        private void OnJumpImpactFrame()
        {
            if (State == CrabState.CrownPounce)
                return; // лёгкая посадка: эффекты — в CrownHandEntered
            Vector2 at = NPC.Bottom;
            Feel(Tier.Climax, Vector2.UnitY); // самый тяжёлый удар босса бьёт камеру вниз
            SandImpact(at, Tier.Climax);
            SpawnCracks(at, 3, 130f, 120);
            ImpactLight(at, ImpactLightColor, 2.8f, 18);
            ScreenWave(at, 0.7f, 34f);

            // Стена пыли из-под краёв туши: два столба по бокам и второй, широкий вал
            Color dust = DustTone(at);
            Color shade = DustShade(at);
            for (int side = -1; side <= 1; side += 2)
                SoAImpactFx.Plume(at + new Vector2(side * 118f, 0f), 120f, 210f, dust, shade, 40);
            ScheduleFx(3, () => SoAImpactFx.Dust(at, 1050f, 74f, dust, shade, 96));
            // Второе кольцо с задержкой: удар отдаётся
            ScheduleFx(4, () => SoAImpactFx.Shock(at, 760f, HotCore, HotRim, 20, half: true));
            ScheduleFx(6, () => SoundEngine.PlaySound(SoundID.Item13 with { Pitch = -0.5f }, at));
            for (int i = 1; i <= 6; i++)
            {
                int delay = i * 5;
                float strength = 1.6f * (1f - i / 7f);
                ScheduleFx(delay, () => ScreenRumble(strength)); // грунт оседает 30 тиков
            }
        }

        // ------------------------------------------------------------------------------------
        //  ЗАХЛОП
        // ------------------------------------------------------------------------------------

        // Щелчок пинцера в AI происходит по Timer <= 0, то есть на кадр ПОЗЖЕ пика клипа.
        // Косметику вешаем на метку — она приходит ровно в кадр смыкания.
        private void OnGripSnap()
        {
            Vector2 grip = _clawFrame[0].Tip;
            Feel(Tier.Medium, new Vector2(NPC.spriteDirection, 0f));
            HitStop(5); // щелчок — главный акцент атаки: кадр держится
            _clawShake = ClawShakeTicks;
            ChitinImpact(grip, Tier.Heavy, anchor: () => _clawFrame[0].Tip);
            // Сомкнулся: белая искра крест-накрест и второе кольцо вдогонку
            SoAParticles.SpawnGlint(grip, Color.White, 230f, 12, () => _clawFrame[0].Tip);
            ScheduleFx(3, () => SoAImpactFx.Shock(_clawFrame[0].Tip, 300f, ChitinCore, ChitinRim, 16, anchor: () => _clawFrame[0].Tip));
            ImpactLight(grip, SparkColor, 2f, 12);
            // Крошка хитина и песок с клешни летят вперёд, по ходу выпада
            Color pale = Color.Lerp(DustTone(NPC.Bottom), Color.White, 0.3f);
            for (int i = 0; i < 14; i++)
            {
                Vector2 velocity = new Vector2(NPC.spriteDirection * Main.rand.NextFloat(2f, 9f), -Main.rand.NextFloat(0.5f, 6f));
                SoAParticles.SpawnGrain(grip + Main.rand.NextVector2Circular(14f, 14f), velocity, pale, Main.rand.Next(20, 36));
            }
            SoundEngine.PlaySound(CrabSounds.KingClawSnap, grip);

            // Промах: пинцер щёлкает в пустоту с эхом и брызгами
            if (!_attackConnected)
                ScheduleFx(9, () => SoundEngine.PlaySound(
                    CrabSounds.KingClawSnap with { Pitch = -0.3f, Volume = 0.35f }, grip));
        }

        // ------------------------------------------------------------------------------------
        //  РЁВ
        // ------------------------------------------------------------------------------------

        // Вдох: частицы ВТЯГИВАЮТСЯ к морде. Эффектнейший телеграф, стоит десяти строк.
        private void OnRoarInhale()
        {
            Vector2 mouth = FacingToWorld(new Vector2(90f, -20f));
            Color dust = DustTone(NPC.Bottom);
            for (int i = 0; i < 36; i++)
            {
                int delay = 1 + i / 3;
                ScheduleFx(delay, () =>
                {
                    Vector2 to = FacingToWorld(new Vector2(90f, -20f));
                    Vector2 from = to + Main.rand.NextVector2CircularEdge(300f, 230f);
                    float ticks = Main.rand.NextFloat(14f, 22f);
                    if (Main.rand.NextBool(3))
                        SoAParticles.SpawnDroplet(from, (to - from) / ticks, FoamRim * 0.9f, 2f, (int)ticks);
                    else
                        SoAParticles.SpawnGrain(from, (to - from) / ticks, dust, (int)ticks, 0f);
                });
            }
            // Воздух стягивается к пасти: два кольца одно за другим
            SoAImpactFx.Shock(mouth, 520f, RoyalCore, RoyalRim, 22, reverse: true);
            ScheduleFx(10, () => SoAImpactFx.Shock(FacingToWorld(new Vector2(90f, -20f)), 360f, RoyalCore, RoyalRim, 18, reverse: true));
            SoundEngine.PlaySound(CrabSounds.KingInhale, NPC.Center);
        }

        // Рёв видно: звуковые кольца расходятся от пасти одно за другим, песок сдувает с земли валом
        private void OnRoarRelease()
        {
            Vector2 mouth = FacingToWorld(new Vector2(90f, -20f));
            Feel(Tier.Heavy, -Vector2.UnitY);
            // Ревёт, ещё не выбравшись: звезда раскрывается с песка, а вал пыли идёт по нему, а не в толще
            Vector2 ground = OutOfGround(NPC.Bottom);
            bool rising = ground != NPC.Bottom;
            SoAImpactFx.Burst(rising ? new Vector2(mouth.X, ground.Y) : mouth, 250f, RoyalCore, RoyalRim, 11, half: rising);
            ImpactLight(mouth, RoyalLightColor, 2.6f, 20);
            ScreenWaveFollow(0.9f, 45f);
            // Рёв сдувает песок из-под лап: широкий холодный вал, без удара
            SandImpact(ground, Tier.Light, hot: false);
            SoAImpactFx.Dust(ground, 900f, 52f, DustTone(ground), DustShade(ground), 70);

            // Звук бьёт из пасти вперёд и вверх: четыре серпа, каждый шире и тоньше предыдущего
            Vector2 roarAxis = Vector2.Normalize(new Vector2(VisualDir, -0.35f));
            for (int i = 0; i < 4; i++)
            {
                int delay = i * 5;
                float size = 420f + i * 300f;
                SoAImpactFx.Roar(mouth, size * 1.4f, roarAxis, 1.2f, RoyalCore, RoyalRim, 20 + i * 4, delay: delay);
            }
            for (int i = 1; i <= 5; i++)
            {
                int delay = i * 5;
                float strength = 1.8f * (1f - i / 6f);
                ScheduleFx(delay, () => ScreenRumble(strength)); // гул ещё 25 тиков после
            }
        }

        // ------------------------------------------------------------------------------------
        //  ХЛОПОК
        // ------------------------------------------------------------------------------------

        private void OnClapApex()
            => SoundEngine.PlaySound(CrabSounds.KingClawSwing with { Volume = 0.6f, Pitch = -0.1f }, NPC.Center);

        private void OnClapReleaseFrame()
        {
            // Клешни сошлись перед мордой: вспышка между их нижними половинами, а не над короной
            Vector2 mid = (ClawFixedTip(0) + ClawFixedTip(1)) * 0.5f;
            Feel(Tier.Heavy, Vector2.UnitY);
            ChitinImpact(mid, Tier.Heavy);
            // Ударная волна воздуха между клешнями: пенные кольца расходятся и уходят в стороны
            SoAImpactFx.Burst(mid, 320f, FoamCore, FoamRim, 10);
            SoAImpactFx.Shock(mid, 560f, FoamCore, FoamRim, 18, delay: 1);
            ScheduleFx(4, () => SoAImpactFx.Shock(mid, 860f, FoamCore, FoamRim, 22));
            for (int side = -1; side <= 1; side += 2)
            {
                WaterImpact(mid, Tier.Light, new Vector2(side, -0.25f), 0.35f); // хлопок бьёт вбок
                // Волны рождаются у грунта: всплеск по бокам туши, там, откуда пойдут валы
                Vector2 foot = NPC.Bottom + new Vector2(side * (NPC.width * 0.5f + 20f), -6f);
                SoAImpactFx.Plume(foot, 110f, 190f, FoamCore, FoamRim, 38, lit: false);
                for (int i = 0; i < 14; i++)
                    SoAParticles.SpawnDroplet(foot, new Vector2(side * Main.rand.NextFloat(2f, 9f), -Main.rand.NextFloat(3f, 11f)),
                        FoamRim * Main.rand.NextFloat(0.6f, 1f), Main.rand.NextBool(3) ? 4f : 2f, Main.rand.Next(26, 44));
            }
            ImpactLight(mid, TideLightColor, 2.2f, 16);
            ScreenWave(mid, 0.5f, 28f);
            FlatShock(mid, 460f, new Color(190, 235, 255));
            SandImpact(NPC.Bottom, Tier.Medium, hot: false);

            ScheduleFx(3, () => SoundEngine.PlaySound(
                CrabSounds.KingClawSnap with { Pitch = -0.4f, Volume = 1f }, NPC.Center)); // схлопывание воздуха
        }


        // ------------------------------------------------------------------------------------
        //  ПОДКОП
        // ------------------------------------------------------------------------------------

        // Края ямы должны осыпаться ВНУТРЬ: раньше песок по кромке летел вверх
        private void OnBurrowDig()
        {
            if (BurrowBuried)
                return; // победил, будучи под землёй: копать уже нечего
            Vector2 rim = NPC.Bottom;
            for (int side = -1; side <= 1; side += 2)
            {
                for (int i = 0; i < 10; i++)
                {
                    Vector2 at = rim + new Vector2(side * Main.rand.NextFloat(60f, 130f), -4f);
                    Dust d = Dust.NewDustPerfect(at, GroundDustType(at),
                        new Vector2(-side * Main.rand.NextFloat(1f, 3f), Main.rand.NextFloat(1f, 3.5f)));
                    d.scale = Main.rand.NextFloat(1f, 1.7f);
                }
            }
            SandImpact(NPC.Bottom, Tier.Medium, hot: false);
            SoundEngine.PlaySound(CrabSounds.KingBurrow, NPC.Center);
        }

        // Гребок перед нырком: песок летит НАЗАД дугой, грунт вздрагивает под клешнёй
        private void OnBurrowScoop()
        {
            Vector2 at = NPC.Bottom + new Vector2(NPC.spriteDirection * Main.rand.NextFloat(60f, 150f), -6f);
            Color ground = GroundColor(at);
            for (int i = 0; i < 12; i++)
            {
                Vector2 velocity = new(-NPC.spriteDirection * Main.rand.NextFloat(4f, 11f), -Main.rand.NextFloat(4f, 10f));
                if (i % 3 == 0)
                    SoAParticles.SpawnClod(at, velocity, new Color(ground.ToVector3() * Main.rand.NextFloat(0.65f, 0.9f)), Main.rand.NextFloat(4f, 9f), Main.rand.Next(50, 80));
                else
                    SoAParticles.SpawnGrain(at, velocity, ground, Main.rand.Next(26, 44));
            }
            SoAParticles.SpawnCloud(at - new Vector2(0f, 14f), new Vector2(-NPC.spriteDirection * 1.4f, -0.2f), ground, 2, 0.85f, 32);
            ScreenRumble(0.9f);
            SoundEngine.PlaySound(CrabSounds.KingBurrow with { Volume = 0.3f, Pitch = 0.2f }, at);
        }

        // Ритм пыли по гребкам, а не ровно каждые BurrowTrailInterval тиков:
        // ритмичная пыль читается как «под землёй кто-то живой»
        private void OnBurrowStroke()
        {
            if (!BurrowBuried)
                return;
            float surfaceY = SurfaceAbove(NPC.Center.X, NPC.Center.Y);
            SandSpurt(new Vector2(NPC.Center.X - NPC.velocity.X * 2f, surfaceY), 5f);
            ScreenRumble(1.1f);
        }

        private void OnBurrowOut()
        {
            if (InWaterBreach)
            {
                ShedWater();
                return;
            }
            // Сам взрыв грунта — в EruptFromGround; тут тело: песок на панцире и лапах,
            // комья поднимаются вместе с тушей и обгоняют её
            _sandyFeet = SandyFeetTicks;
            AddShellGrains(5, GroundColor(NPC.Bottom));
            ShockBody(new Vector2(0f, -3f), 3.5f);
            Color ground = GroundColor(NPC.Bottom);
            for (int i = 0; i < 18; i++)
            {
                Vector2 at = NPC.Bottom + Main.rand.NextVector2Circular(90f, 18f);
                Vector2 velocity = new(Main.rand.NextFloatDirection() * 5f, -Main.rand.NextFloat(7f, 16f));
                SoAParticles.SpawnClod(at, velocity, Main.rand.NextBool(3) ? new Color(112, 106, 100) : ground, Main.rand.NextFloat(4f, 12f), Main.rand.Next(70, 110));
            }
        }

        // ------------------------------------------------------------------------------------
        //  НАСТРОЕНИЕ
        // ------------------------------------------------------------------------------------

        // Тяжёлый выдох: звук и облачко пыли из-под морды
        private void OnSulkSigh()
        {
            Vector2 mouth = FacingToWorld(new Vector2(90f, 10f));
            SoundEngine.PlaySound(CrabSounds.KingInhale with { Pitch = -0.4f, Volume = 0.5f }, NPC.Center);
            for (int i = 0; i < 8; i++)
            {
                Dust d = Dust.NewDustPerfect(mouth, GroundDustType(mouth),
                    new Vector2(NPC.spriteDirection * Main.rand.NextFloat(0.5f, 2f), Main.rand.NextFloat(0.2f, 1f)));
                d.scale = Main.rand.NextFloat(0.8f, 1.3f);
            }
        }

        // Пыль и кольцо в КАДР УДАРА клешнёй по земле. В ReactToDamage они срабатывали
        // мгновенно — за 16 тиков до самого удара.
        private void OnRageSlam()
        {
            Vector2 at = ClawGroundPoint(0);
            Feel(Tier.Medium, Vector2.UnitY, reaction: true);
            SandImpact(at, Tier.Medium, NPC.spriteDirection * 0.5f);
            TriggerImpactRing(at, 200f, 22f, 0.5f);
            ImpactLight(at, RageLightColor, 2f);
            EmitEmbers(10, 3.5f);
            SoundEngine.PlaySound(CrabSounds.KingSlam, NPC.Center);
        }

        // Держа игрока, король СДАВЛИВАЕТ импульсами: раньше 45 тиков ровного удержания
        private void OnRageSqueeze()
        {
            Vector2 grip = FacingToWorld(new Vector2(RageGrabHoldX, RageGrabHoldY));
            ScreenPunch(2f, 6, new Vector2(NPC.spriteDirection, 0f));
            ChitinImpact(grip, Tier.Tap);
            SpawnRageSparks(6, grip);
            SpawnFlash(grip, 140f, new Color(255, 60, 40), 3);
            ShockBody(new Vector2(-NPC.spriteDirection, 0f), 0.8f);
            SoundEngine.PlaySound(SoundID.Item17 with { Pitch = -0.5f, Volume = 0.6f }, grip);
        }

        // ------------------------------------------------------------------------------------
        //  ПЕРЕХОД В ФАЗУ 2
        // ------------------------------------------------------------------------------------

        // Нарастающая тряска и камешки, сыплющиеся с панциря по контуру
        private void OnPhase2Quake()
        {
            float elapsed = _p2QuakeStep++;
            ScreenRumble(MathHelper.Lerp(0.5f, 4f, MathHelper.Clamp(elapsed / 2f, 0f, 1f)));
            SoundEngine.PlaySound(CrabSounds.KingSlam with { Pitch = -0.5f, Volume = 0.35f + 0.15f * elapsed }, NPC.Center);

            for (int i = 0; i < 10; i++)
            {
                Vector2 at = AnimatedFacingToWorld(new Vector2(Main.rand.NextFloat(-100f, 100f), -55f) * NPC.scale);
                Dust d = Dust.NewDustPerfect(at, DustID.Stone, new Vector2(0f, Main.rand.NextFloat(1f, 3f)));
                d.scale = Main.rand.NextFloat(0.9f, 1.4f);
            }
        }

        private void OnPhase2Ignite()
        {
            _p2QuakeStep = 0;
            _wetTimer = WetTicks; // дальше вода стекает с панциря
            // Вспышка от короны: с неё начинается вторая фаза
            Vector2 crown = CrownSeatWorld(out _);
            SoAImpactFx.Burst(crown, 300f, RoyalCore, RoyalRim, 12);
            SoAImpactFx.Shock(crown, 520f, RoyalCore, RoyalRim, 20, delay: 1);
            SpawnFlash(FacingToWorld(new Vector2(0f, -15f)), 300f, new Color(255, 120, 60), 4);
            SpawnWaterColumn(25);
            ImpactLight(FacingToWorld(new Vector2(0f, -15f)), new Color(255, 120, 60), 2.5f, 20);
            SoundEngine.PlaySound(SoundID.Item74 with { Pitch = -0.5f }, NPC.Center);
        }

        // Резкая тишина на 8 тиков перед ударом — приём, который работает всегда
        private void OnPhase2Hush() => SoundEngine.PlaySound(CrabSounds.KingInhale with { Pitch = -0.3f, Volume = 0.4f }, NPC.Center);

        private void OnPhase2Roar()
        {
            Feel(Tier.Climax, -Vector2.UnitY);
            ShockBody(new Vector2(0f, -4f), 4f);
            // Кульминация: волна цвета идёт по всей арене — шторм приходит вместе с рёвом
            Vector2 heart = NPC.Center - new Vector2(0f, 20f);
            SoAImpactFx.Burst(heart, 520f, RoyalCore, RoyalRim, 13);
            for (int i = 0; i < 3; i++)
                SoAImpactFx.Shock(heart, 900f + i * 650f, i == 0 ? RoyalCore : FoamCore, i == 0 ? RoyalRim : FoamRim, 26 + i * 8, delay: 1 + i * 5);
            SoAImpactFx.Dust(NPC.Bottom, 1300f, 70f, DustTone(NPC.Bottom), DustShade(NPC.Bottom), 100, delay: 2);
            SoAImpactFx.Plume(NPC.Bottom, 200f, 460f, FoamCore, FoamRim, 54, lit: false);
            SpawnFlash(NPC.Center, 700f, Color.White, 5);
            SandImpact(NPC.Bottom, Tier.Heavy, hot: false);
            EmitEmbers(34, 5f);
            SoundEngine.PlaySound(CrabSounds.KingRoar with { Pitch = -0.15f }, NPC.Center);
            ScreenWaveFollow(1.1f, 60f, waves: 3);
            ImpactLight(NPC.Center, new Color(200, 230, 255), 3f, 30);

            // Столб воды на весь экран: тяжёлые капли и пена поверх всплеска
            WaterImpact(NPC.Bottom - new Vector2(0f, 10f), Tier.Climax, -Vector2.UnitY, 0.32f);
            for (int i = 0; i < 40; i++)
            {
                SoAParticles.SpawnDroplet(NPC.Bottom + new Vector2(Main.rand.NextFloat(-70f, 70f), -4f),
                    new Vector2(Main.rand.NextFloatDirection() * 2f, -Main.rand.NextFloat(12f, 26f)),
                    WaterSprayColor * Main.rand.NextFloat(0.6f, 1f), Main.rand.NextBool(3) ? 4f : 2f, Main.rand.Next(40, 70));
            }
            for (int i = 1; i <= 8; i++)
            {
                int delay = i * 5;
                float strength = 3f * (1f - i / 9f);
                ScheduleFx(delay, () => ScreenRumble(strength));
            }
        }

        // ------------------------------------------------------------------------------------
        //  АГОНИЯ
        // ------------------------------------------------------------------------------------

        // Зовётся в миг, когда молния дошла до короны (King_crab.CrownRod.cs)
        private void OnDesperateBeat()
        {
            _anim.PlayOnce("hurt_heavy");
            _hurtCrownTilt = HurtCrownTiltTicks;
            Vector2 crown = CrownSeatWorld(out _);
            Feel(Tier.Medium, -Vector2.UnitY, reaction: true);
            ScreenPunch(5f, 20);
            HeartBeat(1f); // сердце срывается: дальше оно уже не успокоится (DesperateHeat)
            // Корона вспыхивает, и от неё по арене идёт красная волна: дальше — агония
            SoAImpactFx.Burst(crown, 340f, RoyalCore, RageRim, 12);
            SoAImpactFx.Shock(crown, 1000f, RageCore, RageRim, 28, delay: 2);
            SoAImpactFx.Shock(crown, 1700f, RageCore, RageRim, 36, delay: 8);
            SpawnFlash(crown, 360f, new Color(255, 205, 110), 4);
            RoyalBurst(crown, 14, 5f);
            ImpactLight(crown, RoyalLightColor, 2.4f, 22);
            SoundEngine.PlaySound(CrabSounds.KingRoar with { Pitch = -0.1f }, NPC.Center);
        }
    }
}
