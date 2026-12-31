using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using SoADev.Common.Graphics;
using SoADev.Common.Systems.CloakArena;

namespace SoADev.Content.NPCs.Bosses
{
    // Три скитальца: рассыпается и собирается в три фигуры вокруг игрока — с любых сторон, сверху и снизу тоже.
    // Первая волна — по одному внахлёст, вторая — все трое разом, с того места, где остановились.
    // Куда бежит, показывают линия и строчка, как и в обычном рывке (.Dash.cs): сперва фигура едет за игроком, а линия
    // идёт чуть впереди него, потом путь выбран.
    // У настоящего пояс и дальняя ступня тёплые, у двойников все звёзды холодные: ранить можно
    // только его. Сбить или оглушить в этой атаке нельзя никого.
    public partial class VoidWanderer
    {
        private const int ThreeCount = 3;
        private const int ThreeFirst = ScatterTicks + 12, ThreeGap = 32;
        private const int LungeLock = 16, LungeWindup = 33, LungeRun = 25, LungeStop = 18, LungeEnd = LungeWindup + LungeRun + LungeStop;
        private const float LungeFast = 38f, LungeSlow = 18f, LungeTau = 8f;
        private const int ThreeSecond = ThreeFirst + ThreeGap * 2 + LungeEnd + 6;      // вторая волна: все разом
        private const int ThreeEnd = ThreeSecond + LungeEnd + 6;
        private const float ThreeNear = 360f, ThreeFar = 440f;
        private const float LungeAhead = 11f;       // на столько тиков бега линия впереди игрока

        private struct Figure
        {
            public Vector2 Center, Velocity, Dash, Offset;
            public int Direction, Turn, Frame;
        }

        // Нулевая — он сам, остальные — двойники
        private readonly Figure[] _figures = new Figure[ThreeCount];
        private int _threeSeed;         // для какой атаки расставлены фигуры

        private static bool LungeRuns(float t) => t > LungeWindup && t <= LungeWindup + LungeRun + 3;

        private bool ThreeLunging => State == EState.Three && LungeRuns(LungeClock(0));

        // Тики рывка фигуры: минус — ещё ждёт. После первой волны часы переходят на вторую
        private float LungeClock(int i)
        {
            float first = Moment - ThreeFirst - _figures[i].Turn * ThreeGap;
            return first <= LungeEnd ? first : Moment - ThreeSecond;
        }

        private int ThreeAct => Timer > ScatterTicks ? _figures[0].Frame : -1;

        // Место фигуры вокруг точки: углы случайные, но не ближе трети круга друг к другу. Мешок тесен — ближе
        private Vector2 ThreeOffset(int i, Vector2 around)
        {
            float angle = Roll(3, 0f, MathHelper.TwoPi) + (i + Roll(i + 4, -0.17f, 0.17f)) * MathHelper.TwoPi / ThreeCount;
            Vector2 way = angle.ToRotationVector2();
            float far = Roll(i + 8, ThreeNear, ThreeFar);
            while (far > 150f && !(CloakArenaSystem.Inside(around + way * (far + 60f)) && CloakArenaSystem.Inside(around + way * far - new Vector2(0f, 110f))))
                far -= 20f;
            return way * far;
        }

        private void Three(Player target)
        {
            // Не только «Timer == 1»: пакет сервера приходит клиенту уже с большим счётом. _seed у каждой атаки свой
            if (Timer == 1f || _threeSeed != _seed)
            {
                _threeSeed = _seed;
                for (int i = 0; i < ThreeCount; i++)
                {
                    ref Figure f = ref _figures[i];
                    f = default;
                    f.Offset = ThreeOffset(i, _anchor);
                    f.Center = _anchor + f.Offset;
                    f.Direction = SideOf(-f.Offset.X);
                    f.Turn = (i + _seed) % ThreeCount;
                }
                if (Timer == 1f)
                    NPC.Center = _figures[0].Center;    // иначе место уже пришло от сервера
                NPC.netOffset = Vector2.Zero;
            }
            _figures[0].Center = NPC.Center;

            for (int i = 0; i < ThreeCount; i++)
            {
                ref Figure f = ref _figures[i];
                Lunge(ref f, i, target);
                if (i == 0)
                    continue;
                f.Center += f.Velocity;
                if (MeAlive && LungeRuns(LungeClock(i)) && RunBox(f.Center).Intersects(Main.LocalPlayer.Hitbox))
                    Strike(DoubleDamage, f.Center.X);
            }
            NPC.velocity = _figures[0].Velocity;
            NPC.direction = _figures[0].Direction;
            if (Timer >= ThreeEnd)
                Finish(target);
        }

        private void Lunge(ref Figure f, int i, Player target)
        {
            float t = LungeClock(i);
            if (t <= LungeLock)
            {
                // Держится на своём месте вокруг игрока: побежал — фигуры едут вместе с ним
                if (Timer == ThreeSecond - LungeStop - 4)
                {
                    Vector2 from = f.Center - target.Center;
                    f.Offset = from.SafeNormalize(-Vector2.UnitY) * MathHelper.Clamp(from.Length(), ThreeNear - 40f, ThreeFar);
                }
                Vector2 want = (target.Center + f.Offset - f.Center) * (Timer < ScatterTicks ? 0.25f : 0.1f);
                float limit = t < 0f ? 15f : 9f;
                if (want.Length() > limit)
                    want = Vector2.Normalize(want) * limit;
                f.Velocity = Vector2.Lerp(f.Velocity, want, 0.3f);
                Vector2 way = Ahead(target, LungeAhead) - f.Center;
                f.Dash = way.SafeNormalize(Vector2.UnitX);
                f.Direction = SideOf(way.X);
            }
            else if (t <= LungeWindup)
            {
                f.Velocity = f.Velocity * 0.8f - f.Dash * 0.5f;     // подаётся назад перед рывком
            }
            else if (t <= LungeWindup + LungeRun)
                f.Velocity = f.Dash * Rush(t - LungeWindup, LungeFast, LungeSlow, LungeTau);
            else
                f.Velocity *= 0.8f;
            if (InCloak)
                f.Velocity = StayIn(f.Center, f.Velocity);
            f.Frame = t > 0f && t <= LungeEnd ? LungeFrame(f.Dash, t) : ((int)(Timer / 8f) + i * 3) % WalkFrames;
        }

        private static int LungeFrame(Vector2 way, float t)
        {
            float run = t - LungeWindup;
            if (run > LungeRun + 2)
                return SkidFirst;
            if (run > 4f)
                return FlyFrame(way, run - 4f);
            if (Steep(way))
                return (way.Y > 0f ? DiveFirst : LeapFirst) + (run > 0f ? 1 : 0);
            return run > 0f ? LaunchFrame : BraceFirst + (t <= LungeLock ? 0 : 1);
        }

        // --- Рисунок и звук ---

        private void ThreeSounds()
        {
            for (int i = 0; i < ThreeCount; i++)
            {
                float t = LungeClock(i);
                if (t == LungeLock)
                    SoundEngine.PlaySound(SoundID.Item29 with { Pitch = 0.2f + i * 0.15f, Volume = 0.7f, MaxInstances = 3 }, _figures[i].Center);
                else if (t == LungeWindup)
                    SoundEngine.PlaySound(SoundID.DD2_GhastlyGlaivePierce with { Pitch = -0.1f, Volume = 1f, MaxInstances = 3 }, _figures[i].Center);
            }
            if (Timer == ThreeSecond + LungeWindup)
                Shake(_figures[0].Center, 6f);
        }

        // Линии и строчки через игрока: у двойников холоднее. Линия целится вместе с фигурой, строчка ложится, когда прицел уже не изменится
        private void DrawLunges(SpriteBatch sb)
        {
            Span<Vector2> path = stackalloc Vector2[2];
            for (int i = 0; i < ThreeCount; i++)
            {
                float t = LungeClock(i);
                ref Figure f = ref _figures[i];
                DrawLaunch(sb, _runs[i], 0.8f);
                if (LungeRuns(t))
                    DrawBow(sb, f.Center, f.Dash, 0.8f * Melt(0f, 10f) * Ramp(f.Velocity.Length(), LungeSlow * 0.8f, LungeFast), Running + i * 7);
                if (Moment < ScatterTicks || t < 0f || t > LungeWindup + LungeRun)
                    continue;
                float left = LungeLeft(MathF.Max(0f, t - LungeWindup));
                while (InCloak && left > 80f && Vector2.Distance(Within(f.Center + f.Dash * left), f.Center + f.Dash * left) > 50f)
                    left -= 30f;            // дальше стенка мешка
                path[0] = f.Center;
                path[1] = f.Center + f.Dash * left;
                float melt = 0.9f * Melt(0f, 10f);
                if (t <= LungeWindup)
                    DrawAim(sb, path[0], path[1], Ease(Ramp(t, 0f, 9f)), Ramp(t, LungeLock, LungeWindup), Pulse(Ramp(t, LungeLock - 1, LungeLock + 8)), t, i > 0, melt, i);
                if (Ramp(t, LungeLock, LungeWindup) <= SeamTorn)
                    continue;
                DrawSeam(sb, path, Ease(Ramp(t, LungeLock - 4, LungeLock + 5)), Ramp(t, LungeLock, LungeWindup), Pulse(Ramp(t, LungeLock - 2, LungeLock + 8)), t, i > 0, 0.9f * Melt(0f, 10f));
            }
        }

        // Сколько фигуре ещё лететь на тике бега t, вместе с торможением
        private static float LungeLeft(float t)
        {
            float left = LungeSlow * 4f;
            for (float s = t + 1f; s <= LungeRun; s++)
                left += Rush(s, LungeFast, LungeSlow, LungeTau);
            return left;
        }

        private void DrawDoubles(SpriteBatch sb, Color light)
        {
            for (int i = 1; i < ThreeCount; i++)
            {
                Figure f = _figures[i];
                // После второй волны рассыпается
                float over = 1f - (1f - Ramp(Moment, ThreeEnd - 20, ThreeEnd - 4)) * Melt(0f, 30f);
                float body = Moment < ScatterTicks ? Ramp(Timer, 48f, 63f) : 1f - over;
                if (Moment < (State == EState.Leave ? ScatterTicks : 6f) || over >= 1f)
                    continue;
                Vector2 corner = CornerAt(f.Center, f.Direction);
                // Холоднее настоящего целиком: синева поверх, тёплых звёзд нет
                DrawSheets(sb, corner, f.Frame, f.Direction, new Color(150, 196, 255).MultiplyRGB(light), body);
                DrawDoubleStars(sb, corner, f, i, over);
            }
        }

        private void DrawDoubleStars(SpriteBatch sb, Vector2 corner, in Figure f, int index, float over)
        {
            SoAVfx.BeginPixelDeferred(sb);
            DrawStreaks(sb, index);
            Span<Vector2> at = stackalloc Vector2[StarCount];
            bool flightDone = Moment >= ScatterTicks - 8;
            float links = Moment < ScatterTicks ? Ramp(Timer, 46f, 58f) : 1f - over;
            for (int i = 0; i < StarCount; i++)
            {
                Vector2 home = PointIn(corner, f.Direction, StarAt(f.Frame, i));
                float flight = Flight(i);
                at[i] = Snap(flight < 1f ? FlightPoint(i, flight, home) : home);
                if (flight is > 0f and < 1f)
                    DrawFlightTail(sb, i, flight, home);
            }
            for (int link = 0; link < Links.Length && links > 0f; link++)
            {
                if (LinkIn(f.Frame, link, out Star a, out Star b))
                    DrawLink(sb, at[(int)a], at[(int)b], links, LineColor * (a == Star.StaffFoot || b == Star.StaffTop ? 0.85f : 0.45f), 0);
            }
            float time = Main.GlobalTimeWrappedHourly, fade = 1f - over;
            for (int i = 0; i < StarCount; i++)
            {
                // пояс и ступня: тёплые пятна листа закрывает холодный ореол
                if (Warm(i) && flightDone)
                {
                    Pixels(sb, at[i] - new Vector2(6f, 2f), 14, 6, RayTip * fade);
                    Pixels(sb, at[i] - new Vector2(2f, 6f), 6, 14, RayTip * fade);
                    Pixels(sb, at[i] - new Vector2(4f), 10, 10, RayTip * fade);
                }
                int size = StarSize[i] + (Warm(i) ? 1 : 0);
                DrawStar(sb, at[i], size, false, 0.5f + 0.5f * MathF.Sin(time * 2.2f + i * 2.4f + index), i == (int)Star.StaffTop ? LungeFlare(LungeClock(index)) : 0f, fade);
            }
            SoAVfx.EndPixelBatch(sb);
        }

        private static float LungeFlare(float t) => Pulse(Ramp(t, LungeLock - 6, LungeWindup + 6));
    }
}
