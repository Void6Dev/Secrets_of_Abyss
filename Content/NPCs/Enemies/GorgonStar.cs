using System;
using System.IO;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.DataStructures;
using Terraria.GameContent;
using Terraria.GameContent.ItemDropRules;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics.Particles;
using SoADev.Common.Players;
using SoADev.Common.Systems.BlackForest;
using SoADev.Common.Utils;
using SoADev.Content.Items.Materials.MonsterDrops;
using SoADev.Content.Items.Weapons;

namespace SoADev.Content.NPCs.Enemies
{
    // Горгона: морская звезда с ветвящимися руками. Сидит в узком месте и перегораживает его руками, как сетью.
    // Свет (ForestLights) не терпит: сворачивается в клубок и пропускает. В темноте хватает того, кто задел руки, и держит.
    //   • Вырваться — дёргаться в любую сторону (GorgonGripPlayer), руки с каждым рывком расходятся.
    //   • Отпускает и от сильного удара, и от брошенного света. Фонарь самого схваченного зажат руками и не в счёт.
    //   • Свёрнутая почти не пробивается.
    internal class GorgonStar : ForestDweller
    {
        private enum Mood { Open, Curl, Hold }

        // Лист 160x160: 0–5 разматывается, 6–8 колышется, 9–11 сжимает. Сама она за спиной героя, а руки поверх него рисует GorgonGripLayer
        internal const int FrameSize = 160;
        private const int FrameCount = 12, UnfoldFrames = 6;

        private const int BaseDefense = 12, CurledDefense = 40;
        private const float CurlStep = 1f / 22f, OpenStep = 1f / 75f;
        private const int DarkTicks = 100;                   // столько темноты, чтобы снова раскрыться
        private const float GrabReach = 64f, ReadyShare = 0.8f;
        private const int SqueezeTicks = 55, SqueezeDamage = 14, MaxHoldTicks = 480;
        private const float LetGoShare = 0.12f;              // доля здоровья одним махом или в сумме за хватку
        private const float HoldEase = 0.16f;

        internal const float SelfLight = 0.42f;               // руки чуть видны и в темноте: иначе хватка кажется нечестной

        private static readonly Color SlimeColor = new(224, 132, 90);

        private Mood State => (Mood)MoodIndex;
        private ref float Held => ref NPC.ai[2];             // чей номер держит
        private ref float Openness => ref NPC.localAI[0];
        private float _hurt;                                 // только сервер

        private bool Holding => State == Mood.Hold;

        public override void SetStaticDefaults()
        {
            Main.npcFrameCount[Type] = FrameCount;
            NPCID.Sets.NPCBestiaryDrawOffset[Type] = new NPCID.Sets.NPCBestiaryDrawModifiers { Scale = 0.75f, PortraitScale = 1f };
        }

        public override void SetDefaults()
        {
            base.SetDefaults();
            NPC.width = 46;
            NPC.height = 46;
            NPC.damage = 0;
            NPC.defense = BaseDefense;
            NPC.lifeMax = 320;
            NPC.knockBackResist = 0f;
            NPC.HitSound = SoundID.NPCHit13;
            NPC.DeathSound = SoundID.NPCDeath12;
            NPC.value = 240f;
        }

        public override void ModifyNPCLoot(NPCLoot npcLoot)
        {
            npcLoot.Add(ItemDropRule.Common(ModContent.ItemType<Ichthyofang>(), 2, 1, 2));
            npcLoot.Add(ItemDropRule.Common(ModContent.ItemType<GorgonHead>(), 20));
        }

        #region Поведение

        public override void AI()
        {
            Timer++;
            NPC.velocity *= 0.85f;
            Openness = MathHelper.Clamp(Openness + (State == Mood.Curl ? -CurlStep : OpenStep), 0f, 1f);
            NPC.defense = State == Mood.Curl ? CurledDefense : BaseDefense;
            switch (State)
            {
                case Mood.Open: Spread(); break;
                case Mood.Curl: Curl(); break;
                case Mood.Hold: Hold(); break;
            }
        }

        private void Spread()
        {
            if (Decides && ForestLights.Reach(NPC.Center))
            {
                Enter((int)Mood.Curl);
                return;
            }
            if (Main.dedServ || Openness < ReadyShare)
                return;
            // Поймана ли своя рука, решает сам пойманный: у него своё положение точнее
            Player me = Main.LocalPlayer;
            if (me.dead || me.ghost || !me.wet || Vector2.Distance(me.Center, NPC.Center) > GrabReach || me.GetModPlayer<RagCloakPlayer>().Hidden
                || !me.GetModPlayer<GorgonGripPlayer>().CanBeCaught || ForestLights.Reach(NPC.Center))
                return;
            Report(true);
        }

        private void Curl()
        {
            if (Timer == 1f && !Main.dedServ)
            {
                SoundEngine.PlaySound(SoundID.NPCHit13 with { Pitch = 0.4f, Volume = 0.45f }, NPC.Center);
                for (int i = 0; i < 6; i++)
                    SoAParticles.SpawnBubble(NPC.Center + Main.rand.NextVector2Circular(40f, 40f), Main.rand.NextVector2Circular(1f, 1f), Main.rand.NextFloat(3f, 5f), SlimeColor, 40);
            }
            if (!Decides)
                return;
            if (ForestLights.Reach(NPC.Center))
                Timer = 1f;
            else if (Timer > DarkTicks)
                Enter((int)Mood.Open);
        }

        private void Hold()
        {
            Player held = Held is >= 0 and < Main.maxPlayers ? Main.player[(int)Held] : null;
            bool lost = held is not { active: true } || held.dead || Vector2.Distance(held.Center, NPC.Center) > GrabReach * 3f;
            if (Decides && (lost || Timer > MaxHoldTicks || ForestLights.Reach(NPC.Center, (int)Held)))
            {
                Enter((int)Mood.Curl);
                return;
            }
            if (lost)
                return;
            held.GetModPlayer<GorgonGripPlayer>().MarkHeld(NPC);
            if (held.whoAmI != Main.myPlayer)
                return;
            held.velocity = (NPC.Center - held.Center) * HoldEase;
            if (Timer % SqueezeTicks != 0f)
                return;
            held.Hurt(PlayerDeathReason.ByNPC(NPC.whoAmI), Main.DamageVar(SqueezeDamage), 0, cooldownCounter: ImmunityCooldownID.General, dodgeable: false, knockback: 0f);
        }

        public override bool CanHitPlayer(Player target, ref int cooldownSlot) => false;

        public override void HitEffect(NPC.HitInfo hit)
        {
            if (Holding && Decides && NPC.life > 0)
            {
                _hurt += hit.Damage;
                if (_hurt > NPC.lifeMax * LetGoShare)
                    Enter((int)Mood.Curl);
            }
            if (Main.netMode == NetmodeID.Server)
                return;
            for (int i = 0; i < (NPC.life > 0 ? 4 : 20); i++)
                Dust.NewDust(NPC.position, NPC.width, NPC.height, DustID.OrangeStainedGlass, hit.HitDirection, -0.5f, 80, default, 0.9f);
            if (NPC.life <= 0)
                BodyGores.Burst(NPC, "GorgonStar", BodyGores.GorgonStar, NPC.Center, new Vector2(FrameSize / 2f), FrameSize, false, hit);
        }

        #endregion

        #region Хватка по сети

        // Схватила героя этой машины или он вырвался
        internal void Report(bool caught)
        {
            if (Main.netMode == NetmodeID.SinglePlayer)
            {
                Apply(Main.myPlayer, caught);
                return;
            }
            // Ответ придёт с состоянием моба; до него второй раз не просимся
            if (caught)
                Main.LocalPlayer.GetModPlayer<GorgonGripPlayer>().Pause(30);
            ModPacket packet = Mod.GetPacket();
            packet.Write((byte)SoAPacketType.GorgonGrip);
            packet.Write((byte)NPC.whoAmI);
            packet.Write(caught);
            packet.Send();
        }

        internal static void Receive(BinaryReader reader, int whoAmI)
        {
            NPC npc = Main.npc[reader.ReadByte()];
            bool caught = reader.ReadBoolean();
            if (Main.netMode == NetmodeID.Server && npc.active && npc.ModNPC is GorgonStar gorgon)
                gorgon.Apply(whoAmI, caught);
        }

        private void Apply(int player, bool caught)
        {
            if (caught ? State != Mood.Open : !Holding || (int)Held != player)
                return;
            _hurt = 0f;
            if (caught)
                Held = player;
            Enter((int)(caught ? Mood.Hold : Mood.Curl));
        }

        #endregion

        #region Рисунок

        public override void FindFrame(int frameHeight)
        {
            int frame;
            if (NPC.IsABestiaryIconDummy)
                frame = 5 + (int)(Main.GameUpdateCount / 16) % 4;
            else if (Holding && Held is >= 0 and < Main.maxPlayers)
                frame = 9 + Main.player[(int)Held].GetModPlayer<GorgonGripPlayer>().GripFrame;
            else if (Openness < 1f)
                frame = Math.Min((int)(Openness * UnfoldFrames), UnfoldFrames - 1);
            else
                frame = 5 + (int)(Main.GameUpdateCount / 16 + NPC.whoAmI) % 4;
            NPC.frame = new Rectangle(0, frame * FrameSize, FrameSize, FrameSize);
        }

        public override bool PreDraw(SpriteBatch spriteBatch, Vector2 screenPos, Color drawColor)
        {
            Vector2 shake = Holding && Held is >= 0 and < Main.maxPlayers ? Main.player[(int)Held].GetModPlayer<GorgonGripPlayer>().Jerk : Vector2.Zero;
            DrawBody(spriteBatch, screenPos - shake, TextureAssets.Npc[Type].Value, Glow, NPC.frame, -1, 0f, Dim(drawColor, SelfLight, NPC.Center));
            return false;
        }

        #endregion
    }
}
