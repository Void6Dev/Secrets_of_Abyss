using Microsoft.Xna.Framework;
using Terraria;
using SoADev.Common.Graphics;
using SoADev.Common.Systems;
using SoADev.Common.UI;
using SoADev.Content.NPCs.Bosses.KingCrab;

namespace SoADev.Content.NPCs.Bosses
{
    // Заставка (общая — BossIntro): пока звёзды собираются в фигуру, экран становится кадром;
    // проступило тело — удар и имя. Дальше он уже шагает рядом, но первой атаки ждёт, пока
    // имя не уйдёт (_breath, .Pace.cs)
    public partial class VoidWanderer
    {
        private const int IntroFrom = 50;           // тики Arrive: полосы
        private const int IntroSlam = 108;          // удар
        private const float IntroRange = 2000f;     // кому показывать
        private bool _introShown;
        private int _introGuard;                    // тики до чистого экрана: столько он неуязвим

        private static readonly BossIntroStyle IntroStyle = new()
        {
            NameKey = "Mods.SoADev.NPCs.VoidWanderer.DisplayName",
            EpithetKey = "Mods.SoADev.Misc.VoidWandererSubtitle",
            Font = "SoADev/Assets/Textures/UI/BossIntro/Void",
            Emblem = "SoADev/Assets/Textures/UI/BossIntro/EmblemStar",
            Accent = new Color(128, 70, 214),
            AccentDark = new Color(52, 24, 110),
            Line = new Color(206, 190, 255),
            Shine = Color.White,
            Light = new Color(232, 222, 255),
            Mid = new Color(186, 160, 250),
            Dark = new Color(130, 100, 214),
            HitSound = CrabSounds.TitleHit,
            ShineSound = CrabSounds.TitleShine,
        };

        // Уже побеждали — только имя, коротко
        private static bool IntroBrief => DownedBossSystem.downedVoidWanderer;

        // Считается на каждой машине от Arrive, по сети не шлётся
        private bool TickIntroGuard()
        {
            if (State == EState.Arrive)
                _introGuard = IntroSlam + BossIntro.LengthTicks(IntroBrief) - (int)Timer;
            else if (_introGuard > 0)
                _introGuard--;
            return _introGuard > 0;
        }

        private void IntroCard()
        {
            bool gather = State == EState.Arrive && Timer >= IntroFrom;
            Player me = Main.LocalPlayer;
            if (!gather && !(_introShown && BossIntro.Holding) || me.dead || me.Distance(NPC.Center) > IntroRange)
                return;

            if (!_introShown && Timer >= IntroSlam)
            {
                _introShown = true;
                BossIntro.Slam(IntroStyle, IntroBrief);
                CameraFocusFx.ZoomPunch(0.05f);
            }
            if (!_introShown)
                BossIntro.Prepare(IntroStyle, IntroBrief);
            CameraFocusFx.Frame(NPC.Center, 0.6f);
            CameraFocusFx.HoldZoom(_introShown ? 1.12f : 1.05f);
        }
    }
}
