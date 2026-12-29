using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;

namespace SoADev.Content.NPCs.Bosses
{
    // Невидимый кусок тела лавового червя: по нему попадают, здоровье у них общее (realLife).
    // Где он сейчас, говорит голова (LavaWorm.PlaceBody). ai[0] — голова, ai[1] — номер
    public class LavaWormBody : ModNPC
    {
        internal const int Count = 6;
        private const int HeadlessTicks = 5;
        private const int FirstRing = 2, RingStep = 3;

        internal static int RingOf(int index) => FirstRing + index * RingStep;

        public override string Texture => "SoADev/Content/NPCs/Bosses/LavaWorm/LavaWorm_Tail";

        private int Index => (int)NPC.ai[1];

        private LavaWorm Head => NPC.ai[0] >= 0 && NPC.ai[0] < Main.maxNPCs && Main.npc[(int)NPC.ai[0]] is { active: true } head
            ? head.ModNPC as LavaWorm : null;

        public override void SetStaticDefaults()
        {
            NPCID.Sets.NPCBestiaryDrawOffset.Add(Type, new NPCID.Sets.NPCBestiaryDrawModifiers { Hide = true });
            NPCID.Sets.TeleportationImmune[Type] = true;
            NPCID.Sets.RespawnEnemyID[Type] = ModContent.NPCType<LavaWorm>();
            NPCID.Sets.ImmuneToRegularBuffs[Type] = true;
        }

        public override void SetDefaults()
        {
            NPC.width = 44;
            NPC.height = 44;
            NPC.lifeMax = 1000;
            NPC.damage = 0;
            NPC.defense = 16;
            NPC.knockBackResist = 0f;
            NPC.aiStyle = -1;
            NPC.noGravity = true;
            NPC.noTileCollide = true;
            NPC.lavaImmune = true;
            NPC.dontCountMe = true;
            NPC.npcSlots = 0f;
            NPC.netAlways = true;
            NPC.dontTakeDamage = true;
            NPC.HitSound = LavaWormSounds.Hit;
        }

        public override void AI()
        {
            NPC.velocity = Vector2.Zero;
            NPC.HitSound = Head?.HitVoice ?? NPC.HitSound;
            NPC.localAI[0] = Head == null ? NPC.localAI[0] + 1f : 0f;
            if (NPC.localAI[0] > HeadlessTicks)
                NPC.active = false;
        }

        public override bool CheckActive() => false;
        public override void HitEffect(NPC.HitInfo hit) => Head?.Struck(NPC.Center, hit.HitDirection, NPC.life <= 0);
        public override bool PreDraw(SpriteBatch spriteBatch, Vector2 screenPos, Color drawColor) => false;
        public override bool? DrawHealthBar(byte hbPosition, ref float scale, ref Vector2 position) => false;

        public override void ModifyHoverBoundingBox(ref Rectangle boundingBox) => boundingBox = Rectangle.Empty;

        public override void ModifyIncomingHit(ref NPC.HitModifiers modifiers) => Head?.ModifyIncomingHit(ref modifiers);

        public override bool? CanBeHitByProjectile(Projectile projectile) => Head?.CanBeShot(projectile, Index);
        public override bool? CanBeHitByItem(Player player, Item item) => Head?.CanBeStruck(player, Index);
        public override void OnHitByProjectile(Projectile projectile, NPC.HitInfo hit, int damageDone) => Head?.MarkShot(projectile, Index);
        public override void OnHitByItem(Player player, Item item, NPC.HitInfo hit, int damageDone) => Head?.MarkStruck(player, Index);
    }
}
