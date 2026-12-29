using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Common.Graphics.Particles;
using SoADev.Common.Weapons;
using SoADev.Content.Items.Weapons;
using SoADev.Content.NPCs.Bosses.KingCrab;

namespace SoADev.Content.Projectiles
{
    // Зубодробилка в руке. Цикл замах → зарядка → удар — в ClubProjectile; здесь приливные
    // эффекты и ритм оружия: «тяжёлый удар → быстрые добивания».
    //  - Половина заряда: удар об землю выбивает из бойка клыки (ToothbreakerFang).
    //  - Полный заряд: оглушает, бьёт об землю ToothbreakerShockwave, молот на миг вязнет в цели.
    //  - Неполный удар по оглушённой цели (ToothbreakerCrack) — добивание: крит, хруст,
    //    из цели летят клыки в соседей
    public class ToothbreakerClub : ClubProjectile
    {
        private static readonly Color TideGlow = new(120, 205, 255, 0);
        // Пена — общий язык прилива (как у Короля-краба и конхи), клык — цвета спрайта ToothbreakerFang
        private static Color FoamCore => King_crab.FoamCore;
        private static Color FoamRim => King_crab.FoamRim;
        private static readonly Color Spray = new(150, 210, 255);
        internal static readonly Color ToothLight = new(222, 230, 250);
        internal static readonly Color ToothShade = new(124, 132, 178);

        private const float FinisherDamageMult = 1.25f; // поверх гарантированного крита
        private const int FullChargeHitstop = 3;
        private const int FinisherHitstop = 2;
        private const int SmashFangs = 3;
        private const int FinisherFangs = 2;

        // Звон с глухим ударом о землю следом
        private static readonly SoundStyle FinisherSound = new("SoADev/Assets/Sounds/Weapons/ToothbreakerFinisher")
        {
            Volume = 0.8f, PitchVariance = 0.08f, MaxInstances = 2,
        };

        public override string Texture => Toothbreaker.TexturePath;

        // Точки спрайта 82×72: хват на нижней четверти рукояти, центр бойка на оси рукояти
        // и середина плоской грани, которой молот бьёт вниз
        protected override Vector2 GripPixel => new(18f, 55f);
        protected override Vector2 HeadPixel => new(60f, 13f);
        protected override Vector2 FacePixel => new(80f, 19f);
        protected override float DrawScale => 1.15f;

        protected override int WindupTicks => 18;
        protected override int ChargeTicks => 36;
        protected override int ChargeStages => 2;
        protected override int SwingTicks => 18;

        protected override Color ChargeColor => TideGlow;
        protected override Color SmashDustColor => SoAVfx.TideSand;
        // За молотом — волна с рядом акульих клыков по кромке; чем сильнее заряд, тем крупнее клыки
        protected override SweepStyle? SwingSweep => new SweepStyle
        {
            Foam = new Color(232, 250, 255), Light = new Color(139, 199, 234), Body = new Color(86, 133, 196),
            Dark = new Color(57, 74, 150), Deep = new Color(35, 40, 88), Width = 42f, Reach = 10f,
            ToothHeight = 14f, ToothPitch = 15f, Tooth = new Color(240, 246, 255), ToothShade = ToothShade,
        };
        // Вспышка ступени не заливает молот белым целиком: поверх неё ещё кольцо и блик
        protected override float FlashStrength => 0.6f;
        // Боёк набирает воду: свечение растёт с зарядом, на полном — ровное, ободок пульсирует сам
        protected override float OverlayStrength => State == ClubState.Charging ? 0.22f * Charge : 0f;

        private Vector2 _lastHead;

        // Вода тянется к бойку струйками со сжимающегося кольца; полный заряд — боёк налит,
        // с него капает и по нему бегут блики
        protected override void OnChargeTick(Player owner)
        {
            if (Main.dedServ)
                return;

            Vector2 head = PixelToWorld(HeadPixel);
            Lighting.AddLight(head, new Vector3(0.15f, 0.45f, 0.6f) * (0.3f + 0.7f * Charge));
            if (FullCharge)
            {
                if (Main.rand.NextBool(7))
                    SoAParticles.SpawnGlint(head + Main.rand.NextVector2Circular(14f, 10f), FoamCore, Main.rand.NextFloat(8f, 14f), 10);
                if (Main.rand.NextBool(9))
                    SoAParticles.SpawnDroplet(head + Main.rand.NextVector2Circular(10f, 6f), new Vector2(0f, 0.5f), Spray, 2f, 30);
                return;
            }
            if (Charge <= 0f || !Main.rand.NextBool(2))
                return;

            const int travel = 9;
            float radius = MathHelper.Lerp(46f, 30f, Charge);
            Vector2 offset = Main.rand.NextVector2Unit() * radius;
            // Струйка закручивается к бойку по ходу удара
            Vector2 velocity = (-offset / travel).RotatedBy(0.4f * Direction);
            SoAParticles.SpawnStreak(head + offset, velocity, TideGlow * (0.45f + 0.55f * Charge), 2f, 0f, travel, 1.8f);
            if (Main.rand.NextBool(4))
            {
                Dust d = Dust.NewDustPerfect(head + offset * 0.6f, DustID.Water, -offset * 0.08f);
                d.noGravity = true;
                d.scale = 0.9f + Charge * 0.4f;
            }
        }

        // Ступень — кольцо стягивается в боёк и лопается пенной звездой; полный заряд — крупнее
        protected override void OnChargeStage(Player owner, int stage)
        {
            if (Main.dedServ)
                return;

            bool full = stage == ChargeStages;
            Vector2 head = PixelToWorld(HeadPixel);
            SoAImpactFx.Arc(head, full ? 96f : 64f, FoamCore, FoamRim, full ? 10 : 8, reverse: true);
            SoAImpactFx.Burst(head, full ? 56f : 36f, FoamCore, FoamRim, full ? 7 : 6, delay: full ? 8 : 6);
            SoAParticles.SpawnGlint(head, Color.White, full ? 28f : 18f, full ? 16 : 12);
            for (int i = 0; i < (full ? 10 : 5); i++)
            {
                Vector2 velocity = Main.rand.NextVector2CircularEdge(1f, 1f) * Main.rand.NextFloat(2f, full ? 4.5f : 3f);
                SoAParticles.SpawnDroplet(head, velocity, Spray, Main.rand.NextBool(4) ? 4f : 2f, Main.rand.Next(20, 32));
            }
        }

        protected override void OnSwingStart(Player owner) => _lastHead = PixelToWorld(HeadPixel);

        // Налитый водой боёк срывает с себя брызги по дуге удара
        protected override void OnSwingTick(Player owner, float progress)
        {
            Vector2 head = PixelToWorld(HeadPixel);
            Vector2 headVelocity = head - _lastHead;
            _lastHead = head;
            if (Main.dedServ || ChargeStage < 1)
                return;

            int count = FullCharge ? 3 : 1;
            for (int i = 0; i < count; i++)
            {
                Vector2 velocity = headVelocity * Main.rand.NextFloat(0.15f, 0.35f) + Main.rand.NextVector2Circular(1.2f, 1.2f);
                SoAParticles.SpawnDroplet(head + Main.rand.NextVector2Circular(12f, 12f), velocity,
                    Spray * Main.rand.NextFloat(0.7f, 1f), Main.rand.NextBool(5) ? 4f : 2f, Main.rand.Next(18, 30));
            }
        }

        protected override void OnSmash(Player owner, Vector2 face)
        {
            if (FullCharge)
            {
                if (Projectile.owner == Main.myPlayer)
                {
                    Projectile.NewProjectile(Projectile.GetSource_FromThis(), face, Vector2.Zero,
                        ModContent.ProjectileType<ToothbreakerShockwave>(),
                        (int)(Projectile.damage * ToothbreakerShockwave.DamageMult), Projectile.knockBack,
                        Projectile.owner);
                }
                return;
            }

            if (ChargeStage < 1)
                return;

            // Всплеск и клыки веером вверх, чуть вперёд по ходу удара
            if (!Main.dedServ)
            {
                SoAImpactFx.Burst(face, 76f, FoamCore, FoamRim, 8, half: true);
                SoAImpactFx.Arc(face, 130f, FoamCore, FoamRim, 12, half: true, delay: 1);
                for (int i = 0; i < 10; i++)
                {
                    Vector2 velocity = (-MathHelper.PiOver2 + Direction * 0.3f + Main.rand.NextFloatDirection() * 0.9f).ToRotationVector2()
                        * Main.rand.NextFloat(3f, 7f);
                    SoAParticles.SpawnDroplet(face + new Vector2(Main.rand.NextFloatDirection() * 10f, -4f), velocity,
                        Spray, Main.rand.NextBool(4) ? 4f : 2f, Main.rand.Next(22, 36));
                }
                ToothChips(face, 6);
                CrackGround(face, 1);
            }
            if (Projectile.owner != Main.myPlayer)
                return;
            for (int i = 0; i < SmashFangs; i++)
            {
                float spread = (i - (SmashFangs - 1) / 2f) * 0.45f + Main.rand.NextFloat(-0.12f, 0.12f);
                float angle = -MathHelper.PiOver2 + Direction * 0.35f + spread;
                ToothbreakerFang.Spawn(Projectile, face - new Vector2(0f, 6f),
                    angle.ToRotationVector2() * Main.rand.NextFloat(6.5f, 8.5f));
            }
        }

        private bool IsFinisher(NPC target) => !FullCharge && ToothbreakerCrack.Cracked(target);

        protected override void ModifyClubHit(NPC target, ref NPC.HitModifiers modifiers)
        {
            if (!IsFinisher(target))
                return;
            modifiers.SetCrit();
            modifiers.SourceDamage *= FinisherDamageMult;
        }

        protected override void OnClubHit(NPC target)
        {
            if (FullCharge)
            {
                ToothbreakerCrack.Crack(target);
                Hitstop(FullChargeHitstop);
                return;
            }

            if (!IsFinisher(target))
                return;

            Hitstop(FinisherHitstop);
            Vector2 at = Vector2.Lerp(Projectile.Center, target.Center, 0.6f);
            if (!Main.dedServ)
            {
                SoundEngine.PlaySound(FinisherSound, at);
                // Кадр удара: белая звезда с пенной кромкой и кольцо — хруст читается глазом
                SoAImpactFx.Burst(at, 100f, Color.White, FoamRim, 8);
                SoAImpactFx.Arc(at, 120f, FoamCore, FoamRim, 10, delay: 1);
                SoAParticles.SpawnGlint(at, Color.White, 34f, 12);
                ToothChips(at, 9);
                ScreenShake.Punch(at, new Vector2(Direction, 0f), 3f, 9f, 10, 900f, "ToothbreakerFinisher");
            }

            // Клыки вылетают из цели вверх и прочь от игрока — в тех, кто стоит за ней
            if (Projectile.owner != Main.myPlayer)
                return;
            for (int i = 0; i < FinisherFangs; i++)
            {
                float angle = -MathHelper.PiOver2 + Direction * Main.rand.NextFloat(0.4f, 1.1f);
                ToothbreakerFang.Spawn(Projectile, target.Center, angle.ToRotationVector2() * Main.rand.NextFloat(5f, 8f), target);
            }
        }

        // Осколки клыков: кувыркаются и блестят гранями; ванильная костяная крошка — для массы
        internal static void ToothChips(Vector2 at, int count)
        {
            for (int i = 0; i < count; i++)
            {
                var velocity = new Vector2(Main.rand.NextFloat(-3.5f, 3.5f), -Main.rand.NextFloat(2f, 5.5f));
                SoAParticles.SpawnShard(at, velocity, Main.rand.NextBool(3) ? ToothShade : ToothLight,
                    Main.rand.NextBool(3) ? 6f : 4f, Main.rand.Next(40, 60));
                if (i % 2 == 0)
                {
                    Dust d = Dust.NewDustPerfect(at, DustID.Bone, velocity * 0.7f);
                    d.scale = Main.rand.NextFloat(0.7f, 1f);
                }
            }
        }

        // Трещины по настоящим блокам под ударом, как от кирки (без сдвига самих тайлов)
        internal static void CrackGround(Vector2 at, int radius)
        {
            int centerX = (int)(at.X / 16f);
            int fromY = (int)((at.Y - 8f) / 16f);
            for (int x = centerX - radius; x <= centerX + radius; x++)
            {
                for (int y = fromY; y <= fromY + 2; y++)
                {
                    if (!WorldGen.InWorld(x, y) || !WorldGen.SolidTile(x, y))
                        continue;
                    int stage = System.Math.Clamp(3 - System.Math.Abs(x - centerX) - Main.rand.Next(2), 0, 3);
                    SoAParticles.SpawnTileCrack(x, y, stage, 200 + Main.rand.Next(60));
                    break;
                }
            }
        }
    }
}
