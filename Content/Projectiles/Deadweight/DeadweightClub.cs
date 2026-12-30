using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Common.Graphics.Particles;
using SoADev.Common.Weapons;
using SoADev.Content.Items.Weapons;
using SoADev.Content.NPCs.Enemies;

namespace SoADev.Content.Projectiles
{
    // Причальная свая в руке (цикл — ClubProjectile). Берёт не темпом, а весом и охватом:
    //  - половина заряда: удар о землю гонит волну вперёд;
    //  - полный: волны в обе стороны и колокольный удар, как у старосты.
    // Волна — DeadweightWave: бежит по земле, мосткам и воде, проходит сквозь врагов
    public class DeadweightClub : ClubProjectile
    {
        private const float WaveDamageMult = 0.8f;
        private const int FullChargeHitstop = 4;
        private static readonly Color BloodGlow = new(255, 70, 50, 0);
        private static readonly Color MudDust = new(96, 74, 62);

        private static readonly SoundStyle Toll = new("SoADev/Assets/Sounds/Tide/DrownedBell") { Volume = 0.45f, Pitch = 0.15f, MaxInstances = 2 };

        public override string Texture => Deadweight.HeldTexturePath;

        // Точки спрайта 96×96, ось рукояти — диагональ
        protected override Vector2 GripPixel => new(27f, 68f);
        protected override Vector2 HeadPixel => new(66f, 29f);
        protected override Vector2 FacePixel => new(80f, 38f);
        protected override Vector2 TipPixel => new(88f, 7f);
        protected override float HitWidth => 37f;

        protected override int WindupTicks => 18;
        protected override int ChargeTicks => 34;
        protected override int ChargeStages => 2;
        protected override int SwingTicks => 17;
        protected override float FullDamageMult => 1.9f;

        protected override Color ChargeColor => BloodGlow;
        protected override Color SmashDustColor => new(150, 110, 100);
        protected override float FlashStrength => 0.5f;
        protected override float RimStrength => base.RimStrength * 0.45f;
        protected override float OverlayStrength => State == ClubState.Charging ? 0.2f * Charge : 0f;

        // Цвета воды — со спрайта волны (ElderWave), как и у всплеска
        protected override SweepStyle? SwingSweep => new SweepStyle
        {
            Foam = new Color(255, 182, 153), Light = new Color(224, 92, 78), Body = new Color(177, 44, 54),
            Dark = new Color(110, 22, 42), Deep = new Color(43, 9, 28), Width = 46f, Reach = 4f,
        };

        private readonly DeadweightTackle _tackle = new();

        public override void AI()
        {
            base.AI();
            if (!Main.dedServ && Projectile.active)
                _tackle.Step(PixelToWorld(DeadweightTackle.HookPixel), ShownScale, onGround: true);
        }

        public override bool PreDraw(ref Color lightColor)
        {
            base.PreDraw(ref lightColor);
            _tackle.Draw(lightColor, ShownScale, new Vector2(0f, Main.player[Projectile.owner].gfxOffY));
            return false;
        }

        private static Color Spray => Main.rand.NextBool(3) ? DrownedHauler.BloodFoam : DrownedHauler.BloodWater;
        private static float SprayStep => Main.rand.NextBool(3) ? 4f : 2f;

        // Свая пьёт воду из земли: капли поднимаются к бойку. Налилась — с неё течёт
        protected override void OnChargeTick(Player owner)
        {
            if (Main.dedServ || Charge <= 0f)
                return;
            Vector2 head = PixelToWorld(HeadPixel);
            Lighting.AddLight(head, 0.5f * Charge, 0.1f * Charge, 0.08f * Charge);
            if (FullCharge)
            {
                if (Main.rand.NextBool(3))
                    SoAParticles.SpawnBloodDrop(head + Main.rand.NextVector2Circular(14f, 14f), new Vector2(0f, 0.5f), Spray, SprayStep, 30);
                return;
            }
            const int travel = 18;
            Vector2 from = (owner.gravDir == -1f ? owner.Top : owner.Bottom) + new Vector2(Main.rand.NextFloat(-70f, 70f), -2f * owner.gravDir);
            SoAParticles.SpawnBloodDrop(from, (head - from) / travel, Spray, SprayStep, travel, gravity: 0f, drag: 1f);
        }

        // Ступень заряда: вода выплёскивается из бойка
        protected override void OnChargeStage(Player owner, int stage)
        {
            if (Main.dedServ)
                return;
            bool full = stage == ChargeStages;
            Vector2 head = PixelToWorld(HeadPixel);
            SoAParticles.SpawnGlint(head, DrownedHauler.BloodFoam, full ? 30f : 18f, full ? 14 : 10);
            for (int i = 0; i < (full ? 14 : 7); i++)
                SoAParticles.SpawnBloodDrop(head, Main.rand.NextVector2CircularEdge(1f, 1f) * Main.rand.NextFloat(1.5f, full ? 4.5f : 3f),
                    Spray, SprayStep, Main.rand.Next(20, 32));
        }

        // Брызги срываются с бойка по касательной к дуге
        protected override void OnSwingTick(Player owner, float progress)
        {
            if (Main.dedServ || ChargeStage < 1 || !TryGetSwingArc(1, out Vector2 shoulder, out Vector2 tip, out _))
                return;
            Vector2 along = (tip - shoulder).SafeNormalize(Vector2.UnitY).RotatedBy(MathHelper.PiOver2 * SwingSide);
            float speed = MathHelper.Lerp(7f, 2f, progress);
            for (int i = 0; i < 1 + ChargeStage; i++)
                SoAParticles.SpawnBloodDrop(Vector2.Lerp(shoulder, tip, Main.rand.NextFloat(0.75f, 1.05f)),
                    along * speed * Main.rand.NextFloat(0.4f, 1f) + Main.rand.NextVector2Circular(1f, 1f), Spray, SprayStep, 28);
        }

        protected override void OnSmash(Player owner, Vector2 face)
        {
            if (ChargeStage < 1)
                return;

            if (!Main.dedServ)
                SmashSplash(face);
            if (Projectile.owner != Main.myPlayer)
                return;

            Wave(face, Direction);
            if (FullCharge)
                Wave(face, -Direction);
        }

        // Из-под сваи бьёт столб воды и раскалывается на гребни, из них выбегают волны;
        // земля трескается, летят её куски
        private void SmashSplash(Vector2 face)
        {
            bool full = FullCharge;
            SoAImpactFx.Crown(face, full ? 240f : 150f, full ? 104f : 68f, full ? 0f : Direction, full ? 30 : 24);
            ToothbreakerClub.CrackGround(face, full ? 2 : 1);

            int tileX = (int)(face.X / 16f), tileY = (int)((face.Y + 10f) / 16f);
            for (int i = 0; i < (full ? 3 : 2); i++)
                SoAParticles.SpawnTileChunk(face + new Vector2(Main.rand.NextFloat(-16f, 16f), -4f),
                    new Vector2(Main.rand.NextFloat(-4f, 4f), -Main.rand.NextFloat(3f, full ? 7.5f : 5f)), tileX, tileY, MudDust, 70);
            for (int i = 0; i < (full ? 34 : 16); i++)
            {
                float side = full ? Main.rand.NextFloat(-1f, 1f) : Direction * Main.rand.NextFloat(-0.3f, 1f);
                SoAParticles.SpawnBloodDrop(face + new Vector2(side * 24f, -4f),
                    new Vector2(side * 5.5f, -Main.rand.NextFloat(2f, full ? 9f : 6f)), Spray, SprayStep, Main.rand.Next(30, 50));
            }
            SoAParticles.AddLight(face - new Vector2(0f, 20f), new Color(255, 90, 70), full ? 1f : 0.6f, 16);
            if (full)
                SoundEngine.PlaySound(Toll, face);
        }

        private void Wave(Vector2 face, int side) => DeadweightWave.Spawn(Projectile, face, side, WaveDamageMult);

        protected override void OnClubHit(NPC target)
        {
            if (FullCharge)
                Hitstop(FullChargeHitstop);
        }
    }
}
