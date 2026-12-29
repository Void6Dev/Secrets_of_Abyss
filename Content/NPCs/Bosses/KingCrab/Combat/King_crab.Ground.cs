using System;
using Microsoft.Xna.Framework;
using Terraria;
using SoADev.Common.Graphics.Particles;

namespace SoADev.Content.NPCs.Bosses.KingCrab
{
    // ==========================================================================================
    //  ГРУНТ ПОД КОРОЛЁМ. Тайлы не двигаются и не перекрашиваются: сдвинутый блок в Террарии
    //  выглядит чужеродно. О том, что под землёй кто-то идёт, говорят трещины на настоящих блоках
    //  (ванильные, как от кирки), подскакивающие камешки и струи песка.
    //  Здесь же — кромка, за которую туша уходит при нырке.
    // ==========================================================================================
    public partial class King_crab
    {
        private const int TunnelCrackLife = 70;
        private const int WarnCrackLife = 110;

        private float _emergeSurfaceY = float.NaN;
        private int _tremorTimer;

        private void UpdateGroundFx()
        {
            if (!Main.dedServ)
                UpdateBurrowGround();
        }

        private bool EruptingNow =>
            (State == CrabState.Burrow && SubState >= BurrowSubErupt)
            || (State == CrabState.CourtDuel && SubState >= 2f)
            || (State == CrabState.Intro && SubState == IntroSubErupt)
            || (State == CrabState.SandVolley && SubState >= SandSubErupt);

        // Туша ещё в толще при выходе: аура и свечение из-под земли выдавали бы её сквозь грунт
        private bool BodyInsideGround => (EruptingNow && !float.IsNaN(_emergeSurfaceY) && NPC.Center.Y > _emergeSurfaceY)
            || SandSubmerged; // выглянул из песка: аура обвела бы и закопанную половину

        private void UpdateBurrowGround()
        {
            if (!EruptingNow)
                _emergeSurfaceY = float.NaN;
            else if (float.IsNaN(_emergeSurfaceY))
                _emergeSurfaceY = SurfaceAbove(NPC.Center.X, NPC.Center.Y);

            // Подземный ход: след на поверхности (King_crab.Underground.cs)
            bool warn = InEmergenceWarn(out float exitX, out float total);
            bool feint = State == CrabState.Burrow && SubState == BurrowSubFeint;
            bool traveling = !warn && !feint
                && (BurrowHidden || (State == CrabState.Intro && SubState < IntroSubErupt));
            if (traveling)
                WakeTick();
            else
                _wakeLastX = float.NaN;

            if (warn)
                EmergenceTick(exitX, total);
            else if (!feint)
                _swellSpawned = false;
        }

        // heat > 0 — трещина светится изнутри: король близко под поверхностью
        private static void CrackSurface(Vector2 surface, int stage, int life, int heat = 0)
            => SoAParticles.SpawnTileCrack((int)(surface.X / 16f), (int)(surface.Y / 16f), stage, life, heat);

        private void HopStones(Vector2 at, int count, float height)
        {
            Color ground = GroundColor(at);
            for (int i = 0; i < count; i++)
            {
                Vector2 velocity = new(Main.rand.NextFloatDirection() * 1.2f, -Main.rand.NextFloat(0.5f, 1f) * height);
                Color color = Main.rand.NextBool(3) ? new Color(136, 130, 132) : Color.Lerp(ground, DustTone(at), Main.rand.NextFloat(0.2f, 0.8f));
                SoAParticles.SpawnClod(at + new Vector2(Main.rand.NextFloatDirection() * 18f, -4f), velocity, color, 2f + 2f * Main.rand.Next(3), Main.rand.Next(24, 40));
            }
        }

        // Тонкая струя песка из трещины: предвестник выхода
        private void SandSpurt(Vector2 at, float height)
        {
            Color dust = DustTone(at);
            for (int i = 0; i < 9; i++)
            {
                SoAParticles.SpawnGrain(at + new Vector2(Main.rand.NextFloatDirection() * 5f, -2f),
                    new Vector2(Main.rand.NextFloatDirection() * 0.9f, -Main.rand.NextFloat(0.55f, 1f) * height),
                    Color.Lerp(dust, Color.White, 0.3f), Main.rand.Next(26, 40));
            }
            SoAParticles.SpawnCloud(at - new Vector2(0f, 10f), new Vector2(0f, -1.1f), dust, 2, 0.8f, 26, drag: 0.94f);
        }

        // Нырок и вылет: всё, что ниже этой линии, не рисуется — туша уходит ЗА поверхность
        private bool GroundClipLine(out float y)
        {
            y = 0f;
            bool sinking = (State == CrabState.Burrow && SubState == BurrowSubSink)
                || (State == CrabState.CourtDuel && SubState == CourtSubSink)
                || SandSubmerged // подземный залп: над песком только то, что выглянуло
                || (InVictory && !VictoryStanding);

            if (sinking && _burrowSurfaceY > 0f)
            {
                y = _burrowSurfaceY + 2f;
                return true;
            }

            // Всплытие: на спуске — кромка там, куда он ныряет, а не там, где вышел
            if (InBreach && NPC.velocity.Y > 0f && _burrowSurfaceY > 0f)
            {
                y = _burrowSurfaceY + 2f;
                return true;
            }

            // Вылет: пока туша выбирается, её низ ещё за кромкой
            if (EruptingNow && !float.IsNaN(_emergeSurfaceY) && NPC.Bottom.Y > _emergeSurfaceY - 2f)
            {
                y = _emergeSurfaceY + 2f;
                return true;
            }
            return false;
        }
    }
}
