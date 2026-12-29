using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ModLoader;

namespace SoADev.Content.Projectiles.LiveBait
{
    // Тварь на крючке удочки «На живца». Пока LiveBaitHook зовёт Lead или Fly каждый тик, своего ИИ у неё нет.
    //
    // Кого можно поймать (Judge):
    //   мимо    — дружелюбные, жители, зверьки, неуязвимые и те, что уже на чьём-то крючке: крючок их не видит;
    //   укол    — крючок колет и отскакивает со звоном: боссы и всё, что считается боссом, части составных тварей
    //             (сегменты червей), манекены, тварь-снаряд, кого не сдвинуть ударом (knockBackResist < 0.3),
    //             тяжелее MaxWeight, сидящие в блоках, только что сорвавшиеся (EscapeGrace) и NeverCaught;
    //   поймана — все остальные.
    // Вес (WeightOf) — от площади хитбокса и того, как тварь держит удар: зомби = 1.
    //
    // Физика — твёрдое тело на леске. Крючок сидит в той точке тела, куда попал (grip), и всё считается от неё:
    //   Lead  — точку крючка пружина тянет за курсором, не дальше длины лески от кончика удочки. Тяжёлую пружина
    //           тянет слабее: она отстаёт, провисает и разгоняется дольше. Тело висит на крючке маятником:
    //           крутит его тяжесть и рывки лески, длинное и крупное качается медленнее (момент инерции
    //           прямоугольника хитбокса, k² = (w² + h²) / 12);
    //   Fly   — брошена: летит, кувыркается с той скоростью вращения, что набрала на леске, по полу катится и
    //           встаёт на ноги, когда выдохлась.
    // Удар о блок оставляет скорость удара (TakeSlam), удар о тварь — короткую заминку (Stall). Урон считает снаряд.
    // Двигают её все: сервер (или одиночка) по-настоящему, клиенты — чтобы не дёргалась между пакетами.
    // Ваниль ограничивает падение 10 px за тик, а махать вниз надо быстрее, поэтому на крючке noGravity и своя
    // тяжесть; сквозь блоки на крючке не проходит никто. Отпустили — всё возвращается как было
    public class HookedCaptive : GlobalNPC
    {
        public enum Verdict { Pass, Poke, Catch }

        private enum Mode : byte { None, Led, Thrown }

        public const float MaxSpeed = 20f;
        public const float MaxWeight = 2.2f;
        private const float NormalArea = 18f * 40f;       // зомби
        private const float MinKnockbackResist = 0.3f;

        private const int HoldTicks = 3;
        private const float Pull = 0.026f;
        private const float PullLimit = 1.9f;
        private const float Damping = 0.925f;
        private const float HangGravity = 0.28f;
        public const float ThrowGravity = 0.32f;
        private const float ThrowSkid = 0.9f;           // брошенная скользит по полу и тормозит
        private const float FreeSpeed = 6f;             // быстрее этого отпущенная не улетает
        private const float SlamSpeed = 7f;
        private const float Bounce = 0.35f;
        private const int EscapeGrace = 90;             // сорвалась — столько тиков крючок её не берёт
        private const float SwingDamping = 0.93f;       // затухание качания на леске
        private const float SettleDamping = 0.86f;      // и когда крючок почти стоит: тело быстро повисает
        private const float JerkShare = 0.45f;          // насколько рывки лески закручивают тело
        private const float TumbleDamping = 0.992f;     // и кувырка в воздухе
        private const float MaxSpin = 0.3f;
        private const float GripInset = 0.25f;          // крючок входит в тело на эту долю от края к центру
        private const int TrailLength = 5;

        // Свои твари, которых ловить нельзя, хотя по правилам выше можно
        public static readonly HashSet<int> NeverCaught = [];

        // Тварь рисует себя сама (свой PreDraw): её кадр без её отрисовки — пятно, следа ей не рисуем
        private static readonly Dictionary<int, bool> OwnDraw = [];

        private Mode _mode;
        private int _held, _grace, _stall;
        private Vector2 _tip, _target, _grip, _lastVelocity, _resume, _hookVelocity;
        private float _length, _angle, _spin, _rotation, _slam, _weight = 1f, _inertia;
        private bool _hadNoGravity, _hadNoTileCollide;
        private readonly Vector2[] _trail = new Vector2[TrailLength];
        private readonly float[] _trailRotation = new float[TrailLength];
        private int _trailCount;

        public override bool InstancePerEntity => true;

        public bool Hooked => _mode != Mode.None;
        public float Weight => _weight;

        // ---------- правила ----------

        public static float WeightOf(NPC npc)
            => MathF.Pow(npc.width * npc.height / NormalArea, 0.8f) * (1.3f - 0.6f * MathHelper.Clamp(npc.knockBackResist, 0f, 1f));

        public static Verdict Judge(NPC npc)
        {
            if (!npc.active || npc.friendly || npc.townNPC || npc.CountsAsACritter || npc.dontTakeDamage
                || npc.GetGlobalNPC<HookedCaptive>().Hooked)
                return Verdict.Pass;
            if (npc.boss || NPCID.Sets.ShouldBeCountedAsBoss[npc.type] || npc.realLife >= 0 || npc.immortal
                || NPCID.Sets.ProjectileNPC[npc.type] || NeverCaught.Contains(npc.type)
                || npc.knockBackResist < MinKnockbackResist || WeightOf(npc) > MaxWeight
                || npc.GetGlobalNPC<HookedCaptive>()._grace > 0
                || Collision.SolidCollision(npc.position, npc.width, npc.height))
                return Verdict.Poke;
            return Verdict.Catch;
        }

        // Вес того, в кого врезались: кого не поймать — тот для удара как стена
        public static float StrikeWeight(NPC npc) => Judge(npc) == Verdict.Catch || npc.GetGlobalNPC<HookedCaptive>().Hooked
            ? WeightOf(npc) : Math.Max(4f, WeightOf(npc));

        // Точка крючка в системе тела (без поворота) — от того места хитбокса, куда крючок попал
        public static Vector2 GripAt(NPC npc, Vector2 hook)
        {
            Vector2 local = npc.Hitbox.ClosestPointInRect(hook) - npc.Center;
            return (local * (1f - GripInset)).RotatedBy(-npc.rotation);
        }

        public Vector2 HookPoint(NPC npc) => npc.Center + _grip.RotatedBy(_angle);

        // ---------- управление со стороны снаряда ----------

        public void Lead(NPC npc, Vector2 tip, Vector2 target, float length, Vector2 grip)
        {
            Begin(npc, Mode.Led, grip);
            _tip = tip;
            _target = target;
            _length = length;
        }

        public void Fly(NPC npc) => Begin(npc, Mode.Thrown, _grip);

        // Удар о тварь: заминка на ticks тиков, потом летит дальше со скоростью after
        public void Stall(NPC npc, int ticks, Vector2 after)
        {
            if (_mode == Mode.None)
                return;
            _stall = ticks;
            _resume = after;
            _hookVelocity = after;
            npc.velocity = Vector2.Zero;
        }

        // Сразу, не дожидаясь, пока кончится HoldTicks
        public void Free(NPC npc)
        {
            if (_mode == Mode.None)
                return;
            if (_stall > 0)
                npc.velocity = _resume;
            _mode = Mode.None;
            _held = _stall = _trailCount = 0;
            _grace = EscapeGrace;
            npc.noGravity = _hadNoGravity;
            npc.noTileCollide = _hadNoTileCollide;
            npc.rotation = _rotation;
            if (npc.velocity.Length() > FreeSpeed)
                npc.velocity = Vector2.Normalize(npc.velocity) * FreeSpeed;
            if (Main.netMode != NetmodeID.MultiplayerClient)
                npc.netUpdate = true;
        }

        public float TakeSlam()
        {
            float slam = _slam;
            _slam = 0f;
            return slam;
        }

        // Насколько тело ещё не встало на ноги (рад)
        public float Tilt => Math.Abs(MathHelper.WrapAngle(_angle - _rotation));

        private void Begin(NPC npc, Mode mode, Vector2 grip)
        {
            if (_mode == Mode.None)
            {
                _hadNoGravity = npc.noGravity;
                _hadNoTileCollide = npc.noTileCollide;
                _rotation = npc.rotation;
                _angle = npc.rotation;
                _spin = 0f;
                _lastVelocity = Vector2.Zero;
                _slam = 0f;
                _weight = WeightOf(npc);
                _inertia = (npc.width * npc.width + npc.height * npc.height) / 12f;
                _hookVelocity = npc.velocity;
                _trailCount = 0;
            }
            _grip = grip;
            _mode = mode;
            _held = HoldTicks;
            npc.noGravity = true;
            npc.noTileCollide = false;
        }

        // ---------- физика ----------

        public override bool PreAI(NPC npc)
        {
            if (_grace > 0)
                _grace--;
            if (_mode == Mode.None)
                return true;
            if (--_held < 0)
            {
                Free(npc);
                return true;
            }

            if (_stall > 0)
            {
                // Заминка удара: стоит на месте, потом продолжает с той скоростью, что ей оставил удар
                if (--_stall == 0)
                {
                    npc.velocity = _resume;
                    _lastVelocity = _resume;
                }
                else
                    npc.velocity = Vector2.Zero;
                return false;
            }

            HitWalls(npc);
            if (_mode == Mode.Led)
                Swing(npc);
            else
                Tumble(npc);
            if (npc.velocity.Length() > MaxSpeed)
                npc.velocity = Vector2.Normalize(npc.velocity) * MaxSpeed;
            _lastVelocity = npc.velocity;

            if (Main.netMode == NetmodeID.Server && Main.GameUpdateCount % 4 == 0)
                npc.netUpdate = true;
            return false;
        }

        // Прошлый тик кончился в блоке: ваниль обнулила скорость — запоминаем удар, отскакиваем, удар закручивает
        private void HitWalls(NPC npc)
        {
            float hit = 0f;
            if (npc.collideX && Math.Abs(_lastVelocity.X) > SlamSpeed)
            {
                hit = Math.Abs(_lastVelocity.X);
                npc.velocity.X = -_lastVelocity.X * Bounce;
                _spin -= _lastVelocity.Y * 0.02f;
            }
            if (npc.collideY && Math.Abs(_lastVelocity.Y) > SlamSpeed)
            {
                hit = Math.Max(hit, Math.Abs(_lastVelocity.Y));
                npc.velocity.Y = -_lastVelocity.Y * Bounce;
                _spin += _lastVelocity.X * 0.02f * Math.Sign(_lastVelocity.Y);
            }
            _slam = Math.Max(_slam, hit);
        }

        private void Swing(NPC npc)
        {
            // Считаем скорость точки крючка; скорость центра — она же плюс поворот тела вокруг крючка.
            // Блок, в который тварь упёрлась, гасит скорость крючка так же, как ваниль погасила скорость тела
            float mass = _weight;
            Vector2 hook = HookPoint(npc);
            Vector2 velocity = _hookVelocity;
            if (npc.collideX)
                velocity.X = npc.velocity.X;
            if (npc.collideY)
                velocity.Y = npc.velocity.Y;
            Vector2 before = velocity;

            Vector2 pull = (_target - hook) * (Pull / mass);
            float limit = PullLimit / MathF.Pow(mass, 0.75f);
            if (pull.Length() > limit)
                pull = Vector2.Normalize(pull) * limit;
            velocity = velocity * Damping + pull + new Vector2(0f, HangGravity);

            // Леска не тянется: наружу от кончика удочки крючок не уходит, только по дуге
            Vector2 from = hook + velocity - _tip;
            float distance = from.Length();
            if (distance > _length)
                velocity -= from / distance * Math.Min(distance - _length, MaxSpeed);
            if (velocity.Length() > MaxSpeed)
                velocity = Vector2.Normalize(velocity) * MaxSpeed;
            _hookVelocity = velocity;

            // Маятник на крючке. В системе крючка на тело действует тяжесть минус ускорение крючка:
            // крючок падает свободно — тело не качается, крючок дёрнули — тело заносит
            Vector2 arm = npc.Center - hook;
            Vector2 felt = new Vector2(0f, HangGravity) - (velocity - before) * JerkShare;
            float torque = arm.X * felt.Y - arm.Y * felt.X;
            _spin = (_spin + torque / (_inertia + arm.LengthSquared())) * (velocity.LengthSquared() < 9f ? SettleDamping : SwingDamping);
            _spin = MathHelper.Clamp(_spin, -MaxSpin, MaxSpin);
            _angle += _spin;
            npc.velocity = velocity + arm.RotatedBy(_spin) - arm;
        }

        private void Tumble(NPC npc)
        {
            float radius = Math.Max(6f, Math.Min(npc.width, npc.height) * 0.5f);
            if (npc.collideY && _lastVelocity.Y >= 0f)
            {
                // По полу катится, а выдохшись — встаёт на ноги
                npc.velocity.X *= ThrowSkid;
                float roll = npc.velocity.X / radius;
                _spin = MathHelper.Lerp(_spin, roll, 0.35f);
                if (npc.velocity.Length() < 3f)
                {
                    _spin *= 0.6f;
                    _angle = _angle.AngleLerp(_rotation, 0.22f);
                }
            }
            else
            {
                npc.velocity.X *= 0.995f;
                _spin *= TumbleDamping;
            }
            npc.velocity.Y += ThrowGravity;
            _spin = MathHelper.Clamp(_spin, -MaxSpin, MaxSpin);
            _angle += _spin;
        }

        public override void PostAI(NPC npc)
        {
            if (_mode == Mode.None)
                return;
            npc.rotation = _angle;
            if (Main.dedServ)
                return;
            for (int i = Math.Min(_trailCount, TrailLength - 1); i > 0; i--)
            {
                _trail[i] = _trail[i - 1];
                _trailRotation[i] = _trailRotation[i - 1];
            }
            _trail[0] = npc.Center;
            _trailRotation[0] = _angle;
            _trailCount = Math.Min(_trailCount + 1, TrailLength);
        }

        // На крючке она никого не кусает
        public override bool CanHitPlayer(NPC npc, Player target, ref int cooldownSlot) => _mode == Mode.None;

        public override bool CanHitNPC(NPC npc, NPC target) => _mode == Mode.None;

        // ---------- вид ----------

        private static bool DrawsItself(NPC npc)
        {
            if (npc.ModNPC == null)
                return false;
            if (!OwnDraw.TryGetValue(npc.type, out bool own))
            {
                own = npc.ModNPC.GetType().GetMethod(nameof(ModNPC.PreDraw))?.DeclaringType != typeof(ModNPC);
                OwnDraw[npc.type] = own;
            }
            return own;
        }

        // Разогнанная тварь — уже оружие: за ней тянутся бледные следы. Рисуем её же кадр в прошлых точках,
        // как ваниль рисует шлейф у быстрых врагов
        public override bool PreDraw(NPC npc, SpriteBatch spriteBatch, Vector2 screenPos, Color drawColor)
        {
            if (_mode == Mode.None || _stall > 0 || _trailCount < 2 || DrawsItself(npc) || !TextureAssets.Npc[npc.type].IsLoaded)
                return true;
            float speed = _lastVelocity.Length();
            float strength = MathHelper.Clamp((speed - LiveBaitHook.HurtSpeed) / 6f, 0f, 1f);
            if (strength <= 0f)
                return true;

            Texture2D texture = TextureAssets.Npc[npc.type].Value;
            Rectangle frame = npc.frame;
            if (frame.Width <= 0 || frame.Height <= 0)
                return true;
            Vector2 origin = frame.Size() / 2f;
            SpriteEffects flip = npc.spriteDirection == 1 ? SpriteEffects.FlipHorizontally : SpriteEffects.None;
            // Ваниль ставит кадр по низу хитбокса
            Vector2 lift = new(0f, npc.height * 0.5f - frame.Height * npc.scale * 0.5f + 4f + npc.gfxOffY + (npc.ModNPC?.DrawOffsetY ?? 0f));
            for (int i = _trailCount - 1; i >= 1; i--)
            {
                float fade = strength * 0.45f * (1f - i / (float)_trailCount);
                Color ghost = npc.GetAlpha(drawColor) * fade;
                spriteBatch.Draw(texture, (_trail[i] + lift - screenPos).Floor(), frame, ghost, _trailRotation[i], origin, npc.scale, flip, 0f);
            }
            return true;
        }
    }
}
