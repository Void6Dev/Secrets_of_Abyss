using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics;

namespace SoADev.Content.NPCs.Bosses
{
    // Звезда брошенного созвездия (VoidWanderer.Road.cs). Отдельный NPC, чтобы её можно было сбить чем
    // угодно: без неё контур фигуры разомкнут. Линии рисует и бьёт ими сам скиталец.
    // Место в фигуре знает он же (FigurePoint): пока клетка не встала, она едет за игроком. До последнего
    // заряда неуязвима. ai[0] — босс, ai[1] — какая по счёту
    public class ConstellationStar : ModNPC
    {
        internal int Owner => (int)NPC.ai[0];
        internal int Order => (int)NPC.ai[1];

        private Vector2 _spot;          // где было её место в прошлый тик

        public override string Texture => "SoADev/Assets/Textures/Vfx/SoftGlow";     // рисуется пикселями

        public override void SetStaticDefaults()
        {
            NPCID.Sets.NPCBestiaryDrawOffset[Type] = new NPCID.Sets.NPCBestiaryDrawModifiers { Hide = true };
            NPCID.Sets.ProjectileNPC[Type] = true;
            NPCID.Sets.ImmuneToRegularBuffs[Type] = true;
        }

        public override void SetDefaults()
        {
            NPC.width = 34;
            NPC.height = 34;
            NPC.lifeMax = 70;
            NPC.damage = 0;
            NPC.knockBackResist = 0f;
            NPC.aiStyle = -1;
            NPC.noGravity = true;
            NPC.noTileCollide = true;
            NPC.chaseable = false;          // самонаведение и миньоны о неё не спотыкаются
            NPC.npcSlots = 0f;
            NPC.HitSound = SoundID.NPCHit5 with { Pitch = 0.5f, Volume = 0.6f };
            NPC.DeathSound = SoundID.Item27 with { Pitch = 0.3f };
        }

        // Здоровья во всех режимах поровну: сбить звезду — это меткость, а не прокачка
        public override void ApplyDifficultyAndPlayerScaling(int numPlayers, float balance, float bossAdjustment) => NPC.lifeMax = 70;

        public override void AI()
        {
            VoidWanderer boss = VoidWanderer.Of(NPC.ai[0]);
            if (boss is not { FigureUp: true })
            {
                for (int i = 0; i < 6 && !Main.dedServ; i++)
                    VoidWanderer.Spark(NPC.Center, Main.rand.NextVector2Circular(3f, 3f));
                NPC.active = false;
                return;
            }
            NPC.dontTakeDamage = !boss.FigureFragile;
            Vector2 spot = boss.FigurePoint(Order), drift = _spot == Vector2.Zero ? Vector2.Zero : spot - _spot;
            _spot = spot;
            Vector2 way = spot - NPC.Center;
            NPC.velocity = way * 0.19f + (drift.Length() < 60f ? drift : Vector2.Zero);
            Lighting.AddLight(NPC.Center, 0.3f, 0.38f, 0.5f);
            if (way.Length() > 20f && Main.rand.NextBool(2))
                VoidWanderer.Spark(NPC.Center, NPC.velocity * 0.1f);
        }

        public override void HitEffect(NPC.HitInfo hit)
        {
            for (int i = 0; i < (NPC.life > 0 ? 3 : 18) && !Main.dedServ; i++)
                VoidWanderer.Spark(NPC.Center, Main.rand.NextVector2Circular(5f, 5f), 1.1f);
        }

        public override bool? DrawHealthBar(byte hbPosition, ref float scale, ref Vector2 position) => false;

        public override bool PreDraw(SpriteBatch spriteBatch, Vector2 screenPos, Color drawColor)
        {
            if (NPC.IsABestiaryIconDummy)
                return false;
            float twinkle = 0.5f + 0.5f * MathF.Sin(Main.GlobalTimeWrappedHourly * 4f + Order * 1.9f);
            float hurt = 1f - NPC.life / (float)NPC.lifeMax;
            SoAVfx.BeginPixelDeferred(spriteBatch);
            // разбить можно — вокруг кольцо-скорлупа
            if (!NPC.dontTakeDamage)
                VoidWanderer.DrawArc(spriteBatch, VoidWanderer.Snap(NPC.Center), 20f + 3f * twinkle, 0f, MathHelper.TwoPi, VoidWanderer.RayColor * 0.8f, 0);
            VoidWanderer.DrawStar(spriteBatch, VoidWanderer.Snap(NPC.Center), 5, Order == 0, twinkle,
                VoidWanderer.Of(NPC.ai[0])?.FigureFlare ?? 0f, 1f - 0.4f * hurt);
            SoAVfx.EndPixelBatch(spriteBatch);
            return false;
        }
    }
}
