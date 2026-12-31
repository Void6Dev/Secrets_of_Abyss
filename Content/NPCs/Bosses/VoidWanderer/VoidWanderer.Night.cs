using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;

namespace SoADev.Content.NPCs.Bosses
{
    // Его ночь (WandererNight): какая она в каждой части боя. Своё небо — на дороге и там, где мешок негде развернуть; в мешке
    // держится наготове, но не рисуется. На лестнице и под Полярной звездой небо другое. В финале — только туман и его свет.
    public partial class VoidWanderer
    {
        private const float NightRange = 3200f;     // дальше своя ночь остаётся своей
        private const float FinaleMistLight = 0.75f;

        private void ShowNight()
        {
            if (State is EState.Ladder or EState.Pole || Main.LocalPlayer.Distance(NPC.Center) > NightRange && !InCloak)
                return;
            float flesh = Flesh;
            WandererNight.Show(new WandererNight.View
            {
                Lamp = Unseen ? Main.LocalPlayer.Center : NPC.Center,
                Light = Unseen ? 0.25f : Finale ? FinaleMistLight * flesh : 0.35f + 0.65f * flesh,
                Sky = Finale || State == EState.Leave ? 0f : 1f,
                Deep = 1f - NPC.life / (float)NPC.lifeMax,
            });
            // Проступил из звёзд, ударило имя — по небу волна и круги от ног
            if (State == EState.Arrive && Timer == IntroSlam)
            {
                WandererNight.Pulse(NPC.Center, 1f);
                WandererSteps.Ripple(StarWorld(Star.FootFar), 120f);
                WandererSteps.Ripple(StarWorld(Star.FootNear), 76f);
                WandererSteps.Sow(NPC.Bottom, 230f, 16);
            }
        }

        private readonly Vector2[] _figureStars = new Vector2[FigureSize];

        // Небо внутри созвездия. false — шейдер не готов
        private bool FillNight(SpriteBatch sb, float charge, float strike)
        {
            for (int i = 0; i < FigureSize; i++)
                _figureStars[i] = Main.npc[_figure[i]].Center;
            return WandererNight.DrawFigure(sb, _figureStars, charge, strike, _seed * 0.137f % 1f);
        }
    }
}
