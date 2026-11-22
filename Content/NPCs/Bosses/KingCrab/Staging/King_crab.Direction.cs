using Microsoft.Xna.Framework;
using Terraria;
using SoA.Common.Graphics;

namespace SoA.Content.NPCs.Bosses.KingCrab
{
    // РЕЖИССУРА БОЯ: камера и погода по ходу схватки. Раньше камера работала только
    // в кат-сценах, а бой между ними был снят как обычный: король то и дело уходил за край кадра.
    //   • кадрирование — камера всегда немного тянется к королю, в постановочных моментах сильнее;
    //   • план — общий на широких атаках (волны), крупный на рёве, смене фазы и смерти;
    //   • толчок зума — на тяжёлых ударах, в такт стоп-кадру (HitStop);
    //   • шторм — растёт с фазами, «Последний прилив» — пик, смерть — тучи расходятся, луч на ключ.
    // Чистая косметика клиента по синхронизированному State/SubState; оба слоя игрок
    // выключает в настройках. «Последний прилив» ведёт камеру сам (UpdateLastTideFx).
    public partial class King_crab
    {
        private const float FightFrameRange = 2400f;   // дальше этого игрок не в бою: камеру не трогаем
        private const float FrameCombat = 0.15f;       // фон боя: король чуть ближе к центру кадра
        private const float FrameStaged = 0.45f;       // постановочные моменты
        private const float FrameIntro = 0.6f;         // появление: король — главный в кадре
        private const float ZoomPunchPerHitStop = 0.006f; // HitStop(8) — наезд на ~5%

        private const float StormPhase2 = 0.55f;       // тучи, ветер, дождь
        private const float StormDesperate = 0.8f;     // шторм, молнии над морем
        private const float StormLastTide = 1f;
        private const float StormCollapsed = 0.5f;

        // Повержен и лежит — мир чуть теряет цвет; последний удар — время будто встаёт, до кульминации.
        // Только насыщенность: яркость кадра та же (FinaleScreenFx)
        private const float SpentDesaturate = 0.22f;
        private const float DeathDesaturate = 0.5f;    // золото короны и свет ключа должны читаться

        private bool LocalPlayerInFight()
        {
            Player me = Main.LocalPlayer;
            return me.active && !me.dead && me.DistanceSQ(NPC.Center) < FightFrameRange * FightFrameRange;
        }

        // Из TickVisuals
        private void UpdateDirection()
        {
            UpdateStormRequest();
            if (!LocalPlayerInFight())
                return;

            switch (State)
            {
                case CrabState.Intro:
                    // Пока король под песком, смотреть надо на корону, что встаёт из грунта
                    if (SubState == IntroSubCrown)
                        CameraFocusFx.Frame(NPC.Center - new Vector2(0f, 80f), 0.6f);
                    else if (SubState >= IntroSubErupt)
                        CameraFocusFx.Frame(NPC.Center, FrameIntro);
                    // Король перед нами — кино: полосы и крупный план на демонстрации и рёве
                    if (SubState >= IntroSubCrown && !IntroShort)
                        CrabSummonFx.RequestLetterbox();
                    if (SubState == IntroSubDisplay || InIntroToss)
                        CameraFocusFx.HoldZoom(1.06f);
                    else if (SubState >= IntroSubRoar)
                        CameraFocusFx.HoldZoom(1.1f);
                    return;

                case CrabState.Phase2Transition:
                    CameraFocusFx.Frame(NPC.Center, FrameStaged);
                    CameraFocusFx.HoldZoom(1.05f);
                    return;

                case CrabState.Dying:
                    DirectDeathCamera();
                    return;

                case CrabState.LastTide:
                    return;
            }

            if (BurrowHidden)
                return; // под землёй смотреть не на что — камера с игроком

            CameraFocusFx.Frame(NPC.Center, FrameCombat);

            // Общий план: волна идёт через весь экран, её надо видеть целиком.
            // Крупный — на рёве. Общий план работает только при зуме игрока выше 100%
            switch (State)
            {
                case CrabState.TideCall:
                case CrabState.TsunamiClap:
                    CameraFocusFx.HoldZoom(0.92f);
                    break;
                case CrabState.RoyalRoar:
                    CameraFocusFx.HoldZoom(1.03f);
                    break;
                case CrabState.RoyalAscent:
                    CameraFocusFx.HoldZoom(0.9f); // взлёт вертикальный: в кадре и грунт, и вершина
                    break;
            }
        }

        // Смерть: кадр идёт за тактом сцены — корона в воздухе, король с игроком, ключ под лучом
        private void DirectDeathCamera()
        {
            Vector2 king = NPC.Center - new Vector2(0f, 30f);
            if (DeathElapsed < DeathSpitWindupTick)
            {
                Vector2 crown = _crownMode == CrownMode.Seated ? king : _crownPos - new Vector2(0f, 20f);
                CameraFocusFx.Frame(Vector2.Lerp(king, crown, 0.4f), 0.55f);
                CameraFocusFx.HoldZoom(1.05f);
            }
            else if (DeathElapsed < DeathSunbeamTick)
            {
                CameraFocusFx.Frame(Vector2.Lerp(king, KeyRestCenter, 0.5f), 0.55f);
                CameraFocusFx.HoldZoom(1.06f);
            }
            else
            {
                CameraFocusFx.Frame(KeyRestCenter - new Vector2(0f, 40f), 0.5f);
                CameraFocusFx.HoldZoom(1.08f);
            }
        }

        private const float CourtStormShare = 0.45f;
        private static readonly Color CourtDustSky = new(214, 160, 108);
        private const float CourtDustAmount = 0.42f;
        private static readonly Color AgonySky = new(186, 60, 52);
        private const float AgonySkyAmount = 0.34f;

        // Шторм просят все клиенты в округе, а не только цель: небо над ареной одно на всех
        private void UpdateStormRequest()
        {
            if (Main.LocalPlayer.DistanceSQ(NPC.Center) > 4000f * 4000f)
                return;

            // Рухнул после волны, лежит, умирает: фоновых молний над морем больше нет — следующая
            // молния та, что его добьёт
            if (State == CrabState.Dying || LastTideCollapsed)
                KingCrabStorm.HoldLightning();

            if (State == CrabState.Dying)
            {
                // Шторм держится, пока король жив; упал — тучи расходятся, луч на выплюнутый ключ.
                // Цвет возвращается в кадр, когда панцирь лопается
                if (DeathElapsed < DeathSunbeamTick)
                    KingCrabStorm.Request(StormCollapsed);
                else
                    KingCrabStorm.ShineSunbeam(KeyRestCenter);
                if (DeathElapsed < DeathBurstTick && LocalPlayerInFight())
                    FinaleScreenFx.Desaturate(DeathDesaturate);
                return;
            }

            // Повержен: фильтр уже прогрет к последнему удару (ваниль разгоняет его секунду)
            if (LastTideSpentNow && LocalPlayerInFight())
                FinaleScreenFx.Desaturate(SpentDesaturate);

            // Король повержен и лежит — шторм стихает вместе с ним
            // Свет арены по фазам: каждая — своё небо, а не только сильнее дождь.
            //   свита — король под песком: шторм ещё собирается, над ареной тёплая пыль;
            //   фаза 2 — шторм; агония — шторм и красный горизонт; финал — пик шторма, свет от купола
            bool court = State is CrabState.Phase2Transition or CrabState.CourtDuel;
            float storm = LastTideSpentNow ? StormCollapsed
                : InLastTide ? StormLastTide
                : Desperate ? StormDesperate
                : court ? StormPhase2 * CourtStormShare
                : Phase2 ? StormPhase2
                : 0f;
            if (storm > 0f)
                KingCrabStorm.Request(storm);

            if (court)
                KingCrabStorm.RequestMood(CourtDustSky, CourtDustAmount);
            else if (Desperate && !InLastTide && !LastTideSpentNow)
                KingCrabStorm.RequestMood(AgonySky, AgonySkyAmount);
        }
    }
}
