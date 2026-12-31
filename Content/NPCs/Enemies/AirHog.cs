using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.Audio;
using Terraria.GameContent;
using Terraria.GameContent.ItemDropRules;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics.Kelp;
using SoADev.Common.Graphics.Particles;
using SoADev.Common.Players;
using SoADev.Common.Systems.BlackForest;
using SoADev.Common.Utils;
using SoADev.Content.Items.Accessories;
using SoADev.Content.Items.Materials;

namespace SoADev.Content.NPCs.Enemies
{
    // Воздухан: морской дракон в лоскутах. Стоит в чаще вниз головой, прижавшись к лозе, и от лозы не отличается.
    // Подплыл — открывает глаз, разворачивается и тянет воду через трубку рта: вместе с водой к нему несёт героя,
    // а воздух из шлема уходит пузырями. Здоровья не трогает вовсе.
    //   • Вырваться можно вбок: струя узкая, а поворачивается он медленно.
    //   • Ударил — давится, бросает и уплывает прятаться к другой лозе.
    internal class AirHog : ForestDweller
    {
        private enum Mood { Hide, Suck, Move, Recoil }

        // Лист 156x112: 0–3 плывёт, 4–5 набирает, 6–7 тянет, 8 отшатнулся. Лист лозы 68x160: 0–3 качается, 4–5 просыпается
        private const int FrameCount = 9, FrameW = 156, FrameH = 112, SwimFrameTicks = 8;
        private const int KelpFrames = 6, KelpW = 68, KelpH = 160;
        private static readonly Vector2 Snout = new(-76f, -8f);

        private const float NoticeRange = 215f;
        private const int WakeTicks = 26, DrawInTicks = 26, SuckTicks = 175;
        private const float SuckRange = 330f, SuckHalf = 0.42f, AimTurn = 0.022f;
        private const float PullFar = 0.14f, PullNear = 0.22f;
        private const float HoldRange = 64f, HoldGap = 12f, HoldStep = 0.1f, HoldEase = 0.22f;  // у рыла держит, а не протаскивает насквозь
        private const float AimFreeze = 70f;                 // ближе трубкой уже не водит
        private const int AirTicks = 3, AirFar = 1, AirNear = 2, AirLeft = 24;     // у самого рыла уходит вдвое быстрее
        private const float MoveSpeed = 7.5f, StemMin = 260f, StemMax = 1100f, ArriveRange = 20f;
        private const int MoveTicks = 520, RecoilTicks = 26;

        private const float SelfLight = 0.5f;                // раскрылся — виден целиком, а не одни огоньки

        private static readonly Color AirColor = new(190, 235, 255), WaterColor = new(150, 205, 210);
        private static Asset<Texture2D> _kelp, _kelpGlow;

        private Mood State => (Mood)MoodIndex;

        // Плывёт к новой лозе: X, Y её середины. Тянет: Aim — куда смотрит трубка
        private ref float Aim => ref NPC.ai[2];
        private Vector2 Goal
        {
            get => new(NPC.ai[2], NPC.ai[3]);
            set => (NPC.ai[2], NPC.ai[3]) = (value.X, value.Y);
        }

        private bool AsKelp => State == Mood.Hide || State == Mood.Suck && Timer < WakeTicks;

        private bool Pulls => State == Mood.Suck && Timer > WakeTicks + DrawInTicks;

        public override bool BodyHidden => State == Mood.Hide;

        public override void SetStaticDefaults()
        {
            Main.npcFrameCount[Type] = FrameCount;
            if (Main.dedServ)
                return;
            _kelp = ModContent.Request<Texture2D>(Texture + "_Kelp");
            _kelpGlow = ModContent.Request<Texture2D>(Texture + "_Kelp_Glow");
        }

        public override void Unload() => _kelp = _kelpGlow = null;

        public override void SetDefaults()
        {
            base.SetDefaults();
            NPC.width = 44;
            NPC.height = 56;
            NPC.damage = 0;
            NPC.defense = 8;
            NPC.lifeMax = 240;
            NPC.knockBackResist = 0.5f;
            NPC.HitSound = SoundID.NPCHit1 with { Pitch = 0.2f };
            NPC.DeathSound = SoundID.NPCDeath1 with { Pitch = 0.3f };
            NPC.value = 200f;
        }

        public override void ModifyNPCLoot(NPCLoot npcLoot)
        {
            npcLoot.Add(ItemDropRule.Common(ModContent.ItemType<BlueEyedBerry>(), 1, 1, 3));
            npcLoot.Add(ItemDropRule.Common(ModContent.ItemType<RagCloak>(), 20));
        }

        #region Поведение

        public override void AI()
        {
            Timer++;
            switch (State)
            {
                case Mood.Hide: Hide(); break;
                case Mood.Suck: Suck(); break;
                case Mood.Move: Move(); break;
                case Mood.Recoil: Recoil(); break;
            }
            if (NPC.direction == 0)
                NPC.direction = 1;
            NPC.spriteDirection = NPC.direction;
        }

        private void Hide()
        {
            NPC.velocity *= 0.8f;
            NPC.rotation = 0f;
            if (!Decides || Timer < 60f || FindPrey(NoticeRange) is not { } prey)
                return;
            Aim = (prey.Center - NPC.Center).ToRotation();
            Enter((int)Mood.Suck);
        }

        private void Suck()
        {
            NPC.velocity *= 0.88f;
            Player prey = Target;
            if (Decides && (prey == null || prey.GetModPlayer<RagCloakPlayer>().Hidden || Timer > WakeTicks + DrawInTicks + SuckTicks
                || Vector2.Distance(prey.Center, NPC.Center) > SuckRange * 1.5f))
            {
                GoHide();
                return;
            }
            if (prey == null)
                return;

            float want = (prey.Center - NPC.Center).ToRotation();
            if (Vector2.Distance(prey.Center, NPC.Center) > AimFreeze)
                Aim = MathHelper.WrapAngle(Aim + MathHelper.Clamp(MathHelper.WrapAngle(want - Aim), -AimTurn, AimTurn));
            Face(Aim, 0.2f);
            if (Main.dedServ || Timer < WakeTicks)
                return;
            if (Timer == WakeTicks)
                SoundEngine.PlaySound(SoundID.Grass with { Pitch = -0.4f, Volume = 0.8f }, NPC.Center);
            if (!Pulls)
                return;
            if (Timer % 22f == 0f)
                SoundEngine.PlaySound(SoundID.Item85 with { Pitch = -0.8f, Volume = 0.55f, MaxInstances = 2 }, NPC.Center);
            Vector2 mouth = Mouth;
            DrawWater(mouth);
            if (!Main.LocalPlayer.dead)
                Drain(Main.LocalPlayer, mouth);
        }

        private Vector2 Mouth => BodyPoint(Snout, NPC.direction, NPC.rotation);

        // Каждый считает себя сам: и ход, и дыхание ведёт клиент героя
        private void Drain(Player player, Vector2 mouth)
        {
            Vector2 to = mouth - player.Center;
            float away = to.Length();
            if (away > SuckRange || !player.wet || Math.Abs(MathHelper.WrapAngle((-to).ToRotation() - Aim)) > SuckHalf + 20f / Math.Max(away, 20f)
                || !Collision.CanHitLine(player.Center, 1, 1, NPC.Center, 1, 1))
                return;
            float near = 1f - away / SuckRange;
            if (away < HoldRange)
                player.velocity = Vector2.Lerp(player.velocity, (to + Aim.ToRotationVector2() * HoldGap) * HoldStep, HoldEase);
            else
                player.velocity += to / away * MathHelper.Lerp(PullFar, PullNear, near);
            if (Timer % AirTicks != 0f)
                return;
            int gulp = near > 0.75f ? AirNear : AirFar;
            if (player.breath > AirLeft)
                player.breath = Math.Max(AirLeft, player.breath - gulp);
            for (int i = 0; i < gulp; i++)
            {
                Vector2 helmet = player.Top + new Vector2(player.direction * 6f, 8f) + Main.rand.NextVector2Circular(4f, 4f);
                SoAParticles.SpawnBubble(helmet, (mouth - helmet) * 0.028f, Main.rand.NextFloat(3f, 6f), AirColor, 40);
            }
        }

        // Струя видна: муть и мелкие пузыри сходятся к трубке
        private void DrawWater(Vector2 mouth)
        {
            if (Timer % 2f != 0f)
                return;
            float reach = Main.rand.NextFloat(90f, SuckRange);
            Vector2 from = mouth + (Aim + Main.rand.NextFloat(-SuckHalf, SuckHalf)).ToRotationVector2() * reach;
            if (!Collision.CanHitLine(from, 1, 1, NPC.Center, 1, 1))
                return;
            int life = 26;
            SoAParticles.SpawnStreak(from, (mouth - from) / life * 1.2f, WaterColor * 0.8f, 2f, 0f, life, 2.6f);
        }

        // К другой лозе, подальше от героя. Нет такой — прячется тут же
        private void GoHide()
        {
            Vector2 from = Target?.Center ?? NPC.Center;
            Goal = ForestLife.TryFindStem(NPC.Center, StemMin, StemMax, out Vector2 stem, at => Vector2.Distance(at, from) > StemMin) ? stem : NPC.Center;
            Enter((int)Mood.Move);
        }

        private void Move()
        {
            Vector2 to = Goal - NPC.Center;
            Swim(to.SafeNormalize(Vector2.Zero) * Math.Min(MoveSpeed, 1f + to.Length() * 0.08f), 16f);
            if (NPC.velocity.LengthSquared() > 1f)
                Face(NPC.velocity.ToRotation(), 0.12f);
            if (!Decides || to.Length() > ArriveRange && Timer < MoveTicks)
                return;
            // Не доплыл — ищет лозу поближе
            if (to.Length() > ArriveRange && ForestLife.TryFindStem(NPC.Center, 0f, StemMin * 1.5f, out Vector2 stem))
            {
                Goal = stem;
                Enter((int)Mood.Move);
                return;
            }
            Enter((int)Mood.Hide);
        }

        private void Recoil()
        {
            if (Timer == 1f)
            {
                Vector2 away = (NPC.Center - (Target?.Center ?? NPC.Center - Vector2.UnitY)).SafeNormalize(-Vector2.UnitY);
                NPC.velocity = away * 9f;
                if (!Main.dedServ)
                    for (int i = 0; i < 16; i++)
                        SoAParticles.SpawnBubble(Mouth, Main.rand.NextVector2Circular(3f, 3f), Main.rand.NextFloat(3f, 7f), AirColor);
            }
            NPC.velocity *= 0.95f;
            NPC.rotation *= 0.9f;
            if (Decides && Timer > RecoilTicks)
                GoHide();
        }

        private void Face(float angle, float share)
        {
            if (Math.Abs(MathF.Cos(angle)) > 0.15f)
                NPC.direction = MathF.Cos(angle) > 0f ? 1 : -1;
            float turn = MathHelper.Clamp(TurnFor(angle, NPC.direction), -0.9f, 0.9f);
            NPC.rotation += MathHelper.WrapAngle(turn - NPC.rotation) * share;
        }

        public override void HitEffect(NPC.HitInfo hit)
        {
            if (NPC.life > 0 && State is Mood.Hide or Mood.Suck)
            {
                FindPrey(SuckRange * 3f, false);
                Enter((int)Mood.Recoil);
            }
            if (Main.netMode == NetmodeID.Server)
                return;
            for (int i = 0; i < (NPC.life > 0 ? 5 : 22); i++)
                Dust.NewDust(NPC.position, NPC.width, NPC.height, i % 3 == 0 ? DustID.Blood : DustID.JungleGrass, hit.HitDirection * 1.5f, -1f, 40);
            if (NPC.life <= 0)
                BodyGores.Burst(NPC, "AirHog", BodyGores.AirHog, NPC.Center, new Vector2(FrameW, FrameH) / 2f, FrameW, NPC.spriteDirection > 0, hit, NPC.rotation);
        }

        public override bool CanHitPlayer(Player target, ref int cooldownSlot) => false;

        #endregion

        #region Рисунок

        public override void FindFrame(int frameHeight)
        {
            int swim = (int)(Main.GameUpdateCount / SwimFrameTicks + NPC.whoAmI) % 4;
            int frame = State switch
            {
                Mood.Recoil => 8,
                Mood.Suck when Pulls => 6 + (int)(Timer / 6f) % 2,
                Mood.Suck => Timer < WakeTicks + DrawInTicks / 2f ? 4 : 5,
                _ => swim,
            };
            NPC.frame = new Rectangle(0, frame * FrameH, FrameW, FrameH);
        }

        public override bool PreDraw(SpriteBatch spriteBatch, Vector2 screenPos, Color drawColor)
        {
            if (!NPC.IsABestiaryIconDummy && AsKelp)
            {
                // Лоза сама тлеет, и спрятавшийся среди неё чёрным не бывает
                int wake = State == Mood.Suck ? 4 + (Timer > WakeTicks / 2f ? 1 : 0) : (int)(Main.GameUpdateCount / 14 + NPC.whoAmI) % 4;
                var frame = new Rectangle(0, wake * KelpH, KelpW, KelpH);
                DrawBody(spriteBatch, screenPos, _kelp.Value, _kelpGlow.Value, frame, NPC.whoAmI % 2 == 0 ? 1 : -1, 0f,
                    KelpForestRenderer.ClothLight(NPC.Center, drawColor));
                return false;
            }
            int side = NPC.IsABestiaryIconDummy ? -1 : NPC.spriteDirection;
            DrawBody(spriteBatch, screenPos, TextureAssets.Npc[Type].Value, Glow, NPC.frame, side, NPC.rotation,
                NPC.IsABestiaryIconDummy ? drawColor : Dim(KelpForestRenderer.ClothLight(NPC.Center, drawColor), SelfLight, NPC.Center));
            return false;
        }

        #endregion
    }
}
