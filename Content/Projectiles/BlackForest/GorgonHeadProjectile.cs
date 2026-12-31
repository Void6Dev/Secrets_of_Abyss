using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Common.Graphics.Particles;
using SoADev.Common.Utils;
using SoADev.Content.NPCs.Enemies;

namespace SoADev.Content.Projectiles
{
    // Брошенная голова горгоны (GorgonHead): летит клубком, у самой добычи раскрывается, оплетает её руками и давит всё
    // туже. Боссов и тех, кого не сдвинуть, только давит. В конце — последний рывок, самый сильный, и домой.
    // Добыча умерла раньше — прыгает на соседнюю, до MostPrey за бросок
    public class GorgonHeadProjectile : ModProjectile
    {
        private enum Mood { Fly, Hold, Return }

        // Лист 96x96: 0–2 раскрывается, 3 колышется, 4–5 сжимает
        private const int FrameSize = 96;
        private const int FlyTicks = 45, HoldTicks = 200, SqueezeTicks = 20, CoilTicks = 12;
        private const float FlyDrag = 0.985f, WaterDrag = 0.97f, ReturnSpeed = 17f, HomeRange = 26f;
        private const float Grip = 0.12f;             // сколько скорости остаётся у схваченного за тик
        private const float OpenRange = 96f;
        private const float CrushShare = 2.5f;
        private const int MostPrey = 3;
        private const float LeapRange = 240f, LeapSpeed = 14f;

        // ---------- Руки ----------
        // Голова садится добыче на макушку с той стороны, откуда прилетела; руки расходятся по бокам, две лежат спереди,
        // короткие торчат: саму добычу видно. X — на сколько радиан рука уходит от головы и в какую сторону, Y — где идёт:
        // 1 — по самому боку, 0 — по середине, Z — куда загнут кончик: минус — внутрь, плюс — наружу
        private static readonly Vector3[] Holds = [new(2.7f, 1f, -0.4f), new(-1.9f, 1.02f, -0.35f), new(-3f, 0.5f, -0.3f), new(0.95f, 1.12f, 0.3f), new(2.1f, 0.36f, 0.3f), new(-0.8f, 1.34f, 0.2f)];
        private const int ArmPoints = 14, ShownTrail = 6;
        private const float ArmMargin = 6f, ArmLeast = 24f, ArmMost = 78f, SeatHeight = 0.95f, SeatTilt = 0.5f;
        private const float ThickReach = 40f;         // на добыче мельче руки тоньше
        private const float SelfLight = 0.5f;
        private static readonly Color Ink = new(36, 12, 34), Dark = new(128, 48, 58), Body = new(196, 92, 64), Light = new(232, 150, 88), Tip = new(248, 210, 134);
        private static readonly Color SlimeColor = new(224, 132, 90), SlimePale = new(250, 196, 140);

        private Mood State
        {
            get => (Mood)Projectile.ai[0];
            set => Projectile.ai[0] = (float)value;
        }

        private ref float Timer => ref Projectile.ai[1];
        private ref float Prey => ref Projectile.ai[2];
        private ref float Caught => ref Projectile.localAI[0];         // только владелец
        private float _open;                                          // 0 — клубок, 1 — раскрыта
        private float _squeeze;
        private bool _crushing, _seated;
        private Vector2 _from;                                        // откуда вцепилась, от середины добычи

        public override string Texture => "SoADev/Content/Projectiles/BlackForest/GorgonHeadProjectile";

        public override void SetStaticDefaults()
        {
            ProjectileID.Sets.TrailCacheLength[Type] = ShownTrail;
            ProjectileID.Sets.TrailingMode[Type] = 2;
            ProjectileID.Sets.NoLiquidDistortion[Type] = true;       // рябь воды рвала бы голову на лоскуты
        }

        public override void SetDefaults()
        {
            Projectile.width = Projectile.height = 30;
            Projectile.friendly = true;
            Projectile.DamageType = DamageClass.Ranged;
            Projectile.penetrate = -1;
            Projectile.ignoreWater = true;
            Projectile.usesLocalNPCImmunity = true;
            Projectile.localNPCHitCooldown = SqueezeTicks;
        }

        public override bool? CanDamage() => State == Mood.Return && !_crushing ? false : null;

        // Держит одного — и давит только его
        public override bool? CanHitNPC(NPC target) => (State == Mood.Hold || _crushing) && target.whoAmI != (int)Prey ? false : null;

        public override void AI()
        {
            Projectile.timeLeft = 60;
            Timer++;
            _squeeze *= 0.84f;
            Player owner = Main.player[Projectile.owner];
            if (!owner.active || owner.dead)
            {
                Projectile.Kill();
                return;
            }
            switch (State)
            {
                case Mood.Fly:
                    _seated = false;
                    Projectile.tileCollide = true;
                    Projectile.velocity *= BerryJuice.Wet(Projectile.Center) ? WaterDrag : FlyDrag;
                    bool near = SoACombat.FindClosestNPC(Projectile.Center + Projectile.velocity * 3f, OpenRange) != null;
                    _open = MathHelper.Clamp(_open + (near ? 0.2f : -0.1f), 0f, 1f);
                    Projectile.rotation += Projectile.velocity.X * MathHelper.Lerp(0.045f, 0.012f, _open);
                    Drip(5);
                    if (Timer > FlyTicks)
                        Turn(Mood.Return);
                    break;
                case Mood.Hold:
                    HoldPrey();
                    break;
                default:
                    ComeBack(owner);
                    break;
            }
        }

        private void HoldPrey()
        {
            NPC npc = Main.npc[(int)Prey];
            Projectile.tileCollide = false;
            Projectile.rotation *= 0.9f;
            Projectile.velocity = Vector2.Zero;
            _open = 1f;
            if (!npc.active)
            {
                Projectile.Center += Seat(npc);
                if (Projectile.owner == Main.myPlayer && !Leap())
                    Turn(Mood.Return);
                return;
            }
            if (!_seated)
                (_from, _seated) = (Projectile.Center - npc.Center, true);
            Projectile.Center = npc.Center;
            if (Timer >= HoldTicks)
            {
                Crush(npc);
                return;
            }
            if (!npc.boss && npc.knockBackResist > 0f)
                npc.velocity *= Grip;
            if (Timer % SqueezeTicks == 0f)
                Squeeze(npc);
        }

        private void Squeeze(NPC npc)
        {
            _squeeze = 1f;
            if (Main.dedServ)
                return;
            float tight = Timer / HoldTicks;
            SoundEngine.PlaySound(SoundID.NPCHit13 with { Pitch = -0.5f + 0.7f * tight, Volume = 0.35f + 0.2f * tight, MaxInstances = 3 }, npc.Center);
            for (int i = 0; i < 5; i++)
            {
                Vector2 way = Main.rand.NextVector2Unit();
                Slime(npc.Center + way * Reach(npc) * 0.8f, way * Main.rand.NextFloat(0.8f, 2.4f));
            }
        }

        // Последний рывок: все руки разом
        private void Crush(NPC npc)
        {
            _crushing = true;
            Projectile.ResetLocalNPCHitImmunity();
            Projectile.Damage();
            _crushing = false;
            _squeeze = 1f;
            Projectile.Center += Seat(npc);
            Turn(Mood.Return);
            if (Main.dedServ)
                return;
            Vector2 at = npc.Center;
            float reach = Reach(npc).Length();
            SoundEngine.PlaySound(SoundID.NPCHit2 with { Pitch = -0.4f, Volume = 0.8f }, at);
            SoundEngine.PlaySound(SoundID.NPCDeath12 with { Pitch = 0.2f, Volume = 0.55f }, at);
            SoAImpactFx.Arc(at, reach * 2.4f, SlimePale, Dark, 13);
            SoAParticles.AddLight(at, SlimeColor, 0.7f, 12);
            for (int i = 0; i < 20; i++)
            {
                Vector2 way = (MathHelper.TwoPi * i / 20f).ToRotationVector2().RotatedByRandom(0.2f);
                Slime(at + way * reach * 0.4f, way * Main.rand.NextFloat(2f, 6f), i % 3 == 0 ? 4f : 2f);
            }
            ScreenShake.Punch(at, Main.rand.NextVector2Unit(), 3f, 8f, 8, uniqueIdentity: "SoAGorgonHead");
        }

        // Добычи не стало — ближайшая рядом
        private bool Leap()
        {
            if (Caught >= MostPrey || SoACombat.FindClosestNPC(Projectile.Center, LeapRange, true) is not { } next)
                return false;
            Projectile.velocity = (next.Center - Projectile.Center).SafeNormalize(Vector2.UnitY) * LeapSpeed;
            Turn(Mood.Fly);
            return true;
        }

        private void ComeBack(Player owner)
        {
            Projectile.tileCollide = false;
            _open = Math.Max(0f, _open - 0.12f);
            Vector2 to = owner.Center - Projectile.Center;
            Projectile.velocity = Vector2.Lerp(Projectile.velocity, to.SafeNormalize(Vector2.Zero) * ReturnSpeed, 0.12f);
            Projectile.rotation += 0.24f * (1f - _open) * Math.Sign(to.X == 0f ? 1f : to.X);
            Drip(4);
            if (to.Length() < HomeRange && Projectile.owner == Main.myPlayer)
                Projectile.Kill();
        }

        private void Turn(Mood mood)
        {
            State = mood;
            Timer = 0f;
            Projectile.netUpdate = true;
        }

        private void Drip(int every)
        {
            if (Main.dedServ || (int)Timer % every != 0)
                return;
            Slime(Projectile.Center + Main.rand.NextVector2Circular(10f, 10f), Projectile.velocity * 0.12f);
            if (BerryJuice.Wet(Projectile.Center))
                SoAParticles.SpawnBubble(Projectile.Center, -Projectile.velocity * 0.05f, Main.rand.NextFloat(2f, 4.5f), SlimePale, 40);
        }

        private static void Slime(Vector2 at, Vector2 velocity, float size = 2f)
        {
            bool wet = Collision.WetCollision(at - new Vector2(4f), 8, 8);
            SoAParticles.SpawnDroplet(at, velocity, Main.rand.NextBool(3) ? SlimePale : SlimeColor, size, Main.rand.Next(20, 38), wet ? 0.05f : 0.24f, wet ? 0.9f : 0.985f);
        }

        public override void ModifyHitNPC(NPC target, ref NPC.HitModifiers modifiers)
        {
            modifiers.Knockback *= 0f;                // хватка, отбрасывать схваченного незачем
            if (_crushing)
                modifiers.SourceDamage *= CrushShare;
        }

        public override void OnHitNPC(NPC target, NPC.HitInfo hit, int damageDone)
        {
            if (State != Mood.Fly)
                return;
            Prey = target.whoAmI;
            Caught++;
            Turn(Mood.Hold);
            Projectile.tileCollide = false;
            SoundEngine.PlaySound(SoundID.Item17 with { Pitch = -0.4f, Volume = 0.8f }, Projectile.Center);
            SoundEngine.PlaySound(SoundID.Item153 with { Pitch = -0.5f, Volume = 0.35f }, Projectile.Center);
            for (int i = 0; i < 10; i++)
                Slime(Projectile.Center, Main.rand.NextVector2Circular(4f, 4f));
        }

        public override bool OnTileCollide(Vector2 oldVelocity)
        {
            if (State != Mood.Fly)
                return false;
            SoundEngine.PlaySound(SoundID.NPCHit13 with { Pitch = -0.2f, Volume = 0.4f }, Projectile.Center);
            for (int i = 0; i < 6; i++)
                Slime(Projectile.Center, -oldVelocity.RotatedByRandom(0.8f) * Main.rand.NextFloat(0.1f, 0.4f));
            Projectile.velocity = -oldVelocity * 0.35f;
            Turn(Mood.Return);
            return false;
        }

        // Поймал обратно
        public override void OnKill(int timeLeft)
        {
            if (Main.dedServ || State != Mood.Return)
                return;
            SoundEngine.PlaySound(SoundID.NPCHit13 with { Pitch = 0.2f, Volume = 0.35f }, Projectile.Center);
            for (int i = 0; i < 5; i++)
                Slime(Projectile.Center, Projectile.velocity * 0.15f + Main.rand.NextVector2Circular(1.5f, 1.5f));
        }

        #region Рисунок

        // Полуоси, по которым ложатся руки
        private static Vector2 Reach(NPC npc) => new(
            MathHelper.Clamp(npc.width / 2f + ArmMargin, ArmLeast, ArmMost), MathHelper.Clamp(npc.height / 2f + ArmMargin, ArmLeast, ArmMost));

        private float SeatTurn => -MathHelper.PiOver2 + (_from.X < 0f ? -SeatTilt : SeatTilt);
        private Vector2 Seat(NPC npc) => SeatTurn.ToRotationVector2() * Reach(npc) * SeatHeight;

        public override bool PreDraw(ref Color lightColor)
        {
            Color light = ForestDweller.Dim(lightColor, SelfLight, Projectile.Center);
            Vector2 at = Projectile.Center - Main.screenPosition;
            if (State == Mood.Hold && Main.npc[(int)Prey] is { active: true } npc)
            {
                Vector2 head = DrawArms(npc, light);
                at = (head - Main.screenPosition).Floor();
            }

            // Держит нарисованными руками, а сам диск сжат в клубок
            int frame = State == Mood.Hold ? 0 : (int)(_open * 2.99f);
            var source = new Rectangle(0, frame * FrameSize, FrameSize, FrameSize);
            Texture2D sheet = TextureAssets.Projectile[Type].Value, glow = ModContent.Request<Texture2D>(Texture + "_Glow").Value;
            if (State != Mood.Hold && Projectile.velocity.LengthSquared() > 9f)
            {
                for (int i = ShownTrail - 1; i > 0; i -= 2)
                {
                    if (Projectile.oldPos[i] == Vector2.Zero)
                        continue;
                    Main.EntitySpriteDraw(sheet, Projectile.oldPos[i] + Projectile.Size / 2f - Main.screenPosition, source,
                        light * (0.42f * (1f - i / (float)ShownTrail)), Projectile.oldRot[i], source.Size() / 2f, 1f, SpriteEffects.None);
                }
            }
            Main.EntitySpriteDraw(sheet, at, source, light, Projectile.rotation, source.Size() / 2f, 1f, SpriteEffects.None);
            // Маска свечения непрозрачная и почти чёрная: только сложением, иначе закрасит руки
            Main.EntitySpriteDraw(glow, at, source, SoAVfx.Additive(Color.White), Projectile.rotation, source.Size() / 2f, 1f, SpriteEffects.None);
            return false;
        }

        // Сперва контуры всех рук, потом тела: на стыках нет швов. Возвращает, где сейчас голова
        private Vector2 DrawArms(NPC npc, Color light)
        {
            float coil = SoAEasing.BackOut(MathHelper.Clamp(Timer / CoilTicks, 0f, 1f), 1.2f);
            // Перед последним рывком тянется и дрожит
            float tense = MathHelper.Clamp((Timer - (HoldTicks - SqueezeTicks)) / SqueezeTicks, 0f, 1f);
            Vector2 full = Reach(npc), reach = full * (1f - 0.16f * SoAEasing.QuadOut(_squeeze) + 0.12f * tense);
            Vector2 center = Projectile.Center + (tense > 0f ? Main.rand.NextVector2Circular(1.6f, 1.6f) * tense : Vector2.Zero);
            Vector2 head = center + Vector2.Lerp(_from, SeatTurn.ToRotationVector2() * reach * SeatHeight, MathHelper.Clamp(coil, 0f, 1f));
            Span<Vector2> path = stackalloc Vector2[Holds.Length * ArmPoints];
            for (int i = 0; i < Holds.Length; i++)
                BuildArm(path.Slice(i * ArmPoints, ArmPoints), center, head, reach, i, coil);

            SpriteBatch sb = Main.spriteBatch;
            Color ink = Ink.MultiplyRGB(light), dark = Dark.MultiplyRGB(light), body = Body.MultiplyRGB(light), lit = Light.MultiplyRGB(light), tip = Tip.MultiplyRGB(light);
            int thick = Math.Min(full.X, full.Y) >= ThickReach ? 1 : 0;
            for (int i = 0; i < Holds.Length; i++)
                CellStroke.Draw(sb, path.Slice(i * ArmPoints, ArmPoints), t => t < 0.45f ? 4 + thick : 3 + (t < 0.75f ? thick : 0), _ => ink);
            for (int i = 0; i < Holds.Length; i++)
            {
                Span<Vector2> arm = path.Slice(i * ArmPoints, ArmPoints);
                CellStroke.Draw(sb, arm, t => t < 0.45f ? 2 + thick : 1 + (t < 0.75f ? thick : 0), t => t < 0.16f ? dark : t > 0.86f ? tip : body);
                CellStroke.Draw(sb, arm, t => t is > 0.12f and < 0.45f ? 1 : 0, _ => lit);
            }
            return head;
        }

        // Рука i: от головы на свою дорожку, по ней вниз, кончик загнут внутрь
        private void BuildArm(Span<Vector2> into, Vector2 center, Vector2 head, Vector2 reach, int i, float coil)
        {
            float wave = Main.GameUpdateCount * 0.09f + i * 1.3f;
            for (int p = 0; p < into.Length; p++)
            {
                float t = p / (float)(into.Length - 1);
                float turn = SeatTurn + Holds[i].X * (_from.X < 0f ? 1f : -1f) * coil * t + (Holds[i].Z > 0f ? 0.3f : 0.07f) * MathF.Sin(wave - t * 5f) * t;
                float far = Holds[i].Y + Holds[i].Z * MathF.Pow(MathF.Max(0f, t - 0.6f) / 0.4f, 1.5f);
                into[p] = Vector2.Lerp(head, center + turn.ToRotationVector2() * reach * far, SoAEasing.QuadOut(MathF.Min(1f, t * 2.4f)));
            }
        }

        #endregion
    }
}
