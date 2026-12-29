using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Audio;
using Terraria.ID;

namespace SoADev.Content.NPCs.Bosses.KingCrab
{
    // ВСТУПЛЕНИЕ: ХВАТ И БРОСОК (на каждом призыве, и коротком тоже). Призвали прямо на годной суше —
    // после жемчужины король не демонстрирует клешни, а идёт к тому, кто его позвал, хватает его клешнёй, держит перед мордой
    // и отшвыривает на дистанцию боя. Урона нет: это знакомство, а не удар. Потом — рёв с именем.
    // При переносе на сушу хватала клешня у алтаря (CrabSummonFx, фаза Snatch), второй раз не хватает.
    //
    // Решение «хватать ли» принимает сервер на спавне (_introToss, шлётся). Положение игрока
    // меняет только его собственный клиент (HoldPlayer, ShovePlayer).
    public partial class King_crab
    {
        private const float IntroSubTossReach = 2.92f; // идёт к игроку
        private const float IntroSubTossHold = 2.95f;  // держит в клешне
        private const float IntroSubTossAfter = 2.97f; // бросил, провожает взглядом

        private const int IntroTossReachMaxTicks = 150; // не дошёл за это время — хватает, где стоит
        private const float IntroTossGrabRangeX = 190f; // с такого расстояния по X дотягивается
        private const float IntroTossWalkSpeed = 6.5f;
        private const int IntroTossHoldTicks = RageGrabHoldTicks; // = длина клипа rage_grab
        private const int IntroTossAfterTicks = 34;
        private const float IntroTossSpeedX = 15f;      // бросок: вперёд и вверх по дуге
        private const float IntroTossLift = 9f;

        private bool _introToss; // шлётся

        // Цель хватает клешня, если она рядом; иначе (игрок улетел, умер) — сразу к рёву
        private void BeginToss(Player target)
        {
            if (!target.active || target.dead)
            {
                EnterSubState(IntroSubRoar, RoarWindupTicks);
                return;
            }
            EnterSubState(IntroSubTossReach, IntroTossReachMaxTicks);
        }

        private void IntroTossReach(Player target)
        {
            ApplyGravity();
            FaceTarget(target);
            float dx = target.Center.X - NPC.Center.X;
            bool inReach = Math.Abs(dx) <= IntroTossGrabRangeX && Math.Abs(target.Center.Y - NPC.Center.Y) < 220f;
            if (inReach || Timer <= 0f)
            {
                Brake();
                NPC.velocity.X = 0f;
                SoundEngine.PlaySound(CrabSounds.KingClawSwing with { Pitch = -0.3f }, NPC.Center);
                EnterSubState(IntroSubTossHold, IntroTossHoldTicks);
                return;
            }
            int dir = Math.Sign(dx);
            NPC.velocity.X = MathHelper.Clamp(NPC.velocity.X + dir * 0.5f, -IntroTossWalkSpeed, IntroTossWalkSpeed);
        }

        private void IntroTossHold(Player target)
        {
            ApplyGravity();
            Brake();

            Vector2 grip = FacingToWorld(new Vector2(RageGrabHoldX, RageGrabHoldY));
            if (target.active && !target.dead)
                HoldPlayer(target, grip);
            if (EveryTicks(6))
                ScreenRumble(1.4f);

            if (Timer > 0f)
                return;

            // Бросок от себя: туда, куда смотрит морда — игрок уже перед ней
            int dir = NPC.spriteDirection == 0 ? 1 : NPC.spriteDirection;
            if (target.active && !target.dead)
                ShovePlayer(target, new Vector2(dir * IntroTossSpeedX, -IntroTossLift));
            SoundEngine.PlaySound(CrabSounds.KingClawSwing with { Pitch = -0.45f }, NPC.Center);
            ScreenPunch(6f, 18, new Vector2(dir, -0.4f));
            if (!Main.dedServ)
            {
                TriggerImpactRing(grip, 220f, 20f, 0.8f);
                PlayClip("rage_throw", once: true);
                HitStop(6);
            }
            EnterSubState(IntroSubTossAfter, IntroTossAfterTicks);
        }

        private void IntroTossAfter(Player target)
        {
            ApplyGravity();
            Brake();
            if (Timer > 0f)
                return;
            FaceTarget(target);
            EnterSubState(IntroSubRoar, RoarWindupTicks);
        }

        private string IntroTossClip() => SubState switch
        {
            IntroSubTossReach => Math.Abs(NPC.velocity.X) > 0.5f ? "walk" : "proud",
            IntroSubTossHold => "rage_grab",
            _ => "proud",
        };

        private bool InIntroToss => State == CrabState.Intro
            && SubState is IntroSubTossReach or IntroSubTossHold or IntroSubTossAfter;
    }
}
