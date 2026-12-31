using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.Audio;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Common.Graphics.Particles;
using SoADev.Common.Weapons;
using SoADev.Content.Projectiles.Harpooner;

namespace SoADev.Content.Projectiles.LiveBait
{
    // Крючок удочки «На живца» и сама удочка в руках.
    //   Fly    — крючок летит. Кого ловить, решает HookedCaptive.Judge: мимо одних пролетает, других колет и
    //            отскакивает со звоном, третьих ловит — крючок сидит там, куда попал;
    //   Held   — тварь на крючке, HookedCaptive носит её за курсором. Тяжёлая гнёт удочку, тормозит бег и на
    //            рывках лески тянет игрока за собой. Через HoldLimit (тяжёлая — раньше) срывается;
    //   Thrown — кнопку отпустили: тварь летит, кувыркается и катится, пока не встанет. Крючок соскакивает и
    //            сматывается на катушку. Отпустили в первые YankWindow тиков после поклёвки (или ещё до неё) —
    //            подсечка: тварь дёргает к игроку;
    //   Return — крючок сматывается.
    // Разогнанная тварь (Strike) бьёт всех, кого задела. Удар — обмен импульсом по весу: тяжёлая проходит
    // сквозь лёгких, лёгкая отскакивает от тяжёлых; на миг замирает (заминка удара), а сбитый лёгкий враг
    // летит и сам сбивает следующего (Ricochet). Впечатали в блок — удар по площади и трещины.
    // Урон, захват и смену стадий решает только владелец; остальным приходят ai, точка курсора, точка крючка
    // на теле и последний удар (номер, заминка, скорость после).
    // ai[0] — стадия, ai[1] — номер твари + 1, ai[2] — 1, если крючок отскочил от неловимой твари
    public class LiveBaitHook : ModProjectile
    {
        private enum Stage { Fly, Held, Thrown, Return }

        public const float HurtSpeed = 6f;

        private const int FlyTicks = 30;
        private const float FlyGravity = 0.16f;
        private const float SlideSpeed = 4f;        // быстрее — крючок скользит по земле, а не цепляется за неё
        private const float LineLength = 300f;
        private const float CastRange = 440f;
        private const float ReturnSpeed = 20f;
        private const int CatchReach = 8;

        private const int HoldLimit = 480;
        private const int StruggleTicks = 90;       // за столько до срыва леска начинает дрожать
        private const int YankWindow = 15;
        private const float ThrowBoost = 1.35f;
        private const int ThrowLimit = 150;
        private const float ThrowEnd = 3f;
        private const int FollowThrough = 14;       // удочка ещё в руках после броска
        private const float YankSpeed = 7f;
        private const float YankMinTicks = 12f, YankMaxTicks = 30f;
        private const float YankShort = 90f;
        private const float TugShare = 0.05f, TugLimit = 0.7f;

        private const float PokeShare = 0.5f;
        private const float SlowDamage = 0.7f, FastDamage = 2.2f;
        private const float RecoilShare = 0.3f;     // сколько урона удара достаётся самой твари
        private const float SlamShare = 0.8f;
        private const float SlamRadius = 64f;
        private const int HitCooldown = 16;
        private const int RicochetTicks = 24;
        private const float RicochetShare = 0.5f;
        private const float RicochetSpeed = 5f;
        private const float RicochetWeight = 1.6f;  // тяжелее — не отлетает

        // Спрайт удочки лежит вдоль оси, рукоять слева. Точки — в пикселях спрайта
        private static readonly Vector2 Grip = new(17f, 7f);
        private static readonly Vector2 RodTip = new(91f, 7f);
        private static readonly Vector2 ReelCenter = new(29f, 19f);
        private const int ReelFrame = 22;
        private const float StiffUntil = 30f;       // до катушки удочка не гнётся
        private const float BendReach = 20f;        // наибольший увод кончика, px
        private const float WhipShare = 2.5f;       // насколько кончик отстаёт на взмахе
        private const float ReelPerPixel = 0.1f;    // поворот катушки (в кадрах) на пиксель лески

        private const float RaiseRod = 0.5f;        // удочка смотрит выше курсора, рад
        private const float CastFrom = -2.3f;

        private static readonly Vector2 HookEye = new(7f, 5f);
        private static readonly Color LineLight = new(196, 240, 226), LineShade = new(118, 204, 184), LineDark = new(63, 130, 128);
        private static readonly Color DustLight = new(214, 206, 190), DustShade = new(150, 140, 128);

        private static Asset<Texture2D> _rodTexture, _reelTexture;

        private readonly int[] _cooldown = new int[Main.maxNPCs];
        private readonly List<(int npc, int ticks, float power)> _ricochets = [];
        private HarpoonRope _line;
        private Vector2 _aim, _sentAim, _hand, _axis, _tip, _grip, _ghost, _impactVelocity;
        private float _rod = CastFrom, _rodVelocity, _bend, _kick, _reel, _span;
        private int _age, _impactSerial, _impactStall, _seenImpact;
        private bool _ghostOut;
        private Stage _shown, _seen;

        public override string Texture => "SoADev/Content/Projectiles/LiveBait/LiveBaitHook";

        private Player Owner => Main.player[Projectile.owner];
        private Stage Now => (Stage)(int)Projectile.ai[0];
        private ref float Ticks => ref Projectile.localAI[0];
        private NPC Captive => Projectile.ai[1] > 0f && Main.npc[(int)Projectile.ai[1] - 1] is { active: true } npc ? npc : null;

        public static LiveBaitHook OnRod(Player player)
        {
            foreach (Projectile projectile in Main.ActiveProjectiles)
                if (projectile.owner == player.whoAmI && projectile.ModProjectile is LiveBaitHook hook && hook.Now != Stage.Thrown)
                    return hook;
            return null;
        }

        public override void Load()
        {
            if (Main.dedServ)
                return;
            _rodTexture = Mod.Assets.Request<Texture2D>("Content/Projectiles/LiveBait/LiveBaitHeld");
            _reelTexture = Mod.Assets.Request<Texture2D>("Content/Projectiles/LiveBait/LiveBaitReel");
        }

        public override void Unload() => _rodTexture = _reelTexture = null;

        public override void SetDefaults()
        {
            Projectile.width = Projectile.height = 10;
            Projectile.friendly = true;
            Projectile.DamageType = DamageClass.Melee;
            Projectile.penetrate = -1;
            Projectile.ignoreWater = true;
            Projectile.netImportant = true;
            Projectile.timeLeft = 10;
        }

        // Бьёт не снаряд, а тварь — см. Strike
        public override bool? CanDamage() => false;

        public override bool? CanCutTiles() => false;

        public override bool ShouldUpdatePosition() => Now == Stage.Fly;

        public override void SendExtraAI(BinaryWriter writer)
        {
            writer.WriteVector2(_aim);
            writer.WriteVector2(_grip);
            writer.Write(_impactSerial);
            writer.Write((byte)_impactStall);
            writer.WriteVector2(_impactVelocity);
        }

        public override void ReceiveExtraAI(BinaryReader reader)
        {
            _aim = reader.ReadVector2();
            _grip = reader.ReadVector2();
            _impactSerial = reader.ReadInt32();
            _impactStall = reader.ReadByte();
            _impactVelocity = reader.ReadVector2();
        }

        private void Switch(Stage stage)
        {
            Projectile.ai[0] = (int)stage;
            Ticks = 0f;
            Projectile.netUpdate = true;
        }

        // Поправка на дугу: крючок проходит через курсор, а не падает перед ним
        public static Vector2 Lob(Vector2 from, Vector2 to, Vector2 velocity)
        {
            float ticks = Math.Min(Vector2.Distance(from, to) / Math.Max(1f, velocity.Length()), FlyTicks);
            return velocity - new Vector2(0f, FlyGravity * ticks * 0.5f);
        }

        public override bool OnTileCollide(Vector2 oldVelocity)
        {
            // По полу едет дальше: до слизня у земли иначе не дотянуться
            if (Projectile.velocity.X == oldVelocity.X && Math.Abs(oldVelocity.X) > SlideSpeed)
            {
                Projectile.velocity = new Vector2(oldVelocity.X, 0f);
                return false;
            }
            if (Projectile.owner == Main.myPlayer && Now == Stage.Fly)
            {
                SoundEngine.PlaySound(SoundID.Dig with { Volume = 0.4f, Pitch = 0.5f }, Projectile.Center);
                Switch(Stage.Return);
            }
            Projectile.velocity = Vector2.Zero;
            return false;
        }

        public override void AI()
        {
            Player owner = Owner;
            if (!owner.active || owner.dead || owner.CCed || owner.HeldItem.ModItem is not Items.Weapons.LiveBait && Now != Stage.Thrown)
            {
                Projectile.Kill();
                return;
            }
            Projectile.timeLeft = 10;
            _age++;
            bool mine = Projectile.owner == Main.myPlayer;
            // Чужие стадии приходят пакетом: счёт тиков начинаем сами
            if (!mine && _seen != Now)
                Ticks = 0f;
            _seen = Now;
            Ticks++;
            if (mine)
            {
                for (int i = 0; i < _cooldown.Length; i++)
                    if (_cooldown[i] > 0)
                        _cooldown[i]--;
                _aim = Main.MouseWorld;
                if (Now != Stage.Thrown && _age % 3 == 0 && Vector2.DistanceSquared(_aim, _sentAim) > 12f * 12f)
                {
                    _sentAim = _aim;
                    Projectile.netUpdate = true;
                }
            }

            if (Now != Stage.Thrown || Ticks <= FollowThrough && OnRod(owner) == null)
                HoldRod(owner);

            switch (Now)
            {
                case Stage.Fly:
                    Fly(owner, mine);
                    break;
                case Stage.Held:
                    Lead(owner, mine);
                    break;
                case Stage.Thrown:
                    Toss(owner, mine);
                    break;
                case Stage.Return:
                    Vector2 back = _tip - Projectile.Center;
                    if (back.Length() < ReturnSpeed + 4f)
                        Projectile.Kill();
                    else
                        Projectile.Center += Vector2.Normalize(back) * ReturnSpeed;
                    break;
            }
            if (!Main.dedServ && Projectile.active)
                UpdateVisuals();
        }

        // ---------- стадии ----------

        private void Fly(Player owner, bool mine)
        {
            Projectile.velocity.Y += FlyGravity;
            if (!mine)
                return;

            Rectangle reach = Projectile.Hitbox;
            reach.Inflate(CatchReach, CatchReach);
            foreach (NPC npc in Main.ActiveNPCs)
            {
                if (!npc.Hitbox.Intersects(reach))
                    continue;
                HookedCaptive.Verdict verdict = HookedCaptive.Judge(npc);
                if (verdict == HookedCaptive.Verdict.Pass)
                    continue;
                int direction = Projectile.velocity.X >= 0f ? 1 : -1;
                if (verdict == HookedCaptive.Verdict.Poke)
                {
                    Hurt(owner, npc, PokeShare, 0.3f, direction);
                    Projectile.ai[2] = 1f;
                    Switch(Stage.Return);
                    return;
                }
                Hurt(owner, npc, PokeShare, 0f, direction);
                if (!npc.active)
                {
                    Switch(Stage.Return);
                    return;
                }
                _grip = HookedCaptive.GripAt(npc, Projectile.Center);
                Projectile.ai[1] = npc.whoAmI + 1;
                Switch(Stage.Held);
                return;
            }
            if (Ticks >= FlyTicks || Vector2.Distance(_tip, Projectile.Center) > CastRange)
                Switch(Stage.Return);
        }

        private void Lead(Player owner, bool mine)
        {
            NPC npc = Captive;
            if (npc == null)
            {
                if (mine)
                    Switch(Stage.Return);
                return;
            }
            HookedCaptive captive = npc.GetGlobalNPC<HookedCaptive>();
            captive.Lead(npc, _tip, _aim, LineLength, _grip);
            StickTo(npc, captive);
            if (!mine)
            {
                Echo(npc, captive);
                return;
            }

            Carry(owner, npc, captive);
            Strike(owner, npc, captive);
            Ricochet(owner, npc);
            if (!npc.active)
                return;
            if (Ticks >= HoldLimit / MathF.Sqrt(Math.Max(1f, captive.Weight)))
            {
                captive.Free(npc);
                Projectile.ai[1] = 0f;
                Switch(Stage.Return);
                return;
            }
            if (owner.channel)
                return;

            // Отпустили сразу после поклёвки — это подсечка: тварь летит дугой к ногам игрока, тяжёлая не долетает
            if (Ticks <= YankWindow)
            {
                // Цель — шаг перед игроком: дальше тварь докатится по полу сама
                float side = npc.Center.X >= owner.Center.X ? 1f : -1f;
                Vector2 to = owner.Center + new Vector2(side * YankShort, 0f) - npc.Center;
                float ticks = MathHelper.Clamp(to.Length() / YankSpeed, YankMinTicks, YankMaxTicks);
                npc.velocity = new Vector2(to.X / ticks, to.Y / ticks - 0.5f * HookedCaptive.ThrowGravity * ticks)
                    / Math.Max(1f, MathF.Sqrt(captive.Weight));
            }
            else
                npc.velocity *= ThrowBoost;
            captive.Fly(npc);
            if (Main.netMode == NetmodeID.MultiplayerClient)
                Projectile.velocity = npc.velocity;         // серверу, чтобы бросил так же (Toss)
            Switch(Stage.Thrown);
        }

        private void Toss(Player owner, bool mine)
        {
            NPC npc = Captive;
            if (npc == null)
            {
                if (mine)
                    Projectile.Kill();
                return;
            }
            // Чужой бросок: скорость твари прислал владелец
            if (!mine && Ticks <= 1f && Projectile.velocity != Vector2.Zero)
                npc.velocity = Projectile.velocity;
            HookedCaptive captive = npc.GetGlobalNPC<HookedCaptive>();
            captive.Fly(npc);
            Projectile.Center = npc.Center;
            if (!mine)
            {
                Echo(npc, captive);
                return;
            }

            // Задела пол — не конец: катится и сбивает дальше, пока не выдохнется и не встанет
            Strike(owner, npc, captive);
            Ricochet(owner, npc);
            bool settled = npc.collideY && npc.velocity.Length() < ThrowEnd && captive.Tilt < 0.35f;
            if (Ticks >= ThrowLimit || Ticks > 8f && settled || !npc.active)
            {
                if (npc.active)
                    captive.Free(npc);
                Projectile.Kill();
            }
        }

        // Удочку убрали или игрок погиб посреди дела: тварь отпускаем
        public override void OnKill(int timeLeft)
        {
            if (Now is Stage.Held or Stage.Thrown && Captive is NPC npc)
                npc.GetGlobalNPC<HookedCaptive>().Free(npc);
        }

        private void StickTo(NPC npc, HookedCaptive captive) => Projectile.Center = captive.HookPoint(npc);

        // ---------- тяжесть в руках ----------

        private void Carry(Player owner, NPC npc, HookedCaptive captive)
        {
            owner.GetModPlayer<LiveBaitPlayer>().Carry(captive.Weight);

            // Леска натянута до конца, а тварь рвётся дальше — тянет игрока за собой
            Vector2 line = captive.HookPoint(npc) - _tip;
            float length = line.Length();
            if (length < LineLength - 6f || length <= 0f)
                return;
            Vector2 along = line / length;
            float outward = Vector2.Dot(npc.velocity, along);
            if (outward <= 0f)
                return;
            Vector2 tug = along * Math.Min(outward * captive.Weight * TugShare, TugLimit);
            if (tug.Y < 0f)
                tug.Y *= 0.3f;                              // вверх почти не тянет: не летать на улове
            owner.velocity += tug;
        }

        // ---------- урон ----------

        private static bool CanStrike(NPC npc) => !npc.friendly && !npc.townNPC && !npc.dontTakeDamage && !npc.CountsAsACritter;

        private void Hurt(Player owner, NPC npc, float share, float knockback, int direction)
            => owner.ApplyDamageToNPC(npc, Math.Max(1, (int)(Projectile.damage * share)), Projectile.knockBack * knockback, direction,
                Main.rand.Next(100) < Projectile.CritChance, Projectile.DamageType, true);

        // Тварь сбивает всех, кого задела на скорости, а впечаталась в блок — бьёт по площади
        private void Strike(Player owner, NPC captive, HookedCaptive hooked)
        {
            float speed = captive.velocity.Length();
            float weight = hooked.Weight;
            if (speed > HurtSpeed)
            {
                float pace = MathHelper.Clamp((speed - HurtSpeed) / (HookedCaptive.MaxSpeed - HurtSpeed), 0f, 1f);
                float power = MathHelper.Lerp(SlowDamage, FastDamage, pace) * MathHelper.Clamp(MathF.Sqrt(weight), 0.7f, 1.5f);
                int direction = captive.velocity.X >= 0f ? 1 : -1;
                Rectangle box = captive.Hitbox;
                box.Inflate(4, 4);
                Vector2 after = captive.velocity;
                float heaviest = 0f;
                foreach (NPC npc in Main.ActiveNPCs)
                {
                    if (npc.whoAmI == captive.whoAmI || _cooldown[npc.whoAmI] > 0 || !CanStrike(npc) || !npc.Hitbox.Intersects(box))
                        continue;
                    _cooldown[npc.whoAmI] = HitCooldown;
                    float other = HookedCaptive.StrikeWeight(npc);
                    Hurt(owner, npc, power, MathHelper.Clamp(speed / 12f * weight / other, 0.3f, 2.2f), direction);
                    if (npc.active && other <= RicochetWeight && !npc.GetGlobalNPC<HookedCaptive>().Hooked)
                        _ricochets.Add((npc.whoAmI, RicochetTicks, power * RicochetShare));
                    // Обмен импульсом: тяжёлая сбивает и летит дальше, лёгкая от тяжёлого отскакивает
                    after *= (weight - 0.35f * other) / (weight + 0.5f * other);
                    heaviest = Math.Max(heaviest, other);
                    ImpactFx(Vector2.Lerp(captive.Center, npc.Center, 0.5f), captive.velocity, weight + other);
                }
                if (heaviest > 0f)
                {
                    Hurt(owner, captive, power * RecoilShare, 0f, -direction);
                    int stall = (int)MathHelper.Clamp(MathF.Round(2f + weight * speed / 10f), 2f, 6f);
                    Impact(captive, hooked, stall, after);
                }
            }

            float slam = captive.active ? hooked.TakeSlam() : 0f;
            if (slam <= 0f)
                return;
            float force = slam / HookedCaptive.MaxSpeed * MathHelper.Clamp(MathF.Sqrt(weight), 0.7f, 1.4f);
            foreach (NPC npc in Main.ActiveNPCs)
            {
                if (npc.whoAmI == captive.whoAmI || _cooldown[npc.whoAmI] > 0 || !CanStrike(npc)
                    || captive.Center.Distance(npc.Hitbox.ClosestPointInRect(captive.Center)) > SlamRadius)
                    continue;
                _cooldown[npc.whoAmI] = HitCooldown;
                Hurt(owner, npc, SlamShare * FastDamage * force, 0.8f, npc.Center.X >= captive.Center.X ? 1 : -1);
            }
            SlamFx(captive, force);
            Hurt(owner, captive, SlamShare * force, 0f, 1);
        }

        // Удар о тварь: заминка у себя и, через пакет, у всех остальных
        private void Impact(NPC captive, HookedCaptive hooked, int stall, Vector2 after)
        {
            hooked.Stall(captive, stall, after);
            _impactSerial++;
            _impactStall = stall;
            _impactVelocity = after;
            _seenImpact = _impactSerial;
            Projectile.netUpdate = true;
        }

        // Не у владельца: повторяем удары и впечатывания, что он прислал
        private void Echo(NPC captive, HookedCaptive hooked)
        {
            if (_impactSerial != _seenImpact)
            {
                _seenImpact = _impactSerial;
                hooked.Stall(captive, _impactStall, _impactVelocity);
                if (!Main.dedServ)
                    ImpactFx(captive.Center, _impactVelocity, hooked.Weight + 1f);
            }
            float slam = hooked.TakeSlam();
            if (slam > 0f && !Main.dedServ)
                SlamFx(captive, slam / HookedCaptive.MaxSpeed);
        }

        // Сбитый лёгкий враг сам летит снарядом: первого, кого заденет, бьёт вполсилы
        private void Ricochet(Player owner, NPC captive)
        {
            for (int i = _ricochets.Count - 1; i >= 0; i--)
            {
                (int index, int ticks, float power) = _ricochets[i];
                NPC flying = Main.npc[index];
                if (--ticks <= 0 || !flying.active)
                {
                    _ricochets.RemoveAt(i);
                    continue;
                }
                _ricochets[i] = (index, ticks, power);
                if (flying.velocity.Length() < RicochetSpeed)
                    continue;
                Rectangle box = flying.Hitbox;
                box.Inflate(2, 2);
                foreach (NPC npc in Main.ActiveNPCs)
                {
                    if (npc.whoAmI == index || npc.whoAmI == captive.whoAmI || _cooldown[npc.whoAmI] > 0 || !CanStrike(npc)
                        || !npc.Hitbox.Intersects(box))
                        continue;
                    _cooldown[npc.whoAmI] = HitCooldown;
                    Hurt(owner, npc, power, 0.8f, flying.velocity.X >= 0f ? 1 : -1);
                    ImpactFx(Vector2.Lerp(flying.Center, npc.Center, 0.5f), flying.velocity, 1f);
                    _ricochets.RemoveAt(i);
                    break;
                }
            }
        }

        // ---------- эффекты ударов ----------

        // Тело о тело: глухой удар, тряска, кольцо пыли поперёк удара. Чем тяжелее оба, тем сильнее
        private static void ImpactFx(Vector2 at, Vector2 velocity, float mass)
        {
            float speed = velocity.Length();
            float heft = MathHelper.Clamp(mass / 2f, 0.5f, 2f);
            Vector2 along = velocity.SafeNormalize(Vector2.UnitX);
            Vector2 across = along.RotatedBy(MathHelper.PiOver2);
            SoundEngine.PlaySound(SoundID.NPCHit1 with { Pitch = -0.15f - 0.25f * heft, Volume = 0.6f + 0.2f * heft, MaxInstances = 4 }, at);
            if (heft > 1.1f)
                SoundEngine.PlaySound(SoundID.Item14 with { Pitch = 0.4f, Volume = 0.15f * heft, MaxInstances = 2 }, at);
            ScreenShake.Punch(at, along, speed * 0.1f * heft, 8f, 6 + (int)(heft * 2f), 700f, "SoALiveBait");
            int puffs = 4 + (int)(heft * 3f);
            for (int i = 0; i < puffs; i++)
            {
                float side = i % 2 == 0 ? 1f : -1f;
                Vector2 push = across * side * Main.rand.NextFloat(1.2f, 2.6f) * heft + along * Main.rand.NextFloat(-0.4f, 1.2f);
                SoAParticles.SpawnPuff(at + across * side * 4f, push, i % 3 == 0 ? DustShade : DustLight, 2, 0.8f, Main.rand.Next(16, 26), 0.86f, -0.02f);
            }
        }

        // Тело о блок: трещины на блоках, в которые ударило, ванильная пыль блока, клубы у земли
        private static void SlamFx(NPC captive, float force)
        {
            force = MathHelper.Clamp(force, 0.2f, 1.4f);
            SoundEngine.PlaySound(SoundID.Item14 with { Pitch = 0.1f, Volume = 0.35f * force }, captive.Center);
            SoundEngine.PlaySound(SoundID.Dig with { Pitch = -0.4f }, captive.Center);
            ScreenShake.Punch(captive.Center, Vector2.UnitY, 4.5f * force, 7f, 10, 700f, "SoALiveBait");
            Collision.HitTiles(captive.position - new Vector2(4f), captive.oldVelocity, captive.width + 8, captive.height + 8);
            int stage = force > 0.9f ? 2 : force > 0.5f ? 1 : 0;
            Rectangle around = captive.Hitbox;
            around.Inflate(6, 6);
            for (int x = around.Left / 16; x <= around.Right / 16; x++)
                for (int y = around.Top / 16; y <= around.Bottom / 16; y++)
                    if (WorldGen.SolidTile(x, y))
                        SoAParticles.SpawnTileCrack(x, y, stage);
            for (int i = 0; i < 6 + (int)(force * 8f); i++)
            {
                Vector2 at = captive.Bottom + new Vector2(Main.rand.NextFloat(-0.6f, 0.6f) * (captive.width + 16f), -2f);
                SoAParticles.SpawnPuff(at, new Vector2(Main.rand.NextFloat(-2.4f, 2.4f) * force, Main.rand.NextFloat(-1.2f, -0.2f)),
                    i % 3 == 0 ? DustShade : DustLight, 2, 0.8f, Main.rand.Next(20, 34), 0.9f, -0.015f);
            }
        }

        // ---------- удочка в руках ----------

        private void HoldRod(Player owner)
        {
            Vector2 toAim = _aim - owner.MountedCenter;
            int dir = Math.Abs(toAim.X) > 8f ? Math.Sign(toAim.X) : owner.direction;
            HeldProjectiles.Hold(Projectile, owner, dir);

            float want = MathHelper.Clamp(WeaponPose.Facing(new Vector2(toAim.X, toAim.Y * owner.gravDir), dir) - RaiseRod, -2f, 0.7f);
            if (Now == Stage.Thrown)
                want += 0.7f;                               // довод после броска
            _rod = WeaponPose.Spring(_rod, ref _rodVelocity, want, Now == Stage.Fly ? 0.42f : 0.3f);

            float arm = WeaponPose.ArmToward(_rod + 0.25f);
            ArmPose shown = WeaponPose.Apply(owner, ArmPose.Both(arm, arm + 0.3f, 1f, 0.75f));
            _hand = WeaponPose.FrontHand(owner, shown)
                + new Vector2(0f, owner.gfxOffY);
            float facing = shown.Front + MathHelper.PiOver2 - 0.25f;
            _axis = new Vector2(MathF.Cos(facing) * dir, MathF.Sin(facing) * owner.gravDir);

            // Изгиб: леска тянет кончик к себе (тем сильнее, чем тяжелее и дальше улов), на взмахе кончик отстаёт
            Vector2 tipRest = OnRod(RodTip);
            Vector2 down = OnRod(RodTip + Vector2.UnitY) - tipRest;
            Vector2 pullTo = Now == Stage.Thrown && _ghostOut ? _ghost : Projectile.Center;
            Vector2 pull = (pullTo - tipRest).SafeNormalize(down);
            float load = Now switch
            {
                Stage.Held when Captive is NPC npc => MathHelper.Clamp((0.3f + Vector2.Distance(npc.Center, tipRest) / LineLength * 0.4f
                    + npc.velocity.Length() * 0.02f) * MathF.Sqrt(npc.GetGlobalNPC<HookedCaptive>().Weight), 0f, 1f),
                Stage.Fly => 0.1f,
                _ => 0.05f,
            };
            float side = Vector2.Dot(pull, down);
            float target = load * MathHelper.Clamp(side * 1.2f + 0.3f * Math.Sign(side), -1f, 1f) - _rodVelocity * WhipShare
                + _kick * Math.Sign(side == 0f ? 1f : side);
            _kick *= 0.8f;
            _bend = MathHelper.Lerp(_bend, MathHelper.Clamp(target, -1f, 1f), 0.3f);
            _tip = OnBentRod(RodTip.X, RodTip.Y);
        }

        // Точка прямого спрайта удочки в мире
        private Vector2 OnRod(Vector2 pixel) => HeldProjectiles.PointOnSprite(_hand, _axis, Grip, pixel, RodSide);

        // Какой стороной повёрнута удочка: вверх ногами катушка остаётся под рукой
        private int RodSide => Owner.direction * (int)Owner.gravDir;

        // То же для согнутой: от катушки к кончику столбцы уходят поперёк оси, квадратично к кончику
        private Vector2 OnBentRod(float x, float y)
        {
            float flex = MathF.Max(0f, (x - StiffUntil) / (RodTip.X - StiffUntil));
            return OnRod(new Vector2(x, y + _bend * BendReach * flex * flex));
        }

        // ---------- вид ----------

        private void UpdateVisuals()
        {
            Stage stage = Now;
            if (_age == 1)
            {
                _line = new HarpoonRope(LineLight, LineShade, LineDark);
                SoundEngine.PlaySound(SoundID.Item1 with { Pitch = 0.35f, Volume = 0.7f }, Projectile.Center);
            }
            if (stage != _shown)
            {
                float heft = Captive is NPC caught ? MathF.Sqrt(caught.GetGlobalNPC<HookedCaptive>().Weight) : 1f;
                if (stage == Stage.Held)
                {
                    _line.Twang(4f);
                    _kick = 0.9f;
                    SoundEngine.PlaySound(SoundID.Item10 with { Pitch = 0.5f - 0.4f * heft, Volume = 0.6f }, Projectile.Center);
                }
                else if (stage == Stage.Thrown)
                {
                    SoundEngine.PlaySound(SoundID.Item1 with { Pitch = 0.4f - 0.35f * heft }, Projectile.Center);
                    _ghost = Projectile.Center;
                    _ghostOut = true;
                }
                else if (stage == Stage.Return && _shown == Stage.Held)
                {
                    // Сорвалась: леска щёлкнула и провисла
                    SoundEngine.PlaySound(SoundID.DD2_BallistaTowerShot with { Pitch = 0.6f, Volume = 0.4f }, Projectile.Center);
                    _line.Twang(4f);
                }
                else if (stage == Stage.Return && Projectile.ai[2] > 0f)
                {
                    // Не взять: крючок звякнул и отскочил
                    SoundEngine.PlaySound(SoundID.Tink with { Pitch = 0.3f, Volume = 0.9f }, Projectile.Center);
                    _line.Twang(2f);
                    for (int i = 0; i < 5; i++)
                    {
                        Dust spark = Dust.NewDustPerfect(Projectile.Center, DustID.Iron, Main.rand.NextVector2Circular(2.5f, 2.5f), 0, default, 0.9f);
                        spark.noGravity = true;
                    }
                }
                _shown = stage;
            }

            Vector2 end = Projectile.Center;
            if (stage == Stage.Thrown)
            {
                // Крючок соскочил с брошенной твари и сматывается, пока удочка ещё в руках
                if (!_ghostOut || Owner.heldProj != Projectile.whoAmI)
                {
                    _ghostOut = false;
                    return;
                }
                Vector2 back = _tip - _ghost;
                if (back.Length() < ReturnSpeed + 4f)
                {
                    _ghostOut = false;
                    return;
                }
                _ghost += Vector2.Normalize(back) * ReturnSpeed;
                end = _ghost;
            }

            bool taut = stage == Stage.Held;
            if (taut && Ticks > HoldLimit / MathF.Sqrt(Math.Max(1f, Captive?.GetGlobalNPC<HookedCaptive>().Weight ?? 1f)) - StruggleTicks && _age % 8 == 0)
            {
                _line.Twang(2.5f);
                if (_age % 24 == 0) // скоро сорвётся: леска поскрипывает
                    SoundEngine.PlaySound(SoundID.Item7 with { Pitch = 0.5f, Volume = 0.35f }, Projectile.Center);
            }
            float slack = stage switch
            {
                Stage.Held => 1f,
                Stage.Fly => 1.01f,
                _ => 1.08f,
            };
            _line.Update(_tip, end, slack, taut ? 0.05f : stage == Stage.Fly ? 0.04f : 0.15f, taut);

            // Катушка: травит леску — крутится назад, сматывает — вперёд
            float span = Vector2.Distance(_tip, end);
            if (_age > 1)
                _reel -= (span - _span) * ReelPerPixel;
            _span = span;

            if (stage == Stage.Fly)
                Projectile.rotation = Projectile.velocity.ToRotation() - MathHelper.PiOver2;
            else
                Projectile.rotation = (end - _tip).ToRotation() - MathHelper.PiOver2;
        }

        public override bool PreDraw(ref Color lightColor)
        {
            bool rod = Owner.heldProj == Projectile.whoAmI;
            if (rod)
                DrawRod();
            bool thrown = Now == Stage.Thrown;
            if (thrown && !_ghostOut)
                return false;
            _line?.Draw();

            Vector2 at = thrown ? _ghost : Projectile.Center;
            Texture2D hook = TextureAssets.Projectile[Type].Value;
            Main.EntitySpriteDraw(hook, (at - Main.screenPosition).Floor(), null, Lighting.GetColor(at.ToTileCoordinates()), Projectile.rotation,
                HookEye, 1f, SpriteEffects.None);
            return false;
        }

        private void DrawRod()
        {
            int dir = RodSide;
            SpriteEffects flip = dir < 0 ? SpriteEffects.FlipVertically : SpriteEffects.None;
            float rotation = _axis.ToRotation();
            Color light = Lighting.GetColor(_hand.ToTileCoordinates());

            // Согнутая удочка — полосками по два столбца вдоль кривой, каждая по касательной. Полоска берёт и
            // соседний столбец: на выгнутой стороне не остаётся щелей
            Texture2D rod = _rodTexture.Value;
            Vector2 origin = new(0f, dir < 0 ? rod.Height - Grip.Y : Grip.Y);
            for (int x = 0; x < rod.Width; x += 2)
            {
                Vector2 at = OnBentRod(x, Grip.Y);
                float along = (OnBentRod(x + 2, Grip.Y) - at).ToRotation();
                Rectangle strip = new(x, 0, Math.Min(4, rod.Width - x), rod.Height);
                Main.EntitySpriteDraw(rod, at - Main.screenPosition, strip, light, along, origin, 1f, flip);
            }

            Texture2D reel = _reelTexture.Value;
            int frame = ((int)MathF.Floor(_reel) % 4 + 4) % 4;
            Vector2 center = OnRod(ReelCenter);
            Main.EntitySpriteDraw(reel, (center - Main.screenPosition).Floor(), new Rectangle(0, frame * ReelFrame, ReelFrame, ReelFrame), light,
                rotation, new Vector2(ReelFrame / 2f), 1f, flip);
        }
    }
}
