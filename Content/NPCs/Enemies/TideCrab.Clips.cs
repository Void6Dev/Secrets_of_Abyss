using System;
using Microsoft.Xna.Framework;
using SoADev.Common.Graphics.Animation;
using Terraria;

namespace SoADev.Content.NPCs.Enemies
{
    // Раскадровка приливного краба. Клешня работает топором: спряталась под панцирь, вылетела через голову,
    // перелетела назад, дрожит на взводе — и рубит вперёд с раскрытыми щипцами. Щелчок приходит только в конце выпада
    internal partial class TideCrab
    {
        // Лист 92x66 на кадр, пиксели 2x2, мордой вправо. Кадры 0–12 — прежние (стойка и клешни поз 5–8 нарисованы руками),
        // 13–26 собраны из их деталей. Исходник — Docs/art_refs/crabs/TideCrab.aseprite, генератор — ~/.cache/soa-art/crabs.
        // 0 стоит, 1–4 ход, 5 стойка, 6 клешня идёт вверх, 7 клешня раскрыта, 8 клешня подобрана, 9 оглушён,
        // 10 присел перед прыжком, 11 в прыжке, 12 моргнул. Ход: 1 и 3 — пара ног ставится, 2 и 4 — другая пара поднята
        public const int FrameCount = 27;
        internal const int SheetWidth = 92;
        internal const int SheetHeight = 66;
        internal const int BodyHeight = 44;      // сам краб в стойке ниже кадра: сверху запас под занесённую клешню
        private const int FrameIdle = 0;
        private const int FrameWalkFirst = 1;
        private const int WalkFrames = 4;
        private const int FrameGuard = 5;
        private const int FrameSwing = 6;
        private const int FrameOpen = 7;
        private const int FrameTucked = 8;
        private const int FrameDazed = 9;
        private const int FrameCrouch = 10;
        private const int FrameLeap = 11;
        private const int FrameBlink = 12;
        private const int FrameGather = 13;      // припал к земле, клешня под подбородком
        private const int FrameOver = 14;        // клешня перелетела за голову
        private const int FrameCock = 15;        // взведена, перед приподнят
        private const int FrameCockShake = 16;
        private const int FrameStrike = 17;      // тело ушло вперёд, рука вытянута
        private const int FrameReach = 18;
        private const int FrameSnap = 19;        // щипцы сомкнулись на вылете
        private const int FrameKick = 20;        // отдача подбросила клешню
        private const int FrameDrop = 21;        // клешня упала и волочится
        private const int FrameTell = 22;        // контрщелчок: раскрытая клешня прижата к себе
        private const int FrameCoil = 23;        // вжался в песок перед прыжком
        private const int FrameLaunch = 24;
        private const int FrameFall = 25;        // клешня занесена над игроком
        private const int FrameLand = 26;

        // Точка тела, которая стоит на NPC.Bottom. Хитбокс садится на краба, а не на пустоту вокруг него
        internal const float BodyCenterFrameX = 40f;

        // Середина краба в стойке: по ней рисуется портрет бестиария
        internal static readonly Vector2 PortraitOrigin = new(44f, 44f);

        // Остриё клешни на кадрах с FrameGather
        private static readonly Vector2[] ClawPoints =
        [
            new(60, 67), new(23, 23), new(33, 19), new(31, 20), new(84, 60), new(79, 58),
            new(81, 58), new(72, 46), new(75, 68), new(56, 43), new(60, 65), new(65, 64),
            new(44, 15), new(78, 66),
        ];

        // Строки листа смаза
        private const int SmearFrames = 9;
        private const int SmearUp = 0;
        private const int SmearOver = 1;
        private const int SmearChop = 2;         // 2–4: свежий, рвётся, гаснет
        private const int SmearJab = 5;
        private const int SmearJump = 6;
        private const int SmearSlam = 7;         // 7–8

        private static readonly PoseClip WindupClip = new(
            new(FrameGather, 4), new(FrameSwing, 2, SmearUp), new(FrameOver, 3, SmearOver), new(FrameCock, 3), new(FrameCockShake, 2));

        // Щипцы открыты ровно половину выпада: щелчок звучит на LungeTicks / 2
        private static readonly PoseClip LungeClip = new(
            new(FrameStrike, 2, SmearChop), new(FrameStrike, 1, SmearChop + 1), new(FrameReach, 2, SmearChop + 2), new(FrameReach, 6),
            new(FrameSnap, 5), new(FrameKick, 6));

        private static readonly PoseClip CounterClip = new(
            new(FrameTell, CounterTellTicks), new(FrameReach, 3, SmearJab), new(FrameSnap, 4), new(FrameTucked, 5));

        private static readonly PoseClip CrouchClip = new(
            new(FrameCrouch, 5), new(FrameCoil, 9), new(FrameCrouch, 2), new(FrameCoil, 2));

        private static readonly PoseClip LaunchClip = new(new(FrameLaunch, 4, SmearJump), new(FrameLaunch, 3));
        private static readonly PoseClip AfterLungeClip = new(new Beat(FrameDrop, 7));
        private static readonly PoseClip AfterLeapClip = new(new(FrameLand, 2, SmearSlam), new(FrameLand, 3, SmearSlam + 1), new(FrameDrop, 8));

        private const float FallPoseSpeed = 1.2f;    // быстрее падает — клешня уже занесена

        private static readonly Beat NoPose = new(-1, 1);

        // Поза атаки; -1 — обычная стойка и ход
        private Beat PoseNow()
        {
            int t = (int)Timer;
            switch (State)
            {
                case CrabState.Guard:
                    return new Beat(FrameGuard, 1);
                case CrabState.Windup:
                    return WindupClip.At(t);
                case CrabState.Lunge:
                    return LungeClip.At(t);
                case CrabState.Counter:
                    return CounterClip.At(t);
                case CrabState.Crouch:
                    return CrouchClip.At(t);
                case CrabState.Leap:
                    return t < LaunchClip.Ticks ? LaunchClip.At(t) : new Beat(NPC.velocity.Y > FallPoseSpeed ? FrameFall : FrameLeap, 1);
                case CrabState.Emerge:
                    return t < LaunchClip.Ticks ? LaunchClip.At(t) : new Beat(Grounded ? FrameIdle : FrameOpen, 1);
                case CrabState.Recover:
                    PoseClip after = _cameFrom switch
                    {
                        CrabState.Lunge => AfterLungeClip,
                        CrabState.Leap => AfterLeapClip,
                        _ => null
                    };
                    if (after != null && t < after.Ticks)
                        return after.At(t);
                    if (Math.Abs(NPC.velocity.X) < 0.6f)
                        return new Beat(FrameDazed, 1);
                    // Ещё едет по инерции: клешня волочится по песку
                    return after != null ? new Beat(FrameDrop, 1) : NoPose;
                default:
                    return NoPose;
            }
        }
    }
}
