using System;
using Microsoft.Xna.Framework;
using SoADev.Common.Graphics.Animation;
using Terraria;

namespace SoADev.Content.NPCs.Bosses.KingCrab
{
    // Раскадровка рыцаря. Щит — его кулак: поджал к земле, рывком закинул за голову, дрожит на взводе
    // и обрушил вперёд всем телом. Перед тараном дважды скребёт песок клешнёй и сжимается пружиной.
    // Замахи считаются от конца (PoseClip.Before): контратака и приказ короля короче обычных и берут только хвост
    public partial class CrabKnight
    {
        // Лист 112x68 на кадр, пиксели 2x2, мордой вправо. Кадры 0–15 прежние, 16–46 собраны из их деталей;
        // корпус под щитом дорисован по обводке автора — круглый, ровно под шлемом.
        // Исходник — Docs/art_refs/crabs/CrabKnight.aseprite, генератор — ~/.cache/soa-art/crabs
        private const int SheetFrames = 47;
        private const int SheetWidth = 112;
        private const int SheetHeight = 68;
        private const int FrameIdle = 0;         // 0–1
        private const int FrameWalk = 2;         // 2–7
        private const int WalkFrames = 6;
        private const int FrameBrace = 8;        // 8–9: щит поднят и выставлен
        private const int FrameShieldFront = 10;
        private const int FrameDazed = 11;       // 11–13: звёзды над шлемом
        private const int FrameRise = 14;        // подскок на уступ и сход с него
        private const int FrameDrop = 15;
        private const int FrameGather = 16;
        private const int FrameHeave = 17;       // щит оторван от земли
        private const int FrameOver = 18;        // щит над головой
        private const int FrameCock = 19;
        private const int FrameCockShake = 20;
        private const int FrameStrike = 21;
        private const int FrameHit = 22;         // щит впечатан, тело догнало
        private const int FramePush = 23;
        private const int FramePull = 24;        // тащит щит обратно
        private const int FrameRakeUp = 25;
        private const int FrameRake = 26;        // клешня идёт по песку назад
        private const int FrameCoil = 27;
        private const int FrameCoilShake = 28;
        private const int FrameLaunch = 29;
        private const int FrameRun = 30;         // 30–33
        private const int FrameSkid = 34;
        private const int FrameLid = 35;         // накрылся щитом, как крышкой
        private const int FrameLidLow = 36;
        private const int FrameJump = 37;
        private const int FrameApex = 38;
        private const int FrameFall = 39;        // щит под собой
        private const int FrameLand = 40;
        private const int FrameHop = 41;
        private const int FrameCurl = 42;
        private const int FrameInhale = 43;
        private const int FrameRoar = 44;        // 44–45
        private const int FrameReel = 46;

        // Щит и клешня на кадрах с FrameGather
        private static readonly Vector2[] ShieldPoints =
        [
            new(22, 56), new(16, 38), new(28, 14), new(18, 22), new(16, 24), new(88, 42),
            new(90, 48), new(82, 46), new(48, 48), new(28, 52), new(24, 54), new(18, 54),
            new(16, 54), new(32, 48), new(32, 46), new(32, 48), new(32, 44), new(32, 48),
            new(20, 52), new(50, 30), new(52, 34), new(24, 52), new(44, 10), new(58, 58),
            new(56, 62), new(32, 54), new(56, 52), new(16, 46), new(14, 30), new(14, 32),
            new(14, 30),
        ];

        private static readonly Vector2[] ClawPoints =
        [
            new(78, 52), new(77, 52), new(74, 54), new(73, 50), new(74, 49), new(25, 47),
            new(28, 55), new(25, 48), new(78, 46), new(80, 58), new(67, 55), new(67, 37),
            new(64, 36), new(95, 40), new(89, 41), new(89, 43), new(89, 40), new(89, 43),
            new(68, 28), new(77, 55), new(76, 58), new(72, 19), new(77, 32), new(71, 17),
            new(83, 36), new(77, 34), new(74, 57), new(64, 26), new(81, 18), new(82, 21),
            new(60, 22),
        ];

        // Строки листа смаза
        private const int SmearLift = 0;         // 0–1
        private const int SmearBash = 2;         // 2–4: свежий, рвётся, гаснет
        private const int SmearRake = 5;
        private const int SmearRush = 6;         // 6–7
        private const int SmearWind = 8;         // 8–9
        private const int SmearUp = 10;
        private const int SmearDown = 11;
        private const int SmearThud = 12;

        private static readonly PoseClip BashWindupClip = new(
            new(FrameGather, 6), new(FrameHeave, 2, SmearLift), new(FrameOver, 4, SmearLift + 1), new(FrameCock, 7), new(FrameCockShake, 3));

        private static readonly PoseClip BashClip = new(
            new(FrameStrike, 2, SmearBash), new(FrameStrike, 1, SmearBash + 1), new(FrameHit, 2, SmearBash + 2), new(FrameHit, 4), new(FramePush, 3));

        private static readonly PoseClip BashRecoverClip = new(
            new(FramePush, 4), new(FrameShieldFront, 10), new(FramePull, 4));

        private static readonly PoseClip ChargeWindupClip = new(
            new(FrameRakeUp, 5), new(FrameRake, 6, SmearRake), new(FrameRakeUp, 3), new(FrameRake, 4, SmearRake),
            new(FrameCoil, 6), new(FrameCoilShake, 2), new(FrameCoil, 1), new(FrameCoilShake, 1));

        private static readonly PoseClip LaunchClip = new(new(FrameLaunch, 2, SmearRush), new(FrameLaunch, 2, SmearRush + 1));
        private static readonly PoseClip RunClip = new(
            new(FrameRun, 3, SmearWind), new(FrameRun + 1, 3), new(FrameRun + 2, 3, SmearWind + 1), new(FrameRun + 3, 3));

        private static readonly PoseClip CrouchClip = new(new(FrameLid, 6), new(FrameLidLow, 8), new(FrameLid, 2));
        private static readonly PoseClip ReboundClip = new(new(FrameLand, 3, SmearThud), new(FrameLidLow, 3)); // посадка и сразу второй прыжок
        private static readonly PoseClip LandClip = new(new(FrameLand, 4, SmearThud), new(FrameHop, 5));

        private static readonly PoseClip WarCryClip = new(
            new(FrameCurl, 9), new(FrameInhale, 13),
            new(FrameRoar, 3), new(FrameRoar + 1, 2), new(FrameRoar, 3), new(FrameRoar + 1, 3), new(FrameRoar, 5), new(FrameRoar + 1, 6));

        // От прорыва грунта (EntranceEruptTick): вылетел, рухнул на щит, набрал воздуха и заревел на EntranceCryTick
        private static readonly PoseClip EntranceClip = new(
            new(FrameJump, 4, SmearUp), new(FrameJump, 4), new(FrameApex, 4), new(FrameFall, 3, SmearDown), new(FrameLand, 4, SmearThud), new(FrameLand, 2),
            new(FrameCurl, 3), new(FrameInhale, 5),
            new(FrameRoar, 3), new(FrameRoar + 1, 2), new(FrameRoar, 3), new(FrameRoar + 1, 3), new(FrameRoar, 5), new(FrameRoar + 1, 6),
            new(FrameShieldFront, 14));

        private static readonly PoseClip DazedClip = new(new(FrameDazed, 10), new(FrameDazed + 1, 10), new(FrameDazed + 2, 10));

        private const int ReelTicks = 9;
        private const int SkidTicks = 5;
        private const int BrakeTicks = 9;
        private const int BraceRaiseTicks = 11;
        private const float ApexSpeed = 2.5f;    // медленнее — висит в верхней точке со щитом над головой
        private const float DownSmearSpeed = 4.2f;

        private static readonly Beat NoPose = new(-1, 1);

        // Поза стадии; -1 — стоит или идёт
        private Beat PoseNow()
        {
            int left = (int)Timer;
            switch (State)
            {
                case PaladinState.Entrance:
                {
                    int t = (int)EntranceElapsed - EntranceEruptTick;
                    return t < EntranceClip.Ticks ? EntranceClip.At(t) : NoPose;
                }

                case PaladinState.Brace:
                    return new Beat(_heardTicks < BraceRaiseTicks ? FrameBrace : FrameBrace + 1, 1);

                case PaladinState.ShieldBash when SubState == 0f:
                    // Контратака рвётся из стойки: щит взлетает сразу, без подготовки
                    return _riposting && _heardTicks < 2 ? new Beat(FrameOver, 1, SmearLift + 1) : BashWindupClip.Before(left);
                case PaladinState.ShieldBash:
                    return SubState == 1f ? BashClip.Before(left) : BashRecoverClip.Before(left);

                case PaladinState.ChargeWindup:
                    if (Feint && left <= FeintTellTicks)
                        return new Beat(FrameLid, 1);
                    return _cameFrom == PaladinState.Charge && _heardTicks < SkidTicks ? new Beat(FrameSkid, 1) : ChargeWindupClip.Before(left);

                case PaladinState.Charge:
                    return _heardTicks < LaunchClip.Ticks ? LaunchClip.At(_heardTicks) : RunClip.At(_heardTicks - LaunchClip.Ticks, loop: true);

                case PaladinState.Slam when SubState == 0f:
                    return _fromAir ? ReboundClip.Before(left) : CrouchClip.Before(left);
                case PaladinState.Slam:
                    return AirPose();

                case PaladinState.WarCry:
                    return WarCryClip.Before(left);

                case PaladinState.Stagger:
                    if (_fromAir && _heardTicks < LandClip.Ticks)
                        return LandClip.At(_heardTicks);
                    return _heardTicks < ReelTicks ? new Beat(FrameReel, 1) : DazedClip.At(_heardTicks - ReelTicks, loop: true);

                default:
                    if (_fromAir && _heardTicks < LandClip.Ticks)
                        return LandClip.At(_heardTicks);
                    return _cameFrom == PaladinState.Charge && _heardTicks < BrakeTicks && OnGround ? new Beat(FrameSkid, 1) : NoPose;
            }
        }

        private Beat AirPose()
        {
            float fall = NPC.velocity.Y;
            if (_heardTicks < 4)
                return new Beat(FrameJump, 1, SmearUp);
            if (fall < -ApexSpeed)
                return new Beat(FrameJump, 1);
            return fall <= ApexSpeed ? new Beat(FrameApex, 1) : new Beat(FrameFall, 1, fall < DownSmearSpeed ? SmearDown : -1);
        }

        // Ход отсчитывается скоростью, а не тиками: иначе шаг живёт отдельно от ног и краб «плывёт»
        private int MarchFrame()
        {
            if (!OnGround)
                return NPC.velocity.Y < 0f ? FrameRise : FrameDrop;
            float speed = Math.Abs(NPC.velocity.X);
            if (speed < 0.15f)
            {
                NPC.frameCounter = 0;
                return FrameIdle + (int)((Main.GameUpdateCount + NPC.whoAmI * 7) / 14 % 2);
            }
            NPC.frameCounter += speed * 0.55;
            return FrameWalk + (int)(NPC.frameCounter / 6.0) % WalkFrames;
        }
    }
}
