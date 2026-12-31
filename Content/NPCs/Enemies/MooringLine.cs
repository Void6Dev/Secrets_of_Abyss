using System;
using System.IO;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics.Particles;
using SoADev.Content.Buffs;
using SoADev.Content.NPCs.Bosses;
using SoADev.Content.NPCs.Bosses.KingCrab;
using SoADev.Content.Projectiles.Harpooner;

namespace SoADev.Content.NPCs.Enemies
{
    // Кто держит швартов
    public interface ILineHolder
    {
        Vector2 LineHand { get; }
        // Только сервер. cut — перерубили (иначе верёвка отпущена сама: сеть порвана, цель пропала)
        void OnLineLost(bool cut);
    }

    // Швартов — верёвка, которую можно перерубить. Два вида (ai[1]):
    //   Player — от тягуна (или старосты) к игроку в сети: выбирается и тащит его к держащему;
    //   Elder — от тягуна к старосте: пока цела хоть одна, урон по старосте почти не проходит.
    // Это NPC, чтобы бить её мог любой урон. Хитбокс маленький и живёт на каждом клиенте свой: стоит
    // в той точке верёвки, куда ближе всего свой снаряд, а если снарядов рядом нет — сам игрок.
    // Так верёвка рубится в любом месте, а не в одной точке посередине.
    // Рисует её HarpoonRope; ветхость видна по лохматым волокнам, полосы здоровья нет
    public class MooringLine : ModNPC, IOwnHellfire
    {
        public const int KindPlayer = 0;
        public const int KindElder = 1;

        private const int PlayerLineLife = 24;
        private const int ElderLineLife = 40;
        private const float ReelPerTick = 1.7f;       // насколько верёвка короче с каждым тиком
        private const float MinLength = 44f;
        private const float MaxLength = 900f;         // дальше — лопнула сама
        private const float PullBase = 1.6f;
        private const float PullPerPixel = 0.05f;
        private const float PullMax = 6.5f;
        private const float ShotReach = 110f;         // снаряд ближе к верёвке — хитбокс идёт к нему
        private const float PulseSpeed = 0.55f;

        private static readonly Color PulseColor = new(255, 74, 58);

        private HarpoonRope _rope;
        private Vector2 _hand, _end;
        private bool _ended;

        private int Holder => (int)NPC.ai[0];
        public int Kind => (int)NPC.ai[1];
        public int Target => (int)NPC.ai[2];
        private ref float Length => ref NPC.ai[3];

        public override string Texture => "Terraria/Images/NPC_0";

        public static NPC Attach(NPC holder, int kind, int target, float length)
        {
            int index = NPC.NewNPC(holder.GetSource_FromAI(), (int)holder.Center.X, (int)holder.Center.Y,
                ModContent.NPCType<MooringLine>(), holder.whoAmI, holder.whoAmI, kind, target, length);
            if (index >= Main.maxNPCs)
                return null;
            NPC line = Main.npc[index];
            if (kind == KindElder)
            {
                line.lifeMax = line.lifeMax * ElderLineLife / PlayerLineLife;
                line.life = line.lifeMax;
            }
            if (Main.netMode == NetmodeID.Server)
                NetMessage.SendData(MessageID.SyncNPC, number: index);
            return line;
        }

        // Верёвка, которую держит этот NPC
        public static MooringLine HeldBy(int holder) => Find(line => line.Holder == holder);

        // Верёвка, на которой этот игрок
        public static MooringLine HoldingPlayer(int player)
            => Find(line => line.Kind == KindPlayer && line.Target == player);

        private static MooringLine Find(Predicate<MooringLine> match)
        {
            foreach (NPC npc in Main.ActiveNPCs)
            {
                if (npc.ModNPC is MooringLine line && !line._ended && match(line))
                    return line;
            }
            return null;
        }

        public static int CountOn(int elder)
        {
            int count = 0;
            foreach (NPC npc in Main.ActiveNPCs)
            {
                if (npc.ModNPC is MooringLine line && !line._ended && line.Kind == KindElder && line.Target == elder)
                    count++;
            }
            return count;
        }

        public override void SetStaticDefaults()
        {
            NPCID.Sets.ImmuneToAllBuffs[Type] = true;
            NPCID.Sets.CantTakeLunchMoney[Type] = true;
            NPCID.Sets.DontDoHardmodeScaling[Type] = true;
            NPCID.Sets.NPCBestiaryDrawOffset.Add(Type, new NPCID.Sets.NPCBestiaryDrawModifiers { Hide = true });
        }

        public override void SetDefaults()
        {
            NPC.width = 28;
            NPC.height = 28;
            NPC.damage = 0;
            NPC.defense = 0;
            NPC.lifeMax = PlayerLineLife;
            NPC.knockBackResist = 0f;
            NPC.aiStyle = -1;
            NPC.noGravity = true;
            NPC.noTileCollide = true;
            NPC.npcSlots = 0f;
            NPC.dontCountMe = true;
            NPC.netAlways = true;
            NPC.ShowNameOnHover = false;
            NPC.value = 0f;
            NPC.HitSound = SoundID.Grass with { Pitch = -0.4f };
            NPC.DeathSound = SoundID.DD2_BallistaTowerShot with { Pitch = 0.5f, Volume = 0.7f };
        }

        // Прочность в Expert и Master растёт слабее, чем у живых: рубить всегда 2–4 удара
        public override void ApplyDifficultyAndPlayerScaling(int numPlayers, float balance, float bossAdjustment)
            => NPC.lifeMax = (int)(NPC.lifeMax * 0.65f);

        // Прочность швартова множит сервер, а полное здоровье ваниль шлёт одним флагом: клиент поставил бы свой максимум
        public override void SendExtraAI(BinaryWriter writer) => CrabPlayerScaling.Write(NPC, writer);
        public override void ReceiveExtraAI(BinaryReader reader) => CrabPlayerScaling.Read(NPC, reader);

        public override bool CheckActive() => false;
        public override bool CanHitPlayer(Player target, ref int cooldownSlot) => false;
        public override bool? DrawHealthBar(byte hbPosition, ref float scale, ref Vector2 position) => false;

        private bool TryGetEnds(out ILineHolder holder)
        {
            holder = null;
            if (Holder < 0 || Holder >= Main.maxNPCs || !Main.npc[Holder].active)
                return false;
            holder = Main.npc[Holder].ModNPC as ILineHolder;
            if (holder == null)
                return false;
            _hand = holder.LineHand;

            if (Kind == KindPlayer)
            {
                Player player = Main.player[Target];
                if (!player.active || player.dead || !player.HasBuff<NettedDebuff>())
                    return false;
                _end = player.MountedCenter;
            }
            else
            {
                NPC elder = Main.npc[Target];
                if (!elder.active || elder.ModNPC is not DrownedElder body)
                    return false;
                _end = body.LinePoint(Holder);
            }
            return Vector2.Distance(_hand, _end) < MaxLength;
        }

        public override void AI()
        {
            bool held = TryGetEnds(out ILineHolder holder);
            if (!held)
            {
                if (Main.netMode != NetmodeID.MultiplayerClient)
                    Release(holder, cut: false);
                return;
            }

            NPC.timeLeft = 300;
            NPC.velocity = Vector2.Zero;
            if (Kind == KindPlayer)
                Length = Math.Max(MinLength, Length - ReelPerTick);
            NPC.Center = HitPoint();

            if (Main.netMode != NetmodeID.Server)
                UpdateRope();
        }

        private bool Taut => Kind == KindElder || Vector2.Distance(_hand, _end) > Length * 0.92f;

        private void UpdateRope()
        {
            bool first = _rope == null;
            _rope ??= new HarpoonRope();
            _rope.Update(_hand, _end, Taut ? 1.01f : 1.12f, 0.35f, Taut);
            if (first)
            {
                _rope.Twang(5f);
                SoundEngine.PlaySound(SoundID.DD2_BallistaTowerShot with { Pitch = -0.5f, Volume = 0.4f, MaxInstances = 2 }, _hand);
            }
            if (Main.rand.NextBool(7))
                _rope.Drip();

            // Истрёпана — с неё летят волокна
            float worn = 1f - NPC.life / (float)NPC.lifeMax;
            if (worn > 0.2f && Main.rand.NextFloat() < worn * 0.35f)
                Fiber(Vector2.Lerp(_hand, _end, Main.rand.NextFloat(0.1f, 0.9f)), Main.rand.NextVector2Circular(1f, 1f));
        }

        // Точка верёвки, ближайшая к своему снаряду (он может её перерубить) или к себе
        private Vector2 HitPoint()
        {
            Vector2 best = Vector2.Zero;
            float bestDistance = ShotReach;
            if (Main.netMode != NetmodeID.Server)
            {
                foreach (Projectile p in Main.ActiveProjectiles)
                {
                    if (!p.friendly || p.owner != Main.myPlayer || p.damage <= 0)
                        continue;
                    Vector2 on = ClosestOnLine(p.Center);
                    float distance = Vector2.Distance(on, p.Center);
                    if (distance >= bestDistance)
                        continue;
                    bestDistance = distance;
                    best = on;
                }
            }
            if (best != Vector2.Zero)
                return best;

            Player near = Main.netMode == NetmodeID.Server ? Main.player[Player.FindClosest(_end, 1, 1)] : Main.LocalPlayer;
            // У игрока, которого тащат, ближайшая точка — он сам: отодвигаем туда, куда можно замахнуться
            return ClosestOnLine(near.Center, Kind == KindPlayer && near.whoAmI == Target ? 34f : 12f);
        }

        private Vector2 ClosestOnLine(Vector2 point, float endMargin = 8f)
        {
            Vector2 along = _hand - _end;
            float length = along.Length();
            if (length < 1f)
                return _end;
            along /= length;
            float margin = Math.Min(endMargin, length * 0.45f);
            float t = MathHelper.Clamp(Vector2.Dot(point - _end, along), margin, length - margin);
            return _end + along * t;
        }

        // Клиент зацепленного игрока, PreUpdateMovement: верёвка короче расстояния — тянет
        public void Pull(Player player)
        {
            Vector2 to = _hand - player.MountedCenter;
            float distance = to.Length();
            if (distance <= Length || distance < MinLength || _hand == Vector2.Zero)
                return;
            to /= distance;
            float pull = Math.Min(PullMax, PullBase + (distance - Length) * PullPerPixel);
            float along = Vector2.Dot(player.velocity, to);
            if (along < pull)
                player.velocity += to * (pull - along);
            player.fallStart = (int)(player.position.Y / 16f);
        }

        // Сервер: верёвка кончилась. Держащий узнаёт один раз
        private void Release(ILineHolder holder, bool cut)
        {
            if (_ended)
                return;
            _ended = true;
            holder?.OnLineLost(cut);
            if (cut)
                return;
            NPC.active = false;
            NPC.netSkip = -1;
            NPC.life = 0;
            if (Main.netMode == NetmodeID.Server)
                NetMessage.SendData(MessageID.SyncNPC, number: NPC.whoAmI);
        }

        // Отпустить без обрыва: держащий сам передумал
        public void LetGo()
        {
            if (Main.netMode != NetmodeID.MultiplayerClient)
                Release(null, cut: false);
        }

        public override void OnKill()
        {
            if (Holder >= 0 && Holder < Main.maxNPCs && Main.npc[Holder].active)
                Release(Main.npc[Holder].ModNPC as ILineHolder, cut: true);
        }

        public override void HitEffect(NPC.HitInfo hit)
        {
            if (Main.netMode == NetmodeID.Server)
                return;
            _rope?.Twang(NPC.life <= 0 ? 9f : 6f);
            for (int i = 0; i < 5; i++)
                Fiber(NPC.Center, new Vector2(hit.HitDirection * Main.rand.NextFloat(0.5f, 2.5f), Main.rand.NextFloat(-2f, 0.5f)));
            if (NPC.life > 0)
                return;

            // Перерубили: оба конца разлетаются волокнами и брызгами
            SoAParticles.SpawnGlint(NPC.Center, new Color(255, 226, 180), 26f, 10);
            for (int i = 0; i <= 18; i++)
            {
                Vector2 at = Vector2.Lerp(_hand, _end, i / 18f);
                Fiber(at, (at - NPC.Center).SafeNormalize(Vector2.Zero) * Main.rand.NextFloat(1f, 3.5f) - Vector2.UnitY);
            }
        }

        private static void Fiber(Vector2 at, Vector2 velocity)
        {
            Dust fiber = Dust.NewDustPerfect(at, DustID.Rope, velocity);
            fiber.scale = Main.rand.NextFloat(0.8f, 1.1f);
        }

        public override bool PreDraw(SpriteBatch spriteBatch, Vector2 screenPos, Color drawColor)
        {
            // По швартовам старосты к нему бегут красные сгустки: видно, чем он держится
            if (Kind == KindElder)
                _rope?.Draw(PulseColor, -(float)Main.timeForVisualEffects * PulseSpeed);
            else
                _rope?.Draw();
            return false;
        }
    }
}
