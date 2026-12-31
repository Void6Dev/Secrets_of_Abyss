using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Common.Systems.CloakArena;
using SoADev.Common.Utils;
using SoADev.Content.NPCs.Bosses;

namespace SoADev.Content.Projectiles.VoidWandererFight
{
    // Украденное солнце — главная атака скитальца, раз за бой (VoidWanderer.Sun.cs). Он вытащил звезду из темноты за ареной,
    // и на глазах у игрока она проживает всю жизнь. По тикам от рывка:
    //   полдень   — огромное, кипящее, идёт по дальнему плану, поднимается и опускается, и жжёт всякого, кого видит. Спасает тень построек,
    //               но она движется, а сами постройки на свету сгорают: из тени в тень приходится перебегать;
    //   затмение  — он заводит на солнце луну. Светить нечем, но из-за её края бьют лучи и метут арену туда и обратно: весь жар собран
    //               в них, и постройки они режут за считаные тики;
    //   гигант    — луна лопается, осколки летят сквозь арену (MoonShard), звезда раздувается и краснеет. Не жжёт, но уже стоит
    //               на месте, и вокруг загорается граница будущего взрыва: пора бежать за неё;
    //   дыра      — схлопнулась. Срывает уцелевшие постройки и тянет к себе всё: подкладку мешка, пыль, осколки, игрока. Чем больше
    //               проглотила, тем шире она сама и тем сильнее и дальше тянет (Hunger). Музыка глохнет;
    //   сверхновая — бьёт всех, кого дыра удержала внутри границы. На её месте до конца боя в мешке остаётся туманность (StarRemnant).
    // Дорога, место гибели и лучи — из ai[0], каждый раз другие; ai[1] — босс. Все машины считают одно и то же,
    // ожоги каждый клиент проверяет по своему игроку. Рисунок — StolenSun.Draw.cs, свет и тень — StolenSun.Light.cs,
    // пожар и тяга дыры — StolenSun.Burn.cs.
    public partial class StolenSun : ModProjectile
    {
        private const int RiseTicks = 70, NoonEnd = 330;
        internal const int MoonFrom = 258, TotalAt = 348;       // луна показалась; закрыла целиком
        private const int BeamsAt = TotalAt + 22, BeamsFire = BeamsAt + 42, BeamsEnd = BeamsFire + 184;
        private const int CrackAt = BeamsEnd - 34;
        internal const int BurstAt = BeamsEnd + 22;
        private const int GiantTicks = 78, FallTicks = 20, HoleTicks = 180, NovaTicks = 14, FadeTicks = 56;
        internal const int FallAt = BurstAt + GiantTicks, HoleAt = FallAt + FallTicks, NovaAt = HoleAt + HoleTicks;
        internal const int LifeTicks = NovaAt + NovaTicks + FadeTicks;

        private const int HeatLimit = 46, HeatCool = 2;     // тиков на свету до ожога; в тени остывает быстрее
        private const int BeamHeat = 5;                     // луч затмения жжёт во столько раз быстрее
        private const int BurnDamage = 34, NovaDamage = 78, HoleDamage = 60, ShardDamage = 22;
        private const float BodyRadius = 264f;              // радиус диска в полный рост, px
        private const float GiantSize = 1.75f;
        internal const float HoleRadius = 92f;              // только раскрылась
        private const float HoleFull = 1.7f;                // во столько раз разрастается к взрыву
        internal const float NovaReach = 660f;              // докуда достаёт взрыв, px
        private const int CollapseSound = 74;               // последний вдох дыры перед взрывом
        private const int Frames = 4;

        private const int Beams = 5, Shards = 9;
        private const float BeamHalf = 0.062f;              // половина ширины луча, рад
        private const float BeamSweep = 0.85f;              // на сколько лучи уходят в сторону, прежде чем вернуться, рад

        private const int RoadSteps = 32, RoadTries = 10;

        private int _heat;
        private bool _struck;       // сверхновая этого игрока уже достала
        private Vector2 _start, _bend, _end, _nova, _born;
        private readonly float[] _road = new float[RoadSteps + 1];      // пройдено к этой точке кривой, px
        private float _moonSide;
        private bool _placed;

        private const int GoneTicks = 40;
        private float _gone;        // бой кончился раньше звезды: гаснет, 0..1
        internal float Alight => 1f - SoAEasing.SmoothStep(_gone);

        private float Age => LifeTicks - Projectile.timeLeft;

        public override string Texture => "SoADev/Content/Projectiles/VoidWanderer/StolenSun";

        public override void SetStaticDefaults()
        {
            Main.projFrames[Type] = Frames;
            ProjectileID.Sets.DrawScreenCheckFluff[Type] = 3000;
        }

        public override void SetDefaults()
        {
            Projectile.width = 60;
            Projectile.height = 60;
            Projectile.penetrate = -1;
            Projectile.tileCollide = false;
            Projectile.ignoreWater = true;
            Projectile.timeLeft = LifeTicks;
        }

        // --- Дорога ---

        private static float Ramp(float t, float from, float to) => MathHelper.Clamp((t - from) / (to - from), 0f, 1f);

        private float Roll(int i, float from, float to) => MathHelper.Lerp(from, to, VoidWanderer.HashOf((int)Projectile.ai[0], i));

        // Доли арены — в точку мира; в стенку не попадает, съезжает к середине
        private static Vector2 Place(float x, float y)
        {
            Rectangle area = CloakArenaSystem.Area;
            Vector2 middle = area.Center.ToVector2() * 16f, at = new((area.X + area.Width * x) * 16f, (area.Y + area.Height * y) * 16f);
            for (int i = 0; i < 40 && (!CloakArenaSystem.Inside(at) || Collision.SolidCollision(at - new Vector2(16f), 32, 32)); i++)
                at = Vector2.Lerp(at, middle, 0.05f);
            return at;
        }

        private void Choose()
        {
            _placed = true;
            // выходит из прорехи; где она на экране, у каждого клиента своё: дальний план едет за камерой
            _born = VoidWanderer.Of(Projectile.ai[1])?.RiftAt ?? Projectile.Center;
            // Из нескольких дорог — та, где звезда меньше всего идёт сквозь постройки: оттуда она не светит, и тень мигала бы
            int best = 0, least = int.MaxValue;
            for (int i = 0; i < RoadTries && least > 0; i++)
            {
                Lay(i);
                int walled = CountWalled();
                if (walled < least)
                    (best, least) = (i, walled);
            }
            Lay(best);
        }

        private void Lay(int variant)
        {
            float Pick(int i, float from, float to) => Roll(100 + variant * 10 + i, from, to);

            float side = Pick(0, 0f, 1f) < 0.5f ? -1f : 1f;
            // По вертикали — одна из четырёх дорог: дугой поверху, нырком понизу, снизу вверх, сверху вниз
            float high = Pick(1, 0.28f, 0.36f), low = Pick(2, 0.62f, 0.70f), middle = Pick(3, 0.44f, 0.54f);
            (float from, float by, float to) = (int)Pick(4, 0f, 3.999f) switch
            {
                0 => (low, high, middle),
                1 => (high, low, middle),
                2 => (low, middle, high),
                _ => (high, middle, low),
            };
            _start = Place(0.5f + side * Pick(5, 0.24f, 0.36f), from);
            _end = Place(0.5f - side * Pick(6, 0.10f, 0.24f), to);
            // дорога проходит через саму эту точку, а не только тянется к ней
            _bend = 2f * Place(0.5f + Pick(7, -0.10f, 0.10f), by) - (_start + _end) / 2f;
            _nova = Place(0.5f + side * Pick(8, -0.04f, 0.16f), Pick(9, 0.50f, 0.62f));        // гибнет не там, где застало затмение, и невысоко: пол под ней — тоже внутри взрыва
            _moonSide = -side;      // луна идёт навстречу

            Vector2 last = _start;
            for (int i = 1; i <= RoadSteps; i++)
            {
                Vector2 at = Curve(i / (float)RoadSteps);
                _road[i] = _road[i - 1] + Vector2.Distance(last, at);
                last = at;
            }
        }

        private int CountWalled()
        {
            int count = 0;
            for (int i = 0; i <= 2 * RoadSteps; i++)
            {
                Vector2 at = i <= RoadSteps ? Curve(i / (float)RoadSteps) : Vector2.Lerp(_end, _nova, i / (float)RoadSteps - 1f);
                if (Collision.SolidCollision(at - new Vector2(16f), 32, 32))
                    count++;
            }
            return count;
        }

        private Vector2 Curve(float p) => Vector2.Lerp(Vector2.Lerp(_start, _bend, p), Vector2.Lerp(_bend, _end, p), p);

        // Место на дороге, когда пройдена доля done её длины: идёт ровно, на изгибах не ускоряется
        private Vector2 RoadAt(float done)
        {
            float far = done * _road[RoadSteps];
            int i = 1;
            while (i < RoadSteps && _road[i] < far)
                i++;
            return Curve((i - 1 + Ramp(far, _road[i - 1], _road[i] + 0.001f)) / RoadSteps);
        }

        private void Move(float t)
        {
            if (t < RiseTicks)
                Projectile.Center = Vector2.Lerp(_born, _start, SoAEasing.SmoothStep(Ramp(t, 6f, RiseTicks)));
            else if (t < NoonEnd)
                Projectile.Center = RoadAt(Ramp(t, RiseTicks, NoonEnd));
            else
                Projectile.Center = Vector2.Lerp(_end, _nova, SoAEasing.SmoothStep(Ramp(t, TotalAt, BurstAt - 10)));
        }

        // --- Что сейчас со звездой ---

        // Размер: 1 — в полный рост. Гигант растёт толчками, как бьётся сердце
        private float Size
        {
            get
            {
                float t = Age;
                if (t < RiseTicks)
                    return MathHelper.Lerp(0.10f, 1f, SoAEasing.CubicOut(Ramp(t, 0f, RiseTicks)));
                if (t < BurstAt)
                    return 1f;
                if (t < FallAt)
                {
                    float beat = (t - BurstAt) % BeatTicks / BeatTicks;
                    return MathHelper.Lerp(1f, GiantSize, SoAEasing.SmoothStep(Ramp(t, BurstAt, FallAt - 8))) * (1f + 0.07f * MathF.Exp(-beat * 5f));
                }
                return t < HoleAt ? MathHelper.Lerp(GiantSize, 0.04f, SoAEasing.CubicIn(Ramp(t, FallAt, HoleAt))) : 0f;
            }
        }

        private const float BeatTicks = 26f;

        internal float Radius => BodyRadius * Size * Alight;

        private float Giant => Ramp(Age, BurstAt, BurstAt + 40);

        // Держат ли солнце и луну нити скитальца. Лопнула луна — нити порвались
        internal float Led => Ramp(Age, 4f, 30f) * (1f - Ramp(Age, BurstAt - 2, BurstAt + 6));
        internal float MoonLed => Ramp(Age, MoonFrom, MoonFrom + 14) * (1f - Ramp(Age, BurstAt - 2, BurstAt + 6));

        internal float MoonRadius => BodyRadius * 1.035f * Alight;
        internal Vector2 MoonAt => Projectile.Center + new Vector2(_moonSide * 1500f, -420f) * (1f - SoAEasing.SmoothStep(Ramp(Age, MoonFrom - 10, TotalAt)));
        private bool MoonThere => Age >= MoonFrom - 10 && Age < BurstAt;
        private float Covered => Age < MoonFrom || Age >= BurstAt ? 0f : 1f - MathHelper.Clamp(Vector2.Distance(MoonAt, Projectile.Center) / (BodyRadius * 2f), 0f, 1f);

        // Свет, который жжёт: только полдень. Луна лопнула — гигант и дыра уже не жгут
        private float Power => Age >= TotalAt ? 0f : Ramp(Age, RiseTicks * 0.5f, RiseTicks) * (1f - Ramp(Covered, 0.45f, 0.94f));

        // 1 — за миг до удара; Nova — сам удар и его угасание
        private float Nova => Age < NovaAt ? 0f : Alight * (1f - Ramp(Age, NovaAt + 3, NovaAt + NovaTicks + 22));

        // Докуда докатилась волна взрыва, px
        private float NovaFront => Age < NovaAt ? 0f : NovaReach * SoAEasing.CubicOut(Ramp(Age, NovaAt - 1, NovaAt + NovaTicks - 2));

        // Тепло на блоках арены
        internal float Warmth => Alight * MathHelper.Clamp(MathF.Max(0.75f * Power, MathF.Max(0.35f * Giant * (1f - Grip), Nova)), 0f, 1f);

        // Насколько сильна дыра: и пока солнце падает в неё
        internal float Grip => Age < FallAt || Age >= NovaAt ? 0f : Ramp(Age, FallAt, HoleAt + 10);

        // Сколько дыра уже проглотила: 0 — только раскрылась, 1 — вот-вот взрыв. От этого её размер и сила
        private float Hunger => Ramp(Age, HoleAt + 6, NovaAt - 30);

        // Горизонт сейчас, px
        private float HoleNow => HoleRadius * MathHelper.Lerp(1f, HoleFull, SoAEasing.SmoothStep(Hunger));

        // Доля от HoleNow: раскрылась, а перед ударом съёживается в точку
        private float HoleSize => Alight * SoAEasing.CubicOut(Ramp(Age, HoleAt - 7, HoleAt + 12)) * (1f - SoAEasing.SmoothStep(Ramp(Age, NovaAt - 18, NovaAt - 6)));

        // Лучи затмения: сперва нить, потом удар
        private float BeamPower => Ramp(Age, BeamsFire - 3, BeamsFire + 3) * (1f - Ramp(Age, BeamsEnd - 6, BeamsEnd + 8));
        private bool BeamsShown => Age >= BeamsAt && Age < BeamsEnd + 8;

        private float BeamAngle(int i)
        {
            float run = Ramp(Age, BeamsFire, BeamsEnd), way = Roll(12, 0f, 1f) < 0.5f ? -1f : 1f;
            return Roll(11, 0f, MathHelper.TwoPi) + MathHelper.TwoPi / Beams * (i + Roll(20 + i, -0.16f, 0.16f)) + way * BeamSweep * MathF.Sin(run * MathHelper.Pi);
        }

        // --- Ход ---

        public override void AI()
        {
            // Некого жечь, скиталец уходит: звезда замирает и гаснет вместе с ним
            if (_placed && _gone < 1f && CloakArenaSystem.Standing && VoidWanderer.Of(Projectile.ai[1]) is { State: VoidWanderer.EState.Leave })
            {
                _gone = MathF.Min(1f, _gone + 1f / GoneTicks);
                Projectile.timeLeft++;          // её время стоит
                if (!Main.dedServ)
                {
                    Shine();
                    CloakArenaBurn.Smoulder();
                    FlyTorn();
                }
                return;
            }
            if (!CloakArenaSystem.Standing || VoidWanderer.Of(Projectile.ai[1]) is not { State: VoidWanderer.EState.Sun })
            {
                Projectile.Kill();
                return;
            }
            if (!_placed)
            {
                Choose();
                _torn.Clear();
            }
            Projectile.velocity = Vector2.Zero;
            float t = Age;
            Move(t);
            if (t == BurstAt && VoidWanderer.Server)
                ThrowShards();
            Burn(t);
            if (Main.dedServ)
                return;

            Shine();
            CloakArenaBurn.Smoulder();
            FlyTorn();
            Sounds(t);
            Debris(t);
            BeamSparks();
            if (t == NovaAt)
                StarRemnant.Begin(Projectile.Center);
            Scorch(Main.LocalPlayer);
        }

        private void ThrowShards()
        {
            float turn = Roll(40, 0f, MathHelper.TwoPi);
            int damage = Main.npc[(int)Projectile.ai[1]].GetAttackDamage_ForProjectiles(ShardDamage, ShardDamage * 0.8f);
            for (int i = 0; i < Shards; i++)
            {
                float angle = turn + MathHelper.TwoPi / Shards * (i + Roll(41 + i, -0.3f, 0.3f));
                Projectile.NewProjectile(Projectile.GetSource_FromAI(), Projectile.Center + angle.ToRotationVector2() * 60f, Vector2.Zero,
                    ModContent.ProjectileType<MoonShard>(), damage, 3f, Main.myPlayer, angle, Projectile.ai[0] + i, 0f);
            }
        }

        private void Shine()
        {
            Vector3 color = Giant > 0f ? new Vector3(1.4f, 0.45f, 0.2f) : new Vector3(1.5f, 1.05f, 0.5f);
            float power = Alight * MathF.Max(Nova * 1.4f, MathF.Max(Power, Giant * (1f - Ramp(Age, FallAt, HoleAt)) * 0.8f));
            if (power > 0f)
            {
                for (int i = 0; i < 8; i++)
                    Lighting.AddLight(Projectile.Center + (i * MathHelper.PiOver4).ToRotationVector2() * Radius * 0.7f, color * power);
            }
            else if (MoonThere)
                Lighting.AddLight(Projectile.Center, 0.5f * Alight, 0.45f * Alight, 0.8f * Alight);
        }

        private void Sounds(float t)
        {
            void Play(SoundStyle style, float pitch, float volume = 1f) => SoundEngine.PlaySound(style with { Pitch = pitch, Volume = volume, MaxInstances = 3 });

            WandererMusic.Duck(t is >= FallAt and < NovaAt ? Ramp(t, FallAt, HoleAt) : 0f);
            switch ((int)t)
            {
                case 1:
                    Play(SoundID.DD2_BetsyFlameBreath, -0.6f);
                    break;
                case MoonFrom:
                    Play(SoundID.DD2_EtherianPortalOpen, -0.7f, 0.8f);
                    break;
                case TotalAt - 2:       // «кольцо с бриллиантом»
                    Play(SoundID.Item29, 0.35f, 0.9f);
                    Play(SoundID.DD2_EtherianPortalDryadTouch, -0.5f);
                    break;
                case BeamsAt:
                    Play(WandererSounds.Hum, 0.1f);
                    break;
                case BeamsFire:
                    Play(WandererSounds.SunBeams, 0f);
                    Punch(7f, 16);
                    break;
                case CrackAt or CrackAt + 18 or CrackAt + 32 or CrackAt + 44:
                    Play(SoundID.Item27, -0.7f + (t - CrackAt) * 0.012f);
                    Punch(3f, 8);
                    break;
                case BurstAt:
                    Play(SoundID.DD2_ExplosiveTrapExplode, -0.5f);
                    Play(SoundID.Item62, -0.5f, 0.9f);
                    Punch(12f, 24);
                    break;
                case FallAt:
                    Play(SoundID.DD2_BetsyWindAttack, -0.8f);
                    break;
                case NovaAt - CollapseSound:
                    Play(SoundID.DD2_BetsyWindAttack, -1f);
                    break;
                case HoleAt:
                    Play(SoundID.DD2_EtherianPortalOpen, -1f);
                    Punch(8f, 18);
                    break;
                case NovaAt:
                    Play(SoundID.DD2_BetsyFireballImpact, -0.4f);
                    Play(SoundID.Item14, -0.6f);
                    Play(SoundID.Item122, -0.6f);
                    ScreenShake.Punch(Main.LocalPlayer.Center, Vector2.UnitY, 22f, 9f, 46, -1f, "SoADev:StolenSun");
                    break;
            }
            // Сердце гиганта
            if (t > BurstAt && t < FallAt && (t - BurstAt) % BeatTicks == 0f)
            {
                Play(SoundID.DD2_OgreGroundPound, -0.6f, 0.9f);
                Punch(4f, 10);
            }
            // Дыра гудит под ногами и стихает: последние тики — тишина
            if (t > HoleAt && t < NovaAt - 14 && t % 10f == 0f)
                Punch(2.5f + 3.5f * Hunger, 10);
            if (t > HoleAt && t < NovaAt - CollapseSound && (t - HoleAt) % 26f == 6f)
                Play(SoundID.Item17, -0.8f, 0.35f);         // срывает постройки
        }

        private static void Punch(float strength, int ticks) => ScreenShake.Punch(Main.LocalPlayer.Center, Vector2.UnitY, strength, 8f, ticks, -1f, "SoADev:StolenSun");

        // Пыль: что летит от звезды и что летит в неё
        private void Debris(float t)
        {
            Vector2 sun = Projectile.Center;
            if (t == BurstAt)
            {
                for (int i = 0; i < 90; i++)
                {
                    Vector2 way = Main.rand.NextVector2Unit();
                    Dust.NewDustPerfect(sun + way * MoonRadius * Main.rand.NextFloat(0.2f, 1f), Main.rand.NextBool(3) ? DustID.SolarFlare : DustID.Stone, way * Main.rand.NextFloat(3f, 15f), 0, default, Main.rand.NextFloat(1f, 1.9f)).noGravity = true;
                }
            }
            else if (t == NovaAt)
            {
                for (int i = 0; i < 120; i++)
                    Dust.NewDustPerfect(sun, DustID.SolarFlare, Main.rand.NextVector2Unit() * Main.rand.NextFloat(6f, 30f), 0, default, Main.rand.NextFloat(1.2f, 2.2f)).noGravity = true;
            }
            if (Grip <= 0f || t > NovaAt - 10)
                return;
            // Вокруг игрока всё мелкое поднимается и летит к дыре по дуге, чем дальше, тем гуще и быстрее
            for (int i = 0; i < 5 + (int)(8f * Hunger); i++)
            {
                Vector2 at = Main.LocalPlayer.Center + new Vector2(Main.rand.NextFloat(-900f, 900f), Main.rand.NextFloat(-520f, 520f));
                Vector2 way = sun - at;
                float far = way.Length();
                if (far < 420f || !CloakArenaSystem.Inside(at) || Collision.SolidCollision(at, 2, 2))
                    continue;
                way /= far;
                Dust dust = Dust.NewDustPerfect(at, Main.rand.NextBool(3) ? DustID.SolarFlare : DustID.ShimmerSpark, (way + new Vector2(-way.Y, way.X) * 0.35f) * (7f + 12f * Grip + 9f * Hunger), 0, default, Main.rand.NextFloat(0.7f, 1.2f + 0.5f * Hunger));
                dust.noGravity = true;
            }
        }

        // --- Ожог ---

        // На свету игрок дымится всё сильнее, потом вспыхивает: видно, что пора в тень
        private void Scorch(Player me)
        {
            if (!me.active || me.dead || me.ghost)
                return;
            Swallow(me);
            // Волна бьёт, пока катится, но один раз: иначе неуязвимость от осколка за миг до неё спасала бы вернее бегства
            if (NovaFront > 0f && Age < NovaAt + NovaTicks && !_struck && !me.immune && Vector2.Distance(me.Center, Projectile.Center) < NovaFront)
            {
                _struck = true;
                Strike(me, NovaDamage, 9f, 240);
            }
            int heat = Power >= 0.95f ? 1 : BeamPower >= 0.95f && InBeam(me) ? BeamHeat : 0;
            if (heat == 0 || !Sees(me))
            {
                _heat = Math.Max(0, _heat - HeatCool);
                return;
            }
            _heat += heat;
            if (Main.rand.NextFloat() < 0.15f + 0.6f * _heat / HeatLimit)
            {
                Dust dust = Dust.NewDustDirect(me.position, me.width, me.height, Main.rand.NextBool(3) ? DustID.Smoke : DustID.Torch, 0f, -1.6f, 60, default, 1.1f);
                dust.noGravity = true;
            }
            if (_heat < HeatLimit || me.immune)
                return;
            _heat = 0;
            Strike(me, BurnDamage, 0f, 90);
        }

        private void Strike(Player me, int damage, float knockback, int fire)
        {
            NPC owner = Main.npc[(int)Projectile.ai[1]];
            me.Hurt(PlayerDeathReason.ByProjectile(-1, Projectile.whoAmI), owner.GetAttackDamage_ScaledByStrength(damage),
                me.Center.X < Projectile.Center.X ? -1 : 1, knockback: knockback);
            if (fire <= 0)
                return;
            me.AddBuff(BuffID.OnFire, fire);
            SoundEngine.PlaySound(SoundID.Item20 with { Volume = 0.8f }, me.Center);
        }

        private bool InBeam(Player me)
        {
            Vector2 way = me.Center - Projectile.Center;
            if (way.Length() < MoonRadius)
                return false;       // перед самой луной лучей нет
            float angle = way.ToRotation(), slack = 6f / MathF.Max(way.Length(), 1f);     // задел краем тела
            for (int i = 0; i < Beams; i++)
            {
                if (MathF.Abs(MathHelper.WrapAngle(angle - BeamAngle(i))) < BeamHalf + slack)
                    return true;
            }
            return false;
        }
    }
}
