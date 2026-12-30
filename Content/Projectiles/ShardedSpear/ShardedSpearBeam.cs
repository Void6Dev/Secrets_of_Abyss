using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.DataStructures;
using Terraria.Enums;
using Terraria.Graphics.Shaders;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics;

namespace SoADev.Content.Projectiles
{
    // Струя Осколочного копья: вода, натянутая от острия через осколки в порядке их броска,
    // а с последнего бьющая в курсор. Несёт в себе щепки клинка. Стена между узлами обрывает её.
    //
    // Вся ломаная — один снаряд: врага, которого задевают сразу несколько отрезков, она бьёт
    // раз в HitCooldown. Каждый узел перед врагом прибавляет урон, но второй и следующие осколки
    // в одном враге дают половину: вести луч через висящие осколки выгоднее, чем утыкать ими цель.
    public class ShardedSpearBeam : ModProjectile
    {
        private const float StraightLength = 1150f;     // без осколков — как обычный луч
        private const float ExitLength = 700f;          // с последнего осколка
        private const float GrowPerTick = 140f;
        private const int FadeTicks = 12;
        private const int HitCooldown = 6;
        private const float HitWidth = 16f;
        private const float QuadWidth = 104f;           // с запасом на сияние
        private const float BendThickness = 0.07f;      // каждый узел прибавляет не только урон, но и толщину
        private const float WaterThickness = 0.35f;     // в воде она набирает силу: прибавка к толщине
        private const float NodeFlare = 128f;
        private const float TipFlare = 84f;
        private const float ImpactFlare = 150f;
        private const float DropShrink = 0.06f;         // капля гаснет примерно за 12 тиков
        private const int StreamSoundTicks = 14;
        private const float NodeBonus = 0.15f;
        private const float SameHostNodeBonus = 0.075f; // второй и следующие осколки в одном враге
        private const float WaterMultiplier = 1.5f;
        private const float WaterProbeStep = 32f;
        private const float NodeClearance = 20f;

        private readonly record struct Segment(Vector2 From, Vector2 To, float Bonus)
        {
            public float Length => Vector2.Distance(From, To);
            public Vector2 Direction => (To - From).SafeNormalize(Vector2.UnitX);
        }

        private static readonly float[] LaserSamples = new float[3];

        private readonly List<Segment> _segments = new();
        private readonly List<Segment> _lit = new();
        private readonly List<Dust> _drops = new();
        private readonly HashSet<int> _hosts = new();
        private float _length;
        private float _reach;       // сколько ломаной уже прошёл луч
        private float _grow;
        private float _waterBlend;
        private bool _hitsWall;
        private int _streamSound;
        private float _sentExit;    // угол, который знают остальные
        private float _stepLift;    // сдвиг героя по ступеньке; гаснущая струя держит последний

        public override string Texture => "SoADev/Content/Projectiles/ShardedSpear/ShardedSpearShard";

        private bool Dying => Projectile.ai[0] >= 1f;
        private float DeathFade => Dying ? Math.Max(0f, 1f - (Projectile.ai[0] - 1f) / FadeTicks) : 1f;
        private ref float ExitAngle => ref Projectile.ai[1];

        public void FadeOut()
        {
            if (Dying)
                return;
            Projectile.ai[0] = 1f;
            Projectile.netUpdate = true;
        }

        public override void SetDefaults()
        {
            Projectile.width = Projectile.height = 18;
            Projectile.friendly = true;
            Projectile.DamageType = DamageClass.Magic;
            Projectile.ignoreWater = true;
            Projectile.tileCollide = false;
            Projectile.timeLeft = 30;
            Projectile.penetrate = -1;
            Projectile.usesLocalNPCImmunity = true;
            Projectile.localNPCHitCooldown = HitCooldown;
            Projectile.hide = true; // рисуется под осколками — DrawBehind
        }

        public override void DrawBehind(int index, List<int> behindNPCsAndTiles, List<int> behindNPCs,
            List<int> behindProjectiles, List<int> overPlayers, List<int> overWiresUI) => behindProjectiles.Add(index);

        public override bool ShouldUpdatePosition() => false;

        public override void OnSpawn(IEntitySource source) => _sentExit = ExitAngle;

        public override void AI()
        {
            ShrinkDrops();
            Player player = Main.player[Projectile.owner];
            if (player.dead || !player.active)
            {
                Projectile.Kill();
                return;
            }

            if (Dying)
            {
                Projectile.timeLeft = 2;
                if (++Projectile.ai[0] > FadeTicks + 1f)
                    Projectile.Kill();
                return; // гаснет там, где был: осколки уже летят назад
            }

            if (!ShardedSpearHoldout.IsFiring(player))
            {
                // Чужой клиент: держатель ещё не доехал или уже ушёл — ждём по timeLeft
                if (Projectile.owner == Main.myPlayer)
                    FadeOut();
                return;
            }

            Projectile.timeLeft = 30;
            if (Projectile.owner == Main.myPlayer)
                Projectile.damage = player.GetWeaponDamage(player.HeldItem); // бонусы меняются на ходу
            _grow = Math.Min(1f, _grow + 0.12f);
            Trace(player);
            _stepLift = player.gfxOffY;
            Projectile.Center = _segments[0].From;
            _reach = Math.Min(_reach + GrowPerTick, _length);

            bool inWater = false;
            DelegateMethods.v3_1 = Vector3.Lerp(new Vector3(0.15f, 0.6f, 0.9f), new Vector3(0.3f, 0.75f, 1f), _waterBlend);
            foreach (Segment lit in LitSegments())
            {
                Utils.PlotTileLine(lit.From, lit.To, 26f, DelegateMethods.CastLight);
                inWater |= CrossesWater(lit);
            }
            _waterBlend = MathHelper.Lerp(_waterBlend, inWater ? 1f : 0f, 0.06f);

            if (Main.dedServ)
                return;
            SpawnDust();
            if (_streamSound-- <= 0)
            {
                _streamSound = StreamSoundTicks;
                SoundEngine.PlaySound(SoundID.Item13 with { Volume = 0.55f, PitchVariance = 0.2f, MaxInstances = 3 }, player.Center);
            }
        }

        // Ломаная этого тика: копьё → осколки по порядку → курсор
        private void Trace(Player player)
        {
            _segments.Clear();
            _hosts.Clear();
            _hitsWall = false;
            float bonus = 1f;
            Vector2 from = ShardedSpearHoldout.SpearTip(player);
            ShardedSpearShard last = null;
            ShardedSpearShard[] shards = ShardedSpearShard.Of(player);

            for (int i = ShardedSpearShard.Count - 1; i >= 0; i--)
            {
                ShardedSpearShard shard = shards[i];
                if (shard is not { IsNode: true })
                    continue;

                Vector2 to = shard.Projectile.Center;
                last?.Light((to - from).ToRotation());
                // Осколок в стене: последние пиксели до него принадлежат самой стене
                if (!Collision.CanHitLine(from, 1, 1, Vector2.Lerp(to, from, Math.Min(1f, NodeClearance / Vector2.Distance(from, to))), 1, 1))
                {
                    AddOpenSegment(from, to - from, Vector2.Distance(from, to), bonus);
                    Measure();
                    return;
                }

                _segments.Add(new Segment(from, to, bonus));
                bool freshNode = shard.Host < 0 || _hosts.Add(shard.Host);
                bonus += freshNode ? NodeBonus : SameHostNodeBonus;
                from = to;
                last = shard;
            }

            if (Projectile.owner == Main.myPlayer)
                UpdateExit(player, from, last != null);
            last?.Light(ExitAngle);
            AddOpenSegment(from, ExitAngle.ToRotationVector2(), last == null ? StraightLength : ExitLength, bonus);
            Measure();
        }

        private void UpdateExit(Player player, Vector2 from, bool refracted)
        {
            // Без осколков луч продолжает копьё, с последнего осколка — тянется к курсору
            ExitAngle = !refracted ? ShardedSpearHoldout.AimOf(player)
                : _grow < 0.2f ? (Main.MouseWorld - from).ToRotation()
                : ExitAngle.AngleLerp((Main.MouseWorld - from).ToRotation(), 0.12f);
            if (Math.Abs(MathHelper.WrapAngle(ExitAngle - _sentExit)) > 0.02f)
            {
                _sentExit = ExitAngle;
                Projectile.netUpdate = true;
            }
        }

        // Отрезок, который может упереться в стену (ванильный лазер-скан, как у Last Prism)
        private void AddOpenSegment(Vector2 from, Vector2 direction, float maxLength, float bonus)
        {
            direction = direction.SafeNormalize(Vector2.UnitX);
            Collision.LaserScan(from, direction, HitWidth * 0.5f, maxLength, LaserSamples);
            float length = maxLength;
            foreach (float sample in LaserSamples)
                length = Math.Min(length, sample);
            _hitsWall = length < maxLength - 5f;
            _segments.Add(new Segment(from, from + direction * length, bonus));
        }

        private void Measure()
        {
            _length = 0f;
            foreach (Segment segment in _segments)
                _length += segment.Length;
        }

        // Часть ломаной, до которой луч уже дошёл
        private IEnumerable<Segment> LitSegments()
        {
            float left = _reach;
            foreach (Segment segment in _segments)
            {
                if (left <= 1f)
                    yield break;
                float length = segment.Length;
                yield return length <= left ? segment : segment with { To = segment.From + segment.Direction * left };
                left -= length;
            }
        }

        private static bool CrossesWater(Segment segment)
        {
            float length = segment.Length;
            for (float along = 0f; along < length; along += WaterProbeStep)
            {
                Point cell = (segment.From + segment.Direction * along).ToTileCoordinates();
                if (!WorldGen.InWorld(cell.X, cell.Y))
                    continue;
                Tile tile = Main.tile[cell.X, cell.Y];
                if (tile.LiquidAmount > 0 && tile.LiquidType == LiquidID.Water)
                    return true;
            }
            return false;
        }

        // ---------- урон ----------

        private static bool Touches(Segment segment, Rectangle target)
        {
            float unused = 0f;
            return Collision.CheckAABBvLineCollision(target.TopLeft(), target.Size(), segment.From, segment.To, HitWidth, ref unused);
        }

        public override bool? CanDamage() => Dying ? false : null;

        public override bool? Colliding(Rectangle projHitbox, Rectangle targetHitbox)
        {
            foreach (Segment segment in LitSegments())
                if (Touches(segment, targetHitbox))
                    return true;
            return false;
        }

        public override void ModifyHitNPC(NPC target, ref NPC.HitModifiers modifiers)
        {
            float bonus = 1f;
            foreach (Segment segment in LitSegments())
                if (segment.Bonus > bonus && Touches(segment, target.Hitbox))
                    bonus = segment.Bonus;
            modifiers.SourceDamage *= bonus * (_waterBlend > 0.5f ? WaterMultiplier : 1f);
        }

        public override void CutTiles()
        {
            DelegateMethods.tilecut_0 = TileCuttingContext.AttackProjectile;
            foreach (Segment segment in LitSegments())
                Utils.PlotTileLine(segment.From, segment.To, HitWidth, DelegateMethods.CutTiles);
        }

        // ---------- вид ----------

        private void SpawnDust()
        {
            bool first = true;
            foreach (Segment segment in LitSegments())
            {
                float length = segment.Length;
                Vector2 along = segment.Direction;
                Vector2 across = along.RotatedBy(MathHelper.PiOver2);
                if (Main.rand.NextFloat() < length / 1100f)
                    Splash(segment.From + along * Main.rand.NextFloat(length) + across * Main.rand.NextFloatDirection() * 8f,
                        along * Main.rand.NextFloat(2f, 5f) + across * Main.rand.NextFloatDirection(), 0.9f);
                // На осколке струя ломается — вода летит в сторону излома
                if (!first && Main.rand.NextBool(6))
                    Splash(segment.From, along.RotatedByRandom(1.3f) * Main.rand.NextFloat(1.5f, 4.5f), 1.1f);
                first = false;
            }

            if (!_hitsWall || _reach < _length - 1f)
                return;
            Segment last = _segments[^1];
            if (Main.rand.NextBool(2))
                Splash(last.To, -last.Direction.RotatedByRandom(1.2f) * Main.rand.NextFloat(2f, 7f), 1.3f);
        }

        private void Splash(Vector2 at, Vector2 velocity, float scale)
        {
            Dust water = Dust.NewDustPerfect(at, DustID.DungeonWater, velocity, 60, default, scale * Main.rand.NextFloat(0.8f, 1.2f));
            water.noGravity = Main.rand.NextBool(3);
            water.customData = this;
            _drops.Add(water);
        }

        // Ванильные капли живут около секунды и засоряют луч — гасим свои быстрее.
        // customData отличает нашу каплю от чужой, занявшей тот же слот
        private void ShrinkDrops()
        {
            for (int i = _drops.Count - 1; i >= 0; i--)
            {
                Dust drop = _drops[i];
                bool ours = drop.active && drop.customData == this;
                if (ours && (drop.scale -= DropShrink) > 0.3f)
                    continue;
                if (ours)
                    drop.active = false;
                _drops.RemoveAt(i);
            }
        }

        public override void OnKill(int timeLeft)
        {
            if (_segments.Count > 0)
                SoundEngine.PlaySound(SoundID.Splash, _segments[^1].To);
        }

        public override bool PreDraw(ref Color lightColor)
        {
            if (_reach < 12f || _segments.Count == 0)
                return false;

            float fade = DeathFade;
            float thickness = _grow * (1f + WaterThickness * _waterBlend);
            bool wholeReach = _reach >= _length - 1f;
            _lit.Clear();
            _lit.AddRange(LitSegments());
            // Струя выходит из нарисованного копья: на ступеньке герой ещё доезжает до места
            if (_lit.Count > 0)
                _lit[0] = _lit[0] with { From = _lit[0].From + new Vector2(0f, _stepLift) };

            SoAVfx.BeginPixelImmediate(Main.spriteBatch);
            GraphicsDevice device = Main.graphics.GraphicsDevice;
            device.Textures[1] = ModContent.Request<Texture2D>("SoADev/Assets/Textures/Vfx/WaveNoise").Value;
            device.SamplerStates[1] = SamplerState.LinearWrap;
            device.Textures[2] = SoAVfx.TrailNoise;
            device.SamplerStates[2] = SamplerState.LinearWrap;

            // Вспышки под лучом: наружу торчат только грани, белое ядро остаётся целым
            MiscShaderData flare = GameShaders.Misc["SoADev:ShardedFlare"];
            flare.UseOpacity(1f);
            for (int i = 0; i < _lit.Count; i++)
                DrawFlare(flare, _lit[i].From, _lit[i].Direction, i == 0 ? TipFlare : NodeFlare, thickness, fade, i);
            if (wholeReach && _hitsWall)
                DrawFlare(flare, _lit[^1].To, _lit[^1].Direction, ImpactFlare, thickness, fade, _lit.Count - 1);

            MiscShaderData beam = GameShaders.Misc["SoADev:ShardedBeam"];
            beam.UseOpacity(1f);
            var parameters = beam.Shader.Parameters;
            parameters["uWidth"]?.SetValue(QuadWidth);
            parameters["uFade"]?.SetValue(fade);

            float behind = 0f;
            for (int i = 0; i < _lit.Count; i++)
            {
                Segment segment = _lit[i];
                float length = segment.Length;
                Vector2 before = i > 0 ? _lit[i - 1].From - segment.From : Vector2.Zero;
                Vector2 after = i < _lit.Count - 1 ? _lit[i + 1].To - segment.To : Vector2.Zero;
                bool openEnd = i == _lit.Count - 1 && !(wholeReach && _hitsWall);
                parameters["uFrom"]?.SetValue(GridOffset(segment.From));
                parameters["uDir"]?.SetValue(segment.Direction);
                parameters["uLength"]?.SetValue(length);
                parameters["uOffset"]?.SetValue(behind);
                parameters["uThickness"]?.SetValue(thickness * (1f + BendThickness * i));
                parameters["uBend"]?.SetValue(i / (float)ShardedSpearShard.Count);
                parameters["uOpenEnd"]?.SetValue(openEnd ? 1f : 0f);
                parameters["uOpenStart"]?.SetValue(i == 0 ? 1f : 0f);
                parameters["uJoin"]?.SetValue(new Vector4(before, after.X, after.Y));
                parameters["uHasJoin"]?.SetValue(new Vector2(i > 0 ? 1f : 0f, i < _lit.Count - 1 ? 1f : 0f));
                beam.Apply();
                // Квад длиннее отрезка на полширины с каждой стороны: там скруглённые концы
                Main.EntitySpriteDraw(SoAVfx.Quad, segment.From - segment.Direction * (QuadWidth / 2f) - Main.screenPosition, null,
                    Color.White, segment.Direction.ToRotation() - MathHelper.PiOver2, new Vector2(SoAVfx.Quad.Width / 2f, 0f),
                    new Vector2(QuadWidth / SoAVfx.Quad.Width, (length + QuadWidth) / SoAVfx.Quad.Height), SpriteEffects.None, 0);
                behind += length;
            }

            SoAVfx.EndPixelBatch(Main.spriteBatch);
            return false;
        }

        // Точка относительно мировой сетки арт-пикселей: шейдер рисует по ней
        private static Vector2 GridOffset(Vector2 world) =>
            new(MathF.IEEERemainder(world.X, 2f), MathF.IEEERemainder(world.Y, 2f));

        private static void DrawFlare(MiscShaderData flare, Vector2 at, Vector2 direction, float size, float thickness, float fade, int bend)
        {
            var parameters = flare.Shader.Parameters;
            parameters["uFrom"]?.SetValue(GridOffset(at));
            parameters["uDir"]?.SetValue(direction);
            parameters["uWidth"]?.SetValue(size * Math.Max(1f, thickness));
            parameters["uThickness"]?.SetValue(Math.Min(1f, thickness));
            parameters["uFade"]?.SetValue(fade);
            parameters["uBend"]?.SetValue(bend / (float)ShardedSpearShard.Count);
            parameters["uSeed"]?.SetValue(bend + 1f);
            flare.Apply();
            Main.EntitySpriteDraw(SoAVfx.Quad, at - Main.screenPosition, null, Color.White, 0f, SoAVfx.Quad.Size() / 2f,
                size * Math.Max(1f, thickness) / SoAVfx.Quad.Width, SpriteEffects.None, 0);
        }
    }
}
