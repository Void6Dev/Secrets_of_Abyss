using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.GameContent;
using Terraria.GameContent.ItemDropRules;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics.Particles;
using SoADev.Common.Systems;
using SoADev.Common.Systems.BlackForest;
using SoADev.Common.Utils;
using SoADev.Content.Items.Accessories;
using SoADev.Content.Items.Materials.MonsterDrops;
using SoADev.Content.Items.Weapons;

namespace SoADev.Content.NPCs.Enemies
{
    // Обманка: удильщик Чёрного леса. Приманка — пузырь воздуха, точь-в-точь как у пузырницы (AirBubbles). В темноте видно
    // только его: тело чёрное и не светится. Настоящий пузырь всплывает, этот висит на месте.
    //   • Сунулся дышать — пузырь схлопывается, и пасть бьёт в упор. Укус отнимает и здоровье, и воздух.
    //   • Раскрытая охотится в открытую: подплывает, долго разевает пасть и бросается по прямой. Прицел заперт до броска.
    //   • Устав, уходит в темноту и там снова вешает пузырь.
    // Бьёт только зубами и только в броске: само тело безвредно
    internal class Fibber : ForestDweller, IBubbleDecoy
    {
        private enum Mood { Lure, Lunge, Rest, Stalk, Slip }

        // Лист 112x84 на кадр: 0–3 висит, 4–6 пасть раскрывается, 7–8 захлопывается
        private const int FrameCount = 9, FrameW = 112, FrameH = 84, SwimFrameTicks = 9;

        private const int ContactDamage = 34;
        private const int AirBite = 60, AirLeft = 30;         // воздух: сколько отнимает и сколько всегда оставит

        // ---------- Пузырь ----------
        private const float BubbleReach = 22f;
        private const int BubbleTicks = 90, PopTicks = 15;
        private static readonly Vector2 BubbleAt = new(-76f, -36f), RodRoot = new(-20f, -26f), LimpAt = new(-58f, 2f);
        private static readonly Vector3 BubbleLight = new(0.05f, 0.12f, 0.15f);
        private const float TurnRange = 620f;                 // при ком-то ближе не разворачивается: прыгнувший пузырь выдал бы её

        // ---------- Бросок ----------
        private const int AmbushWindup = 8, OpenWindup = 38, LockTicks = 8;
        private const float LungeSpeed = 18f, LungeDrag = 0.93f;
        private const int BiteTicks = 15, LungeTicks = 34;

        // ---------- Охота ----------
        private const float StrikeRange = 165f, StalkSpeed = 6.2f, SlipSpeed = 8f, HuntRange = 460f, BumpRange = 74f;
        private const int RestTicks = 65, StalkTicks = 260, SlipTicks = 200, LungesPerHunt = 3;

        private static readonly Color RodColor = new(0x9c, 0x5a, 0x84), KnotColor = new(0xf0, 0xbc, 0xa0);
        private static readonly Color BubbleColor = new(190, 235, 255);

        private Mood State => (Mood)MoodIndex;
        private ref float Windup => ref NPC.ai[2];
        private ref float Aim => ref NPC.ai[3];
        private ref float Growth => ref NPC.localAI[0];
        private ref float Pop => ref NPC.localAI[1];
        private ref float Lunges => ref NPC.localAI[2];       // только сервер
        private bool _bit;

        private bool Biting => State == Mood.Lunge && Timer >= Windup && Timer < Windup + BiteTicks;

        private Vector2 Bubble => BodyPoint(BubbleAt, NPC.direction, 0f) + new Vector2(MathF.Sin(Main.GameUpdateCount * 0.03f + NPC.whoAmI) * 2f, 0f);

        public override bool BodyHidden => State == Mood.Lure && NPC.life == NPC.lifeMax;

        public override void SetStaticDefaults()
        {
            Main.npcFrameCount[Type] = FrameCount;
            NPCID.Sets.NPCBestiaryDrawOffset[Type] = new NPCID.Sets.NPCBestiaryDrawModifiers { Position = new Vector2(8f, 0f) };
        }

        public override void SetDefaults()
        {
            base.SetDefaults();
            NPC.width = 58;
            NPC.height = 46;
            NPC.damage = ContactDamage;
            NPC.defense = 12;
            NPC.lifeMax = 280;
            NPC.knockBackResist = 0.25f;
            NPC.HitSound = SoundID.NPCHit1 with { Pitch = -0.3f };
            NPC.DeathSound = SoundID.NPCDeath1 with { Pitch = -0.4f };
            NPC.value = 220f;
        }

        public override void ModifyNPCLoot(NPCLoot npcLoot)
        {
            npcLoot.Add(ItemDropRule.Common(ModContent.ItemType<Ichthyofang>(), 2, 1, 3));
            npcLoot.Add(ItemDropRule.Common(ModContent.ItemType<FalseBubble>(), 20));
        }

        #region Поведение

        public override void AI()
        {
            Timer++;
            if (NPC.direction == 0)
                NPC.direction = 1;
            switch (State)
            {
                case Mood.Lure: Lure(); break;
                case Mood.Lunge: Lunge(); break;
                case Mood.Rest: Rest(); break;
                case Mood.Stalk: Stalk(); break;
                case Mood.Slip: Slip(); break;
            }
            NPC.spriteDirection = NPC.direction;
            TickBubble();
        }

        private void Lure()
        {
            NPC.velocity *= 0.9f;
            NPC.rotation *= 0.85f;
            _bit = false;
            Growth = Math.Min(1f, Growth + 1f / BubbleTicks);
            if (!Decides)
                return;

            Lunges = 0f;
            Player near = FindPrey(TurnRange);
            if (near == null)
            {
                if (Timer % 120f == 0f && Main.rand.NextBool(3))
                {
                    NPC.direction = -NPC.direction;
                    NPC.netUpdate = true;
                }
                return;
            }
            Vector2 bubble = Bubble;
            bool sips = Growth >= 1f && Vector2.Distance(bubble, near.Hitbox.ClosestPointInRect(bubble)) < BubbleReach;
            if (sips)
                Strike(near, AmbushWindup);
            else if (Vector2.Distance(near.Center, NPC.Center) < BumpRange)
                Strike(near, OpenWindup);
        }

        private void Strike(Player prey, int windup)
        {
            Windup = windup;
            Aim = (prey.Center - NPC.Center).ToRotation();
            Lunges++;
            Enter((int)Mood.Lunge);
        }

        private void Lunge()
        {
            if (Growth > 0f)
                Burst();
            if (Timer == 1f)
                _bit = false;
            if (Timer < Windup)
            {
                NPC.velocity *= 0.86f;
                if (Timer < Windup - LockTicks && Target is { } prey)
                {
                    Vector2 way = SeaHunting.Lead(prey, 8f, 44f) - NPC.Center;
                    Aim = way.ToRotation();
                }
                // Чуть подаётся назад перед самым броском
                if (Timer > Windup - LockTicks)
                    NPC.velocity -= Aim.ToRotationVector2() * 0.5f;
                Face(Aim, 0.3f);
                return;
            }
            if (Timer == Windup)
            {
                NPC.velocity = Aim.ToRotationVector2() * LungeSpeed;
                SoundEngine.PlaySound(SoundID.Item1 with { Pitch = -0.7f, Volume = 0.9f }, NPC.Center);
                SoundEngine.PlaySound(SoundID.NPCHit2 with { Pitch = -0.55f, Volume = 0.7f }, NPC.Center);
            }
            NPC.velocity *= LungeDrag;
            Face(Aim, 0.5f);
            if (Timer > Windup + LungeTicks)
                Enter((int)Mood.Rest);
        }

        private void Rest()
        {
            Player prey = Target;
            Vector2 away = prey == null ? new Vector2(NPC.direction, 0f) : (NPC.Center - prey.Center).SafeNormalize(-Vector2.UnitY);
            Swim(away * 3.4f, 24f);
            NPC.rotation *= 0.9f;
            if (!Decides || Timer < RestTicks)
                return;
            Enter((int)(Lunges < LungesPerHunt && FindPrey(HuntRange) != null ? Mood.Stalk : Mood.Slip));
        }

        private void Stalk()
        {
            Player prey = Target;
            if (Decides && (prey == null || Timer > StalkTicks || FindPrey(HuntRange * 1.3f, false) == null))
            {
                Enter((int)Mood.Slip);
                return;
            }
            if (prey == null)
                return;
            Vector2 to = prey.Center - NPC.Center;
            // Заходит сбоку, а не лоб в лоб
            Vector2 side = to.SafeNormalize(Vector2.UnitX).RotatedBy(MathHelper.PiOver2 * (NPC.whoAmI % 2 == 0 ? 1f : -1f)) * 0.35f;
            Swim((to.SafeNormalize(Vector2.Zero) + side) * StalkSpeed, 26f);
            Face(NPC.velocity.ToRotation(), 0.12f);
            if (Decides && Timer > 30f && to.Length() < StrikeRange && FindPrey(StrikeRange) != null)
                Strike(prey, OpenWindup);
        }

        // Уходит с глаз, чтобы повесить пузырь на новом месте
        private void Slip()
        {
            Player prey = Target;
            if (prey != null)
                Swim((NPC.Center - prey.Center).SafeNormalize(-Vector2.UnitY) * SlipSpeed, 20f);
            Face(NPC.velocity.ToRotation(), 0.12f);
            if (Decides && Timer > SlipTicks && (FindPrey(HuntRange) == null || Timer > SlipTicks * 2f))
                Enter((int)Mood.Lure);
        }

        private void Face(float angle, float share)
        {
            if (Math.Abs(MathF.Cos(angle)) > 0.12f)
                NPC.direction = MathF.Cos(angle) > 0f ? 1 : -1;
            float turn = MathHelper.Clamp(TurnFor(angle, NPC.direction), -0.95f, 0.95f);
            NPC.rotation += MathHelper.WrapAngle(turn - NPC.rotation) * share;
        }

        public override bool CanHitPlayer(Player target, ref int cooldownSlot) => Biting;

        // Идёт у самого укушенного: дыхание ведёт его клиент
        public override void OnHitPlayer(Player target, Player.HurtInfo hurtInfo)
        {
            _bit = true;
            if (target.breath > AirLeft)
                target.breath = Math.Max(AirLeft, target.breath - AirBite);
            for (int i = 0; i < 14; i++)
                SoAParticles.SpawnBubble(target.Top + new Vector2(0f, 8f), Main.rand.NextVector2Circular(3f, 2f) - Vector2.UnitY, Main.rand.NextFloat(3f, 7f), BubbleColor);
        }

        // Спугнули издалека — пузырь больше не нужен
        public override void HitEffect(NPC.HitInfo hit)
        {
            if (State == Mood.Lure && NPC.life > 0 && Decides)
            {
                Player prey = FindPrey(HuntRange * 1.6f, false);
                Enter((int)(prey != null ? Mood.Stalk : Mood.Slip));
            }
            if (Main.netMode == NetmodeID.Server)
                return;
            for (int i = 0; i < (NPC.life > 0 ? 4 : 18); i++)
                Dust.NewDust(NPC.position, NPC.width, NPC.height, DustID.Blood, hit.HitDirection * 1.5f, -1f, 60);
            if (NPC.life > 0)
                return;
            if (Growth > 0f)
                Burst();
            BodyGores.Burst(NPC, "Fibber", BodyGores.Fibber, NPC.Center, new Vector2(FrameW, FrameH) / 2f, FrameW, NPC.spriteDirection > 0, hit, NPC.rotation);
        }

        #endregion

        #region Пузырь

        private void TickBubble()
        {
            if (Pop > 0f && ++Pop > PopTicks)
                Pop = 0f;
            if (Growth <= 0f || Main.dedServ)
                return;
            Lighting.AddLight(Bubble, BubbleLight * Growth);
        }

        private void Burst()
        {
            Growth = 0f;
            Pop = 1f;
            if (Main.dedServ)
                return;
            Vector2 at = Bubble;
            // Лопается внутрь: воздуха в нём не было
            SoundEngine.PlaySound(SoundID.Item54 with { Pitch = -0.9f, Volume = 0.8f }, at);
            for (int i = 0; i < 12; i++)
            {
                Vector2 way = Main.rand.NextVector2CircularEdge(1f, 1f);
                SoAParticles.SpawnBubble(at + way * 26f, -way * Main.rand.NextFloat(1f, 2.4f), Main.rand.NextFloat(3f, 6f), BubbleColor, 30);
            }
        }

        public bool TryGetBubble(out Vector2 center, out float growth, out int pop)
        {
            (center, growth, pop) = (Bubble, Growth, (int)Pop);
            return Growth > 0f || Pop > 0f;
        }

        #endregion

        #region Рисунок

        public override void FindFrame(int frameHeight)
        {
            int frame = (int)(Main.GameUpdateCount / SwimFrameTicks + NPC.whoAmI) % 4;
            if (State == Mood.Lunge)
            {
                float open = Timer / Math.Max(1f, Windup);
                frame = Timer < Windup ? 4 + Math.Min((int)(open * 3f), 2) : _bit || Timer > Windup + BiteTicks ? 8 : Timer > Windup + BiteTicks - 5f ? 7 : 6;
            }
            NPC.frame = new Rectangle(0, frame * FrameH, FrameW, FrameH);
        }

        public override bool PreDraw(SpriteBatch spriteBatch, Vector2 screenPos, Color drawColor)
        {
            int side = NPC.IsABestiaryIconDummy ? -1 : NPC.spriteDirection;
            DrawRod(spriteBatch, screenPos, side, drawColor);
            DrawBody(spriteBatch, screenPos, TextureAssets.Npc[Type].Value, Glow, NPC.frame, side, NPC.rotation, drawColor);
            return false;
        }

        // Удочка от темени к пузырю, по клеткам 2x2. Без пузыря висит плетью
        private void DrawRod(SpriteBatch sb, Vector2 screenPos, int side, Color light)
        {
            float full = NPC.IsABestiaryIconDummy ? 1f : MathHelper.SmoothStep(0f, 1f, Growth);
            Vector2 root = BodyPoint(RodRoot, side, NPC.rotation), tip = Vector2.Lerp(BodyPoint(LimpAt, side, NPC.rotation), BodyPoint(BubbleAt + new Vector2(2f, -18f), side, 0f), full);
            Vector2 a = root + new Vector2(side * 2f, -26f), b = tip + new Vector2(-side * 10f, -18f);
            Texture2D pixel = TextureAssets.MagicPixel.Value;
            var one = new Rectangle(0, 0, 1, 1);
            Point last = default;
            const int Steps = 70;
            for (int i = 0; i <= Steps; i++)
            {
                float t = i / (float)Steps, u = 1f - t;
                Vector2 p = root * (u * u * u) + a * (3f * u * u * t) + b * (3f * u * t * t) + tip * (t * t * t);
                var cell = new Point((int)MathF.Floor(p.X / 2f), (int)MathF.Floor(p.Y / 2f));
                if (cell == last)
                    continue;
                last = cell;
                Color color = (i % 9 == 0 ? KnotColor : RodColor).MultiplyRGB(light) * NPC.Opacity;
                sb.Draw(pixel, new Vector2(cell.X, cell.Y) * 2f - screenPos, one, color, 0f, Vector2.Zero, new Vector2(t < 0.3f ? 4f : 2f, 2f), SpriteEffects.None, 0f);
            }
        }

        #endregion
    }
}
