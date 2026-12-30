using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics.Atmosphere;
using SoADev.Content.Buffs;

namespace SoADev.Content.NPCs.Enemies
{
    // Чудовище Ничьего берега как моб: чтобы его было видно в списках NPC (DragonLens и подобные) и можно
    // было вызвать оттуда. Сам ничего не делает и не рисует: появился — началась охота (DeepBeast),
    // дальше он лишь держится у её головы. Охота кончилась — исчез; убрали моба — зверь уходит.
    // В счёт двух встреч не идёт, сам по себе не появляется, в бестиарии его нет: убить нельзя.
    // В сети охоту начинает клиент ближайшего игрока, сервер о её ходе не знает — там моб живёт
    // секунду, только чтобы дойти до клиента
    internal class TideBeast : ModNPC, IOwnHellfire
    {
        private const int NetLifeTicks = 60;
        private const float WorldMarginPx = 800f;       // за краем мира NPC пропадает, а голова туда заплывает
        private const float IconScale = 0.25f;

        private bool _started;

        public override string Texture => "SoADev/Assets/Textures/Ambience/DeepBeastHead";

        public override void SetStaticDefaults()
        {
            NPCID.Sets.NPCBestiaryDrawModifiers hide = new() { Hide = true };
            NPCID.Sets.NPCBestiaryDrawOffset.Add(Type, hide);
        }

        public override void SetDefaults()
        {
            NPC.width = 60;
            NPC.height = 40;
            NPC.lifeMax = 1_000_000;
            NPC.damage = 0;
            NPC.npcSlots = 0f;
            NPC.aiStyle = -1;
            NPC.noGravity = true;
            NPC.noTileCollide = true;
            NPC.dontTakeDamage = false;
            NPC.chaseable = false;
            NPC.ShowNameOnHover = false;
        }

        public override bool CheckActive() => false;

        public override void AI()
        {
            NPC.velocity = Vector2.Zero;
            if (Main.netMode != NetmodeID.SinglePlayer)
            {
                if (!_started)
                {
                    _started = true;
                    NPC.TargetClosest(false);
                    if (!Main.dedServ && NPC.target == Main.myPlayer)
                        DeepBeast.TryStart(Main.LocalPlayer);
                }
                if (++NPC.localAI[0] > NetLifeTicks)
                    Vanish();
                return;
            }

            if (!_started)
            {
                _started = true;
                if (!DeepBeast.TryStart(Main.LocalPlayer, host: NPC))
                {
#if SOA_DEV
                    Main.NewText(DeepBeast.Active ? "The beast is already hunting." : "The beast needs open water in the port of Nobody's Shore.");
#endif
                    Vanish();
                    return;
                }
            }
            if (!DeepBeast.HostedBy(NPC))
            {
                Vanish();
                return;
            }
            if (DeepBeast.HeadAt is Vector2 head)
                NPC.Center = Vector2.Clamp(head, new Vector2(WorldMarginPx),
                    new Vector2(Main.maxTilesX, Main.maxTilesY) * 16f - new Vector2(WorldMarginPx));
        }

        private void Vanish()
        {
            NPC.active = false;
            NPC.netUpdate = true;
        }

        // В мире его рисует DeepBeast, здесь — только иконка в списках: голова из тех же слоёв
        public override bool PreDraw(SpriteBatch spriteBatch, Vector2 screenPos, Color drawColor)
        {
            if (NPC.IsABestiaryIconDummy)
                DeepBeast.DrawIcon(spriteBatch, NPC.Center - screenPos, IconScale);
            return false;
        }
    }
}
