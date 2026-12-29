using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Audio;
using Terraria.DataStructures;
using Terraria.ID;

namespace SoADev.Content.NPCs.Bosses.KingCrab
{
    // УДАРЫ КЛЕШНЁЙ: рывок (ClawSweep) и захлоп (CrushingGrip).
    //
    // Раньше обе атаки до самого выпада доворачивались за игроком, выбирались только когда игрок
    // уже в досягаемости, и ранила их вся туша 260×200 — вблизи увернуться было нечем: из полосы
    // не выйти, за спину не зайти, тушу не перепрыгнуть. А сама клешня, которая щёлкает у лица,
    // не ранила вовсе.
    //
    // Теперь:
    //   • ФИКСАЦИЯ. На CommitShare изготовки король перестаёт доворачиваться — щелчок упора,
    //     зона из полупрозрачной становится сплошной. После этого направление и цель известны;
    //   • РАНИТ ОРУЖИЕ, А НЕ ТУША. На рывке и выпаде туша проходит сквозь игрока безвредно;
    //     ранит хитбокс клешни: в рывке — низкая клешня у грунта (перепрыгивается обычным
    //     прыжком), в захлопе — пинцер, который щёлкает ровно туда, где игрок стоял в момент
    //     фиксации (уклонение — уйти с места).
    // Хитбокс клешни детерминирован (позиция NPC, направление, Timer) — одинаков на всех машинах;
    // попадание считает клиент самого игрока, как и ванильное касание.
    public partial class King_crab
    {
        private const float StrikeCommitShare = 0.35f;  // доля изготовки, оставшаяся на момент фиксации

        // Рывок: клешня ведёт по грунту перед тушей
        private const float SweepClawNear = 140f;   // от центра туши вперёд
        private const float SweepClawFar = 260f;
        private const int SweepClawHeight = 80;     // ниже прыжка без аксессуаров (~106 px)
        private const int SweepWaveTravelTicks = 120; // вал за рывком гаснет, а не катится 1920 px

        // Захлоп: пинцер на вытянутой руке
        private const float GripReach = 220f;       // центр пинцера от центра туши
        private const int GripPincerWidth = 140;
        private const int GripPincerHeight = 120;   // от грунта: стоящего и подпрыгнувшего достаёт
        private const float GripSnapWindow = 6f;    // последние тики выпада (по Timer) пинцер ранит
        private const float GripLungeMin = 0f;
        private const float GripLungeMax = 288f;    // = GripLungeSpeed * GripLungeTicks

        private bool SweepCommitted => State == CrabState.ClawSweep && SubState == 0f
                                       && Timer <= ClawSweepWindupTicks * StrikeCommitShare;
        private bool GripCommitted => State == CrabState.CrushingGrip && SubState == 0f
                                      && Timer <= GripWindupTicks * StrikeCommitShare;

        // Изготовка: до фиксации доворачивается, на фиксации — щелчок упора.
        // Захлоп запоминает, куда щёлкнет: X игрока в этот миг (StateData)
        private void StrikeWindupFacing(Player target, float windupTicks)
        {
            float commit = windupTicks * StrikeCommitShare;
            if (Timer > commit)
            {
                FaceTarget(target);
                return;
            }
            if (!TimerPassed(commit))
                return;

            if (State == CrabState.CrushingGrip)
                StateData = target.Center.X;
            NPC.netUpdate = true;
            // Захлоп — свой сигнал: перламутровая вспышка и звук (King_crab.Grip.cs)
            if (State == CrabState.CrushingGrip && !_swimming)
            {
                StartGripSignal();
                return;
            }
            if (!Main.dedServ)
            {
                SoundEngine.PlaySound(CrabSounds.KingClawSnap with { Pitch = -0.5f, Volume = 0.6f }, NPC.Center);
                ScreenPunch(1.5f, 6, new Vector2(-NPC.spriteDirection, 0f));
            }
        }

        // Скорость выпада: пинцер к концу выпада приходит в запомненную точку
        private float GripLungeVelocityX()
        {
            float snapX = StateData != 0f ? StateData : Main.player[NPC.target].Center.X;
            float dist = MathHelper.Clamp(Math.Abs(snapX - NPC.Center.X) - GripReach, GripLungeMin, GripLungeMax);
            return NPC.spriteDirection * dist / GripLungeTicks * _actionTempo;
        }

        private Vector2 GripPincerCenter()
        {
            if (_swimming && NPC.velocity.LengthSquared() > 1f)
                return NPC.Center + NPC.velocity.SafeNormalize(Vector2.UnitX) * GripReach;
            return new Vector2(NPC.Center.X + NPC.spriteDirection * GripReach, NPC.Bottom.Y - GripPincerHeight / 2f);
        }

        // Хитбокс клешни в этом тике. false — клешня сейчас не ранит
        private bool ClawStrikeHitbox(out Rectangle box)
        {
            box = default;
            int dir = NPC.spriteDirection;
            if (State == CrabState.ClawSweep && SubState == 1f)
            {
                float a = NPC.Center.X + dir * SweepClawNear;
                float b = NPC.Center.X + dir * SweepClawFar;
                box = new Rectangle((int)Math.Min(a, b), (int)NPC.Bottom.Y - SweepClawHeight,
                    (int)Math.Abs(b - a), SweepClawHeight);
                return true;
            }
            if (State == CrabState.CrushingGrip && SubState == 1f && Timer <= GripSnapWindow)
            {
                Vector2 c = GripPincerCenter();
                box = new Rectangle((int)(c.X - GripPincerWidth / 2f), (int)(c.Y - GripPincerHeight / 2f),
                    GripPincerWidth, GripPincerHeight);
                return true;
            }
            return CrownHandHitbox(out box); // атаки за корону (King_crab.CrownSnatch.cs)
        }

        // Туша на рывке и выпаде безвредна — ранит клешня (ClawStrikeTick)
        private bool BodyHarmless => (State == CrabState.ClawSweep || State == CrabState.CrushingGrip) && SubState == 1f
            || InGripCatchStage; // держит игрока у самой туши: касание не должно добивать зажатого

        public override bool CanHitPlayer(Player target, ref int cooldownSlot) => !BodyHarmless;

        // Попадание клешнёй по игроку этой машины. Зовётся из AI: на сервере игроков не бьём —
        // касание, как и ванильное, считает клиент самого игрока
        private void ClawStrikeTick()
        {
            if (Main.dedServ || !ClawStrikeHitbox(out Rectangle box))
                return;
            Player me = Main.LocalPlayer;
            if (!me.active || me.dead || !box.Intersects(me.Hitbox))
                return;
            // Пинцер хватает, а не ранит: урон придёт ударом об землю. Неуязвимость
            // после чужого удара хвату не мешает — иначе захлоп «проходил бы сквозь» игрока
            if (State == CrabState.CrushingGrip && TryGripCatch(me))
                return;
            // Хватка ищет корону: носителя втягивает в схватку, остальных не трогает
            if (State == CrabState.CrownSnatch)
            {
                if (WearsCrown(me))
                    TryBeginClash(me);
                return;
            }
            if (me.immune)
                return;

            int damage = State switch
            {
                CrabState.ClawSweep => ClawSweepContactDamage,
                CrabState.CrownSwipes => SwipeDamage,
                CrabState.CrownPounce => PounceDamage,
                _ => GripContactDamage,
            };
            int hitDir = Math.Sign(me.Center.X - NPC.Center.X);
            me.Hurt(PlayerDeathReason.ByNPC(NPC.whoAmI), NPC.GetAttackDamage_ScaledByStrength(damage),
                hitDir == 0 ? NPC.spriteDirection : hitDir);
            ReportAttackLanded();
        }
    }
}
