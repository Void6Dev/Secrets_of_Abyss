using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics.Particles;
using SoADev.Common.Utils;
using SoADev.Content.Buffs;

namespace SoADev.Content.Projectiles
{
    // Струя Брызгуна: прямая, без дуги, пробивает врагов и броню, мочит цель.
    // Враг в воздухе сбит (KnockedDownDebuff): падает и бьётся о землю на SlamDamageScale урона струи.
    //
    // Вид — сжатая масса воды под давлением (Archerfish.fx, рисует ArcherfishFx):
    //   • тело — пиксельная форма вдоль оси полёта: плотная голова с рваным пенным лбом и
    //     бело-голубой жилой, тёмное брюхо и светлая спина, две нити-витка крутятся вокруг,
    //     внутри пузыри; хвост рвётся на комки и капли. Длина тела — путь за BodyTicks тиков,
    //     так что форма тянется со скоростью (в воде струя короче и толще) и никогда не рвётся
    //     на точки: она считается аналитически, а не собирается из частиц;
    //   • с тела срываются капли (падают), тонкие ленты (по бокам) и водяная пыль (хвост
    //     растворяется ванильной DungeonWater — как у Водяного скипетра). Частицы рождаются
    //     в каждом extraUpdate, то есть равномерно по пройденному пути;
    //   • у пасти — кольцо давления, на втором тике полёта — второе, поменьше.
    // Попадание во врага: голову сплющивает (squash), вспышка, чаша воды назад и вбок, прострел
    // насквозь, корона капель, вытянутые брызги по ходу удара и висящая взвесь. Каждый пробой
    // отнимает у струи часть воды (mass): дальше она летит тоньше. Серия попаданий по одному
    // врагу тише по вспышке, зато с него капает вода.
    // О блок: вода растекается вдоль поверхности, веер брызг, тело струи втягивается в стену.
    // Выдохлась — рвётся на капли. В воде — пузыри.
    //
    // Сеть: OnHitNPC бывает только у владельца. Он пишет в ai[0] счётчик попаданий, в ai[1] —
    // цель и шлёт netUpdate; остальные клиенты видят рост счётчика и играют тот же удар.
    // Свой удар владелец уже сыграл и по счётчику его не повторит
    public class ArcherfishJet : ModProjectile
    {
        private const int Pierce = 4;
        private const int ArmorPierce = 20;
        private const int LifeTicks = 45;
        private const int HitCooldownTicks = 10;
        private const int Updates = 3;                  // extraUpdates + 1
        private const float SlamDamageScale = 1.5f;

        private const int StreamDelay = 1;              // столько обновлений после вылета без частиц
        private const int FadeUpdates = 18;

        // Форма
        private const float BodyTicks = 3.2f;           // тело — путь за столько тиков
        private const float MaxBodyLength = 130f;
        private const float HeadHalfWidth = 7f;
        private const float TipAhead = 4f;              // кончик впереди центра хитбокса
        private const float PierceMassLoss = 0.8f;
        private const float MinMass = 0.55f;
        private const int SquashUpdates = 8;

        // Частицы, шанс 1 к N за обновление
        private const int DropletChance = 4;
        private const int MistChance = 2;
        private const int RibbonChance = 6;
        private const int BubbleChance = 4;

        private static readonly SoundStyle HitSplash = SoundID.SplashWeak with
        {
            Volume = 0.45f,
            PitchVariance = 0.25f,
            MaxInstances = 2,
            SoundLimitBehavior = SoundLimitBehavior.ReplaceOldest
        };

        private bool _started;
        private int _age;                               // обновлений с вылета
        private Vector2 _origin;                        // точка вылета: тело не тянется за неё
        private Vector2 _lastCenter;
        private float _speed;                           // px за тик, сглаженно (в воде меньше)
        private float _squash;
        private float _mass = 1f;
        private int _hitsSeen;
        private int _impactAge = -1;                    // в каком обновлении сыграли удар
        private bool _hitTile;
        private Vector2 _wallAt;
        private Vector2 _wallNormal;

        public override string Texture => "SoADev/Assets/Textures/Vfx/SoftGlow"; // не рисуется: струю рисует ArcherfishFx

        public override void SetDefaults()
        {
            Projectile.width = 10;
            Projectile.height = 10;
            Projectile.friendly = true;
            Projectile.DamageType = DamageClass.Ranged;
            Projectile.penetrate = Pierce;
            Projectile.ArmorPenetration = ArmorPierce;
            Projectile.extraUpdates = Updates - 1;
            Projectile.timeLeft = LifeTicks * Updates;
            Projectile.usesLocalNPCImmunity = true;
            Projectile.localNPCHitCooldown = HitCooldownTicks;
        }

        private float Fade => Math.Min(1f, Projectile.timeLeft / (float)FadeUpdates);
        private Vector2 Direction => Projectile.velocity.SafeNormalize(Vector2.UnitX);
        private Vector2 Tip => Projectile.Center + Direction * TipAhead;
        private float Seed => (Projectile.identity * 0.6180339f) % 1f;   // одинаков у всех клиентов
        private float Traveled => Math.Max(Vector2.Dot(Tip - _origin, Direction), 0f);
        // Медленнее (в воде) — короче и толще. Потерю воды на пробоях (mass) шейдер вычтет сам
        private float HalfWidth => HeadHalfWidth * MathHelper.Lerp(1.2f, 1f, Math.Min(_speed / 30f, 1f));
        private float BodyLength => Math.Min(Math.Min(Traveled, _speed * BodyTicks), MaxBodyLength) * (0.7f + 0.3f * _mass);

        public override void AI()
        {
            if (!_started)
            {
                _started = true;
                _origin = Projectile.Center;
                _lastCenter = Projectile.Center;
                _speed = Projectile.velocity.Length() * Updates;
            }
            _age++;
            // Скорость меряем по настоящему смещению: в воде ваниль двигает снаряд вполовину
            float step = Vector2.Distance(Projectile.Center, _lastCenter) * Updates;
            if (_age > 1)
                _speed = MathHelper.Lerp(_speed, step, 0.5f);
            _lastCenter = Projectile.Center;
            _squash = Math.Max(0f, _squash - 1f / SquashUpdates);

            if (Main.dedServ)
                return;

            // Чужая струя: удар пришёл по сети
            if (Projectile.owner != Main.myPlayer && (int)Projectile.ai[0] > _hitsSeen)
            {
                _hitsSeen = (int)Projectile.ai[0];
                int target = (int)Projectile.ai[1];
                if (target >= 0 && target < Main.maxNPCs && Main.npc[target].active)
                    Impact(Main.npc[target]);
            }

            Vector2 dir = Direction;
            float angle = dir.ToRotation();
            bool wet = Collision.WetCollision(Projectile.position, Projectile.width, Projectile.height);

            // Кольцо давления у пасти: вода вырвалась
            if (_age == 1)
                ArcherfishFx.Ring(_origin + dir * 2f, angle, 4f, 10f, 14f, 7);

            Lighting.AddLight(Projectile.Center, CrabStaffFx.Water.ToVector3() * (0.3f * Fade));
            if (_age <= StreamDelay)
                return;

            float length = BodyLength;
            float hw = HalfWidth * _mass;
            Vector2 tip = Tip;
            Vector2 normal = dir.RotatedBy(MathHelper.PiOver2);

            if (wet)
            {
                // Под водой струя тащит за собой пузыри
                if (Main.rand.NextBool(BubbleChance))
                    SoAParticles.SpawnBubble(tip - dir * length * Main.rand.NextFloat(0.2f, 0.9f) + normal * Main.rand.NextFloat(-hw, hw),
                        dir * Main.rand.NextFloat(0.3f, 1f), Main.rand.NextFloat(2f, 3.5f), new Color(200, 230, 255));
                return;
            }

            // Хвост растворяется водяной пылью — равномерно по пути, у самой оси
            if (Main.rand.NextBool(MistChance))
            {
                Vector2 mistAt = tip - dir * length * Main.rand.NextFloat(0.6f, 1.1f) + normal * Main.rand.NextFloat(-1f, 1f) * hw * 0.35f;
                Dust d = Dust.NewDustPerfect(mistAt, DustID.DungeonWater,
                    dir * _speed * Main.rand.NextFloat(0.02f, 0.06f) + Main.rand.NextVector2Circular(0.25f, 0.25f),
                    100, default, Main.rand.NextFloat(0.75f, 1.05f) * Fade);
                d.noGravity = true;
            }

            // Капли отрываются от боков тела и падают
            if (Main.rand.NextBool(DropletChance))
            {
                float side = Main.rand.NextBool() ? 1f : -1f;
                Vector2 at = tip - dir * length * Main.rand.NextFloat(0.15f, 0.6f) + normal * side * hw * 0.8f;
                Vector2 velocity = dir * _speed * Main.rand.NextFloat(0.06f, 0.18f)
                    + normal * side * Main.rand.NextFloat(0.5f, 1.6f) - Vector2.UnitY * Main.rand.NextFloat(1f);
                SoAParticles.SpawnDroplet(at, velocity, TideSpearFx.SprayColor(), Main.rand.NextBool(6) ? 4f : 2f,
                    Main.rand.Next(22, 34));
            }

            // Тонкие ленты срываются с плеч головы и отстают
            if (Main.rand.NextBool(RibbonChance))
            {
                float side = Main.rand.NextBool() ? 1f : -1f;
                Vector2 at = tip - dir * Main.rand.NextFloat(hw * 2f, Math.Max(length * 0.4f, hw * 2.5f)) + normal * side * (hw + 1f);
                Vector2 velocity = dir * _speed * Main.rand.NextFloat(0.22f, 0.36f) + normal * side * Main.rand.NextFloat(0.6f, 1.4f);
                SoAParticles.SpawnStreak(at, velocity, Color.Lerp(TideSpearFx.Crest, TideSpearFx.Foam, Main.rand.NextFloat()), 2f,
                    gravity: 0.08f, life: Main.rand.Next(7, 12), lengthPerSpeed: 1.6f);
            }
        }

        public override bool OnTileCollide(Vector2 oldVelocity)
        {
            _hitTile = true;
            // Нормаль поверхности: какую составляющую скорости срезал блок
            bool wall = Math.Abs(Projectile.velocity.X - oldVelocity.X) > 0.01f && Math.Abs(oldVelocity.X) > 0.01f;
            _wallNormal = wall ? new Vector2(-Math.Sign(oldVelocity.X), 0f) : new Vector2(0f, -Math.Sign(oldVelocity.Y));
            if (_wallNormal == Vector2.Zero)
                _wallNormal = -oldVelocity.SafeNormalize(Vector2.UnitY);
            _wallAt = Projectile.Center - _wallNormal * (Projectile.width / 2f);
            return true;
        }

        public override void OnHitNPC(NPC target, NPC.HitInfo hit, int damageDone)
        {
            SoACombat.Soak(target);
            KnockedDownDebuff.Apply(target, Main.player[Projectile.owner], (int)(Projectile.damage * SlamDamageScale));

            // Остальным клиентам: счётчик попаданий и цель
            Projectile.ai[0]++;
            Projectile.ai[1] = target.whoAmI;
            _hitsSeen = (int)Projectile.ai[0];
            Projectile.netUpdate = true;

            if (!Main.dedServ)
                Impact(target);
        }

        // Удар о врага — у владельца из OnHitNPC, у остальных по сети. Один раз на попадание
        private void Impact(NPC target)
        {
            if (_impactAge == _age)
                return;
            _impactAge = _age;

            Vector2 dir = Direction;
            Vector2 at = EntryPoint(target.Hitbox, Projectile.Center, dir);
            int streak = ArcherfishFx.RegisterHit(target.whoAmI);
            bool repeat = streak > 1;
            float mass = _mass;
            float flash = streak switch { 1 => 1f, 2 => 0.75f, _ => 0.55f };

            _squash = 1f;
            _mass = Math.Max(MinMass, _mass * PierceMassLoss);

            ArcherfishFx.Splat(at, dir.ToRotation(), 20f * mass + 6f, flash, true, 16);
            SoAParticles.AddLight(at, CrabStaffFx.Water, 0.7f * flash, 8);
            SoundEngine.PlaySound(HitSplash, at);

            Vector2 normal = dir.RotatedBy(MathHelper.PiOver2);
            // Корона: крупные и мелкие капли назад и вбок, с подбросом вверх
            int big = repeat ? 1 : 3;
            int small = repeat ? 3 : 7;
            for (int i = 0; i < big + small; i++)
            {
                float side = Main.rand.NextBool() ? 1f : -1f;
                Vector2 velocity = (-dir).RotatedBy(side * Main.rand.NextFloat(0.5f, 1.5f)) * Main.rand.NextFloat(2f, 5.5f)
                    - Vector2.UnitY * Main.rand.NextFloat(0.5f, 2f);
                SoAParticles.SpawnDroplet(at + normal * side * Main.rand.NextFloat(4f), velocity, TideSpearFx.SprayColor(),
                    i < big ? 4f : 2f, Main.rand.Next(26, 44));
            }
            // Вытянутые клочья: по ходу удара (вода насквозь) и вдоль поверхности цели
            int through = repeat ? 2 : 4;
            for (int i = 0; i < through; i++)
                SoAParticles.SpawnStreak(at + dir * 6f, dir.RotatedByRandom(0.55f) * Main.rand.NextFloat(5f, 9f),
                    Color.Lerp(TideSpearFx.Crest, TideSpearFx.Foam, Main.rand.NextFloat(0.7f)), Main.rand.NextFloat(2f, 3f),
                    gravity: 0.14f, life: Main.rand.Next(10, 16), lengthPerSpeed: 2f);
            for (int s = -1; s <= 1; s += 2)
                SoAParticles.SpawnStreak(at, (normal * s - dir * 0.35f).RotatedByRandom(0.25f) * Main.rand.NextFloat(4f, 6.5f),
                    TideSpearFx.Crest, 2f, gravity: 0.18f, life: Main.rand.Next(9, 14), lengthPerSpeed: 1.8f);
            // Взвесь: мелкие капли зависают в воздухе и медленно оседают
            int mist = repeat ? 2 : 6;
            for (int i = 0; i < mist; i++)
                SoAParticles.SpawnDroplet(at + Main.rand.NextVector2Circular(10f, 10f),
                    Main.rand.NextVector2Circular(1.2f, 1.2f) - dir * 0.6f, Color.Lerp(TideSpearFx.Crest, TideSpearFx.Foam, 0.5f) * 0.8f,
                    2f, Main.rand.Next(40, 70), gravity: 0.015f, drag: 0.92f);
            for (int i = 0; i < (repeat ? 2 : 4); i++)
            {
                Dust d = Dust.NewDustPerfect(at + Main.rand.NextVector2Circular(6f, 6f), DustID.DungeonWater,
                    (-dir).RotatedByRandom(1.2f) * Main.rand.NextFloat(1f, 3f), 100, default, Main.rand.NextFloat(1f, 1.4f));
                d.noGravity = true;
            }
            // Серия: враг промок — с низа стекает вода
            if (repeat)
            {
                Rectangle box = target.Hitbox;
                for (int i = 0; i < 2; i++)
                    SoAParticles.SpawnDroplet(new Vector2(Main.rand.NextFloat(box.Left + 4, box.Right - 4), box.Bottom - 2f),
                        new Vector2(Main.rand.NextFloat(-0.3f, 0.3f), Main.rand.NextFloat(0.2f, 0.8f)), TideSpearFx.SprayColor(),
                        2f, Main.rand.Next(24, 36));
            }
        }

        // Точка входа луча в хитбокс цели (слэб-метод); не попали — центр снаряда
        private static Vector2 EntryPoint(Rectangle box, Vector2 center, Vector2 dir)
        {
            Vector2 start = center - dir * 48f;
            float tMin = 0f, tMax = 96f;
            for (int axis = 0; axis < 2; axis++)
            {
                float s = axis == 0 ? start.X : start.Y;
                float d = axis == 0 ? dir.X : dir.Y;
                float lo = axis == 0 ? box.Left : box.Top;
                float hi = axis == 0 ? box.Right : box.Bottom;
                if (Math.Abs(d) < 0.0001f)
                {
                    if (s < lo || s > hi)
                        return center;
                    continue;
                }
                float t1 = (lo - s) / d, t2 = (hi - s) / d;
                tMin = Math.Max(tMin, Math.Min(t1, t2));
                tMax = Math.Min(tMax, Math.Max(t1, t2));
            }
            return tMin <= tMax ? start + dir * tMin : center;
        }

        public override void OnKill(int timeLeft)
        {
            if (Main.dedServ)
                return;
            Vector2 dir = Projectile.oldVelocity.SafeNormalize(Direction);
            float angle = dir.ToRotation();
            bool wet = Collision.WetCollision(Projectile.position, Projectile.width, Projectile.height);
            float length = BodyLength;
            if (wet)
            {
                for (int i = 0; i < 5; i++)
                    SoAParticles.SpawnBubble(Projectile.Center, Main.rand.NextVector2Circular(1.5f, 1.5f) - Vector2.UnitY * 0.5f,
                        Main.rand.NextFloat(2f, 4f), new Color(200, 230, 255));
                ArcherfishFx.Remnant(Tip, angle, length, HalfWidth, Traveled, _mass, true, Seed, 8);
                return;
            }
            if (_hitTile)
            {
                WallSplash(dir, length);
                return;
            }
            if (timeLeft <= 0)
            {
                // Выдохлась: голова распадается на капли, летящие дальше по ходу
                for (int i = 0; i < 4; i++)
                    SoAParticles.SpawnDroplet(Projectile.Center, Projectile.oldVelocity.RotatedByRandom(0.3f) * Main.rand.NextFloat(0.4f, 1f),
                        TideSpearFx.SprayColor(), Main.rand.NextBool(3) ? 4f : 2f, Main.rand.Next(26, 40));
                return;
            }
            // Исчерпала пробой на враге: тело втягивается в цель. У чужих клиентов последний удар
            // мог не дойти по сети раньше гибели снаряда — тогда всплеск без цели
            if (_impactAge != _age)
                ArcherfishFx.Splat(Projectile.Center, angle, 20f * _mass + 6f, 0.8f, false, 16);
            ArcherfishFx.Remnant(Tip, angle, length, HalfWidth, Traveled, _mass, false, Seed, 7);
        }

        // Удар о блок: тело втягивается в стену, вода растекается вдоль неё и брызжет веером
        private void WallSplash(Vector2 dir, float length)
        {
            Vector2 n = _wallNormal;
            Vector2 tangent = n.RotatedBy(MathHelper.PiOver2);
            float normalAngle = n.ToRotation();
            float slant = Vector2.Dot(dir, tangent);
            Vector2 at = _wallAt;

            ArcherfishFx.Wall(at, normalAngle, 18f * _mass + 6f, slant, 18);
            ArcherfishFx.Remnant(at, dir.ToRotation(), length, HalfWidth, Traveled + Vector2.Dot(at - Tip, dir), _mass, false, Seed, 7);
            SoAParticles.AddLight(at, CrabStaffFx.Water, 0.6f, 8);
            SoundEngine.PlaySound(HitSplash with { Volume = 0.3f, Pitch = -0.2f }, at);

            // Отражённые брызги веером от поверхности
            Vector2 reflect = Vector2.Reflect(dir, n);
            for (int i = 0; i < 7; i++)
                SoAParticles.SpawnDroplet(at + n * 2f, (reflect.RotatedByRandom(0.8f) * Main.rand.NextFloat(1.5f, 4.5f)) - Vector2.UnitY * Main.rand.NextFloat(1.5f),
                    TideSpearFx.SprayColor(), Main.rand.NextBool(3) ? 4f : 2f, Main.rand.Next(26, 42));
            // Вдоль поверхности — клочья в обе стороны, больше по ходу струи
            for (int i = 0; i < 4; i++)
            {
                float s = i < 3 ? (slant >= 0f ? 1f : -1f) : (slant >= 0f ? -1f : 1f);
                SoAParticles.SpawnStreak(at + n * 3f, (tangent * s + n * 0.35f).RotatedByRandom(0.2f) * Main.rand.NextFloat(3.5f, 6.5f),
                    Color.Lerp(TideSpearFx.Crest, TideSpearFx.Foam, Main.rand.NextFloat(0.6f)), 2f,
                    gravity: 0.16f, life: Main.rand.Next(9, 14), lengthPerSpeed: 1.8f);
            }
            // Взвесь у стены
            for (int i = 0; i < 4; i++)
                SoAParticles.SpawnDroplet(at + n * 6f + Main.rand.NextVector2Circular(8f, 8f), n * Main.rand.NextFloat(0.3f, 1f) + Main.rand.NextVector2Circular(0.6f, 0.6f),
                    Color.Lerp(TideSpearFx.Crest, TideSpearFx.Foam, 0.5f) * 0.8f, 2f, Main.rand.Next(40, 60), gravity: 0.015f, drag: 0.92f);
            // По стене стекают капли
            if (n.Y == 0f)
                for (int i = 0; i < 2; i++)
                    SoAParticles.SpawnDroplet(at + n * 2f + tangent * Main.rand.NextFloat(-6f, 6f), new Vector2(n.X * 0.2f, Main.rand.NextFloat(0.3f, 1f)),
                        TideSpearFx.SprayColor(), 2f, Main.rand.Next(30, 44));
        }

        // ---------- рисование ----------

        public override bool PreDraw(ref Color lightColor) => false;   // струю рисует ArcherfishFx

        internal void DrawJet()
        {
            if (!_started || _age <= StreamDelay)
                return;
            bool wet = Collision.WetCollision(Projectile.position, Projectile.width, Projectile.height);
            ArcherfishFx.DrawJet(Tip, Direction.ToRotation(), BodyLength, HalfWidth, _squash, 1f - Fade,
                Traveled, _age / (float)Updates, wet, _mass, Seed);
        }
    }
}
