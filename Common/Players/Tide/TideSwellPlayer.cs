using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ModLoader;
using SoADev.Common.Systems.Tide;

namespace SoADev.Common.Players
{
    // Герой на волнах шторма (TideSwell). Пловца у поверхности вода носит вместе с собой: вверх-вниз с валом
    // и чуть вперёд-назад, глубже — слабее. Скорость героя не меняется, только место. Кто ходит по воде, стоит
    // на гребне: ванильная опора осталась на ровном уровне
    public class TideSwellPlayer : ModPlayer
    {
        private const float Tick = 1f / 60f;
        private const float CarryDepthPx = 72f;     // глубже волна не чувствуется
        private const float SwayPx = 0.6f;          // px за тик на самом гребне
        private const float SwayBalance = 0.4f;     // при такой высоте вала вода стоит: ниже — относит назад
        private const float StepUpPx = TideSwell.MaxRaisePx + 4f;   // на сколько ступни могут быть ниже гребня, чтобы встать на него
        private const float LiftPx = 5f;            // и так быстро, px за тик, вода их поднимает
        private const float JumpSpeed = 3.5f;       // вверх быстрее — это прыжок, а не волна
        private const float StickPx = 5f;           // гребень ушёл вниз — идём за ним, а не падаем

        private const float AfloatPx = 22f;         // держащийся на плаву: середина тела не выше зеркала, чем на столько

        private bool _onCrest, _afloat;
        private float _crestY;                      // position.Y, где гребень держал героя прошлый тик

        public override void PreUpdateMovement()
        {
            bool wasOnCrest = _onCrest;
            bool wasAfloat = _afloat;
            _onCrest = _afloat = false;
            if (!TideSwell.Active || Player.grappling[0] >= 0 || Player.pulley || Player.tongued || Player.shimmering)
                return;

            if (Player.waterWalk || Player.waterWalk2)
                StandOnCrest(wasOnCrest);
            else if ((Player.wet || wasAfloat && Player.velocity.Y > -JumpSpeed) && !Player.lavaWet && !Player.honeyWet && !Player.shimmerWet)
                CarrySwimmer();
        }

        private void StandOnCrest(bool wasOnCrest)
        {
            if (Player.velocity.Y < 0f || Player.controlDown || !TideSwell.TryGetSurface(Player.Center.X, out float surface, out _, Tick))
                return;
            // До этого места ваниль успевает «шагнуть вниз» на ровную воду (Collision.StepDown) — возвращаем
            float feet = (wasOnCrest ? MathHelper.Min(Player.position.Y, _crestY) : Player.position.Y) + Player.height;
            float reach = feet + Player.velocity.Y + (wasOnCrest ? StickPx : 0f);
            if (feet > surface + StepUpPx || reach < surface)
                return;

            var at = new Vector2(Player.position.X, MathHelper.Max(surface, feet - LiftPx) - Player.height);
            if (Collision.SolidCollision(at, Player.width, Player.height))
                return;
            Player.position = at;
            Player.velocity.Y = 0f;
            Player.gfxOffY = 0f;
            _crestY = at.Y;
            _onCrest = true;
        }

        private void CarrySwimmer()
        {
            float x = Player.Center.X;
            if (!TideSwell.TryGetSurface(x, out float surface, out _))
                return;
            float depth = Player.Center.Y - surface;
            float share = 1f - depth / CarryDepthPx;
            bool onGround = Collision.SolidCollision(Player.position + new Vector2(0f, 2f), Player.width, Player.height);
            if (share <= 0f || depth < -AfloatPx || onGround)
                return;

            share = MathHelper.Min(share, 1f);
            var shift = new Vector2(
                TideSwell.SwayAt(x, SwayBalance) * SwayPx,
                TideSwell.RaiseAt(x) - TideSwell.RaiseAt(x, Tick)) * share;
            Player.position += Collision.TileCollision(Player.position, shift, Player.width, Player.height, fallThrough: true);
            _afloat = true;     // вал ушёл из-под тела — оно опускается с ним, а не зависает и не плюхается
        }
    }
}
