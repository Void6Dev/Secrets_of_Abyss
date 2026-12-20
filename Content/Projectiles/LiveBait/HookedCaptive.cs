using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using SoA.Content.Projectiles.Harpooner;

namespace SoA.Content.Projectiles.LiveBait
{
    // Тварь на крючке удочки «На живца». Пока LiveBaitHook зовёт Lead или Fly каждый тик, своего ИИ у неё нет:
    //   Lead — груз на пружине за курсором, не дальше длины лески от кончика удочки. Пружина с недобором
    //          затухания: тварь пролетает цель и разгоняется на взмахе, тяжёлая — медленнее;
    //   Fly  — брошена, летит и падает сама.
    // Двигают её все: сервер (или одиночка) по-настоящему, клиенты — чтобы не дёргалась между пакетами.
    // Скорость, с которой её впечатало в блок, забирает снаряд (TakeSlam) — урон считает он.
    // Гравитация ваниллы ограничивает падение 10 px за тик, а махать вниз надо быстрее, поэтому на крючке
    // noGravity и своя тяжесть. Отпустили — всё возвращается как было
    public class HookedCaptive : GlobalNPC
    {
        private enum Mode : byte { None, Led, Thrown }

        public const float MaxSpeed = 20f;
        private const int HoldTicks = 3;
        private const float Pull = 0.024f;
        private const float PullLimit = 1.9f;
        private const float Damping = 0.925f;
        private const float HangGravity = 0.28f;
        private const float ThrowGravity = 0.32f;
        private const float ThrowSkid = 0.93f;          // брошенная скользит по полу и тормозит
        private const float FreeSpeed = 6f;             // быстрее этого отпущенная не улетает
        private const float SlamSpeed = 7f;
        private const float Bounce = 0.35f;
        private const int EscapeGrace = 90;             // сорвалась — столько тиков крючок её не берёт
        private const float NormalMass = 32f * 40f;

        private Mode _mode;
        private int _held;
        private int _grace;
        private Vector2 _tip, _target, _lastVelocity;
        private float _length, _spin, _rotation, _slam;
        private bool _hadNoGravity;

        public override bool InstancePerEntity => true;

        // Те же враги, каких подтаскивает Гарпун-хук
        public bool CanBeCaught(NPC npc) => _mode == Mode.None && _grace <= 0 && HarpoonHookProjectile.IsLight(npc);

        public void Lead(NPC npc, Vector2 tip, Vector2 target, float length)
        {
            Begin(npc, Mode.Led);
            _tip = tip;
            _target = target;
            _length = length;
        }

        public void Fly(NPC npc) => Begin(npc, Mode.Thrown);

        // Сразу, не дожидаясь, пока кончится HoldTicks
        public void Free(NPC npc)
        {
            if (_mode == Mode.None)
                return;
            _mode = Mode.None;
            _held = 0;
            _grace = EscapeGrace;
            npc.noGravity = _hadNoGravity;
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

        private void Begin(NPC npc, Mode mode)
        {
            if (_mode == Mode.None)
            {
                _hadNoGravity = npc.noGravity;
                _rotation = npc.rotation;
                _spin = npc.rotation;
                _lastVelocity = Vector2.Zero;
                _slam = 0f;
            }
            _mode = mode;
            _held = HoldTicks;
            npc.noGravity = true;
        }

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

            HitWalls(npc);
            if (_mode == Mode.Led)
                Swing(npc);
            else
                npc.velocity = new Vector2(npc.velocity.X * (npc.collideY ? ThrowSkid : 0.995f), npc.velocity.Y + ThrowGravity);
            if (npc.velocity.Length() > MaxSpeed)
                npc.velocity = Vector2.Normalize(npc.velocity) * MaxSpeed;
            _lastVelocity = npc.velocity;

            if (Main.netMode == NetmodeID.Server && Main.GameUpdateCount % 4 == 0)
                npc.netUpdate = true;
            return false;
        }

        // Прошлый тик кончился в блоке: ваниль обнулила скорость — запоминаем удар и отскакиваем
        private void HitWalls(NPC npc)
        {
            float hit = 0f;
            if (npc.collideX && Math.Abs(_lastVelocity.X) > SlamSpeed)
            {
                hit = Math.Abs(_lastVelocity.X);
                npc.velocity.X = -_lastVelocity.X * Bounce;
            }
            if (npc.collideY && Math.Abs(_lastVelocity.Y) > SlamSpeed)
            {
                hit = Math.Max(hit, Math.Abs(_lastVelocity.Y));
                npc.velocity.Y = -_lastVelocity.Y * Bounce;
            }
            _slam = Math.Max(_slam, hit);
        }

        private void Swing(NPC npc)
        {
            float mass = MathHelper.Clamp(npc.width * npc.height / NormalMass, 0.6f, 2f);
            Vector2 pull = (_target - npc.Center) * (Pull / MathF.Sqrt(mass));
            float limit = PullLimit / MathF.Sqrt(mass);
            if (pull.Length() > limit)
                pull = Vector2.Normalize(pull) * limit;
            npc.velocity = npc.velocity * Damping + pull + new Vector2(0f, HangGravity);

            // Леска не тянется: наружу от кончика удочки тварь не летит, только по дуге
            Vector2 from = npc.Center + npc.velocity - _tip;
            float distance = from.Length();
            if (distance > _length)
                npc.velocity -= from / distance * Math.Min(distance - _length, MaxSpeed);
        }

        // Висит на крючке: макушкой к кончику удочки. В броске кувыркается
        public override void PostAI(NPC npc)
        {
            if (_mode == Mode.None)
                return;
            if (_mode == Mode.Led)
                _spin = _spin.AngleLerp((_tip - npc.Center).ToRotation() + MathHelper.PiOver2, 0.3f);
            else
                _spin += npc.velocity.X * 0.035f;
            npc.rotation = _spin;
        }

        // На крючке она никого не кусает
        public override bool CanHitPlayer(NPC npc, Player target, ref int cooldownSlot) => _mode == Mode.None;

        public override bool CanHitNPC(NPC npc, NPC target) => _mode == Mode.None;
    }
}
