using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using SoADev.Common.Utils;
using System;
using Terraria;
using Terraria.Audio;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ModLoader;

namespace SoADev.Content.Projectiles
{
    // Стрела бездны — маленький глубинный хищник: клык ихтиофанга и приманка удильщика на хвосте.
    // Вонзается и светит; на огонёк сворачивают остальные стрелы бездны, даже на суше.
    // Четвёртая в одной жертве смыкает пасть: все ныряют внутрь и кусают разом.
    // Жертва умерла раньше — стая вырывается и плывёт к следующей.
    // Под водой стрела охотится сама, огонёк ей не нужен
    public class AbyssArrowProjectile : ModProjectile
    {
        private enum Phase { Flying, Latched, Diving, Freed }

        // Полёт
        private const int GravityDelayTicks = 15;
        private const float Gravity = 0.1f;
        private const float MaxFallSpeed = 16f;
        private const int FlightLifetime = 600;

        // Охота: поворот за тик; растёт, пока стрела видит цель, чтобы она не кружила вокруг неё
        private const float LureRange = 360f;
        private const float WaterHuntRange = 400f;
        private const float TurnPerTick = 0.06f;
        private const float TurnGrowth = 0.004f;
        private const float MaxTurn = 0.24f;

        // Укус
        private const int PackSize = 4;
        private const float BiteDamage = 1.5f;
        private const int LatchTicks = 360;
        private const int DiveTicks = 10;
        private const float SinkDepth = 9f;

        // Освободившаяся стая
        private const float FreedSpeed = 9f;
        private const int FreedLifetime = 90;

        private const int FrameCount = 3;
        private const int FrameHeight = 40;
        private const int FangHeight = 12;      // часть кадра, ушедшая в тело
        private const int LureFromTip = 35;     // от острия до середины огонька
        private const int TrailLength = 9;

        private static readonly Color LureLight = new(70, 225, 205);

        private static readonly SoundStyle LatchSound = new("SoADev/Assets/Sounds/Swamp/LeechLatch")
            { Volume = 0.35f, Pitch = 0.35f, PitchVariance = 0.2f, MaxInstances = 3 };
        private static readonly SoundStyle BiteSound = new("SoADev/Assets/Sounds/Tide/SeaBeastBite")
            { Volume = 0.4f, Pitch = 0.6f, PitchVariance = 0.15f, MaxInstances = 2 };

        // До какого тика на враге горит огонёк. Пишут вонзившиеся стрелы, читают летящие
        private static readonly uint[] _litUntil = new uint[Main.maxNPCs];

        private static Asset<Texture2D> _lure;

        private Phase State
        {
            get => (Phase)(int)Projectile.ai[0];
            set => Projectile.ai[0] = (float)value;
        }
        private int Host => (int)Projectile.ai[1];
        private ref float Timer => ref Projectile.ai[2];

        private ref float CruiseSpeed => ref Projectile.localAI[0];
        private ref float HuntTicks => ref Projectile.localAI[1];

        private int _hostType;      // место погибшего врага может сразу занять другой
        private bool _leader;       // кусает за всю стаю; знает только владелец
        private bool _biting;
        private bool _freedOnce;    // вырваться можно один раз, вторая жертва последняя

        private bool InFlight => State is Phase.Flying or Phase.Freed;

        public override void SetStaticDefaults()
        {
            Main.projFrames[Type] = FrameCount;
            ProjectileID.Sets.TrailCacheLength[Type] = TrailLength;
            ProjectileID.Sets.TrailingMode[Type] = 2;
            ProjectileID.Sets.CultistIsResistantTo[Type] = true;    // как всё самонаводящееся
        }

        public override void Load()
        {
            if (!Main.dedServ)
                _lure = ModContent.Request<Texture2D>("SoADev/Content/Projectiles/AbyssArrowProjectile_Lure");
        }

        public override void Unload() => _lure = null;

        public override void SetDefaults()
        {
            Projectile.width = 10;
            Projectile.height = 10;
            Projectile.friendly = true;
            Projectile.DamageType = DamageClass.Ranged;
            Projectile.arrow = true;
            Projectile.penetrate = -1;              // после попадания живёт дальше, уже в теле
            Projectile.usesLocalNPCImmunity = true;
            Projectile.localNPCHitCooldown = -1;
            Projectile.timeLeft = FlightLifetime;
            Projectile.ignoreWater = true;
            Projectile.aiStyle = -1;
        }

        public override void AI()
        {
            Timer++;

            // Фаза приходит по сети, поэтому столкновения выводятся из неё на каждом клиенте.
            // В обычном полёте флаг не трогаем: его мог снять лук
            if (State != Phase.Flying)
                Projectile.tileCollide = State == Phase.Freed;

            switch (State)
            {
                case Phase.Flying:
                case Phase.Freed:
                    Fly();
                    break;
                case Phase.Latched:
                    Hold(1f);
                    break;
                case Phase.Diving:
                    Dive();
                    break;
            }
        }

        // ---------- полёт ----------

        private void Fly()
        {
            if (CruiseSpeed <= 0f)
                CruiseSpeed = Math.Max(Projectile.velocity.Length(), 1f);

            _hostType = 0;
            if (State == Phase.Freed && Timer <= 1f)
                Array.Clear(Projectile.oldPos);     // последняя поза в теле: от неё след шёл бы углом

            bool underwater = SoACombat.IsInWater(Projectile.Center);
            NPC prey = FindPrey(underwater);

            if (prey != null)
            {
                HuntTicks++;
                float growth = State == Phase.Freed ? TurnGrowth * 2f : TurnGrowth;
                float turn = Math.Min(TurnPerTick + HuntTicks * growth, MaxTurn);
                float heading = Projectile.velocity.ToRotation()
                    .AngleTowards((prey.Center - Projectile.Center).ToRotation(), turn);
                Projectile.velocity = heading.ToRotationVector2() * CruiseSpeed;
            }
            else
            {
                HuntTicks = 0f;
                if (!underwater && Timer > GravityDelayTicks)
                    Projectile.velocity.Y = Math.Min(Projectile.velocity.Y + Gravity, MaxFallSpeed);
            }

            Projectile.rotation = Projectile.velocity.ToRotation() + MathHelper.PiOver2;

            // Пока добычи нет, это просто стрела; почуяв её, она оживает и гребёт хвостом
            Wag(prey != null ? 4 : 0);

            Vector2 lure = LurePosition;
            Lighting.AddLight(lure, LureLight.ToVector3() * 0.35f);

            if (underwater && Main.rand.NextBool(5))
            {
                Dust bubble = Dust.NewDustPerfect(lure, DustID.BubbleBurst_White, -Projectile.velocity * 0.05f, 120, default, 0.7f);
                bubble.noGravity = true;
            }
        }

        // Сначала огонёк сородича, и только под водой — любой враг
        private NPC FindPrey(bool underwater)
        {
            NPC lit = null;
            float best = LureRange;

            foreach (NPC npc in Main.ActiveNPCs)
            {
                // Счётчик тиков в новом мире идёт с нуля, поэтому сравниваем разностью: старые отметки в неё не попадают
                if (_litUntil[npc.whoAmI] - Main.GameUpdateCount > 2 || !Edible(npc))
                    continue;

                float distance = Projectile.Distance(npc.Center);
                if (distance < best && Collision.CanHitLine(Projectile.Center, 1, 1, npc.position, npc.width, npc.height))
                {
                    best = distance;
                    lit = npc;
                }
            }

            if (lit != null)
                return lit;

            return underwater || State == Phase.Freed
                ? SoACombat.FindClosestNPC(Projectile.Center, WaterHuntRange, requireLineOfSight: true)
                : null;
        }

        private static bool Edible(NPC npc) => npc.active && !npc.friendly && !npc.dontTakeDamage;

        // ---------- в теле ----------

        // velocity хранит смещение от центра жертвы: так оно само уходит остальным клиентам
        private void Hold(float depth)
        {
            Array.Clear(Projectile.oldPos);     // иначе вырвавшаяся стрела потянет след через всё старое

            NPC host = Main.npc[Host];
            if (_hostType == 0 && host.active)
                _hostType = host.type;

            if (!host.active || host.type != _hostType)
            {
                if (Projectile.owner == Main.myPlayer)
                    BreakFree();
                return;
            }

            Projectile.Center = host.Center + new Vector2(0f, host.gfxOffY) + Projectile.velocity * depth;

            if (State != Phase.Latched)
                return;

            _litUntil[Host] = Main.GameUpdateCount + 2;
            Wag(9);
            Lighting.AddLight(LurePosition, LureLight.ToVector3() * (0.4f + 0.1f * Pulse));

            if (Timer >= LatchTicks)
                Projectile.Kill();
        }

        // Короткий замах наружу и рывок к середине жертвы
        private void Dive()
        {
            float t = Math.Min(Timer / DiveTicks, 1f);
            Hold(t < 0.4f ? 1f + 0.25f * (t / 0.4f) : MathHelper.Lerp(1.25f, 0.15f, (t - 0.4f) / 0.6f));

            if (State != Phase.Diving || Timer < DiveTicks || Projectile.owner != Main.myPlayer)
                return;

            // Удар наносит обычная проверка попаданий этого же тика, следующий тик — конец
            if (_leader && !_biting)
            {
                _biting = true;
                Projectile.localNPCImmunity[Host] = 0;
                return;
            }

            Projectile.Kill();
        }

        private void BreakFree()
        {
            NPC next = SoACombat.FindClosestNPC(Projectile.Center, WaterHuntRange, requireLineOfSight: true);

            if (State != Phase.Latched || _freedOnce || next == null)
            {
                Projectile.Kill();
                return;
            }

            _freedOnce = true;
            State = Phase.Freed;
            Array.Clear(Projectile.localNPCImmunity);   // место погибшего мог занять новый враг
            Timer = 0f;
            HuntTicks = 0f;
            CruiseSpeed = FreedSpeed;
            // Фонтаном вверх и дугой к следующей жертве: вбок стрела сразу втыкалась бы в пол
            float side = Math.Sign(next.Center.X - Projectile.Center.X) * 0.5f;
            Projectile.velocity = (-Vector2.UnitY).RotatedBy(side).RotatedByRandom(0.6f) * FreedSpeed;
            Projectile.timeLeft = FreedLifetime;
            Projectile.netUpdate = true;
        }

        private void Latch(NPC target)
        {
            State = Phase.Latched;
            Projectile.ai[1] = target.whoAmI;
            Timer = 0f;
            _hostType = target.type;
            // Попадание засчитано по краю хитбокса, а он шире рисунка — вгоняем глубже
            Vector2 offset = Projectile.Center - target.Center;
            Projectile.velocity = offset.SafeNormalize(Vector2.Zero) * Math.Max(offset.Length() - SinkDepth, 2f);
            Projectile.timeLeft = LatchTicks + DiveTicks + 10;
            Projectile.netUpdate = true;
            SoundEngine.PlaySound(LatchSound, Projectile.Center);

            CloseJaws(target);
        }

        private void CloseJaws(NPC target)
        {
            int count = 0;
            foreach (Projectile other in Main.ActiveProjectiles)
            {
                if (InPack(other, target))
                    count++;
            }

            if (count < PackSize)
                return;

            foreach (Projectile other in Main.ActiveProjectiles)
            {
                if (!InPack(other, target))
                    continue;
                var arrow = (AbyssArrowProjectile)other.ModProjectile;
                arrow.State = Phase.Diving;
                arrow.Timer = 0f;
                other.netUpdate = true;
            }

            _leader = true;
        }

        private bool InPack(Projectile other, NPC target)
            => other.type == Type && other.owner == Projectile.owner
               && other.ModProjectile is AbyssArrowProjectile { State: Phase.Latched } arrow && arrow.Host == target.whoAmI;

        // ---------- попадания ----------

        public override bool ShouldUpdatePosition() => InFlight;

        public override bool? CanCutTiles() => InFlight ? null : false;

        public override bool? CanHitNPC(NPC target)
        {
            if (InFlight)
                return null;
            return _biting && target.whoAmI == Host ? null : false;
        }

        public override bool CanHitPvp(Player target) => InFlight;

        public override void ModifyHitNPC(NPC target, ref NPC.HitModifiers modifiers)
        {
            if (!_biting)
                return;
            modifiers.SourceDamage *= BiteDamage;
            modifiers.Knockback *= 0f;
        }

        public override void OnHitNPC(NPC target, NPC.HitInfo hit, int damageDone)
        {
            if (InFlight)
                Latch(target);
        }

        public override void OnHitPlayer(Player target, Player.HurtInfo info) => Projectile.Kill();

        public override bool OnTileCollide(Vector2 oldVelocity)
        {
            SoundEngine.PlaySound(SoundID.Dig, Projectile.position);
            return true;
        }

        public override void OnKill(int timeLeft)
        {
            if (Main.dedServ)
                return;

            if (State == Phase.Diving)
            {
                BiteFx();
                return;
            }

            // Огонёк гаснет
            Vector2 lure = LurePosition;
            for (int i = 0; i < 5; i++)
                Spark(lure, Main.rand.NextVector2Circular(1.6f, 1.6f), 0.9f);

            for (int i = 0; i < 4; i++)
            {
                Dust bone = Dust.NewDustDirect(Projectile.position, Projectile.width, Projectile.height, DustID.Bone,
                    0f, 0f, 60, new Color(155, 167, 206), 0.8f);
                bone.velocity *= 0.5f;
            }
        }

        // Каждая стрела стаи даёт свою часть: искры проходят жертву насквозь туда, куда она нырнула
        private void BiteFx()
        {
            Vector2 inward = -Projectile.velocity.SafeNormalize(Vector2.UnitY);
            for (int i = 0; i < 7; i++)
                Spark(Projectile.Center, inward.RotatedByRandom(0.35f) * Main.rand.NextFloat(2f, 7f), Main.rand.NextFloat(0.9f, 1.4f));

            // Владелец знает вожака, остальным хватит ограничения MaxInstances
            if (_leader || Projectile.owner != Main.myPlayer)
                SoundEngine.PlaySound(BiteSound, Projectile.Center);
        }

        private static void Spark(Vector2 at, Vector2 velocity, float scale)
        {
            Dust spark = Dust.NewDustPerfect(at, DustID.Vortex, velocity, 80, default, scale * 0.8f);
            spark.noGravity = true;
        }

        // ---------- рисунок ----------

        private float Pulse => MathF.Sin((Main.GameUpdateCount + Projectile.whoAmI * 17) * 0.12f);

        private Vector2 Forward => (Projectile.rotation - MathHelper.PiOver2).ToRotationVector2();

        private Vector2 LurePosition => Projectile.Center - Forward * (LureFromTip - Projectile.height / 2);

        private void Wag(int ticksPerFrame)
        {
            if (ticksPerFrame == 0)
            {
                Projectile.frame = 0;
                return;
            }
            // прямо — влево — прямо — вправо
            int step = (int)(Main.GameUpdateCount + Projectile.whoAmI * 5) / ticksPerFrame % 4;
            Projectile.frame = step switch { 1 => 1, 3 => 2, _ => 0 };
        }

        public override bool PreDraw(ref Color lightColor)
        {
            SpriteBatch batch = Main.spriteBatch;
            Vector2 tip = Projectile.Center + Forward * (Projectile.height / 2) - Main.screenPosition;

            if (InFlight)
                DrawTrail(batch);

            // Клык сидит в теле: рисуется только то, что торчит наружу
            int cut = InFlight ? 0 : FangHeight;
            Texture2D texture = TextureAssets.Projectile[Type].Value;
            Rectangle source = new(0, Projectile.frame * FrameHeight + cut, texture.Width, FrameHeight - cut);
            batch.Draw(texture, tip, source, lightColor, Projectile.rotation,
                new Vector2(texture.Width / 2f, -cut), 1f, SpriteEffects.None, 0f);

            DrawLure(batch, tip);
            return false;
        }

        // Сплошной световой штрих за огоньком: у хвоста толще, к концу тоньше и бледнее
        private void DrawTrail(SpriteBatch batch)
        {
            Texture2D pixel = TextureAssets.MagicPixel.Value;
            Vector2 from = LurePosition;

            for (int i = 1; i < TrailLength; i++)
            {
                if (Projectile.oldPos[i] == Vector2.Zero)
                    break;

                Vector2 forward = (Projectile.oldRot[i] - MathHelper.PiOver2).ToRotationVector2();
                Vector2 to = Projectile.oldPos[i] + Projectile.Size / 2f - forward * (LureFromTip - Projectile.height / 2);
                Vector2 step = to - from;
                float fade = 1f - i / (float)TrailLength;

                batch.Draw(pixel, from - Main.screenPosition, new Rectangle(0, 0, 1, 1),
                    (LureLight with { A = 0 }) * (fade * fade * 0.7f), step.ToRotation(), new Vector2(0f, 0.5f),
                    new Vector2(step.Length(), fade > 0.6f ? 4f : 2f), SpriteEffects.None, 0f);
                from = to;
            }
        }

        private void DrawLure(SpriteBatch batch, Vector2 tip)
        {
            Texture2D lure = _lure.Value;
            // хвост отклонён — огонёк вместе с ним
            float side = Projectile.frame switch { 1 => -4f, 2 => 4f, _ => 0f };
            Vector2 at = tip - Forward * LureFromTip + Projectile.rotation.ToRotationVector2() * side;
            float strength = State == Phase.Latched ? 0.85f + 0.15f * Pulse : State == Phase.Diving ? 1.3f : 0.8f;
            batch.Draw(lure, at, null, (Color.White with { A = 0 }) * strength, 0f, lure.Size() / 2f, 1f, SpriteEffects.None, 0f);
        }
    }
}
