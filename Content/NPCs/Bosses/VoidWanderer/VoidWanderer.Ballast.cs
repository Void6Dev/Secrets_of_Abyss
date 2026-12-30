using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Content.Projectiles.VoidWandererFight;

namespace SoADev.Content.NPCs.Bosses
{
    // Балласт: чтобы подниматься быстрее, выбрасывает добро из мешка. Первая вещь летит прямо в игрока, две — по сторонам от
    // него, и упав они не пропадают: тяжёлое бьётся на осколки, круглое катится следом, лампы и чайник горят
    // (TossedLuggage). Под конец — якорь на цепи: раскрутил, швырнул, от удара бегут валы, и тащит его по кругу обратно
    public partial class VoidWanderer
    {
        private const int BallastFirst = 38, BallastGap = 45;
        internal const int BallastFlight = 52;
        private const int BallastEach = 3;

        // Якорь, тики от начала раскрутки: цель выбрана, бросил, упал, цепь натянулась, тащит, сорвался с круга, в руке
        private const int AnchorLock = 72, AnchorToss = 66, AnchorHit = 97, AnchorTaut = 116, AnchorDrag = 130, AnchorLift = 158, AnchorBack = 172;
        private const int AnchorCell = 100, AnchorTurns = 16;

        private static int BallastThrows(int n) => Late(n) ? 6 : 4;        // чётное: якорь падает в долю
        private static int BallastLength(int n) => BallastFirst + BallastGap * BallastThrows(n) + AnchorBack + 6;

        // Тики от последнего броска; toss — какой он (-1 — ещё ни одного)
        private static float BallastClock(float since, int n, out int toss)
        {
            toss = (int)MathF.Floor((since - BallastFirst) / BallastGap);
            return toss < 0 || toss >= BallastThrows(n) ? -1f : since - BallastFirst - toss * BallastGap;
        }

        private static float AnchorClock(float since, int n) => since - BallastFirst - BallastGap * BallastThrows(n);

        private static int BallastAct(float since, int n)
        {
            float clock = BallastClock(since, n, out int toss), anchor = AnchorClock(since, n);
            if (anchor >= 0f)
                return anchor < AnchorToss ? HeaveFirst : anchor < AnchorTaut ? ThrowFirst + 2 : anchor < AnchorDrag ? HeaveFirst : anchor < AnchorBack ? HeaveFirst + 1 : 0;
            return toss < 0 ? ThrowFirst : clock < 14f ? ThrowFirst + 2 : clock < 32f ? ThrowFirst : ThrowFirst + 1;
        }

        private void BallastMove(Player target, int n, float since)
        {
            if (Server && BallastClock(since, n, out int toss) == 0f)
                TossBallast(target, n, toss);
            float a = AnchorClock(since, n);
            if (a is >= 0f and < AnchorLock)
            {
                float goal = OnDisc(target.Center.X + target.velocity.X * 14f - SceneAt.X, 90f);
                _slamAt[0] = a < 2f ? goal : Chase(_slamAt[0], goal, 0.25f, 20f);
            }
            if (Due(n, since, 28, since - a + AnchorHit))
                Hit(_slamAt[0], Late(n) ? 9 : 7, crest: true, 210f);
        }

        // Только сервер
        private void TossBallast(Player target, int n, int toss)
        {
            Vector2 hand = StarWorld(Star.HandNear), floor = SceneAt - new Vector2(0f, TossedLuggage.FloorGap);
            int pick = Main.rand.Next(TossedLuggage.Kinds);
            float lead = target.Center.X + target.velocity.X * 22f;
            for (int i = 0; i < BallastEach; i++)
            {
                // первая — в игрока, где бы он ни был; остальные ложатся на круг по сторонам от него
                Vector2 goal = new(SceneAt.X + OnDisc(lead - SceneAt.X + (i == 0 ? 0f : (i == 1 ? -1f : 1f) * Main.rand.NextFloat(220f, 340f)), 60f), floor.Y);
                if (i == 0)
                    goal.Y = MathF.Min(floor.Y, target.Center.Y);
                int ticks = BallastFlight - (i == 0 && goal.Y < floor.Y - 60f ? 10 : 0);
                Vector2 way = goal - hand;
                var speed = new Vector2(way.X / ticks, way.Y / ticks - TossedLuggage.DropPull * (ticks + 1) / 2f);
                Throw(ModContent.ProjectileType<TossedLuggage>(), hand, speed, LuggageDamage, TossedLuggage.Mix(pick, i + toss), 1f, NPC.whoAmI);
            }
        }

        private const float SpinFlat = 0.62f;
        private static float AnchorSpin(float a) => a * 0.10f + a * a * 0.0016f;
        private static float AnchorReach(float a) => 40f + 120f * Ease(Ramp(a, 0f, 40f));

        // Якорь от середины круга и его поворот
        private Vector2 AnchorAt(float a, out float turn)
        {
            Vector2 hand = StarWorld(Star.HandNear) - SceneAt, rest = new(_slamAt[0], -62f);
            float spin = AnchorSpin(a), reach = AnchorReach(a);
            turn = spin + MathHelper.PiOver2;
            Vector2 swing = hand + new Vector2(0f, -50f) + new Vector2(MathF.Cos(spin) * reach, MathF.Sin(spin) * reach * SpinFlat);
            if (a < AnchorToss)
                return swing;
            if (a < AnchorHit)
            {
                float u = (a - AnchorToss) / (AnchorHit - AnchorToss);
                turn = MathHelper.Lerp(turn % MathHelper.TwoPi - MathHelper.TwoPi, 0f, Ease(MathF.Min(1f, u * 1.4f)));
                return Vector2.Lerp(swing, rest, u) - new Vector2(0f, 260f * 4f * u * (1f - u) * (1f - u * 0.35f));
            }
            float lean = DragWay * 0.9f;
            turn = 0.12f * MathF.Sin((a - AnchorHit) * 0.7f) * (1f - Ramp(a, AnchorHit, AnchorHit + 16f)) + lean * Ease(Ramp(a, AnchorTaut, AnchorDrag));
            float drag = Ramp(a, AnchorDrag, AnchorLift), back = Ramp(a, AnchorLift, AnchorBack);
            rest.X = MathHelper.Lerp(rest.X, DragEnd, drag * drag);
            return Vector2.Lerp(rest, hand, back * back);
        }

        // Тащит к себе, а если якорь упал прямо под ним — через весь круг
        private int DragWay => NPC.Center.X < SceneAt.X + _slamAt[0] ? -1 : 1;
        private float DragEnd
        {
            get
            {
                float own = NPC.Center.X - SceneAt.X;
                return MathF.Abs(own - _slamAt[0]) > 240f ? own : OnDisc(_slamAt[0] + DragWay * 420f, 30f);
            }
        }

        private void AnchorBurns(Rectangle body, int n, float since)
        {
            float a = AnchorClock(since, n);
            bool falls = a is > AnchorHit - 13 and < AnchorHit + 6, drags = a is > AnchorDrag + 2 and < AnchorLift + 4;
            if (!falls && !drags)
                return;
            Vector2 at = SceneAt + AnchorAt(a, out _);
            if (body.Intersects(Utils.CenteredRectangle(at, falls ? new Vector2(116f, 130f) : new Vector2(120f, 104f))))
                Strike(ArcDamage, at.X);
        }

        // ---------- РИСУНОК ----------

        private void DrawBallast(SpriteBatch sb, int n, float since)
        {
            float a = AnchorClock(since, n);
            if (a < 0f || a > AnchorBack || _anchorSheet is not { IsLoaded: true })
                return;
            float mark = Ramp(a, AnchorToss - 22f, AnchorToss - 10f) * Kept, pull = Ramp(a, AnchorTaut, AnchorDrag) * (1f - Ramp(a, AnchorLift, AnchorBack)) * Kept;
            Vector2 at = SceneAt + AnchorAt(a, out float turn), hand = StarWorld(Star.HandNear);
            float seen = Ramp(a, 0f, 8f) * (1f - Ramp(a, AnchorBack - 7, AnchorBack)) * Kept;
            AscentBlaze.Fire(sb, () =>
            {
                if (a < AnchorHit)
                    AscentBlaze.Mark(sb, SceneAt + new Vector2(_slamAt[0], 0f), 96f, Ramp(a, AnchorLock, AnchorHit), mark, 150f + 180f * Ramp(a, AnchorLock, AnchorHit));
                // куда потащит: свет течёт по кругу
                AscentBlaze.Lane(sb, SceneAt + new Vector2(_slamAt[0], 0f), SceneAt + new Vector2(DragEnd, 0f), pull * (1f - Ramp(a, AnchorLift - 8, AnchorLift + 4)), 0.4f);
                if (a < AnchorToss + 12)
                {
                    float spin = AnchorSpin(MathF.Min(a, AnchorToss));
                    AscentBlaze.Swirl(sb, hand + new Vector2(0f, -50f), AnchorReach(a), spin, MathF.Min(spin * 0.8f, 3.4f), SpinFlat, Ramp(a, 6f, 44f) * (1f - Ramp(a, AnchorToss, AnchorToss + 12)) * Kept);
                }
                Vector2 way = at - SceneAt - AnchorAt(a - 1f, out _);
                float fast = way.Length();
                if (a is > AnchorToss + 1 and < AnchorHit && fast > 0.1f)
                    AscentBlaze.Tail(sb, at + way / fast * 24f, way / fast, 120f + 220f * Ramp(a, AnchorToss, AnchorHit), 78f, Ramp(a, AnchorToss, AnchorToss + 8) * Kept, 0.2f, shock: 0.75f);
                else if (a is > AnchorDrag and < AnchorLift + 4 && fast > 0.1f)
                    AscentBlaze.Tail(sb, at + new Vector2(DragWay * 54f, 34f), new Vector2(DragWay, 0f), 90f + fast * 16f, 44f, Ramp(fast, 1f, 9f) * Kept, 0.7f);
            });
            DrawChain(sb, hand, at - new Vector2(0f, 62f).RotatedBy(turn), a is > AnchorHit and < AnchorTaut ? 70f : 14f, pull, seen);
            int frame = ((int)MathF.Round(turn / MathHelper.TwoPi * AnchorTurns) % AnchorTurns + AnchorTurns) % AnchorTurns;
            sb.Draw(_anchorSheet.Value, Snap(at - new Vector2(AnchorCell)) - Main.screenPosition, new Rectangle(frame % 4 * AnchorCell, frame / 4 * AnchorCell, AnchorCell, AnchorCell),
                Color.White * seen, 0f, Vector2.Zero, 2f, SpriteEffects.None, 0f);
        }

        // Цепь провисает; heat — натянута и накалилась. Звенья через одно: плашмя и ребром
        private const int LinkWide = 9, LinkTall = 11;

        private static void DrawChain(SpriteBatch sb, Vector2 from, Vector2 to, float sag, float heat, float alpha)
        {
            if (_chainSheet is not { IsLoaded: true })
                return;
            float length = Vector2.Distance(from, to);
            int links = Math.Clamp((int)(length / 13f), 1, 90);
            Color glow = Color.Lerp(WarmTip, WarmRay, heat) * heat;
            glow.A = 0;
            glow *= alpha;
            Vector2 last = Spot(0);
            for (int i = 1; i <= links; i++)
            {
                Vector2 next = Spot(i);
                var cell = new Rectangle(i % 2 * LinkWide, 0, LinkWide, LinkTall);
                float turn = (next - last).ToRotation() - MathHelper.PiOver2;
                Vector2 at = (last + next) / 2f - Main.screenPosition;
                sb.Draw(_chainSheet.Value, at, cell, Color.White * alpha, turn, new Vector2(LinkWide, LinkTall) / 2f, 2f, SpriteEffects.None, 0f);
                if (heat > 0f)
                    sb.Draw(_chainSheet.Value, at, cell, glow, turn, new Vector2(LinkWide, LinkTall) / 2f, 2f, SpriteEffects.None, 0f);
                last = next;
            }

            Vector2 Spot(int i)
            {
                float u = i / (float)links;
                return Vector2.Lerp(from, to, u) + new Vector2(0f, sag * 4f * u * (1f - u));
            }
        }

        private void BallastSounds(int n, float since)
        {
            if (BallastClock(since, n, out _) == 0f)
                SoundEngine.PlaySound(SoundID.Item1 with { Pitch = -0.4f, Volume = 1f, MaxInstances = 3 }, NPC.Center);
            float a = AnchorClock(since, n);
            if (a is > 8f and < AnchorToss && (int)(a * 0.10f + a * a * 0.0016f) / 3 != (int)((a - 1f) * 0.10f + (a - 1f) * (a - 1f) * 0.0016f) / 3)
                SoundEngine.PlaySound(SoundID.Item1 with { Pitch = -0.7f + a * 0.006f, Volume = 0.9f, MaxInstances = 3 }, NPC.Center);
            else if (a == AnchorToss)
                SoundEngine.PlaySound(SoundID.DD2_BetsyWindAttack with { Pitch = 0.2f, Volume = 0.9f, MaxInstances = 2 }, NPC.Center);
            else if (a == AnchorHit)
            {
                SoundEngine.PlaySound(SoundID.Item37 with { Pitch = -0.8f, Volume = 1f, MaxInstances = 3 }, SceneAt);
                SoundEngine.PlaySound(SoundID.DD2_ExplosiveTrapExplode with { Pitch = -0.4f, Volume = 1f, MaxInstances = 3 }, SceneAt);
                Shake(SceneAt, 13f);
                DiscSplash(_slamAt[0], 40, 80f);
            }
            else if (a == AnchorTaut)
                SoundEngine.PlaySound(SoundID.Item37 with { Pitch = 0.3f, Volume = 0.7f, MaxInstances = 3 }, NPC.Center);
            else if (a == AnchorDrag)
                SoundEngine.PlaySound(SoundID.DD2_SkeletonHurt with { Pitch = -0.7f, Volume = 0.9f, MaxInstances = 2 }, SceneAt);
            if (a is > AnchorDrag and < AnchorLift)
            {
                Vector2 at = SceneAt + AnchorAt(a, out _) + new Vector2(0f, 56f);
                for (int i = 0; i < 4; i++)
                    Ember(at + new Vector2(Main.rand.NextFloat(-40f, 40f), 0f), new Vector2(-DragWay * Main.rand.NextFloat(1f, 5f), -Main.rand.NextFloat(1f, 6f)), 1.5f);
            }
        }
    }
}
