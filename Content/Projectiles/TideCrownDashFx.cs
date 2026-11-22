using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;
using SoA.Common.Graphics;
using SoA.Common.Graphics.Particles;
using SoA.Common.Players;
using SoA.Content.NPCs.Bosses.KingCrab;

namespace SoA.Content.Projectiles
{
    // Эффект рывка Короны прилива: струя воды из-под ног, лента-шлейф за игроком и золотой блик
    // короны. Урона нет, игрока не двигает — двигает TideCrownPlayer у владельца. Снаряд нужен,
    // чтобы рывок видели и другие игроки: его спавн приходит по сети сам.
    // Шлейф — путь ног игрока за время рывка; после рывка хвост втягивается к вершине.
    public class TideCrownDashFx : ModProjectile
    {
        private const int Linger = 26;          // столько живёт шлейф после рывка
        private const int MaxPoints = 24;
        private const float HeadWidth = 15f;

        private static readonly Color Water = new(110, 200, 255);

        private readonly List<Vector2> _path = new();

        public override string Texture => "SoA/Content/Projectiles/KingCrab/KingCrabBubble"; // не рисуется

        private int Age => (int)Projectile.localAI[0];
        private bool Dashing => Age <= TideCrownPlayer.DashTicks;

        public override void SetDefaults()
        {
            Projectile.width = 8;
            Projectile.height = 8;
            Projectile.friendly = false;
            Projectile.hostile = false;
            Projectile.tileCollide = false;
            Projectile.ignoreWater = true;
            Projectile.penetrate = -1;
            Projectile.timeLeft = TideCrownPlayer.DashTicks + Linger;
        }

        public override bool ShouldUpdatePosition() => false;

        public override void AI()
        {
            Player owner = Main.player[Projectile.owner];
            if (!owner.active || owner.dead)
            {
                Projectile.Kill();
                return;
            }

            Projectile.localAI[0]++;
            Vector2 feet = owner.Bottom + new Vector2(0f, owner.gfxOffY - 4f);

            if (Dashing)
            {
                Projectile.Center = feet;
                _path.Insert(0, feet);
                if (_path.Count > MaxPoints)
                    _path.RemoveAt(_path.Count - 1);
            }
            else if (_path.Count > 0)
            {
                // Хвост втягивается к вершине: за время Linger лента сходит на нет
                int drop = Math.Max(1, _path.Count / Math.Max(1, Projectile.timeLeft));
                for (int i = 0; i < drop && _path.Count > 0; i++)
                    _path.RemoveAt(_path.Count - 1);
            }

            if (Main.dedServ)
                return;

            if (Age == 1)
                LaunchFx(owner, feet);
            if (Dashing)
                JetFx(feet);
            if (Age == TideCrownPlayer.DashTicks + 1)
                CrestFx(feet);
            Lighting.AddLight(feet, Water.ToVector3() * (Dashing ? 0.6f : 0.25f));
        }

        // Старт: всплеск из-под ног, кольцо пены, золотой блик на голове
        private static void LaunchFx(Player owner, Vector2 feet)
        {
            SoundEngine.PlaySound(CrabSounds.TideCrownDash, feet);
            SoAImpactFx.Burst(feet, 70f, King_crab.FoamCore, King_crab.FoamRim, 6);
            SoAImpactFx.Arc(feet, 120f, King_crab.FoamCore, King_crab.FoamRim, 10);
            for (int i = 0; i < 12; i++)
            {
                Vector2 v = new Vector2(Main.rand.NextFloatDirection() * 3.5f, Main.rand.NextFloat(1f, 4.5f));
                SoAParticles.SpawnDroplet(feet + new Vector2(Main.rand.NextFloatDirection() * 8f, 0f), v, Water,
                    Main.rand.NextBool(3) ? 4f : 2f, Main.rand.Next(20, 32));
            }
            for (int i = 0; i < 6; i++)
            {
                Dust d = Dust.NewDustDirect(feet - new Vector2(10f, 4f), 20, 8, DustID.Water);
                d.velocity = new Vector2(Main.rand.NextFloatDirection() * 2f, Main.rand.NextFloat(1f, 3f));
            }
            SoAParticles.SpawnGlint(owner.Top + new Vector2(0f, 6f), King_crab.RoyalCore, 9f, 12);
            SoAParticles.SpawnGlow(feet, Vector2.Zero, Water * 0.5f, 20f, 70f, 10);
        }

        // На рывке: из-под ног бьёт струя — капли летят вниз и в стороны, пузырьки
        private void JetFx(Vector2 feet)
        {
            for (int i = 0; i < 2; i++)
                SoAParticles.SpawnDroplet(feet + new Vector2(Main.rand.NextFloatDirection() * 6f, 2f),
                    new Vector2(Main.rand.NextFloatDirection() * 1.6f, Main.rand.NextFloat(2f, 5f)), Water,
                    Main.rand.NextBool(3) ? 4f : 2f, Main.rand.Next(16, 26));
            if (Age % 3 == 0)
                SoAParticles.SpawnBubble(feet + new Vector2(Main.rand.NextFloatDirection() * 8f, 4f),
                    new Vector2(Main.rand.NextFloatDirection() * 0.6f, Main.rand.NextFloat(0.2f, 1.2f)),
                    Main.rand.NextFloat(3f, 6f), new Color(190, 230, 255), Main.rand.Next(26, 40));
        }

        // Конец рывка: гребень струи рассыпается брызгами
        private static void CrestFx(Vector2 feet)
        {
            for (int i = 0; i < 10; i++)
            {
                Vector2 v = Vector2.UnitY.RotatedBy(Main.rand.NextFloatDirection() * 1.4f) * -Main.rand.NextFloat(1f, 3.5f);
                SoAParticles.SpawnDroplet(feet, v, Water, 2f, Main.rand.Next(18, 28));
            }
            SoAParticles.SpawnPuff(feet, new Vector2(0f, 0.4f), new Color(215, 240, 255), 2, 0.6f, 22, drag: 0.9f);
        }

        public override bool PreDraw(ref Color lightColor)
        {
            if (_path.Count < 2)
                return false;
            float fade = Dashing ? 1f : MathHelper.Clamp(Projectile.timeLeft / (float)Linger, 0f, 1f);
            SoATrail.Draw(CollectionsMarshal.AsSpan(_path),
                p => (HeadWidth * (1f - p) + 2f) * (0.4f + 0.6f * fade),
                p => Water * ((1f - p * 0.7f) * fade * 1.2f),
                TrailStyle.Tide);
            return false;
        }
    }
}
