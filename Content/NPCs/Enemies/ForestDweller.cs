using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.GameContent.Bestiary;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics.Atmosphere;
using SoADev.Common.Players;
using SoADev.Common.Utils;
using SoADev.Content.Biomes;
using SoADev.Content.Buffs;

namespace SoADev.Content.NPCs.Enemies
{
    // Общее у тварей Чёрного леса (Fibber, AirHog, GorgonStar). Сами не появляются: их расставляет ForestLife.
    // Все трое сидят в засаде и ждут, пока к ним подплывут, и каждая живёт своим обманом: ложный воздух, ложная лоза,
    // ложный проход. Настроение меняет только сервер, клиенты играют то, что пришло
    internal abstract class ForestDweller : ModNPC, IDrawsOwnBody, IHidesBody
    {
        private const float DrySink = 0.25f, DryFall = 8f;

        protected static bool Decides => Main.netMode != NetmodeID.MultiplayerClient;

        protected int MoodIndex => (int)NPC.ai[0];

        protected ref float Timer => ref NPC.ai[1];

        // Притворяется кем-то другим: без имени под курсором, полоски жизни и пыли от ожогов
        public virtual bool BodyHidden => false;

        private Asset<Texture2D> _glow;

        protected Texture2D Glow => (_glow ??= ModContent.Request<Texture2D>(Texture + "_Glow", AssetRequestMode.ImmediateLoad)).Value;

        protected void Enter(int mood)
        {
            if (!Decides)
                return;
            NPC.ai[0] = mood;
            Timer = 0f;
            NPC.netUpdate = true;
        }

        public override void SetDefaults()
        {
            NPC.aiStyle = -1;
            NPC.noGravity = true;
            NPC.waterMovementSpeed = 0.5f;
            SpawnModBiomes = [ModContent.GetInstance<NobodysShoreBiome>().Type];
        }

        public override void SetBestiary(BestiaryDatabase database, BestiaryEntry bestiaryEntry)
        {
            bestiaryEntry.Info.AddRange(
            [
                BestiaryDatabaseNPCsPopulator.CommonTags.SpawnConditions.Biomes.Ocean,
                new FlavorTextBestiaryInfoElement($"Mods.SoADev.NPCs.{Name}.Bestiary")
            ]);
        }

        public override bool PreAI()
        {
            NPC.chaseable = NPC.ShowNameOnHover = !BodyHidden;
            if (NPC.wet)
                return true;
            NPC.velocity = new Vector2(NPC.velocity.X * 0.95f, Math.Min(NPC.velocity.Y + DrySink, DryFall));
            return false;
        }

        public override bool? DrawHealthBar(byte hbPosition, ref float scale, ref Vector2 position) => BodyHidden ? false : null;

        // Ближайший герой в воде. Замершего под лоскутной накидкой не замечают
        protected Player FindPrey(float range, bool sight = true)
        {
            Player best = null;
            foreach (Player player in Main.ActivePlayers)
            {
                if (player.dead || player.ghost || !player.wet || player.GetModPlayer<RagCloakPlayer>().Hidden)
                    continue;
                float away = Vector2.Distance(player.Center, NPC.Center);
                if (away >= range || sight && !Collision.CanHitLine(NPC.Center - new Vector2(4f), 8, 8, player.Center - new Vector2(4f), 8, 8))
                    continue;
                range = away;
                best = player;
            }
            if (best != null && Decides)
                NPC.target = best.whoAmI;
            return best;
        }

        protected Player Target => NPC.HasValidTarget ? Main.player[NPC.target] : null;

        protected void Swim(Vector2 wish, float inertia)
            => NPC.velocity = (NPC.velocity * (inertia - 1f) + SeaHunting.SteerClear(NPC, wish, 56f)) / inertia;

        // Кадр смотрит влево. side — куда повёрнута морда, turn — наклон от горизонтали в осях мира
        protected void DrawBody(SpriteBatch sb, Vector2 screenPos, Texture2D sheet, Texture2D glow, Rectangle frame, int side, float turn,
            Color light, float glowGain = 1f)
        {
            Vector2 at = NPC.Center + new Vector2(0f, NPC.gfxOffY) - screenPos, origin = frame.Size() / 2f;
            SpriteEffects flip = side > 0 ? SpriteEffects.FlipHorizontally : SpriteEffects.None;
            BuffedBody.Draw(sb, NPC, sheet, at, frame, NPC.GetAlpha(light), turn, origin, new Vector2(NPC.scale), flip);
            if (glow != null)
                sb.Draw(glow, at, frame, Color.White * (NPC.Opacity * glowGain), turn, origin, NPC.scale, flip, 0f);
        }

        // Не темнее, чем floor: силуэт угадывается и без лампы. Свет ничейный, поэтому слушается ForestGloom
        internal static Color Dim(Color light, float floor, Vector2 at)
        {
            Point tile = at.ToTileCoordinates();
            int least = (int)(floor * ForestGloom.LightAt(tile.X, tile.Y) * 255f);
            return new Color(Math.Max(light.R, least), Math.Max(light.G, least), Math.Max(light.B, least), light.A);
        }

        // Точка тела: offset от середины кадра, как он нарисован (мордой влево)
        protected Vector2 BodyPoint(Vector2 offset, int side, float turn)
            => NPC.Center + new Vector2(side > 0 ? -offset.X : offset.X, offset.Y).RotatedBy(turn);

        // Наклон кадра, когда морда смотрит под углом angle
        protected static float TurnFor(float angle, int side) => MathHelper.WrapAngle(side > 0 ? angle : angle - MathHelper.Pi);
    }
}
