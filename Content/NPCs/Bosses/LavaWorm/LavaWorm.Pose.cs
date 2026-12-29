using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ModLoader;
using SoADev.Common.Utils;

namespace SoADev.Content.NPCs.Bosses
{
    // Поза червя. Считается в своих координатах: начало — точка на поверхности лавы (_base), игрок
    // слева. Смотрит вправо — вся картина зеркалится (_side) уже при переводе в мир.
    // Углы в градусах: -90 — вверх, -180 — на игрока, -210 — на игрока и вниз
    public partial class LavaWorm
    {
        private enum Ease { Linear, InOut, Out, In }

        private readonly record struct Key(float Tick, float X, float Y, float Angle, float Open, Ease Ease);

        private struct Pose
        {
            public Vector2 Head;     // шея: отсюда начинается тело
            public float Angle;
            public float Open;       // раствор крючьев, радианы
        }

        internal const float LurkDepth = 150f;
        private const float RootDepth = 90f;            // тело уходит вниз до этой глубины
        private const float RingSpacing = 21.2f;
        private const int MaxRings = 26;
        private const int LeapRings = 22;
        private const float HitboxAhead = 16f;
        private const float GripReach = 54f;            // от шеи до зажатого в крючьях
        private const float ClosedHooks = -0.05f, WideHooks = 0.66f;
        private const float StuckDeeper = 14f;

        private static readonly Pose HiddenPose = new() { Head = new Vector2(-6f, LurkDepth), Angle = -90f, Open = -0.2f };

        private const int BurstRise = 17;
        private static readonly Key[] BurstKeys =
        [
            new(BurstRise, -34, -166, -118, 0.55f, Ease.Out), new(34, -46, -152, -140, 0.42f, Ease.InOut),
            new(46, -44, -154, -150, 0.38f, Ease.Linear)
        ];

        private static readonly Key[] WindKeys = [new(22, 4, -172, -128, 0.62f, Ease.InOut), new(31, 6, -172, -128, WideHooks, Ease.Linear)];

        private const int HoldTicks = 151, DunkTick = 138;
        private static readonly Key[] HoldKeys =
        [
            new(38, -110, -138, -140, ClosedHooks, Ease.InOut), new(48, -92, -130, -166, ClosedHooks, Ease.InOut),
            new(58, -114, -140, -138, ClosedHooks, Ease.InOut), new(67, -94, -130, -164, ClosedHooks, Ease.InOut),
            new(82, -98, -112, -172, ClosedHooks, Ease.InOut), new(96, -78, -74, -176, ClosedHooks, Ease.In),
            new(106, -80, -84, -180, ClosedHooks, Ease.Out), new(122, -54, -26, -196, ClosedHooks, Ease.In),
            new(130, -54, -32, -204, ClosedHooks, Ease.Out), new(HoldTicks, -22, 142, -236, ClosedHooks, Ease.In)
        ];

        private static readonly int[] SpitShots = [58, 79, 101];
        private const int SpitTicks = 205;
        private static readonly Key[] SpitKeys =
        [
            new(43, 0, -170, -128, 0.05f, Ease.InOut), new(53, 4, -172, -128, 0.6f, Ease.InOut),
            new(60, -50, -142, -164, 0.6f, Ease.Out), new(74, -4, -166, -134, 0.6f, Ease.InOut),
            new(82, -50, -142, -158, 0.6f, Ease.Out), new(96, -4, -166, -134, 0.6f, Ease.InOut),
            new(103, -50, -142, -168, 0.6f, Ease.Out), new(140, -34, -148, -162, 0.1f, Ease.InOut),
            new(SpitTicks, -30, -142, -160, 0.1f, Ease.InOut)
        ];

        private const int CrackTicks = 138;
        private static readonly Key[] CrackKeys =
        [
            new(14, -20, -176, -112, 0.35f, Ease.Out), new(98, -12, -180, -108, 0.2f, Ease.Linear),
            new(110, -40, -164, -146, 0.62f, Ease.Out), new(CrackTicks, -48, -158, -150, 0.45f, Ease.Linear)
        ];

        private const int SinkTicks = 26, PullOutTicks = 36;
        private static readonly Key[] SinkKeys = [new(SinkTicks, -4, LurkDepth, -90, -0.1f, Ease.In)];
        private static readonly Key[] PullOutKeys =
        [
            new(14, -112, -150, -164, 0.5f, Ease.Out), new(PullOutTicks, -44, -158, -130, 0.1f, Ease.InOut),
            new(PullOutTicks + SinkTicks, -4, LurkDepth, -90, -0.1f, Ease.In)
        ];

        // Дуга прыжка, снятая при размахе LeapDrawnSpan; по X растягивается под настоящий
        private const float LeapDrawnSpan = 480f;
        private const float LeapSpeed = 8.4f, LeapSpeedBare = 9.8f;
        private static readonly Vector2[] LeapPath = Smooth(
        [
            new(0, 512), new(0, 272), new(-1, 132), new(-10, 0), new(-46, -102), new(-130, -164), new(-240, -184),
            new(-350, -164), new(-434, -102), new(-470, 0), new(-479, 132), new(-480, 332), new(-480, 1012)
        ], 24);

        private Pose _pose = HiddenPose, _poseFrom = HiddenPose;
        private Vector2[] _ringAt;          // свои координаты колец, от головы к хвосту
        private float[] _ringTurn;
        private int _rings;
        private Vector2[] _spine;

        private float Side(float x) => (x - _base.X) * _side;
        private Vector2 ToWorld(Vector2 local) => _base + new Vector2(local.X * _side, local.Y);
        private Vector2 ToLocal(Vector2 world) => new(Side(world.X), world.Y - _base.Y);
        private static Vector2 Facing(float degrees) => MathHelper.ToRadians(degrees).ToRotationVector2();
        private bool Exposed(int ring) => _ringAt != null && ring < _rings && _ringAt[ring].Y < -4f;
        private Vector2 GripPoint => ToWorld(_pose.Head + Facing(_pose.Angle) * GripReach);

        private void UpdatePose()
        {
            _pose = PoseNow();
            if (State == EState.Leap && Timer > 0f)
                LayAlongLeap();
            else
                LayFromRoot();
        }

        private Pose PoseNow()
        {
            switch (State)
            {
                case EState.Feel: return FeelPose();
                case EState.Burst: return Track(BurstKeys, Timer);
                case EState.Wind:
                {
                    Pose pose = Track(WindKeys, Timer * WindKeys[^1].Tick / WindTicks);
                    pose.Angle += MathF.Sin(Timer * 1.1f) * 1.5f * Timer / WindTicks;
                    return pose;
                }
                case EState.Lunge: return LungePose(Timer);
                case EState.Stuck: return StuckPose();
                case EState.Hold: return Track(HoldKeys, Timer);
                case EState.Spit: return Track(SpitKeys, Timer);
                case EState.Crack:
                {
                    Pose pose = Track(CrackKeys, Timer);
                    if (Timer is > 8f and < 98f)
                    {
                        pose.Angle += 7f * MathF.Sin(Timer * 0.96f);
                        pose.Head += new Vector2(MathF.Sin(Timer * 1.2f) * 4f, MathF.Cos(Timer * 0.88f) * 2f);
                    }
                    return pose;
                }
                case EState.Sink: return Track(Param > 0f ? PullOutKeys : SinkKeys, Timer);
                case EState.Leap:
                {
                    Vector2 head = LeapPoint(LeapDistance, out Vector2 along);
                    return new Pose
                    {
                        Head = head, Angle = MathHelper.ToDegrees(along.ToRotation()),
                        Open = _pose.Open + ((head.Y < -60f && head.X > LandAt * 0.6f ? 0.5f : ClosedHooks) - _pose.Open) * 0.15f
                    };
                }
                default: return HiddenPose;
            }
        }

        // Усики торчат над лавой, пока голова ждёт под самой поверхностью. Перед плевком не показывается
        private Pose FeelPose()
        {
            float up = SoAEasing.SmoothStep(MathHelper.Clamp(Timer / (FeelTicks * 0.35f), 0f, 1f));
            float down = SoAEasing.CubicIn(MathHelper.Clamp((Timer - (FeelTicks - BoilTicks)) / BoilTicks, 0f, 1f));
            Pose pose = HiddenPose;
            if ((EAttack)Param != EAttack.Spit)
                pose.Head.Y = MathHelper.Lerp(MathHelper.Lerp(LurkDepth, 56f, up), LurkDepth, down);
            return pose;
        }

        private Pose LungePose(float tick)
        {
            Vector2 aim = ToLocal(_aim);
            Vector2 way = aim - new Vector2(WindKeys[^1].X, WindKeys[^1].Y);
            float angle = MathHelper.ToDegrees(way.ToRotation());
            if (angle > 0f)
                angle -= 360f;
            float t = MathHelper.Clamp(tick / LungeTicks, 0f, 1f);
            float open = MathHelper.Lerp(WideHooks, ClosedHooks, MathHelper.Clamp((tick - LungeTicks + 3f) / 3f, 0f, 1f));
            return Mix(_poseFrom, new Pose { Head = aim - Facing(angle) * GripReach, Angle = angle, Open = open }, SoAEasing.CubicIn(t)) with { Open = open };
        }

        // Крючья в земле: дёргается рывками, вытащить не может
        private Pose StuckPose()
        {
            Pose pose = _poseFrom;
            pose.Head += Facing(pose.Angle) * StuckDeeper * MathHelper.Clamp(Timer / 3f, 0f, 1f);
            if (Param > 0f)
                return pose;
            float pull = Math.Max(0f, MathF.Sin(Timer * 0.175f));
            pose.Angle += 5f * pull * MathF.Sin(Timer * 0.92f);
            pose.Head += new Vector2(6f, -5f) * pull;
            pose.Open = 0f;
            return pose;
        }

        private Pose Track(Key[] keys, float tick)
        {
            Pose from = _poseFrom;
            float start = 0f;
            foreach (Key key in keys)
            {
                var to = new Pose { Head = new Vector2(key.X, key.Y), Angle = key.Angle, Open = key.Open };
                if (tick <= key.Tick)
                {
                    float t = MathHelper.Clamp((tick - start) / (key.Tick - start), 0f, 1f);
                    return Mix(from, to, key.Ease switch
                    {
                        Ease.InOut => SoAEasing.SmoothStep(t),
                        Ease.Out => SoAEasing.CubicOut(t),
                        Ease.In => SoAEasing.CubicIn(t),
                        _ => t,
                    });
                }
                from = to;
                start = key.Tick;
            }
            return from;
        }

        private static Pose Mix(Pose a, Pose b, float t) => new()
        {
            Head = Vector2.Lerp(a.Head, b.Head, t),
            Angle = MathHelper.Lerp(a.Angle, b.Angle, t),
            Open = MathHelper.Lerp(a.Open, b.Open, t),
        };

        // ---------- прыжок ----------

        private float LandAt => -Math.Abs(_landX - _base.X);
        private float LeapDistance => LeapStart + Timer * (_bare ? LeapSpeedBare : LeapSpeed);
        private const float LeapStart = 512f - LurkDepth;
        private const float LeapStep = 6f;

        // Точка дуги на расстоянии distance от её начала; along — куда смотрит голова
        private Vector2 LeapPoint(float distance, out Vector2 along)
        {
            float stretch = -LandAt / LeapDrawnSpan;
            Vector2 previous = LeapPath[0] * new Vector2(stretch, 1f);
            along = -Vector2.UnitY;
            for (int i = 1; i < LeapPath.Length; i++)
            {
                Vector2 next = LeapPath[i] * new Vector2(stretch, 1f);
                float length = Vector2.Distance(previous, next);
                if (length > 0f)
                    along = (next - previous) / length;
                if (distance <= length)
                    return previous + along * distance;
                distance -= length;
                previous = next;
            }
            return previous;
        }

        private void LayAlongLeap()
        {
            const int steps = (int)(LeapRings * RingSpacing / LeapStep) + 4;
            _spine ??= new Vector2[120];
            for (int i = 0; i < steps; i++)
                _spine[i] = LeapPoint(Math.Max(LeapDistance - i * LeapStep, 0f), out _);
            LayRings(steps, LeapRings);
        }

        // ---------- тело ----------

        // Кривая от шеи (назад по взгляду) до корня под лавой
        private void LayFromRoot()
        {
            _spine ??= new Vector2[120];
            const int steps = 90;
            Vector2 root = new(0f, RootDepth);
            Vector2 head = _pose.Head;
            float reach = Vector2.Distance(head, root) * 0.42f;
            Vector2 neck = head - Facing(_pose.Angle) * Math.Max(reach, 24f);
            Vector2 stem = root + new Vector2(4f, -Math.Max(reach, 24f));
            for (int i = 0; i < steps; i++)
            {
                float t = i / (steps - 1f), u = 1f - t;
                _spine[i] = u * u * u * head + 3f * u * u * t * neck + 3f * u * t * t * stem + t * t * t * root;
            }
            LayRings(steps, MaxRings);
        }

        private void LayRings(int steps, int most)
        {
            _ringAt ??= new Vector2[MaxRings];
            _ringTurn ??= new float[MaxRings];
            _rings = 0;
            float walked = 0f, next = RingSpacing / 2f + 2f;
            for (int i = 1; i < steps && _rings < most; i++)
            {
                Vector2 step = _spine[i] - _spine[i - 1];
                float length = step.Length();
                if (length < 0.001f)
                    continue;
                while (_rings < most && walked + length >= next)
                {
                    _ringAt[_rings] = _spine[i - 1] + step * ((next - walked) / length);
                    // Кольцо нарисовано головой вверх; направление — по отрезку в толщину кольца
                    int ahead = Math.Max(i - 2, 0), behind = Math.Min(i + 1, steps - 1);
                    _ringTurn[_rings] = (_spine[ahead] - _spine[behind]).ToRotation() + MathHelper.PiOver2;
                    _rings++;
                    next += RingSpacing;
                }
                walked += length;
            }
        }

        private void PlaceBody()
        {
            int type = ModContent.NPCType<LavaWormBody>();
            foreach (NPC part in Main.ActiveNPCs)
            {
                if (part.type != type || (int)part.ai[0] != NPC.whoAmI)
                    continue;
                int ring = LavaWormBody.RingOf((int)part.ai[1]);
                bool outside = Exposed(ring);
                part.Center = outside ? ToWorld(_ringAt[ring]) : _base + new Vector2(0f, LurkDepth);
                part.velocity = Vector2.Zero;
                part.dontTakeDamage = !outside;
                part.damage = outside && State == EState.Leap ? NPC.defDamage : 0;
                part.life = NPC.life;
                part.lifeMax = NPC.lifeMax;
                part.realLife = NPC.whoAmI;
            }
        }

        // Сплайн Катмулла — Рома через точки
        private static Vector2[] Smooth(Vector2[] points, int perSpan)
        {
            var path = new Vector2[(points.Length - 1) * perSpan + 1];
            for (int i = 0; i < path.Length; i++)
            {
                int k = Math.Min(i / perSpan, points.Length - 2);
                float t = (i - k * perSpan) / (float)perSpan;
                path[i] = Vector2.CatmullRom(points[Math.Max(k - 1, 0)], points[k], points[k + 1], points[Math.Min(k + 2, points.Length - 1)], t);
            }
            return path;
        }
    }
}
