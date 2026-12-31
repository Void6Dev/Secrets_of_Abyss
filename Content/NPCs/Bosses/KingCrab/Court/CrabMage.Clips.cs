using System;
using Microsoft.Xna.Framework;
using SoADev.Common.Graphics.Animation;
using Terraria;

namespace SoADev.Content.NPCs.Bosses.KingCrab
{
    // Раскадровка мага. Посох — хлыст: описал дугу над капюшоном, повис за спиной и щёлкает вперёд на каждом пузыре.
    // Гейзер — посох вскинут, завис и воткнут в песок ровно на StaffHitTick
    public partial class CrabMage
    {
        // Лист 102x76 на кадр, пиксели 2x2, мордой вправо. Кадры 0–22 прежние, 23–39 собраны из их деталей.
        // Исходник — Docs/art_refs/crabs/CrabMage.aseprite, генератор — ~/.cache/soa-art/crabs
        private const int SheetFrames = 40;
        private const int SheetWidth = 102;
        private const int FrameIdle = 0;         // 0–1
        private const int FrameWalk = 2;         // 2–7
        private const int WalkFrames = 6;
        private const int BlinkFirstFrame = 8;   // 8 кадров погружения, кадр берётся из Timer
        private const int FrameStaffHold = 16;   // 16–19
        private const int FrameDazed = 20;       // 20–22
        private const int FrameGather = 23;
        private const int FrameSweep = 24;
        private const int FrameOver = 25;
        private const int FrameCock = 26;
        private const int FrameCockShake = 27;
        private const int FrameCast = 28;
        private const int FrameFlick = 29;       // посох отдёрнут для следующего щелчка
        private const int FrameHoist = 30;
        private const int FrameHang = 31;
        private const int FrameSlam = 32;
        private const int FrameSpring = 33;      // посох спружинил в песке
        private const int FrameTug = 34;
        private const int FramePop = 35;
        private const int FrameChant = 36;       // 36–38
        private const int FrameReel = 39;

        // Шар на посохе на кадрах с FrameGather
        private static readonly Vector2[] OrbPoints =
        [
            new(86, 52), new(75, 21), new(36, 24), new(42, 17), new(40, 20), new(91, 50),
            new(77, 26), new(69, 12), new(56, 11), new(75, 46), new(75, 38), new(69, 38),
            new(57, 20), new(70, 12), new(74, 11), new(64, 10), new(82, 23),
        ];

        // Строки листа смаза
        private const int SmearUp = 0;           // 0–1
        private const int SmearWhip = 2;         // 2–3
        private const int SmearKick = 4;
        private const int SmearLift = 5;
        private const int SmearDrop = 6;         // 6–7
        private const int SmearOut = 8;

        private static readonly PoseClip VolleyWindupClip = new(
            new(FrameGather, 7), new(FrameSweep, 2, SmearUp), new(FrameOver, 4, SmearUp + 1), new(FrameCock, 7), new(FrameCockShake, 3), new(FrameCock, 3));

        // Пауза перед первым пузырём: посох дрожит за спиной
        private static readonly PoseClip CockedClip = new(new(FrameCockShake, 2), new(FrameCock, 2), new(FrameCockShake, 3));

        // Щелчок приходится на тик самого пузыря; отдёргивание — на последние тики перед следующим
        private static readonly PoseClip CastClip = new(new(FrameCast, 2, SmearWhip), new(FrameCast, 3, SmearWhip + 1), new(FrameCast, 7));
        private const int FlickTicks = 2;

        private static readonly PoseClip StaffPlantClip = new(
            new(FrameGather, 5), new(FrameHoist, 2, SmearLift), new(FrameHang, StaffHitTick - 7),
            new(FrameSlam, 2, SmearDrop), new(FrameSlam, 4, SmearDrop + 1), new(FrameSpring, 5));

        private static readonly PoseClip StaffHoldClip = new(
            new(FrameStaffHold, 6), new(FrameStaffHold + 1, 6), new(FrameStaffHold + 2, 6), new(FrameStaffHold + 3, 6));

        private static readonly PoseClip StaffPullClip = new(new(FrameTug, 5), new(FramePop, 2, SmearOut), new(FramePop, 2), new(FrameIdle, 3));
        private static readonly PoseClip ChantClip = new(new(FrameChant, 6), new(FrameChant + 1, 6), new(FrameChant + 2, 6));
        private static readonly PoseClip DazedClip = new(new(FrameDazed, 9), new(FrameDazed + 1, 9), new(FrameDazed + 2, 9));
        private const int ReelTicks = 8;
        private const int CastHoldTicks = 9;     // последний пузырь ушёл, посох ещё вытянут

        private static readonly Beat NoPose = new(-1, 1);

        // Поза стадии; -1 — стоит или идёт
        private Beat PoseNow()
        {
            int left = (int)Timer;
            switch (State)
            {
                case MageState.Blink:
                    return new Beat(BlinkFrame(), 1);

                case MageState.Entrance:
                    if (EntranceElapsed < EntranceLandTick)
                        return ChantClip.At(EntranceElapsed, loop: true);
                    return EntranceElapsed < EntranceTicks ? CastClip.At(EntranceElapsed - EntranceLandTick) : NoPose;

                case MageState.Channel:
                    return ChantClip.At(_shownTicks, loop: true);

                case MageState.Dazed:
                    return _reeling && _shownTicks < ReelTicks ? new Beat(FrameReel, 1) : DazedClip.At(_shownTicks, loop: true);

                case MageState.Volley when SubState == 0f:
                    return VolleyWindupClip.Before(left);
                case MageState.Volley when StateData < 1f:
                    return CockedClip.Before(left);
                case MageState.Volley:
                    return left <= FlickTicks ? new Beat(FrameFlick, 1, SmearKick) : CastClip.At((_ricochet ? RicochetGap : VolleyShotGap) - left);

                case MageState.Geyser when SubState == 0f:
                {
                    int elapsed = GeyserTelegraphTicks - left;
                    return elapsed < StaffPlantClip.Ticks ? StaffPlantClip.At(elapsed) : StaffHoldClip.At(elapsed, loop: true);
                }
                case MageState.Geyser:
                    return left > StaffPullTicks ? StaffHoldClip.At(_shownTicks, loop: true) : StaffPullClip.Before(left);

                default:
                    return _cameFrom == MageState.Volley && _shownTicks < CastHoldTicks ? CastClip.At(_shownTicks) : NoPose;
            }
        }

        private int DriftFrame()
        {
            float speed = Math.Abs(NPC.velocity.X);
            if (speed < 0.15f)
            {
                NPC.frameCounter = 0;
                return FrameIdle + (int)((Main.GameUpdateCount + NPC.whoAmI * 7) / 14 % 2);
            }
            NPC.frameCounter += speed * 0.6;
            return FrameWalk + (int)(NPC.frameCounter / 6.0) % WalkFrames;
        }
    }
}
