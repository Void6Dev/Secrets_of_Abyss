using Microsoft.Xna.Framework;
using Terraria;
using SoADev.Common.UI;
using SoADev.Common.Graphics;

namespace SoADev.Content.NPCs.Bosses.KingCrab
{
    // РЕЖИССУРА БОЯ: камера и погода по ходу схватки. Раньше камера работала только
    // в кат-сценах, а бой между ними был снят как обычный: король то и дело уходил за край кадра.
    //   • кадрирование — камера всегда немного тянется к королю, в постановочных моментах сильнее;
    //   • план — общий на широких атаках (волны), крупный на рёве, смене фазы и смерти;
    //   • толчок зума — на тяжёлых ударах, в такт стоп-кадру (HitStop);
    //   • шторм — растёт с фазами, борьба за корону — пик, смерть — тучи расходятся.
    // Чистая косметика клиента по синхронизированному State/SubState; оба слоя игрок
    // выключает в настройках.
    public partial class King_crab
    {
        private const float FightFrameRange = 2400f;   // дальше этого игрок не в бою: камеру не трогаем
        private const float FrameCombat = 0.15f;       // фон боя: король чуть ближе к центру кадра
        private const float FrameStaged = 0.45f;       // постановочные моменты
        private const float FrameIntro = 0.6f;         // появление: король — главный в кадре
        private const float FrameTaken = 0.62f;        // большая волна уносит короля: кадр едет за ним
        private const float FrameTakenMaxY = 0.34f;    // и вверх, внутрь трубы
        private const float ZoomPunchPerHitStop = 0.006f; // HitStop(8) — наезд на ~5%

        private const float StormPhase2 = 0.55f;       // тучи, ветер, дождь
        private const float StormDesperate = 0.8f;     // шторм, молнии над морем
        private const float StormFinale = 1f;
        private const float StormDying = 0.5f;

        // Последний удар — мир теряет цвет, время будто встаёт, до кульминации.
        // Только насыщенность: яркость кадра та же (FinaleScreenFx)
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

            DirectClash();
            if (DirectCrownCall())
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
                    if (SubState == IntroSubRoar)
                        BossIntro.Prepare(IntroCard, IntroShort);
                    return;

                // Король уже выпущен, но на экране его имя — кадр ещё его
                case CrabState.Scuttle when BossIntro.Holding && !IntroShort:
                    CameraFocusFx.Frame(NPC.Center, FrameIntro);
                    CameraFocusFx.HoldZoom(1.16f);
                    return;

                case CrabState.Phase2Transition:
                    CameraFocusFx.Frame(NPC.Center, FrameStaged);
                    CameraFocusFx.HoldZoom(1.05f);
                    return;

                case CrabState.CrownTaken:
                    CameraFocusFx.Frame(NPC.Center, FrameTaken, FrameTakenMaxY);
                    CameraFocusFx.HoldZoom(0.95f);
                    return;

                case CrabState.Dying:
                    DirectDeathCamera();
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

        // Смерть: кадр идёт за тактом сцены — корона в воздухе, король с игроком, ключ
        private void DirectDeathCamera()
        {
            Vector2 king = NPC.Center - new Vector2(0f, 30f);
            if (DeathElapsed < DeathSpitWindupTick)
            {
                Vector2 crown = _crownMode == CrownMode.Seated ? king : _crownPos - new Vector2(0f, 20f);
                CameraFocusFx.Frame(Vector2.Lerp(king, crown, 0.4f), 0.55f);
                CameraFocusFx.HoldZoom(1.05f);
            }
            else if (DeathElapsed < DeathClearTick)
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

            // Умирает: фоновых молний над морем больше нет — следующая молния та, что его добьёт
            if (State == CrabState.Dying)
                KingCrabStorm.HoldLightning();

            if (State == CrabState.Dying)
            {
                if (TideDeath)
                    KingCrabStorm.LandSwell();
                // Шторм держится, пока король жив; упал — тучи расходятся.
                // Цвет возвращается в кадр, когда панцирь лопается
                if (DeathElapsed < DeathClearTick)
                {
                    KingCrabStorm.Request(StormDying);
                    if (KingCrabStorm.Vortex > 0f)
                        KingCrabStorm.RequestVortex();
                }
                if (DeathElapsed < DeathBurstTick && LocalPlayerInFight())
                    FinaleScreenFx.Desaturate(DeathDesaturate);
                return;
            }

            if (InCrownWar)
            {
                RequestWarStorm();
                return;
            }

            // Свет арены по фазам: каждая — своё небо, а не только сильнее дождь.
            //   свита — король под песком: шторм ещё собирается, над ареной тёплая пыль;
            //   фаза 2 — шторм; агония — шторм и красный горизонт; финал — RequestWarStorm
            bool court = State is CrabState.Phase2Transition or CrabState.CourtDuel;
            float storm = Desperate ? StormDesperate
                : court ? StormPhase2 * CourtStormShare
                : Phase2 ? StormPhase2
                : 0f;
            if (storm > 0f)
                KingCrabStorm.Request(storm);

            if (court)
                KingCrabStorm.RequestMood(CourtDustSky, CourtDustAmount);
            else if (Desperate)
                KingCrabStorm.RequestMood(AgonySky, AgonySkyAmount);
        }
    }
}
