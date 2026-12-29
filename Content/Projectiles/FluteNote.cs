using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ModLoader;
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

        // Записаны ноты через пять полутонов, остальные — ближайшая из них со сдвигом (Docs/art_sources/KeeperShop/sound.py: Pipe, Reply)
        private static readonly int[] Recorded = { -4, 1, 6, 11 };
        private static readonly int[] Shapes = { ProjectileID.QuarterNote, ProjectileID.EighthNote, ProjectileID.TiedEighthNote };
        private static readonly Color PlayerColor = new(255, 232, 170);
        private static readonly Color KeeperColor = new(225, 200, 255);

        public override string Texture => "Terraria/Images/Projectile_" + ProjectileID.QuarterNote;

        private int Semitone => (int)Projectile.ai[0];
        private bool FromKeeper => Projectile.ai[1] > 0f;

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
            int age = Life - Projectile.timeLeft;
            Projectile.position += new Vector2(MathF.Sin(age * 0.05f + Projectile.identity) * 0.35f, -0.55f);
        }

        private void Sound()
        {
            int keeper = (int)Projectile.ai[1] - 1;
            if (keeper >= 0 && keeper < Main.maxNPCs && Main.npc[keeper].active && Main.npc[keeper].ModNPC is LighthouseKeeper her)
                her.PlayFlute(Projectile.owner);
            if (Main.dedServ)
                return;

            int nearest = 0;
            for (int i = 1; i < Recorded.Length; i++)
            {
                if (Math.Abs(Recorded[i] - Semitone) < Math.Abs(Recorded[nearest] - Semitone))
                    nearest = i;
            }
            string voice = FromKeeper ? "FluteReply" : "FlutePipe";
            SoundEngine.PlaySound(new SoundStyle("SoADev/Assets/Sounds/Keeper/" + voice + (nearest + 1))
            {
                Volume = FromKeeper ? KeeperVolume : PlayerVolume,
                Pitch = (Semitone - Recorded[nearest]) / 12f,
                MaxInstances = 4,
            }, Projectile.Center);
        }

        public override bool PreDraw(ref Color lightColor)
        {
            int shape = Shapes[Projectile.identity % Shapes.Length];
            Main.instance.LoadProjectile(shape);
            Texture2D tex = TextureAssets.Projectile[shape].Value;
            float fade = Math.Min(1f, (Life - Projectile.timeLeft) / 10f) * Math.Min(1f, Projectile.timeLeft / 40f);
            Vector2 at = Projectile.Center - Main.screenPosition;
            at = new Vector2(MathF.Round(at.X / 2f), MathF.Round(at.Y / 2f)) * 2f;
            Main.EntitySpriteDraw(tex, at, null, (FromKeeper ? KeeperColor : PlayerColor) * (0.8f * fade), 0f, tex.Size() / 2f, 1f, SpriteEffects.None);
            return false;
        }
    }
}
