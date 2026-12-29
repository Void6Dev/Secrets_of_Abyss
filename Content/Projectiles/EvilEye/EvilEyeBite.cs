using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Common.Graphics.Atmosphere;
using SoADev.Common.Utils;

namespace SoADev.Content.Projectiles
{
    // Чудовище по зову «Дурного глаза». Выныривает дугой: снизу из-за края кадра, из глубины за блоками,
    // в верхней точке кусает добычу и уходит вниз по другую сторону, пока не скроется весь, с хвостом.
    // Не появляется и не тает на виду: и приходит, и уходит за блоками и краем кадра.
    // Тело, голову и челюсти рисует DeepBeast.Phantom.cs, здесь — путь, пасть и урон.
    // ai[0] — добыча, ai[1] — в какую сторону плывёт
    public class EvilEyeBite : ModProjectile
    {
        public override string Texture => "SoADev/Content/Projectiles/EvilEye/EvilEyeHoldout";

        private const int RiseTicks = 22;
        private const int ChewTicks = 10;
        private const int SurgeTicks = 12;              // разгон после укуса
        private const int HurtTicks = 2;
        private const float SidePenalty = 0.6f;         // урон тем, кто оказался рядом с добычей
        private const int BitePenetration = 15;
        private const float BiteWidth = 190f, BiteHeight = 130f;
        private const float RetargetPx = 320f;

        // Дуга: p(u) = (ArcX·u, ArcY·u², ArcZ·u²), u = 0 — укус
        private const float ArcX = 1250f, ArcY = 1300f, ArcZ = 620f;
        private const float StartU = -1.45f;
        private const float RiseCurve = 1.35f;
        private const float ChewDrift = 0.045f, CruiseStep = 0.045f;
        private const int MoveSteps = 8;                // точек следа за тик: иначе тело ломаное
        private const float JawsNear = 0.05f, JawsFar = 0.13f;     // по u: поверх мобов — только у самой добычи
        private const float GlareU = 0.6f;              // красный отсвет глаз на земле и стенах

        private static readonly SoundStyle Roar = new("SoADev/Assets/Sounds/Tide/SeaBeastHunt")
        {
            Volume = 0.55f, Pitch = 0.05f, PitchVariance = 0.1f, MaxInstances = 2,
        };
        private static readonly SoundStyle Snap = new("SoADev/Assets/Sounds/Tide/SeaBeastBite")
        {
            Volume = 0.8f, PitchVariance = 0.08f, MaxInstances = 2,
        };

        internal DeepBeast.Phantom Beast;               // только у клиента
        private Vector2 _anchor, _prey;
        private float _u = StartU;
        private int _age;
        private float _travel;

        public bool Bitten => _age > RiseTicks;
        private NPC Prey => Projectile.ai[0] >= 0f && Projectile.ai[0] < Main.maxNPCs ? Main.npc[(int)Projectile.ai[0]] : null;
        private int Side => Projectile.ai[1] >= 0f ? 1 : -1;

        public override void SetStaticDefaults() => ProjectileID.Sets.DrawScreenCheckFluff[Type] = 10000;

        public override void SetDefaults()
        {
            Projectile.width = Projectile.height = 40;
            Projectile.friendly = true;
            Projectile.DamageType = DamageClass.Magic;
            Projectile.penetrate = -1;
            Projectile.tileCollide = false;
            Projectile.ignoreWater = true;
            Projectile.usesLocalNPCImmunity = true;
            Projectile.localNPCHitCooldown = -1;
            Projectile.ArmorPenetration = BitePenetration;
            Projectile.hide = true;                     // слой выбирает DrawBehind
            Projectile.timeLeft = 400;
        }

        public override bool ShouldUpdatePosition() => false;

        public override bool? CanCutTiles() => false;

        public override bool? CanDamage() => _age > RiseTicks && _age <= RiseTicks + HurtTicks ? null : false;

        public override bool? Colliding(Rectangle projHitbox, Rectangle targetHitbox)
            => Utils.CenteredRectangle(_prey, new Vector2(BiteWidth, BiteHeight)).Intersects(targetHitbox);

        public override void ModifyHitNPC(NPC target, ref NPC.HitModifiers modifiers)
        {
            modifiers.HitDirectionOverride = Side;
            if (target.whoAmI != (int)Projectile.ai[0])
                modifiers.SourceDamage *= SidePenalty;
        }

        public override void SendExtraAI(BinaryWriter writer) => writer.Write((short)_age);

        public override void ReceiveExtraAI(BinaryReader reader) => _age = Math.Max(_age, reader.ReadInt16());

        public override void AI()
        {
            if (_age == 0)
            {
                _prey = _anchor = Projectile.Center;
                SoundEngine.PlaySound(Roar, _prey);
            }
            _age++;
            if (!Bitten)
                Chase();
            Projectile.Center = _prey;

            float from = _u;
            _u = Along(_age);
            if (_age == RiseTicks + 1)
                Crunch();
            if (!Main.dedServ)
                MoveBeast(from, _u);
            // Весь ушёл: от укуса голова проплыла больше своей длины и ещё путь до края
            if (_u > 1f && _travel > DeepBeast.PhantomLength + Math.Max(Main.screenWidth, 1920) * 0.9f)
                Projectile.Kill();
        }

        // Добыча погибла раньше — берёт ближайшую, а нет никого — щёлкнет впустую
        private void Chase()
        {
            NPC prey = Prey;
            if (prey == null || !prey.active || prey.dontTakeDamage)
            {
                if (Projectile.owner == Main.myPlayer)
                {
                    int next = Nearest();
                    if (next != (int)Projectile.ai[0])
                    {
                        Projectile.ai[0] = next;
                        Projectile.netUpdate = true;
                    }
                }
                prey = Prey;
            }
            if (prey is { active: true })
                _prey = prey.Center;
        }

        private int Nearest()
        {
            int best = -1;
            float nearest = RetargetPx;
            foreach (NPC npc in Main.ActiveNPCs)
            {
                float distance = Vector2.Distance(npc.Center, _prey);
                if (npc.friendly || npc.dontTakeDamage || npc.CountsAsACritter || distance >= nearest)
                    continue;
                nearest = distance;
                best = npc.whoAmI;
            }
            return best;
        }

        private static float Along(int age)
        {
            if (age <= RiseTicks)
                return StartU * MathF.Pow(1f - age / (float)RiseTicks, RiseCurve);
            float after = age - RiseTicks;
            if (after <= ChewTicks)
                return ChewDrift * after / ChewTicks;
            after -= ChewTicks;
            float start = ChewDrift / ChewTicks;
            float surge = Math.Min(after, SurgeTicks);
            return ChewDrift + start * surge + (CruiseStep - start) * surge * surge / (2f * SurgeTicks) + CruiseStep * Math.Max(after - SurgeTicks, 0f);
        }

        private void Crunch()
        {
            SoundEngine.PlaySound(Snap, _prey);
            ScreenShake.Punch(_prey, new Vector2(Side, 0.3f), 9f, 8f, 20, 1400f, "SoAEvilEyeBite");
            if (Main.dedServ)
                return;
            for (int i = 0; i < 34; i++)
                Dust.NewDustPerfect(_prey + Main.rand.NextVector2Circular(24f, 18f), DustID.Blood,
                    new Vector2(Side * Main.rand.NextFloat(-2f, 8f), Main.rand.NextFloat(-5f, 3f)), 40, default, Main.rand.NextFloat(1.1f, 2f));
        }

        // ---------- зверь (клиент) ----------

        // Шея от точки укуса: пасть приходится на добычу
        private Vector3 HeadAt(float u)
        {
            Vector2 joint = _prey - new Vector2(Side * DeepBeast.PhantomReach, DeepBeast.PhantomDrop) - _anchor;
            return new Vector3(joint.X + Side * ArcX * u, joint.Y + ArcY * u * u, ArcZ * u * u);
        }

        private void MoveBeast(float from, float to)
        {
            if (Beast == null)
            {
                Vector3 start = HeadAt(from), ahead = HeadAt(from + 0.01f) - start;
                ahead.Normalize();
                Beast = new DeepBeast.Phantom(_anchor, start, ahead);
            }
            Vector3 was = Beast.Head, lag = was - HeadAt(from);    // добыча сдвинулась — дуга догоняет её за тик
            for (int i = 1; i <= MoveSteps; i++)
            {
                float q = i / (float)MoveSteps;
                Beast.MoveTo(HeadAt(MathHelper.Lerp(from, to, q)) + lag * (1f - q));
            }
            if (to > 0f)
                _travel += Vector3.Distance(was, Beast.Head);

            int chew = _age - RiseTicks;
            float open = SoAEasing.SmoothStep(MathHelper.Clamp((_age - 4f) / (RiseTicks - 10f), 0f, 1f));
            if (!Bitten)
                Beast.Jaw = open;
            else if (chew <= ChewTicks)
                Beast.Jaw = chew <= 3 ? MathHelper.Lerp(Beast.Jaw, 0f, 0.75f) : 0.12f * MathF.Max(MathF.Sin(chew * 1.5f), 0f);
            else
                Beast.Jaw = MathHelper.Lerp(Beast.Jaw, 0.1f, 0.1f);
            Beast.Tilt = Bitten && chew <= ChewTicks + 4 ? 0.14f * MathF.Sin(chew * 1.3f) * (1f - chew / (ChewTicks + 5f)) : 0f;
            Point eye = Beast.Eye.ToTileCoordinates();
            if (Math.Abs(to) < GlareU && !SightVision.BlocksSight(eye.X, eye.Y))
                Lighting.AddLight(Beast.Eye, new Vector3(1f, 0.22f, 0.12f) * (1f - Math.Abs(to) / GlareU));
            Beast.JawsShown = 1f - SoAEasing.SmoothStep(MathHelper.Clamp((Math.Abs(to) - JawsNear) / (JawsFar - JawsNear), 0f, 1f));
        }

        public override void DrawBehind(int index, List<int> behindNPCsAndTiles, List<int> behindNPCs, List<int> behindProjectiles,
            List<int> overPlayers, List<int> overWiresUI) => behindNPCsAndTiles.Add(index);

        public override bool PreDraw(ref Color lightColor)
        {
            DeepBeast.DrawPhantoms(Main.spriteBatch);
            return false;
        }
    }

    // Пока зверь поблизости кусает, музыка отступает: ваниль сама возвращает её за пару секунд
    public class EvilEyeHush : ModSystem
    {
        private const float Level = 0.45f, Ease = 0.06f, HearPx = 1600f;

        public override void PostUpdateEverything()
        {
            if (Main.dedServ || Main.gameMenu || Main.curMusic <= 0 || Main.curMusic >= Main.musicFade.Length)
                return;
            foreach (Projectile projectile in Main.ActiveProjectiles)
            {
                if (projectile.ModProjectile is not EvilEyeBite { Bitten: false } || projectile.Distance(Main.LocalPlayer.Center) > HearPx)
                    continue;
                ref float fade = ref Main.musicFade[Main.curMusic];
                if (fade > Level)
                    fade = MathHelper.Lerp(fade, Level, Ease);
                return;
            }
        }
    }
}
