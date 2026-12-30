using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.GameContent;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Common.Graphics.Animation;
using SoADev.Common.Graphics.Particles;
using Terraria.Audio;
using Terraria.ID;

namespace SoADev.Content.NPCs.Bosses.KingCrab
{
    // Процедурные ноги Короля-краба (прототип).
    // Чистая косметика: считается локально на каждом клиенте из синхронизированных
    // позиции/скорости тела, ничего по сети не шлём и ai[] не тратим.
    // Рисуется в PreDraw ПОЗАДИ панциря.
    public partial class King_crab
    {
        // Все числа рига (BodyLift, LegScale, кости, бёдра, походка) — в King_crab.Rig.cs

        private Asset<Texture2D> _legUpper;
        private Asset<Texture2D> _legLower;
        private Leg[] _legs;
        private int _airborneTicks;   // гистерезис детекта «в воздухе»
        private bool _wasAirborne;    // для чистой постановки ног при приземлении
        private float _squashPose;      // деформация от текущей стадии (присед/вытяжка)
        private float _squashImpact;    // импульс сжатия от приземления (пружина, не экспонента)
        private float _squashImpactVel;
        private float _bodySquash;      // итог для DrawBody: >0 сплющен, <0 вытянут
        private float _gaitBob;         // 0..1: доля лап в фазе переноса — оседание корпуса
        private int _idleStepTimer;     // до следующего одиночного переступа в покое
        private float _gaitPhase;       // 0..1: фаза походки по пройденному пути

        private class Leg
        {
            public Vector2 Hip;
            public Vector2 Foot;
            public Vector2 StepFrom;
            public Vector2 StepTo;
            public int StepTimer;
            public int StepSpan = StepDuration; // длина ИМЕННО ЭТОГО шага: скорость могла
                                                // измениться, пока стопа летит по дуге
            public float LiftMul = 1f;          // приземление ставит стопы почти без подъёма
            public bool Silent;                 // посадка звучит одним ударом, а не восемью шагами
        }

        private bool _visualsTicked;

        // Вся визуальная симуляция: клипы, IK ног и клешней, корона, пружины, частицы, шлейф.
        // Раньше она крутилась в PreDraw, то есть по кадрам отрисовки, а не по тикам: вне экрана
        // или на пропущенных при просадке кадрах поза замирала, ноги потом «телепортировались»,
        // а клип отставал от боевого Timer'а — клешня опускалась уже после удара.
        // Зовётся из ModSystem.PostUpdateNPCs, когда позиция NPC за тик уже окончательная
        internal void TickVisuals()
        {
            // Тушу рисуют в position + netOffset (сглаживание сети). Риг решаем в той же точке: раньше
            // лапы и клешни стояли на позиции из пакета, а панцирь ехал отдельно — до 90 px в стороне
            Vector2 smoothing = NPC.netOffset;
            NPC.position += smoothing;
            FollowTeleport(); // King_crab.Net.cs
            TickRig();
            NPC.position -= smoothing;
        }

        private void TickRig()
        {
            _visualsTicked = true;
            UpdateAnimation(); // кейфреймовый слой первым: риг ниже читает его позы
            UpdateLegs();
            UpdateClaws();
            UpdateGripHold(); // игрок в пинцере — по только что решённой клешне (King_crab.Grip.cs)
            UpdateAppendages();
            UpdateClawTrails();
            UpdateCrown();
            UpdateCrownRod(); // корона притягивает молнию (King_crab.CrownRod.cs)
            UpdateWear(); // износ по ходу боя (King_crab.Wear.cs)
            UpdateGroundFx();
            UpdateBursts();
            UpdateRageAura();
            UpdateRageWarningFx();
            UpdateDelayedFx();
            UpdateFlashes();
            UpdateLiveliness();
            RecordWake();
            UpdateTaken(); // большая волна уносит короля (King_crab.TideTaken.cs)
            UpdateDeathScene();
            UpdateFeast();
            UpdateStaggerFx();
            UpdateClashFx();
            UpdateDirection();
            UpdateBreachFx();
        }

        public override bool PreDraw(SpriteBatch spriteBatch, Vector2 screenPos, Color drawColor)
        {
            _legUpper ??= ModContent.Request<Texture2D>("SoADev/Content/NPCs/Bosses/KingCrab/KingCrabLegUpper", AssetRequestMode.ImmediateLoad);
            _legLower ??= ModContent.Request<Texture2D>("SoADev/Content/NPCs/Bosses/KingCrab/KingCrabLegLower", AssetRequestMode.ImmediateLoad);
            _clawBase ??= ModContent.Request<Texture2D>("SoADev/Content/NPCs/Bosses/KingCrab/KingCrabClawBase", AssetRequestMode.ImmediateLoad);
            _clawTip ??= ModContent.Request<Texture2D>("SoADev/Content/NPCs/Bosses/KingCrab/KingCrabClawTip", AssetRequestMode.ImmediateLoad);
            _armUpper ??= ModContent.Request<Texture2D>("SoADev/Content/NPCs/Bosses/KingCrab/KingCrabArmUpper", AssetRequestMode.ImmediateLoad);
            _armLower ??= ModContent.Request<Texture2D>("SoADev/Content/NPCs/Bosses/KingCrab/KingCrabArmLower", AssetRequestMode.ImmediateLoad);
            // Кость руки: своя текстура, когда появится KingCrabArmBone.png; до тех пор — верхний сегмент ноги
            _armBone ??= ModContent.HasAsset("SoADev/Content/NPCs/Bosses/KingCrab/KingCrabArmBone")
                ? ModContent.Request<Texture2D>("SoADev/Content/NPCs/Bosses/KingCrab/KingCrabArmBone", AssetRequestMode.ImmediateLoad)
                : _legUpper;

            // Манекен бестиария не стоит на земле — процедурные ноги и подъём тела там
            // разъезжаются. Рисуем статичную позу покоя без симуляции и эффектов.
            if (NPC.IsABestiaryIconDummy)
            {
                DrawBestiary(spriteBatch, screenPos, drawColor);
                return false;
            }

            // Симуляцию визуала тикает KingCrabVisualTicker, раз в игровой тик; здесь только
            // отрисовка. Первый кадр может прийти раньше первого тика (NPC пришёл по сети)
            if (!_visualsTicked)
                TickVisuals();

            // Нырок, выход, подземный залп: центр туши в толще грунта, а свет там — чёрный. Видна только
            // часть над кромкой, свет берём над ней — иначе король был тёмным силуэтом
            bool groundClip = GroundClipLine(out float groundClipY);
            float litY = groundClipY - 42f;
            if (groundClip && NPC.Center.Y > litY)
            {
                float fade = drawColor.A / 255f;
                drawColor = Lighting.GetColor(new Vector2(NPC.Center.X, litY).ToTileCoordinates()) * fade;
            }

            drawColor = TideLight(drawColor); // в толще волны он синеет

            // Трещины на грунте — единственное тёмное, что рисует босс: это повреждение
            // поверхности, оно обязано быть темнее грунта. Всё остальное СВЕТИТСЯ:
            // затемнять картинку в бою нечем.

            // Зоны удара — непрозрачной рамкой поверх фона, а не аддитивом: видны и днём
            SoAVfx.BeginAlphaImmediate(spriteBatch);
            DrawDangerZones(spriteBatch);
            SoAVfx.EndAdditive(spriteBatch);

            // Под кромку грунта свет не заходит, как и туша: в нырке он горел сквозь песок
            if (groundClip)
                SoAVfx.BeginClippedAbove(spriteBatch, groundClipY);
            SoAVfx.BeginAdditive(spriteBatch);
            DrawGripGlow(spriteBatch);
            DrawCrownGroundLight(spriteBatch);
            SoAVfx.EndAdditive(spriteBatch);
            if (groundClip)
                SoAVfx.EndClipped(spriteBatch);

            DrawWarCrown(spriteBatch, screenPos); // корона может быть далеко от туши

            // Всё ниже — туша и эффекты вокруг неё. Далеко за экраном рисовать их незачем;
            // зоны и корона выше рисуются всегда (MustAlwaysDraw)
            if (!BodyNearScreen())
                return false;

            // Аддитивные слои позади тела. Раздельные батчи: шейдерная аура и плоские ауры/кольца
            // не смешиваются в одном Immediate-батче (иначе последний Apply испортит следующий Draw).
            if (groundClip)
                SoAVfx.BeginClippedAbove(spriteBatch, groundClipY);
            SoAVfx.BeginAdditive(spriteBatch);
            DrawWaterAura(spriteBatch);
            SoAVfx.EndAdditive(spriteBatch);

            SoAVfx.BeginAdditive(spriteBatch);
            DrawTintAuras(spriteBatch);
            SoAVfx.EndAdditive(spriteBatch);
            if (groundClip)
                SoAVfx.EndClipped(spriteBatch);

            // Пылевые всплески — непрозрачные, рисуем в AlphaBlend-батче
            if (_bursts.Count > 0)
            {
                SoAVfx.BeginAlphaImmediate(spriteBatch);
                DrawBursts(spriteBatch);
                SoAVfx.EndAdditive(spriteBatch);
            }

            // Струя королевского взлёта — позади туши (King_crab.Ascent.cs)
            if (_ascentJetAge >= 0)
            {
                SoAVfx.BeginAlphaImmediate(spriteBatch);
                DrawAscentJet(spriteBatch);
                SoAVfx.EndAdditive(spriteBatch);
            }

            // Свет из-под треснувшего панциря в сцене смерти — за тушей (King_crab.DeathFx.cs)
            if (State == CrabState.Dying)
            {
                SoAVfx.BeginAdditive(spriteBatch);
                DrawDeathRays(spriteBatch);
                SoAVfx.EndAdditive(spriteBatch);
            }
            DrawDeathShockAura(spriteBatch, screenPos); // сияние тока за контуром — под тушей

            // Нырок и вылет: всё, что ниже кромки грунта, не рисуется — туша уходит ЗА поверхность.
            // Раньше она висела поверх тайлов и исчезала рывком, а вылетала сразу целиком
            if (groundClip)
                SoAVfx.BeginClippedAbove(spriteBatch, groundClipY);

            DrawCallStreams(spriteBatch); // море поднимается в шар над короной (King_crab.CallOrb.cs)
            DrawWake(); // вода и песок за тушей; под кромку грунта они тоже не заходят
            if (!BurrowBuried)
            {
                DrawClawTrail(1);
                DrawClawTrail(0); // обе — за тушей: по морде полоса чертила бы белую линию
            }

            // Под толщей грунта самого короля не видно — на поверхности остаются только пыль,
            // бугор и слетевшая корона (их рисуют блоки выше и DrawCrown ниже)
            // В сцене смерти всё сгорает в песок раскалённой кромкой (King_crab.DeathFx.cs):
            // панцирь — сверху вниз, ноги и клешни крошатся. Прозрачность им больше не нужна
            Color partColor = Dissolving ? drawColor : drawColor * DeathPartOpacity();

            if (!BurrowBuried)
            {
                BeginDissolve(spriteBatch, DissolvePartProgress, crumble: true);
                DrawLegs(spriteBatch, screenPos, partColor);
                DrawArmRoots(spriteBatch, screenPos, partColor); // рука «из-под панциря»: корень — под телом
                EndDissolve(spriteBatch);
                if (DeathWipe() <= 0f)
                    DrawAppendages(spriteBatch, screenPos, partColor); // усики и водоросли — позади панциря
                BeginDissolve(spriteBatch, DeathWipe(), crumble: false);
                DrawBody(spriteBatch, screenPos, drawColor); // тело рисуем сами — ради squash & stretch
                EndDissolve(spriteBatch);
                if (DeathWipe() <= 0f && EnsureParts())
                    DrawKelpParts(spriteBatch, screenPos, partColor);
                DrawArmSockets(spriteBatch, screenPos, partColor); // тень гнезда на кромке, куда входит рука
                if (!groundClip)
                    DrawEyesGlow(spriteBatch); // свечение глаз на морде, под короной и клешнями

                if (State == CrabState.Dying)
                {
                    SoAVfx.BeginAdditive(spriteBatch);
                    DrawDeathCracks(spriteBatch); // трещины под клешнями: свет идёт из панциря
                    SoAVfx.EndAdditive(spriteBatch);
                }
            }

            DrawEmergenceClawTips(); // клешни показываются из кочки раньше панциря (King_crab.Underground.cs)
            DrawCrown(spriteBatch, screenPos, drawColor); // корона на панцире, под клешнями («забота» ложится поверх)

            if (!BurrowBuried)
            {
                BeginDissolve(spriteBatch, DissolvePartProgress, crumble: true);
                DrawEyeStalks(screenPos, partColor); // глаза перед короной, но под клешнями
                DrawClawBack(spriteBatch, screenPos, partColor);  // обе клешни перед панцирем; задняя — под передней
                DrawClawFront(spriteBatch, screenPos, partColor);
                EndDissolve(spriteBatch);
                DrawPearlFlight(spriteBatch, screenPos, drawColor); // подброшенная жемчужина — поверх клешней
            }

            if (!BurrowBuried && DeathWipe() <= 0f)
                DrawShellGrains(spriteBatch, drawColor); // налипший песок поверх панциря, под аурой ярости

            if (groundClip)
            {
                SoAVfx.EndClipped(spriteBatch);
                if (!BurrowBuried)
                    DrawEyesGlow(spriteBatch);
            }

            // «Ярость океана» — вторым проходом поверх всей туши и по той же кромке грунта
            if (groundClip)
                SoAVfx.BeginClippedAbove(spriteBatch, groundClipY);
            DrawRageOverlay(spriteBatch, screenPos, drawColor);
            if (groundClip)
                SoAVfx.EndClipped(spriteBatch);

            DrawCrownRod(spriteBatch); // искры на зубцах короны (King_crab.CrownRod.cs)
            DrawWarShield(spriteBatch); // щит борьбы за корону (King_crab.CrownWar.cs)

            // Разряд молнии по туше (King_crab.DeathFx.cs)
            if (!BurrowBuried)
                DrawDeathShock(spriteBatch, screenPos);

            DrawTideOver(); // большая волна — и перед королём тоже (King_crab.TideTaken.cs)
            DrawSpatKey(spriteBatch, screenPos); // выплюнутый ключ — перед тушей (King_crab.KeySpit.cs)

            // Блик на мокром хитине и вспышки импактов — самым верхним слоем.
            // Туша наполовину в грунте (выход, подземный залп) — вспышка и блик по той же кромке,
            // иначе белый силуэт попадания проступал бы сквозь песок целиком
            if (groundClip)
                SoAVfx.BeginClippedAbove(spriteBatch, groundClipY);
            SoAVfx.BeginAdditive(spriteBatch);
            DrawHitFlash();
            DrawShellGlint(spriteBatch);
            DrawAscentCrown(spriteBatch); // корона горит перед взлётом (King_crab.Ascent.cs)
            SoAVfx.EndAdditive(spriteBatch);
            if (groundClip)
                SoAVfx.EndClipped(spriteBatch);
            SoAVfx.BeginAdditive(spriteBatch);
            DrawFlashes(spriteBatch);
            DrawGripSignal(spriteBatch); // сигнал захвата — поверх клешни
            SoAVfx.EndAdditive(spriteBatch);

            DevDrawOverlay(spriteBatch); // dev-сборка: хитбоксы — что на самом деле ранит (Dev/Crab)
            return false;
        }

        // Тот же запас, с которым ваниль решает, рисовать ли NPC: туша с клешнями шире хитбокса,
        // а при отъезде камеры (HoldZoom) в кадре больше мира
        private const int BodyDrawMargin = 800;

        private bool BodyNearScreen()
        {
            Rectangle screen = new((int)Main.screenPosition.X - BodyDrawMargin, (int)Main.screenPosition.Y - BodyDrawMargin,
                Main.screenWidth + BodyDrawMargin * 2, Main.screenHeight + BodyDrawMargin * 2);
            return screen.Intersects(NPC.Hitbox);
        }

        private void UpdateLegs()
        {
            float bodyScale = NPC.scale;        // крепление бёдер к телу
            float scale = NPC.scale * LegScale; // размер самих ног
            int moveDir = Math.Sign(NPC.velocity.X);
            float speed = Math.Abs(NPC.velocity.X);

            // Адаптивная походка: чем быстрее едем, тем короче и чаще шаги.
            // Фаза идёт по пройденному пути, а не по времени: лапы не скользят ни на какой скорости
            float speedT = MathHelper.Clamp(speed / FullSpeed, 0f, 1f);
            _gaitPhase = (_gaitPhase + speed / GaitCyclePx) % 1f;
            bool walking = speed > GaitMoveSpeed && moveDir != 0;
            int stepDur = (int)MathHelper.Lerp(StepDuration, StepDurationFast, speedT);
            float trigger = MathHelper.Lerp(StepTrigger, StepTriggerFast, speedT) * scale;
            float lift = MathHelper.Lerp(StepLift, StepLiftFast, speedT) * scale;
            float lead = (StepLead + speed * StepLeadPerSpeed) * scale;

            // Слой legs авторит не только сдвиг стойки: Aux расширяет расстановку стоп
            // (приседы, упоры, рёв — «стойка шире»), Aux2 вообще запрещает переставлять лапы
            // (под землёй и после обрушения в смерти краб больше не шагает).
            LayerPose legsPose = AnimPose(LayerLegs);
            float spreadMul = 1f + legsPose.Aux * LegSpreadPerAux + _rageHeat * RageStanceSpread;
            bool stepLocked = legsPose.Aux2 > 0.5f;

            // Бобб корпуса от РЕАЛЬНОЙ фазы походки: корпус оседает ровно тогда, когда лапы
            // под ним переставляются. Раньше клип подпрыгивал в своём ритме (36 тиков), а ноги
            // шагали в своём (12→6) — отсюда и брался эффект «плывёт, а не идёт».
            if (_legs != null)
            {
                int swinging = 0;
                foreach (Leg l in _legs)
                {
                    if (l.StepTimer > 0)
                        swinging++;
                }
                _gaitBob = MathHelper.Lerp(_gaitBob, swinging / (float)_legs.Length, 0.25f);
            }

            // Детект «в воздухе» с гистерезисом + привязкой к явным воздушным стадиям —
            // иначе мелкие подскоки/шаг-апы дёргают лапки между «стоит» и «висит»
            bool stateAir = (State == CrabState.JumpCrush && SubState >= 1f)
                         || PounceAirborne
                         || (State == CrabState.Burrow && SubState >= BurrowSubSink) // с провала лапы уже не на грунте
                         || (State == CrabState.SandVolley && SubState >= SandSubSink)
                         || AscentAirborne
                         || TakenAloft
                         || (State == CrabState.CourtDuel && SubState >= CourtSubSink)
                         || (State == CrabState.Intro && SubState == IntroSubErupt)
                         || _swimming; // в воде лапы не стоят, а гребут
            bool groundedNow = NPC.velocity.Y == 0f || NPC.collideY;
            if (!groundedNow || stateAir)
                _airborneTicks++;
            else
                _airborneTicks = 0;
            bool airborne = stateAir || (_airborneTicks > 4 && !TakenSkidding);
            bool landed = _wasAirborne && !airborne;
            _wasAirborne = airborne;

            UpdateBodySquash(airborne, landed);

            if (_legs == null)
            {
                _legs = new Leg[HipLocal.Length * 2];
                for (int i = 0; i < HipLocal.Length; i++)
                {
                    for (int s = 0; s < 2; s++)
                    {
                        int sign = s == 0 ? -1 : 1;
                        Vector2 hip = HipWorld(i, sign, bodyScale);
                        float homeX = hip.X + sign * FootSpread[i] * scale;
                        float groundY = FindGroundY(homeX, hip.Y - 8f, FootProbeDepth, true);
                        _legs[i * 2 + s] = new Leg
                        {
                            Hip = hip,
                            Foot = float.IsNaN(groundY) ? hip + new Vector2(sign * 12f * scale, 46f * scale)
                                                        : new Vector2(homeX, groundY),
                        };
                    }
                }
            }

            for (int i = 0; i < HipLocal.Length; i++)
            {
                for (int s = 0; s < 2; s++)
                {
                    int sign = s == 0 ? -1 : 1;
                    Leg leg = _legs[i * 2 + s];
                    leg.Hip = HipWorld(i, sign, bodyScale);

                    if (airborne)
                    {
                        // В воздухе лапы разведены веером и поджаты (колено над бедром), отстают
                        // по ходу движения и слегка покачиваются. Раньше свисали отвесно — спичками
                        float sway = (float)Math.Sin(Main.GameUpdateCount * 0.15f + i * 1.3f) * 4f * scale;
                        // Поворот туши (кувырок после удара о купол) разворачивает и веер лап;
                        // в обычном прыжке NPC.rotation = 0
                        // Каждая лапа тянется за тушей со своим запаздыванием: задние отстают сильнее
                        Vector2 hang = leg.Hip + new Vector2(
                            sign * (34f + 9f * i) * scale + sway,
                            (10f + 5f * i) * scale).RotatedBy(NPC.rotation)
                            - NPC.velocity * new Vector2(1.6f, 0.9f + 0.25f * i);
                        // Плывёт — лапы гребут, как у Latcher (King_crab.Swim.cs)
                        if (_swimming)
                            hang = leg.Hip + SwimLegStroke(i, sign, scale);
                        leg.Foot = Vector2.Lerp(leg.Foot, hang, _swimming ? 0.45f : 0.2f); // толчок в воде — резкий
                        leg.StepTimer = 0;
                        continue;
                    }

                    float homeX = leg.Hip.X + sign * FootSpread[i] * spreadMul * scale;

                    // Волна тащит: лапы упёрты и едут по песку, отставая от туши (King_crab.TideTaken.cs)
                    if (TakenSkidding)
                    {
                        float slideX = homeX - NPC.velocity.X * 2.5f;
                        float sand = FindGroundY(slideX, leg.Hip.Y - 8f, FootProbeDepth, true);
                        leg.Foot = Vector2.Lerp(leg.Foot, ClampToLegReach(leg.Hip,
                            new Vector2(slideX, float.IsNaN(sand) ? leg.Hip.Y + 46f * scale : sand), scale), 0.6f);
                        leg.StepTimer = 0;
                        continue;
                    }

                    // Только что приземлились — ставим стопы сразу на место, без рывков-догоняний
                    // Приземление: стопы бьют в грунт одна за другой, от передних к задним, а не
                    // телепортируются на места. Звук и пыль даёт сам удар о землю
                    if (landed)
                    {
                        float g = FindGroundY(homeX, leg.Hip.Y - 8f, FootProbeDepth, true);
                        leg.StepFrom = leg.Foot;
                        leg.StepTo = ClampToLegReach(leg.Hip,
                            float.IsNaN(g) ? new Vector2(homeX, leg.Hip.Y + 46f * scale) : new Vector2(homeX, g),
                            scale);
                        leg.StepTimer = leg.StepSpan = LandStepBase + i;
                        leg.LiftMul = 0.15f;
                        leg.Silent = true;
                        continue;
                    }

                    // Шаг в процессе — ведём стопу по дуге. Передняя пара поднимает стопу выше
                    // задней: краб тащит зад, и это читается сразу.
                    if (leg.StepTimer > 0)
                    {
                        leg.StepTimer--;
                        float t = 1f - leg.StepTimer / (float)leg.StepSpan;
                        Vector2 pos = Vector2.Lerp(leg.StepFrom, leg.StepTo, t * t * (3f - 2f * t));
                        // Лапа быстро отрывается и тяжело падает: вершина дуги раньше середины шага
                        pos.Y -= (float)Math.Sin(Math.Pow(t, FootLiftBias) * Math.PI) * lift * (1f - i * StepLiftRearBias) * leg.LiftMul;
                        leg.Foot = leg.StepTimer == 0 ? leg.StepTo : pos;
                        if (leg.StepTimer == 0)
                        {
                            OnFootPlanted(i, leg.Foot, speedT, sign, leg.Silent); // постановка стопы — вес, звук, пыль
                            leg.Silent = false;
                            leg.LiftMul = 1f;
                        }
                        continue;
                    }

                    if (stepLocked)
                        continue;

                    if (walking)
                    {
                        // Крабья походка: две четвёрки лап в противофазе. Пока одна несёт тушу,
                        // другая идёт по воздуху; внутри четвёрки передние отрываются чуть раньше
                        float behind = (leg.Foot.X - homeX) * -moveDir;
                        if (behind < trigger * GaitTriggerShare)
                            continue;
                        float phase = (_gaitPhase + i * GaitLegWave + ((i + s) % 2 == 0 ? 0f : 0.5f)) % 1f;
                        if (phase > GaitLiftWindow && behind < trigger * GaitOverdueShare)
                            continue;
                    }
                    else
                    {
                        // Стоим: если стопа уехала слишком далеко от «дома» — шагаем
                        if (Math.Abs(leg.Foot.X - homeX) <= trigger)
                            continue;

                        // Соседняя (ближе к голове) нога того же бока не отрывается одновременно
                        if (i > 0 && _legs[(i - 1) * 2 + s].StepTimer > 0)
                            continue;
                    }

                    // Осторожность у обрыва: если впереди пола нет, передняя пара «щупает» край
                    // укороченным забросом, а не замирает совсем
                    float targetX = homeX + moveDir * lead;
                    float targetGround = FindGroundY(targetX, leg.Hip.Y - 8f, FootProbeDepth, true);
                    if (float.IsNaN(targetGround))
                    {
                        targetX = homeX + moveDir * lead * CliffProbeLeadCut;
                        targetGround = FindGroundY(targetX, leg.Hip.Y - 8f, FootProbeDepth, true);
                        if (float.IsNaN(targetGround))
                            continue; // некуда ставить — стоим на месте
                    }

                    leg.StepFrom = leg.Foot;
                    leg.StepTo = ClampToLegReach(leg.Hip, new Vector2(targetX, targetGround), scale);
                    leg.StepTimer = stepDur;
                    leg.StepSpan = stepDur;
                }
            }

            TryIdleMicroStep(scale, spreadMul, stepLocked, speed, airborne);
            ScrapeFeetOnCoil(airborne);
            BuckleLegsInDeath(airborne);
        }

        // Смерть: лапы подламываются по одной, от задних к передним, и туша заваливается на
        // ту сторону, что сдала первой. Раньше ноги разъезжались все разом, одним ключом
        private void BuckleLegsInDeath(bool airborne)
        {
            if (State != CrabState.Dying || airborne || _legs == null)
                return;

            for (int i = 0; i < _legs.Length; i++)
            {
                int pair = i / 2;
                int side = i % 2 == 0 ? -1 : 1;
                float start = DeathBuckleStart + (HipLocal.Length - 1 - pair) * DeathBuckleStep + (side > 0 ? DeathBuckleSideLag : 0f);
                float elapsed = DeathElapsed - start;
                if (elapsed < 0f || elapsed > DeathBuckleTicks)
                    continue;

                _legs[i].Foot.X += side * DeathBuckleSlide * (1f - elapsed / DeathBuckleTicks);
                if (elapsed < 1f && !Main.dedServ)
                {
                    _roll.Velocity += side * 0.02f;
                    _chassis.Velocity.Y += 1.8f;
                    SoAParticles.SpawnCloud(_legs[i].Foot - new Vector2(0f, 12f), new Vector2(side * 1.6f, -0.2f), GroundColor(_legs[i].Foot), 2, 0.85f, 30);
                    SoundEngine.PlaySound(SoundID.Item50 with { Volume = 0.3f, Pitch = -0.9f + 0.1f * pair }, _legs[i].Foot);
                }
            }
        }

        // На взводе рывка стопы ПРОСКАЛЬЗЫВАЮТ назад по 1–2 px за тик: краб упирается и
        // скребёт грунт. Пыль от этого сыплется по метке sweep_coil.
        private void ScrapeFeetOnCoil(bool airborne)
        {
            if (airborne || _legs == null)
                return;
            bool coiling = State == CrabState.ClawSweep && SubState == 0f && Timer <= 10f;
            if (!coiling)
                return;

            float slip = 1.5f * -NPC.spriteDirection;
            foreach (Leg leg in _legs)
            {
                if (leg.StepTimer > 0)
                    continue;
                leg.Foot.X += slip;
            }
        }

        // В покое стопы стояли намертво. Раз в 3–5 секунд одна случайная нога делает короткий
        // переступ — стойка перестаёт быть мебелью, а стоит это одного таймера.
        private void TryIdleMicroStep(float scale, float spreadMul, bool stepLocked, float speed, bool airborne)
        {
            if (stepLocked || airborne || speed > 0.5f || _legs == null)
                return;

            if (_idleStepTimer > 0)
            {
                _idleStepTimer--;
                return;
            }
            _idleStepTimer = Main.rand.Next(IdleStepMinDelay, IdleStepMaxDelay);

            Leg leg = _legs[Main.rand.Next(_legs.Length)];
            if (leg.StepTimer > 0)
                return;

            float shift = Main.rand.NextFloatDirection() * IdleStepDistance * scale;
            float targetX = leg.Foot.X + shift;
            float ground = FindGroundY(targetX, leg.Hip.Y - 8f, FootProbeDepth, true);
            if (float.IsNaN(ground))
                return;

            leg.StepFrom = leg.Foot;
            leg.StepTo = ClampToLegReach(leg.Hip, new Vector2(targetX, ground), scale);
            leg.StepTimer = leg.StepSpan = 16;
        }

        // Стопу нельзя ставить дальше, чем нога физически достаёт: иначе двухкостный IK
        // клампится, колено распрямляется в спичку и лапка отрывается от грунта.
        // Сначала поджимаем заброс по X, оставив стопу на найденной земле; если земля сама
        // по себе ниже досягаемости (обрыв) — подтягиваем цель радиально к бедру.
        private static Vector2 ClampToLegReach(Vector2 hip, Vector2 foot, float scale)
        {
            float max = (LegBoneUpperPx + LegBoneLowerPx) * scale * LegReachSafety;
            Vector2 delta = foot - hip;
            if (delta.LengthSquared() <= max * max)
                return foot;

            float dy = Math.Abs(delta.Y);
            if (dy < max)
            {
                float maxDx = (float)Math.Sqrt(max * max - dy * dy);
                return new Vector2(hip.X + Math.Sign(delta.X) * maxDx, foot.Y);
            }
            return hip + delta * (max / delta.Length());
        }

        // Squash & stretch тела: позу диктуют кейфреймовые клипы (канал Aux слоя body),
        // здесь остаётся только физика — вытяжка на взлёте и импульс сжатия от приземления.
        private void UpdateBodySquash(bool airborne, bool landed)
        {
            float targetPose = AnimPose(LayerBody).Aux;
            if (airborne && NPC.velocity.Y < -1f)
                targetPose -= 0.22f; // на взлёте вытягивается
            _squashPose = MathHelper.Lerp(_squashPose, targetPose, 0.2f);

            // Плюха приземления — ДЕМПФИРОВАННАЯ ПРУЖИНА, а не чистая экспонента: после сжатия
            // тело обязано один раз перелететь в вытяжку, иначе приземление «садится» мёртво.
            if (landed)
            {
                _squashImpact = 0.55f;
                _squashImpactVel = 0f;
            }
            _squashImpactVel += -SquashSpringK * _squashImpact - SquashSpringDamp * _squashImpactVel;
            _squashImpact += _squashImpactVel;

            _bodySquash = _squashPose + _squashImpact;
        }

        // Рисуем панцирь с неоднородным масштабом. При _bodySquash == 0 совпадает с ванильной
        // отрисовкой (та же привязка к bodyCenter, что и у ног), поэтому в покое картинка не меняется.
        private void DrawBody(SpriteBatch spriteBatch, Vector2 screenPos, Color drawColor)
        {
            if (TextureAssets.Npc[Type].Value == null)
                return;

            BodySpriteTransform(out Vector2 drawCenter, out float rotation, out Vector2 scale);
            // Под шейдером рассыпания срез не нужен: кромку рисует он сам
            DrawShellAndJaw(drawCenter, rotation, scale, drawColor, screenPos, _dissolveActive ? 0f : DeathWipe());
        }

        // Где и как рисуется панцирь — общее для отрисовки и для осыпания в песок (Cinematics)
        private void BodySpriteTransform(out Vector2 drawCenter, out float rotation, out Vector2 scale)
        {
            Texture2D tex = TextureAssets.Npc[Type].Value;
            LayerPose bodyPose = AnimPose(LayerBody);
            float sx = 1f + _bodySquash * BodySquashAmount;
            float sy = 1f - _bodySquash * BodySquashAmount;
            // «Дыхание жабр»: период 77 тиков не совпадает ни с одним клипом, амплитуда 0.008 —
            // сознательно незаметно, подсознательно заметно
            float gills = 1f + _breathBody * BreathBodyAmp;
            scale = new Vector2(NPC.scale * sx * YawWidth, NPC.scale * sy) * bodyPose.Scale * gills;

            // Держим «ноги» на месте: при сжатии центр опускаем на убыль полувысоты
            int frameCount = Math.Max(1, Main.npcFrameCount[Type]);
            float halfHeightWorld = tex.Height / frameCount / 2f * NPC.scale;
            drawCenter = AnimatedBodyCenter() + new Vector2(0f, halfHeightWorld * (1f - sy));
            rotation = AnimatedBodyRotation();
        }

        // Точка, ПРИКЛЕЕННАЯ к панцирю, в мировых координатах — с той же поправкой на squash &
        // stretch и на scale-канал клипа, с какими рисуется само тело (см. DrawBody выше).
        // Всё, что крепится к панцирю, обязано ехать вместе с его деформацией: при
        // BodySquashAmount = 0.32 панцирь на плюхе раздаётся почти на треть ширины и проглатывает
        // руки, а на вытяжке — отрывается от них. В покое (_bodySquash == 0, Scale == 1) даёт
        // ровно то же, что AnimatedFacingToWorld, поэтому статичная поза не меняется.
        private Vector2 BodyAnchorToWorld(Vector2 localOffset)
        {
            return BodyLocalToWorld(new Vector2(localOffset.X * YawRaw, localOffset.Y));
        }

        // То же без отражения по взгляду — для симметричных креплений (бёдра): нога с индексом
        // стороны s обязана оставаться на своей стороне экрана, а не прыгать при развороте
        private Vector2 BodyLocalToWorld(Vector2 local)
        {
            Texture2D tex = TextureAssets.Npc[Type].Value;
            LayerPose bodyPose = AnimPose(LayerBody);
            float sx = 1f + _bodySquash * BodySquashAmount;
            float sy = 1f - _bodySquash * BodySquashAmount;

            int frameCount = Math.Max(1, Main.npcFrameCount[Type]);
            float halfHeightWorld = tex == null ? 0f : tex.Height / frameCount / 2f * NPC.scale;
            Vector2 center = AnimatedBodyCenter() + new Vector2(0f, halfHeightWorld * (1f - sy));

            local = new Vector2(local.X * sx, local.Y * sy) * NPC.scale * bodyPose.Scale;
            return center + local.RotatedBy(AnimatedBodyRotation());
        }

        // Статичный портрет для бестиария: тело с позой покоя, ноги расставлены под бёдрами.
        // Композиция привязана к NPC.Center - BodyLift, поэтому манекен временно опускаем,
        // чтобы портрет оказался по центру рамки.
        private void DrawBestiary(SpriteBatch spriteBatch, Vector2 screenPos, Color drawColor)
        {
            NPC.position.Y += BodyLift * 0.6f;

            UpdateClaws(); // State манекена — Scuttle по умолчанию: клешни сходятся к позе покоя

            _legs ??= new Leg[HipLocal.Length * 2];
            float legScale = NPC.scale * LegScale;
            for (int i = 0; i < HipLocal.Length; i++)
            {
                for (int s = 0; s < 2; s++)
                {
                    int sign = s == 0 ? -1 : 1;
                    Vector2 hip = HipWorld(i, sign, NPC.scale);
                    // Стопа на 82% длины ноги от бедра — как в стойке на грунте
                    float reach = (LegBoneUpperPx + LegBoneLowerPx) * legScale * 0.82f;
                    float spread = FootSpread[i] * legScale;
                    Vector2 foot = new(hip.X + sign * spread, hip.Y + MathF.Sqrt(Math.Max(0f, reach * reach - spread * spread)));
                    _legs[i * 2 + s] = new Leg { Hip = hip, Foot = foot, StepFrom = foot, StepTo = foot };
                }
            }

            DrawLegs(spriteBatch, screenPos, drawColor);
            DrawArmRoots(spriteBatch, screenPos, drawColor); // кости рук под панцирем: без них клешни висят отдельно
            DrawBody(spriteBatch, screenPos, drawColor);
            DrawArmSockets(spriteBatch, screenPos, drawColor);
            DrawCrown(spriteBatch, screenPos, drawColor);
            DrawEyeStalks(screenPos, drawColor);
            DrawClawBack(spriteBatch, screenPos, drawColor);
            DrawClawFront(spriteBatch, screenPos, drawColor);

            NPC.position.Y -= BodyLift * 0.6f;
        }

        private void DrawLegs(SpriteBatch spriteBatch, Vector2 screenPos, Color drawColor)
        {
            if (_legUpper?.Value == null || _legLower?.Value == null)
                return;

            Texture2D upper = _legUpper.Value;
            Texture2D lower = _legLower.Value;
            float scale = NPC.scale * LegScale;
            float l1 = LegBoneUpperPx * scale;
            float l2 = LegBoneLowerPx * scale;

            foreach (Leg leg in _legs)
            {
                Vector2 hip = leg.Hip;
                Vector2 foot = leg.Foot;

                // Двухкостный IK: колено через теорему косинусов
                float d = MathHelper.Clamp(Vector2.Distance(hip, foot), Math.Abs(l1 - l2) + 0.1f, l1 + l2 - 0.1f);
                float baseAngle = (foot - hip).ToRotation();
                float cosA = MathHelper.Clamp((l1 * l1 + d * d - l2 * l2) / (2f * l1 * d), -1f, 1f);
                float offset = (float)Math.Acos(cosA);

                Vector2 kneeA = hip + new Vector2(l1, 0f).RotatedBy(baseAngle + offset);
                Vector2 kneeB = hip + new Vector2(l1, 0f).RotatedBy(baseAngle - offset);
                // Колено гнём вверх (крабья стойка) — в осях ТУШИ, а не экрана: стоя это одно и
                // то же, а плывущий на боку король иначе выворачивал колени не в ту сторону
                float bodyRot = AnimatedBodyRotation();
                bool aUp = (kneeA - hip).RotatedBy(-bodyRot).Y < (kneeB - hip).RotatedBy(-bodyRot).Y;
                Vector2 knee = aUp ? kneeA : kneeB;

                float upperRot = (knee - hip).ToRotation();
                float lowerRot = (foot - knee).ToRotation();

                // Сегмент смотрит вправо; если повёрнут влево (в осях туши) — переворачиваем,
                // чтобы «верх» ноги остался сверху. По экранным осям лапы лежащей на боку туши
                // показывали наружу нижнюю сторону — выглядели вывернутыми
                SpriteEffects upperFx = Math.Cos(upperRot - bodyRot) < 0f ? SpriteEffects.FlipVertically : SpriteEffects.None;
                SpriteEffects lowerFx = Math.Cos(lowerRot - bodyRot) < 0f ? SpriteEffects.FlipVertically : SpriteEffects.None;

                PrepareDissolve(upper);
                spriteBatch.Draw(upper, hip - screenPos, null, drawColor, upperRot, UpperPivot, NPC.scale * LegArtScale, upperFx, 0f);
                PrepareDissolve(lower);
                spriteBatch.Draw(lower, knee - screenPos, null, drawColor, lowerRot, LowerPivot, NPC.scale * LegArtScale, lowerFx, 0f);
            }
        }

        private Vector2 HipWorld(int i, int sign, float scale)
        {
            // Бедро приклеено к панцирю и деформируется вместе с ним (squash & stretch, scale
            // клипа) — раньше на вытяжке панцирь сужался на треть и отрывался от ног.
            // Слой legs добавляет сдвиг стойки (стопы держит на земле IK); бёдра утоплены под
            // кромку с запасом, так что этот сдвиг щели не открывает
            LayerPose legsPose = AnimPose(LayerLegs);
            // В развороте панцирь сужается, и бёдра сходятся вместе с ним; стопы стоят на месте
            Vector2 hip = BodyLocalToWorld(new Vector2(sign * HipLocal[i].X * YawWidth, HipLocal[i].Y) * (scale / NPC.scale));
            return hip + new Vector2(legsPose.Offset.X * AnimDirSign, legsPose.Offset.Y).RotatedBy(AnimatedBodyRotation()) * NPC.scale;
        }

        // Ищем верх первого «пола» под точкой. NaN — пола нет (воздух/вода/обрыв).
        // includePlatforms=true — считать полом и платформы (для ног), false — только сплошные блоки (для закапывания).
        private float FindGroundY(float worldX, float startY, float maxDist, bool includePlatforms)
        {
            int tileX = (int)(worldX / 16f);
            if (tileX < 0 || tileX >= Main.maxTilesX)
                return float.NaN;

            int startTileY = (int)(startY / 16f);
            int endTileY = (int)((startY + maxDist) / 16f);
            for (int ty = startTileY; ty <= endTileY; ty++)
            {
                if (ty < 0 || ty >= Main.maxTilesY)
                    continue;
                Tile t = Main.tile[tileX, ty];
                if (t == null || !t.HasUnactuatedTile)
                    continue;

                bool solid = Main.tileSolid[t.TileType] && !Main.tileSolidTop[t.TileType];
                bool platform = Main.tileSolidTop[t.TileType];
                if (solid || (includePlatforms && platform))
                    return ty * 16f;
            }
            return float.NaN;
        }
    }
}
