using System;
using System.IO;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Content.Items.Weapons;

namespace SoADev.Content.Projectiles
{
    // Осколок клинка Осколочного копья.
    //
    // Летит к курсору и остаётся там: висит в воздухе, торчит в стене или во враге. Пока он
    // снаружи — он узел, через который преломляется луч (ShardedSpearBeam). Узлы идут в порядке
    // броска: первым улетает остриё (номер 5), последним — кусок у рукояти (номер 0).
    //
    // Запас копья нигде не хранится: в клинке есть осколок, если его снаряда нет в мире.
    // Осколки уходят с острия и возвращаются в обратном порядке, поэтому в клинке всегда
    // куски 0..InHand-1, и у всех клиентов картинка одна.
    public class ShardedSpearShard : ModProjectile
    {
        public const int Count = 6;

        private const float FlySpeed = 12f;             // на подшаг, их два в тик
        private const float MaxThrow = 1000f;
        private const float MaxOwnerDistance = 1800f;
        private const int MaxAge = 60 * 20;
        private const int ReturnStagger = 3;
        private const float ReturnSpeed = 34f;
        private const float DockDistance = 26f;
        private const float ReturnDamage = 0.6f;
        private const float StuckDepth = 10f;
        private const int WaterFrames = 4;
        private const int WaterFrameTicks = 5;
        private const int LinkDotSpacing = 14;

        private enum State { Fly, Stuck, Hang, Return }

        private Vector2 _target;        // куда летит
        private Vector2 _stuckOffset;   // место во враге, в его осях
        private float _stuckRotation;
        private int _age;
        private int _returnDelay;
        private float _lit;             // 1 — сквозь осколок идёт луч
        private float _linkGlow;        // яркость нити к предыдущему узлу

        public override string Texture => "SoADev/Content/Projectiles/ShardedSpear/ShardedSpearShard";

        public int Index => (int)Projectile.ai[0];
        private State Phase
        {
            get => (State)(int)Projectile.ai[1];
            set => Projectile.ai[1] = (float)value;
        }

        public bool IsNode => Phase is State.Stuck or State.Hang;

        // Кто держит узел: номер врага или -1 — висит сам
        public int Host => Phase == State.Stuck ? (int)Projectile.ai[2] : -1;

        // ---------- осколки игрока ----------

        private static readonly ShardedSpearShard[] Found = new ShardedSpearShard[Count];

        // Осколки героя по номерам, null — осколок в клинке. Массив общий: не хранить
        public static ShardedSpearShard[] Of(Player owner)
        {
            Array.Clear(Found);
            int type = ModContent.ProjectileType<ShardedSpearShard>();
            foreach (Projectile projectile in Main.ActiveProjectiles)
            {
                if (projectile.type == type && projectile.owner == owner.whoAmI
                    && projectile.ModProjectile is ShardedSpearShard shard && shard.Index is >= 0 and < Count)
                    Found[shard.Index] = shard;
            }
            return Found;
        }

        public static int InHand(Player owner)
        {
            int index = Array.FindIndex(Of(owner), shard => shard != null);
            return index < 0 ? Count : index;
        }

        public static bool AnyReturning(Player owner)
            => Array.Exists(Of(owner), shard => shard is { Phase: State.Return });

        public static void Throw(Player owner, Vector2 from, Vector2 target, int damage, float knockback)
        {
            int index = InHand(owner) - 1;
            if (index < 0)
                return;

            Vector2 path = target - from;
            if (path.Length() > MaxThrow)
                target = from + Vector2.Normalize(path) * MaxThrow;
            Vector2 velocity = path.SafeNormalize(Vector2.UnitX) * FlySpeed;
            int id = Projectile.NewProjectile(owner.GetSource_ItemUse(owner.HeldItem), from, velocity,
                ModContent.ProjectileType<ShardedSpearShard>(), damage, knockback, owner.whoAmI, index);
            if (id < Main.maxProjectiles && Main.projectile[id].ModProjectile is ShardedSpearShard shard)
            {
                shard._target = target;
                Main.projectile[id].netUpdate = true;
            }
        }

        // Зовёт владелец: вода стягивает все осколки обратно, последний брошенный — первым
        public static void RecallAll(Player owner)
        {
            int order = 0;
            foreach (ShardedSpearShard shard in Of(owner))
            {
                if (shard == null || shard.Phase == State.Return)
                    continue;
                shard.Phase = State.Return;
                shard._returnDelay = order++ * ReturnStagger;
                Array.Clear(shard.Projectile.localNPCImmunity); // по дороге назад режет всех заново
                shard.Projectile.netUpdate = true;
            }
            if (order == 0)
                return;
            ShardedSpearHoldout.RaiseToCatch(owner);
            SoundEngine.PlaySound(SoundID.Item21 with { Pitch = 0.35f, Volume = 0.6f }, owner.Center);
        }

        // Луч проходит через узел: осколок разворачивается по выходящему лучу и горит
        public void Light(float exitAngle)
        {
            _lit = 1f;
            if (Phase == State.Hang)
                Projectile.rotation = Projectile.rotation.AngleLerp(exitAngle, 0.25f);
        }

        // ---------- жизнь ----------

        public override void SetStaticDefaults()
        {
            ProjectileID.Sets.TrailCacheLength[Type] = 10;
            ProjectileID.Sets.TrailingMode[Type] = 2;
        }

        public override void SetDefaults()
        {
            Projectile.width = Projectile.height = 12;
            Projectile.friendly = true;
            Projectile.DamageType = DamageClass.Magic;
            Projectile.penetrate = -1;
            Projectile.ignoreWater = true;
            Projectile.extraUpdates = 1;
            Projectile.timeLeft = 120;
            Projectile.netImportant = true;
            Projectile.usesLocalNPCImmunity = true;
            Projectile.localNPCHitCooldown = -1;
        }

        public override void SendExtraAI(BinaryWriter writer)
        {
            writer.WriteVector2(_target);
            writer.WriteVector2(_stuckOffset);
            writer.Write(_stuckRotation);
            writer.Write((byte)Math.Clamp(_returnDelay, 0, 255));
        }

        public override void ReceiveExtraAI(BinaryReader reader)
        {
            _target = reader.ReadVector2();
            _stuckOffset = reader.ReadVector2();
            _stuckRotation = reader.ReadSingle();
            _returnDelay = reader.ReadByte();
        }

        public override bool? CanDamage() => Phase is State.Fly or State.Return ? null : false;

        // Воткнувшись, в том же тике других уже не режет
        public override bool? CanHitNPC(NPC target) => Phase is State.Fly or State.Return ? null : false;

        public override void AI()
        {
            Player owner = Main.player[Projectile.owner];
            if (!owner.active || owner.dead)
            {
                Projectile.Kill();
                return;
            }

            Projectile.timeLeft = 120;
            switch (Phase)
            {
                case State.Fly:
                    Fly();
                    break;
                case State.Stuck:
                    FollowHost();
                    break;
                case State.Hang:
                    Projectile.velocity = Vector2.Zero;
                    break;
                case State.Return:
                    Return(owner);
                    break;
            }

            if (Projectile.numUpdates != -1) // дальше — раз в тик, а не в подшаг
                return;

            _age++;
            _lit = Math.Max(0f, _lit - 0.12f);
            if (Projectile.owner == Main.myPlayer && Phase != State.Return && ShouldComeBack(owner))
                RecallAll(owner);

            if (Main.dedServ)
                return;
            Lighting.AddLight(Projectile.Center, new Vector3(0.1f, 0.35f, 0.5f) * (1f + _lit));
            if (IsNode && Main.rand.NextBool(14))
            {
                Dust drop = Dust.NewDustPerfect(Projectile.Center + Main.rand.NextVector2Circular(8f, 8f), DustID.DungeonWater,
                    new Vector2(0f, 0.6f), 100, default, 0.8f);
                drop.noGravity = false;
            }
        }

        private bool ShouldComeBack(Player owner)
            => owner.HeldItem.type != ModContent.ItemType<Items.Weapons.ShardedSpear>()
                || _age > MaxAge
                || Projectile.DistanceSQ(owner.Center) > MaxOwnerDistance * MaxOwnerDistance;

        private void Fly()
        {
            Projectile.rotation = Projectile.velocity.ToRotation();
            if (Main.rand.NextBool(3))
            {
                Dust trail = Dust.NewDustPerfect(Projectile.Center, DustID.IceTorch, Projectile.velocity * 0.1f);
                trail.noGravity = true;
                trail.scale = 0.9f;
            }

            if (Vector2.Dot(_target - Projectile.Center, Projectile.velocity) > 0f)
                return;
            Projectile.Center = _target;
            Settle(0.2f);
        }

        // Повис или воткнулся: теперь это узел
        private void Settle(float pitch)
        {
            Phase = State.Hang;
            Projectile.velocity = Vector2.Zero;
            if (Main.dedServ)
                return;
            SoundEngine.PlaySound(SoundID.Item27 with { Pitch = pitch, Volume = 0.45f }, Projectile.Center);
            WaterBurst(10, 2.4f);
        }

        public override bool OnTileCollide(Vector2 oldVelocity)
        {
            Projectile.rotation = oldVelocity.ToRotation();
            Settle(-0.1f);
            return false;
        }

        public override void ModifyHitNPC(NPC target, ref NPC.HitModifiers modifiers)
        {
            if (Phase == State.Return)
                modifiers.SourceDamage *= ReturnDamage;
        }

        public override void OnHitNPC(NPC target, NPC.HitInfo hit, int damageDone)
        {
            if (Phase != State.Fly)
                return;

            WaterBurst(8, 3f);
            SoundEngine.PlaySound(SoundID.Item27 with { Pitch = 0.5f, Volume = 0.5f }, Projectile.Center);
            if (target.life <= 0)
            {
                Phase = State.Hang;
            }
            else
            {
                Phase = State.Stuck;
                Projectile.ai[2] = target.whoAmI;
                Vector2 point = Vector2.Clamp(Projectile.Center, target.position, target.BottomRight)
                    + Projectile.rotation.ToRotationVector2() * StuckDepth;
                _stuckOffset = (point - target.Center).RotatedBy(-target.rotation);
                _stuckRotation = Projectile.rotation - target.rotation;
            }
            Projectile.velocity = Vector2.Zero;
            Projectile.netUpdate = true;
        }

        private void FollowHost()
        {
            NPC host = Main.npc[(int)Projectile.ai[2]];
            if (!host.active)
            {
                Phase = State.Hang; // враг погиб — осколок остаётся висеть на этом месте
                return;
            }
            Projectile.velocity = Vector2.Zero;
            Projectile.Center = host.Center + _stuckOffset.RotatedBy(host.rotation) + new Vector2(0f, host.gfxOffY);
            Projectile.rotation = _stuckRotation + host.rotation;
        }

        private void Return(Player owner)
        {
            Projectile.tileCollide = false;
            if (_returnDelay > 0)
            {
                if (Projectile.numUpdates == -1)
                    _returnDelay--;
                Projectile.velocity *= 0.8f;
                return;
            }

            Vector2 toSlot = ShardedSpearHoldout.ShardSlot(owner, Index) - Projectile.Center;
            float distance = toSlot.Length();
            if (distance < DockDistance && InHand(owner) == Index)
            {
                Dock();
                return;
            }

            // Разгоняется и доворачивает по дуге; у руки ждёт своей очереди
            float speed = Math.Min(ReturnSpeed / 2f, Math.Max(distance * 0.2f, 2f));
            Projectile.velocity = Vector2.Lerp(Projectile.velocity, toSlot.SafeNormalize(Vector2.Zero) * speed, 0.16f);
            if (Projectile.velocity.LengthSquared() > 4f)
                Projectile.rotation = Projectile.rotation.AngleLerp(Projectile.velocity.ToRotation(), 0.3f);

            if (Main.rand.NextBool(2))
            {
                Dust water = Dust.NewDustPerfect(Projectile.Center, DustID.DungeonWater, Projectile.velocity * 0.2f, 100, default, 1.1f);
                water.noGravity = true;
            }
        }

        // Осколок встал на место. Убирает его хозяин, остальным приходит пакет — звон в OnKill, один раз у каждого
        private void Dock()
        {
            if (Projectile.owner == Main.myPlayer)
                Projectile.Kill();
        }

        // Чем полнее клинок, тем выше звон
        public override void OnKill(int timeLeft)
        {
            if (Main.dedServ || Phase != State.Return || Main.player[Projectile.owner] is not { active: true, dead: false })
                return;
            SoundEngine.PlaySound(SoundID.Item27 with { Pitch = -0.2f + 0.16f * Index, Volume = 0.4f, MaxInstances = Count }, Projectile.Center);
            WaterBurst(6, 1.6f);
        }

        private void WaterBurst(int count, float speed)
        {
            for (int i = 0; i < count; i++)
            {
                Dust water = Dust.NewDustPerfect(Projectile.Center, Main.rand.NextBool(3) ? DustID.IceTorch : DustID.DungeonWater,
                    Main.rand.NextVector2Circular(speed, speed), 80, default, Main.rand.NextFloat(0.8f, 1.3f));
                water.noGravity = true;
            }
        }

        // ---------- рисунок ----------

        public override bool PreDraw(ref Color lightColor)
        {
            Player owner = Main.player[Projectile.owner];
            DrawLink(owner);

            Texture2D tex = TextureAssets.Projectile[Type].Value;
            int water = (int)(Main.GameUpdateCount / WaterFrameTicks % WaterFrames);
            Rectangle src = tex.Frame(Count, WaterFrames, Index, water);
            Vector2 origin = src.Size() / 2f;
            float spriteRotation = Projectile.rotation + MathHelper.PiOver4; // в листе остриё смотрит вверх-вправо

            // Висящий осколок покачивается на воде, рисунок — по сетке в два пикселя
            float bob = Phase == State.Hang ? MathF.Round(MathF.Sin(Main.GameUpdateCount * 0.06f + Index * 1.7f)) * 2f : 0f;
            Vector2 drawPos = Projectile.Center + new Vector2(0f, bob) - Main.screenPosition;

            if (!IsNode)
            {
                for (int i = Projectile.oldPos.Length - 1; i > 0; i--)
                {
                    if (Projectile.oldPos[i] == Vector2.Zero)
                        continue;
                    float fade = 1f - i / (float)Projectile.oldPos.Length;
                    Main.EntitySpriteDraw(tex, Projectile.oldPos[i] + Projectile.Size / 2f - Main.screenPosition, src,
                        SoAVfx.Additive(new Color(50, 110, 255)) * (0.45f * fade), Projectile.oldRot[i] + MathHelper.PiOver4,
                        origin, 0.6f + 0.4f * fade, SpriteEffects.None, 0);
                }
            }

            // Вода в сколах светится сама: в темноте узлы должно быть видно
            Color color = Color.Lerp(lightColor, Color.White, 0.55f);
            Main.EntitySpriteDraw(tex, drawPos, src, color, spriteRotation, origin, 1f, SpriteEffects.None, 0);
            if (_lit > 0.01f)
                Main.EntitySpriteDraw(SilhouetteCache.Get(tex), drawPos, src, SoAVfx.Additive(new Color(190, 240, 255)) * (0.3f * _lit),
                    spriteRotation, origin, 1f, SpriteEffects.None, 0);
            return false;
        }

        // Нить воды к узлу, брошенному раньше: показывает, какой ломаной пойдёт луч.
        // Видит только хозяин, на заряде разгорается
        private void DrawLink(Player owner)
        {
            bool show = Projectile.owner == Main.myPlayer && IsNode && _lit < 0.5f;
            _linkGlow = MathHelper.Lerp(_linkGlow, show ? 0.4f + 0.6f * ShardedSpearHoldout.ChargeOf(owner) : 0f, 0.15f);
            if (_linkGlow < 0.03f)
                return;

            ShardedSpearShard previous = Index + 1 < Count ? Of(owner)[Index + 1] : null;
            if (previous is { IsNode: true })
                DrawThread(previous.Projectile.Center, Projectile.Center, _linkGlow);
            else if (ShardedSpearHoldout.ChargeOf(owner) > 0f)
                DrawThread(ShardedSpearHoldout.SpearTip(owner) + new Vector2(0f, owner.gfxOffY), Projectile.Center, _linkGlow);
        }

        private static void DrawThread(Vector2 from, Vector2 to, float strength)
        {
            Vector2 path = to - from;
            float length = path.Length();
            if (length < LinkDotSpacing)
                return;
            path /= length;
            Vector2 side = path.RotatedBy(MathHelper.PiOver2);
            float run = Main.GameUpdateCount * 1.5f % LinkDotSpacing;
            for (float along = run; along < length; along += LinkDotSpacing)
            {
                float ends = Math.Min(1f, Math.Min(along, length - along) / 30f);
                Vector2 at = from + path * along + side * MathF.Sin(along * 0.05f - Main.GameUpdateCount * 0.08f) * 4f * ends;
                at = new Vector2(MathF.Floor(at.X / 2f), MathF.Floor(at.Y / 2f)) * 2f - Main.screenPosition;
                Main.EntitySpriteDraw(SoAVfx.Quad, at, null, SoAVfx.Additive(new Color(90, 160, 255)) * (strength * ends), 0f,
                    Vector2.Zero, 0.5f, SpriteEffects.None, 0);
            }
        }
    }
}
