using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Utils;
using SoADev.Content.NPCs.Town;

namespace SoADev.Content.Projectiles
{
    // Нота Тростниковой флейты: звучит в первый тик и всплывает, как ноты колыбельной.
    // ai[0] — полутон от ля первой октавы, ai[1] — чья: 0 — игрока, иначе номер NPC смотрительницы + 1.
    // Снарядом она сделана ради сети: так её слышат все. Никого не бьёт
    public class FluteNote : ModProjectile
    {
        private const int Life = 130;
        private const float KeeperVolume = 0.45f;
        private const float PlayerVolume = 0.55f;

        private static readonly int[] Shapes = { ProjectileID.QuarterNote, ProjectileID.EighthNote, ProjectileID.TiedEighthNote };
        private static readonly Color PlayerColor = new(255, 232, 170);
        private static readonly Color KeeperColor = new(225, 200, 255);

        public override string Texture => "Terraria/Images/Projectile_" + ProjectileID.QuarterNote;

        protected int Semitone => (int)Projectile.ai[0];
        private bool FromKeeper => Projectile.ai[1] > 0f;
        protected virtual string Tune => null;   // FluteVoice.Play
        protected int Age => Life - Projectile.timeLeft;

        // Появляется и тает плавно, стоит по сетке пикселей 2x2
        protected float Fade => Math.Min(1f, Age / 10f) * Math.Min(1f, Projectile.timeLeft / 40f);
        protected Vector2 ScreenSpot
        {
            get
            {
                Vector2 at = Projectile.Center - Main.screenPosition;
                return new Vector2(MathF.Round(at.X / 2f), MathF.Round(at.Y / 2f)) * 2f;
            }
        }

        public override void SetDefaults()
        {
            Projectile.width = Projectile.height = 10;
            Projectile.tileCollide = false;
            Projectile.ignoreWater = true;
            Projectile.penetrate = -1;
            Projectile.timeLeft = Life;
        }

        public override bool? CanDamage() => false;

        public override bool? CanCutTiles() => false;

        public override void AI()
        {
            if (Projectile.localAI[0] == 0f)
            {
                Projectile.localAI[0] = 1f;
                Sound();
            }
            Projectile.position += new Vector2(MathF.Sin(Age * 0.05f + Projectile.identity) * 0.35f, -0.55f);
        }

        private void Sound()
        {
            int keeper = (int)Projectile.ai[1] - 1;
            if (keeper >= 0 && keeper < Main.maxNPCs && Main.npc[keeper].active && Main.npc[keeper].ModNPC is LighthouseKeeper her)
                her.PlayFlute(Projectile.owner);
            FluteVoice.Play(FromKeeper ? FluteVoice.Reply : FluteVoice.Pipe, Semitone,
                FromKeeper ? KeeperVolume : PlayerVolume, Projectile.Center, Tune);
        }

        public override bool PreDraw(ref Color lightColor)
        {
            int shape = Shapes[Projectile.identity % Shapes.Length];
            Main.instance.LoadProjectile(shape);
            Texture2D tex = TextureAssets.Projectile[shape].Value;
            Main.EntitySpriteDraw(tex, ScreenSpot, null, (FromKeeper ? KeeperColor : PlayerColor) * (0.8f * Fade), 0f, tex.Size() / 2f, 1f, SpriteEffects.None);
            return false;
        }
    }
}
