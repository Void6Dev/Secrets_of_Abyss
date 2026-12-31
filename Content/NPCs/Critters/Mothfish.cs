using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.GameContent;
using Terraria.GameContent.Bestiary;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics.Particles;
using SoADev.Common.Players;
using SoADev.Common.Systems.BlackForest;
using SoADev.Common.Utils;
using SoADev.Content.Biomes;

namespace SoADev.Content.NPCs.Critters
{
    // Мотылёк: рыбка Чёрного леса, которую тянет на свет. Облепляет фонарь ныряльщика и заслоняет его: лампа тускнеет,
    // луч короче (DivingSuitPlayer.LampShare), и Горгона от такого света уже не сворачивается.
    // Отгоняет взмах оружием или резкий разворот. Брошенный свет (ForestLights) для него слаще фонаря.
    // Ставит стайки ForestLife, ловится сачком
    internal class Mothfish : ModNPC
    {
        private const int FrameCount = 4, FrameW = 36, FrameH = 32;
        private const float LampRange = 300f, ThrownRange = 520f, CoverRange = 34f, FearRange = 90f;
        private const int FearTicks = 200;
        private const float DriftSpeed = 1.6f, FlockSpeed = 7f, FleeSpeed = 9f, Flutter = 0.35f;
        private const float SwarmX = 15f, SwarmY = 12f;
        private static readonly Color ScaleColor = new(180, 240, 200);

        private ref float Timer => ref NPC.ai[0];
        private ref float Fear => ref NPC.ai[1];
        private ref float Phase => ref NPC.ai[2];

        public override void SetStaticDefaults()
        {
            Main.npcFrameCount[Type] = FrameCount;
            NPCID.Sets.CountsAsCritter[Type] = true;
            Main.npcCatchable[Type] = true;
        }

        public override void SetDefaults()
        {
            NPC.width = 16;
            NPC.height = 14;
            NPC.lifeMax = 5;
            NPC.HitSound = SoundID.NPCHit1 with { Pitch = 0.6f, Volume = 0.6f };
            NPC.DeathSound = SoundID.NPCDeath1 with { Pitch = 0.7f, Volume = 0.5f };
            NPC.knockBackResist = 1f;
            NPC.aiStyle = -1;
            NPC.noGravity = true;
            NPC.friendly = true;
            NPC.npcSlots = 0.1f;
            NPC.catchItem = ModContent.ItemType<MothfishItem>();
            SpawnModBiomes = [ModContent.GetInstance<NobodysShoreBiome>().Type];
        }

        public override void SetBestiary(BestiaryDatabase database, BestiaryEntry bestiaryEntry)
        {
            bestiaryEntry.Info.AddRange(
            [
                BestiaryDatabaseNPCsPopulator.CommonTags.SpawnConditions.Biomes.Ocean,
                new FlavorTextBestiaryInfoElement("Mods.SoADev.NPCs.Mothfish.Bestiary")
            ]);
        }

        public override void AI()
        {
            Timer++;
            if (Phase == 0f)
                Phase = 1f + NPC.whoAmI * 0.77f % 6f;
            if (!NPC.wet)
            {
                NPC.velocity = new Vector2(NPC.velocity.X * 0.96f, Math.Min(NPC.velocity.Y + 0.25f, 8f));
                return;
            }

            Vector2 wish;
            float inertia = 14f;
            if (Fear > 0f)
            {
                Fear--;
                wish = NPC.velocity.SafeNormalize(-Vector2.UnitY) * MathHelper.Lerp(DriftSpeed, FleeSpeed, Fear / FearTicks);
            }
            else if (FindLight(out Vector2 light, out Player lampOwner))
            {
                // Каждый кружит по своей петле, вместе они и закрывают стекло
                float t = Timer * 0.13f + Phase * 2f;
                Vector2 spot = light + new Vector2(MathF.Cos(t) * SwarmX, MathF.Sin(t * 1.7f + Phase) * SwarmY);
                Vector2 to = spot - NPC.Center;
                wish = to.SafeNormalize(Vector2.Zero) * Math.Min(to.Length() * 0.35f, FlockSpeed);
                inertia = 5f;
                if (lampOwner != null)
                {
                    wish += lampOwner.velocity * 1.6f;
                    if (Vector2.Distance(NPC.Center, light) < CoverRange)
                        lampOwner.GetModPlayer<DivingSuitPlayer>().CoverLamp();
                    if (Startled(lampOwner))
                        Flee(light);
                }
            }
            else
            {
                float t = Timer * 0.02f + Phase * 3f;
                wish = new Vector2(MathF.Cos(t) + 0.4f * MathF.Sin(t * 2.3f), 0.6f * MathF.Sin(t * 1.4f + Phase)) * DriftSpeed;
            }
            wish += Main.rand.NextVector2Circular(Flutter, Flutter) * 2f;
            if (inertia > 8f)
                wish = SeaHunting.SteerClear(NPC, wish, 30f);
            NPC.velocity = (NPC.velocity * (inertia - 1f) + wish) / inertia;
            if (Math.Abs(NPC.velocity.X) > 0.3f)
                NPC.spriteDirection = NPC.direction = NPC.velocity.X > 0f ? 1 : -1;
            NPC.rotation = MathHelper.Clamp(NPC.velocity.Y * 0.07f, -0.5f, 0.5f) * NPC.spriteDirection;
        }

        private bool FindLight(out Vector2 light, out Player lampOwner)
        {
            lampOwner = null;
            light = default;
            if (ForestLights.Nearest(NPC.Center, ThrownRange) is { } thrown && Sees(thrown.Center))
            {
                light = thrown.Center;
                return true;
            }
            float range = LampRange;
            foreach (Player player in Main.ActivePlayers)
            {
                var suit = player.GetModPlayer<DivingSuitPlayer>();
                if (player.dead || !player.wet || !suit.LampLures)
                    continue;
                float away = Vector2.Distance(suit.LampPoint, NPC.Center);
                if (away >= range || !Sees(player.Center))
                    continue;
                range = away;
                light = suit.LampPoint;
                lampOwner = player;
            }
            return lampOwner != null;
        }

        private bool Sees(Vector2 at) => Collision.CanHitLine(NPC.Center, 1, 1, at, 1, 1);

        // Взмахнул рядом или рванул в другую сторону
        private bool Startled(Player player)
            => Vector2.Distance(player.Center, NPC.Center) < FearRange
                && (player.itemAnimation > 0 || player.velocity.LengthSquared() > 9f && Vector2.Dot(player.velocity, player.oldVelocity) < 0f);

        private void Flee(Vector2 from)
        {
            Fear = FearTicks;
            NPC.velocity = (NPC.Center - from).SafeNormalize(-Vector2.UnitY).RotatedByRandom(0.7f) * FleeSpeed;
            NPC.netUpdate = true;
        }

        public override void HitEffect(NPC.HitInfo hit)
        {
            if (Main.netMode == NetmodeID.Server || NPC.life > 0)
                return;
            for (int i = 0; i < 9; i++)
                SoAParticles.SpawnDebris(NPC.Center, Main.rand.NextVector2Circular(2f, 2f), ScaleColor, 2f, 40);
        }

        public override void FindFrame(int frameHeight)
        {
            NPC.frameCounter += 0.6 + NPC.velocity.Length() * 0.12;
            NPC.frame = new Rectangle(0, (int)(NPC.frameCounter / 4.0 + Phase) % FrameCount * FrameH, FrameW, FrameH);
        }

        public override bool PreDraw(SpriteBatch spriteBatch, Vector2 screenPos, Color drawColor)
        {
            Vector2 at = NPC.Center - screenPos, origin = new(FrameW / 2f, FrameH / 2f);
            SpriteEffects flip = NPC.spriteDirection > 0 ? SpriteEffects.FlipHorizontally : SpriteEffects.None;
            Texture2D glow = ModContent.Request<Texture2D>(Texture + "_Glow").Value;
            spriteBatch.Draw(TextureAssets.Npc[Type].Value, at, NPC.frame, NPC.GetAlpha(drawColor), NPC.rotation, origin, NPC.scale, flip, 0f);
            spriteBatch.Draw(glow, at, NPC.frame, Color.White * NPC.Opacity, NPC.rotation, origin, NPC.scale, flip, 0f);
            return false;
        }
    }
}
