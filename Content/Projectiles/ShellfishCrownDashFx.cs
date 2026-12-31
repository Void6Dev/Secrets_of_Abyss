using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Common.Graphics.Particles;
using SoADev.Common.Players;
using SoADev.Content.NPCs.Bosses.KingCrab;

namespace SoADev.Content.Projectiles
{
    // Эффект струи Крабьей короны и «Золочёная эгида»: струя воды из-за спины (у подъёма — из-под ног),
    // лента-шлейф за игроком и золотой блик короны. Урона нет, игрока не двигает — двигает
    // ShellfishCrownPlayer у владельца. Снаряд нужен, чтобы струю видели и другие игроки: его спавн
    // приходит по сети сам. ai[0] — угол направления струи, ai[1] = 1 — владелец сообщил, что струя
    // кончилась (подъём длится, пока держат клавишу). Шлейф — путь «сопла» игрока; потом хвост втягивается.
    public class ShellfishCrownDashFx : ModProjectile
    {
        private const int Linger = 26;          // столько живёт шлейф после струи
        private const int MaxLife = 90;         // страховка, если конец струи не дошёл по сети
        private const int MaxPoints = 24;
        private const float HeadWidth = 15f;
        private const float NoseShare = 0.25f;  // после струи нос ленты сходится в точку на этой доле пути

        private static readonly Color Water = new(110, 200, 255);

        private readonly List<Vector2> _path = new();

        public override string Texture => "SoADev/Content/Projectiles/KingCrab/KingCrabBubble"; // не рисуется

        private int Age => (int)Projectile.localAI[0];
        private bool Dashing => Projectile.ai[1] == 0f;
        private Vector2 Dir => Projectile.ai[0].ToRotationVector2();
        private Vector2 Back => -Dir;

        public override void SetDefaults()
        {
            Projectile.width = 8;
            Projectile.height = 8;
            Projectile.friendly = false;
            Projectile.hostile = false;
            Projectile.tileCollide = false;
            Projectile.ignoreWater = true;
            Projectile.penetrate = -1;
            Projectile.timeLeft = MaxLife;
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
            // «Сопло» — край игрока за спиной у струи: у подъёма это ноги
            Vector2 feet = owner.Center + new Vector2(0f, owner.gfxOffY) + Back * new Vector2(10f, 17f);

            // Конец струи: один раз гребень и отсчёт хвоста
            if (!Dashing && Projectile.localAI[1] == 0f)
            {
                Projectile.localAI[1] = 1f;
                Projectile.timeLeft = Linger;
                if (!Main.dedServ)
                    CrestFx(feet);
            }
            else if (Dashing && Projectile.timeLeft <= Linger)
                Projectile.ai[1] = 1f; // страховка: доиграть хвост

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

            // Эгида: золотая обводка персонажа, пока бьёт струя (GildedAegisPlayer)
            if (Dashing && owner.GetModPlayer<ShellfishCrownPlayer>().AllDirections)
                owner.GetModPlayer<GildedAegisPlayer>().MarkJet();

            if (Main.dedServ)
                return;

            if (Age == 1)
                LaunchFx(owner, feet);
            if (Dashing)
                JetFx(feet);
            Lighting.AddLight(feet, Water.ToVector3() * (Dashing ? 0.6f : 0.25f));
        }

        // Старт: всплеск из-под ног (из-за спины), кольцо пены, золотой блик на голове
        private void LaunchFx(Player owner, Vector2 feet)
        {
            Vector2 back = Back, side = back.RotatedBy(MathHelper.PiOver2);
            SoundEngine.PlaySound(CrabSounds.ShellfishCrownDash, feet);
            SoAImpactFx.Burst(feet, 70f, King_crab.FoamCore, King_crab.FoamRim, 6);
            SoAImpactFx.Arc(feet, 120f, King_crab.FoamCore, King_crab.FoamRim, 10);
            for (int i = 0; i < 12; i++)
            {
                Vector2 v = side * Main.rand.NextFloatDirection() * 3.5f + back * Main.rand.NextFloat(1f, 4.5f);
                SoAParticles.SpawnDroplet(feet + side * Main.rand.NextFloatDirection() * 8f, v, Water,
                    Main.rand.NextBool(3) ? 4f : 2f, Main.rand.Next(20, 32));
            }
            for (int i = 0; i < 6; i++)
            {
                Dust d = Dust.NewDustDirect(feet - new Vector2(10f, 4f), 20, 8, DustID.Water);
                d.velocity = side * Main.rand.NextFloatDirection() * 2f + back * Main.rand.NextFloat(1f, 3f);
            }
            SoAParticles.SpawnGlint(owner.Top + new Vector2(0f, 6f), King_crab.RoyalCore, 9f, 12);
            SoAParticles.SpawnGlow(feet, Vector2.Zero, Water * 0.5f, 20f, 70f, 10);
        }

        // На струе: из «сопла» бьёт вода — капли летят назад и в стороны, пузырьки
        private void JetFx(Vector2 feet)
        {
            Vector2 back = Back, side = back.RotatedBy(MathHelper.PiOver2);
            for (int i = 0; i < 2; i++)
                SoAParticles.SpawnDroplet(feet + side * Main.rand.NextFloatDirection() * 6f + back * 2f,
                    side * Main.rand.NextFloatDirection() * 1.6f + back * Main.rand.NextFloat(2f, 5f), Water,
                    Main.rand.NextBool(3) ? 4f : 2f, Main.rand.Next(16, 26));
            if (Age % 3 == 0)
                SoAParticles.SpawnBubble(feet + side * Main.rand.NextFloatDirection() * 8f + back * 4f,
                    side * Main.rand.NextFloatDirection() * 0.6f + back * Main.rand.NextFloat(0.2f, 1.2f),
                    Main.rand.NextFloat(3f, 6f), new Color(190, 230, 255), Main.rand.Next(26, 40));
        }

        // Конец струи: гребень рассыпается брызгами
        private void CrestFx(Vector2 feet)
        {
            SoundEngine.PlaySound(SoundID.SplashWeak with { Volume = 0.3f, Pitch = 0.2f, MaxInstances = 2 }, feet);
            for (int i = 0; i < 10; i++)
            {
                Vector2 v = Dir.RotatedBy(Main.rand.NextFloatDirection() * 1.4f) * Main.rand.NextFloat(1f, 3.5f);
                SoAParticles.SpawnDroplet(feet, v, Water, 2f, Main.rand.Next(18, 28));
            }
            SoAParticles.SpawnPuff(feet, Back * 0.4f, new Color(215, 240, 255), 2, 0.6f, 22, drag: 0.9f);
        }

        public override bool PreDraw(ref Color lightColor)
        {
            if (_path.Count < 2)
                return false;
            float fade = Dashing ? 1f : MathHelper.Clamp(Projectile.timeLeft / (float)Linger, 0f, 1f);
            SoATrail.Draw(CollectionsMarshal.AsSpan(_path),
                p => (HeadWidth * (1f - p) + 2f) * (0.4f + 0.6f * fade) * Nose(p),
                p => Water * ((1f - p * 0.7f) * fade * 1.2f),
                TrailStyle.Tide);
            return false;
        }

        // Пока бьёт струя, голову ленты закрывает игрок; потом он улетает, и плоский срез остался бы на виду
        private float Nose(float progress) => Dashing ? 1f : Math.Min(progress / NoseShare, 1f);
    }
}
