using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics.Particles;

namespace SoADev.Common.Systems.Tide
{
    // Враг, в которого ударила струя жемчужины (PearlJet): тело раздувает и отпускает, а убитое ею разрывает.
    // Только вид, урон наносит сама струя. Боссы не раздуваются
    public class PressureSwell : GlobalNPC
    {
        private const int SwellTicks = 24, RiseTicks = 6;
        private const float MaxSwell = 0.3f;

        private static readonly Color Blood = new(150, 24, 30), DarkBlood = new(84, 12, 24), Bubble = new(190, 230, 255);

        private int _left;
        private float _scale;       // настоящий размер, пока рисуется раздутый; 0 — не раздут

        public override bool InstancePerEntity => true;

        public override bool AppliesToEntity(NPC entity, bool lateInstantiation)
            => lateInstantiation && !entity.boss && !NPCID.Sets.ShouldBeCountedAsBoss[entity.type] && !entity.townNPC;

        public void Start()
        {
            if (_left == 0)
                _left = SwellTicks;
        }

        public override void PostAI(NPC npc)
        {
            if (_left > 0)
                _left--;
        }

        public override bool PreDraw(NPC npc, SpriteBatch spriteBatch, Vector2 screenPos, Color drawColor)
        {
            if (_left == 0)
                return true;
            _scale = npc.scale;
            int age = SwellTicks - _left;
            npc.scale *= 1f + MaxSwell * (age < RiseTicks ? age / (float)RiseTicks : _left / (float)(SwellTicks - RiseTicks));
            return true;
        }

        public override void PostDraw(NPC npc, SpriteBatch spriteBatch, Vector2 screenPos, Color drawColor)
        {
            if (_scale > 0f)
                npc.scale = _scale;
            _scale = 0f;
        }

        public override void HitEffect(NPC npc, NPC.HitInfo hit)
        {
            if (Main.dedServ || _left == 0 || npc.life > 0)
                return;

            float size = Math.Clamp(npc.Size.Length(), 24f, 120f);
            SoundEngine.PlaySound(SoundID.NPCDeath21 with { Volume = 0.7f, Pitch = -0.2f }, npc.Center);
            for (int i = 0; i < size / 5f; i++)
                SoAParticles.SpawnBubble(npc.Center, Main.rand.NextVector2Circular(6f, 6f), Main.rand.NextFloat(3f, 7f), Bubble, Main.rand.Next(30, 60));
            if (!ChildSafety.Disabled)
                return;
            for (int i = 0; i < size / 6f; i++)
                SoAParticles.SpawnCloud(npc.Center + Main.rand.NextVector2Circular(npc.width, npc.height) * 0.3f, Main.rand.NextVector2Circular(4.5f, 4.5f),
                    i % 3 == 0 ? DarkBlood : Blood, 2, Main.rand.NextFloat(0.45f, 0.7f), Main.rand.Next(50, 110), 0.9f, -0.002f);
            for (int i = 0; i < size / 3f; i++)
                SoAParticles.SpawnBloodDrop(npc.Center, Main.rand.NextVector2Unit() * Main.rand.NextFloat(3f, 10f), i % 4 == 0 ? DarkBlood : Blood,
                    Main.rand.NextBool(3) ? 4f : 2f, Main.rand.Next(24, 50), 0.03f, 0.92f);
        }
    }
}
