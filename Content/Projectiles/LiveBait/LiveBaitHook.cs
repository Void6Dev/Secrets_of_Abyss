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
using SoA.Common.Graphics;
using SoA.Common.Graphics.Particles;
using SoA.Common.Weapons;
using SoA.Content.NPCs.Enemies;
using SoA.Content.Projectiles.Harpooner;

namespace SoA.Content.Projectiles.LiveBait
{
    // Крючок удочки «На живца» и сама удочка в руках.
    //   Fly    — крючок летит. Тяжёлого врага и босса просто колет и возвращается;
    //   Held   — лёгкая тварь на крючке, HookedCaptive носит её за курсором. Разогнанная бьёт всех, кого задела,
    //            и сама получает урон; впечатали в блок — удар по площади. Через HoldLimit срывается;
    //   Thrown — кнопку отпустили: тварь летит и скачет по земле, пока не выдохнется. Отпустили ещё до поклёвки —
    //            подсечка: тварь дёргает к игроку;
    //   Return — крючок сматывается.
    // Урон, захват и смену стадий решает только владелец; остальным приходят ai и точка курсора.
    // ai[0] — стадия, ai[1] — номер твари + 1
    public class LiveBaitHook : ModProjectile
    {
        private enum Stage { Fly, Held, Thrown, Return }

        private const int FlyTicks = 30;
        private const float FlyGravity = 0.16f;
        private const float SlideSpeed = 4f;        // быстрее — крючок скользит по земле, а не цепляется за неё
        private const float LineLength = 300f;
        private const float CastRange = 440f;
        private const float ReturnSpeed = 20f;
        private const int CatchReach = 8;

        private const int HoldLimit = 480;
        private const int StruggleTicks = 90;       // за столько до срыва леска начинает дрожать
        private const int MinHold = 6;
        private const float ThrowBoost = 1.35f;
        private const int ThrowLimit = 90;
        private const float ThrowEnd = 4f;
        private const int FollowThrough = 14;       // удочка ещё в руках после броска
        private const float YankSpeed = 9f, YankLift = 7f;

        private const float PokeShare = 0.5f;
        private const float HurtSpeed = 6f;
        private const float SlowDamage = 0.7f, FastDamage = 2.2f;
        private const float RecoilShare = 0.3f;     // сколько урона удара достаётся самой твари
        private const float SlamShare = 0.8f;
        private const float SlamRadius = 64f;
        private const int HitCooldown = 16;

        private const float ShaftLength = 62f;
        private const float ShaftBend = 22f;
        private const float RaiseRod = 0.5f;        // удочка смотрит выше курсора, рад
        private const float CastFrom = -2.3f;

        private static readonly Vector2 HandleGrip = new(10f, 10f);
        private static readonly Vector2 HandleEnd = new(35f, 10f);
        private static readonly Vector2 HookEye = new(7f, 5f);
        private static readonly Color LineLight = new(214, 226, 214), LineShade = new(150, 172, 170), LineDark = new(92, 122, 130);
        private static readonly Color ShaftLight = new(184, 126, 78), ShaftDark = new(132, 80, 56), ShaftRim = new(46, 26, 34), Binding = new(176, 48, 64);
        private static readonly Color ImpactCore = new(255, 246, 220), ImpactRim = new(150, 210, 220);
        private static readonly List<Point> Cells = [];

        private static Asset<Texture2D> _handle;

        private readonly int[] _cooldown = new int[Main.maxNPCs];
        private HarpoonRope _line;
        private Vector2 _aim, _sentAim, _hand, _axis, _tip;
        private float _rod = CastFrom, _rodVelocity, _bend;
        private int _age;
        private Stage _shown, _seen;

        public override string Texture => "SoA/Content/Projectiles/LiveBait/LiveBaitHook";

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
            if (!Main.dedServ)
                _handle = Mod.Assets.Request<Texture2D>("Content/Projectiles/LiveBait/LiveBaitRod");
        }

        public override void Unload() => _handle = null;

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

        public override void SendExtraAI(BinaryWriter writer) => writer.WriteVector2(_aim);

        public override void ReceiveExtraAI(BinaryReader reader) => _aim = reader.ReadVector2();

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
                    Toss(mine);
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
                if (!CanStrike(npc) || !npc.Hitbox.Intersects(reach))
                    continue;
                bool caught = npc.GetGlobalNPC<HookedCaptive>().CanBeCaught(npc);
                Hurt(owner, npc, PokeShare, caught ? 0f : 0.3f);
                if (!caught || !npc.active)
                {
                    Switch(Stage.Return);
                    return;
                }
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
            captive.Lead(npc, _tip, _aim, LineLength);
            StickTo(npc);
            if (!mine)
                return;

            Strike(owner, npc);
            if (!npc.active)
                return;
            if (Ticks >= HoldLimit)
            {
                captive.Free(npc);
                Projectile.ai[1] = 0f;
                Switch(Stage.Return);
                return;
            }
            if (owner.channel || Ticks < MinHold)
                return;

            // Отпустили сразу, тварь разогнаться не успела — это подсечка, рвём к себе
            if (Ticks <= MinHold + 1)
                npc.velocity = (owner.Center - npc.Center).SafeNormalize(Vector2.Zero) * YankSpeed - new Vector2(0f, YankLift);
            else
                npc.velocity *= ThrowBoost;
            captive.Fly(npc);
            if (Main.netMode == NetmodeID.MultiplayerClient)
                Projectile.velocity = npc.velocity;         // серверу, чтобы бросил так же (Toss)
            Switch(Stage.Thrown);
        }

        private void Toss(bool mine)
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
            StickTo(npc);
            if (!mine)
                return;

            // Задела пол — не конец: скачет и сбивает дальше, пока не выдохнется
            Strike(Owner, npc);
            if (Ticks >= ThrowLimit || Ticks > 8f && npc.velocity.Length() < ThrowEnd || !npc.active)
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

        private void StickTo(NPC npc)
        {
            Vector2 up = (npc.rotation - MathHelper.PiOver2).ToRotationVector2();
            Projectile.Center = npc.Center + up * (Math.Min(npc.width, npc.height) * 0.42f);
        }

        // ---------- урон ----------

        private static bool CanStrike(NPC npc) => !npc.friendly && !npc.townNPC && !npc.dontTakeDamage && !npc.CountsAsACritter;

        private void Hurt(Player owner, NPC npc, float share, float knockback)
        {
            int direction = npc.Center.X >= owner.Center.X ? 1 : -1;
            owner.ApplyDamageToNPC(npc, Math.Max(1, (int)(Projectile.damage * share)), Projectile.knockBack * knockback, direction,
                Main.rand.Next(100) < Projectile.CritChance, Projectile.DamageType, true);
        }

        // Тварь сбивает всех, кого задела на скорости, а впечаталась в блок — бьёт по площади
        private void Strike(Player owner, NPC captive)
        {
            float speed = captive.velocity.Length();
            if (speed > HurtSpeed)
            {
                float power = MathHelper.Lerp(SlowDamage, FastDamage, MathHelper.Clamp((speed - HurtSpeed) / (HookedCaptive.MaxSpeed - HurtSpeed), 0f, 1f));
                Rectangle box = captive.Hitbox;
                box.Inflate(4, 4);
                bool hit = false;
                foreach (NPC npc in Main.ActiveNPCs)
                {
                    if (npc.whoAmI == captive.whoAmI || _cooldown[npc.whoAmI] > 0 || !CanStrike(npc) || !npc.Hitbox.Intersects(box))
                        continue;
                    _cooldown[npc.whoAmI] = HitCooldown;
                    Hurt(owner, npc, power, 1f);
                    ImpactFx(Vector2.Lerp(captive.Center, npc.Center, 0.5f), captive.velocity, speed);
                    hit = true;
                }
                if (hit)
                {
                    captive.velocity *= 0.6f;
                    Hurt(owner, captive, power * RecoilShare, 0f);
                }
            }

            float slam = captive.active ? captive.GetGlobalNPC<HookedCaptive>().TakeSlam() : 0f;
            if (slam <= 0f)
                return;
            float force = slam / HookedCaptive.MaxSpeed;
            foreach (NPC npc in Main.ActiveNPCs)
            {
                if (npc.whoAmI == captive.whoAmI || _cooldown[npc.whoAmI] > 0 || !CanStrike(npc)
                    || captive.Center.Distance(npc.Hitbox.ClosestPointInRect(captive.Center)) > SlamRadius)
                    continue;
                _cooldown[npc.whoAmI] = HitCooldown;
                Hurt(owner, npc, SlamShare * FastDamage * force, 0.8f);
            }
            SlamFx(captive, force);
            Hurt(owner, captive, SlamShare * force, 0f);
        }

        private static void ImpactFx(Vector2 at, Vector2 velocity, float speed)
        {
            SoundEngine.PlaySound(SoundID.NPCHit1 with { Pitch = -0.35f, Volume = 0.8f, MaxInstances = 4 }, at);
            ScreenShake.Punch(at, velocity.SafeNormalize(Vector2.UnitX), speed * 0.16f, 8f, 7, 700f, "SoALiveBait");
            SoAImpactFx.Burst(at, 26f + speed, ImpactCore, ImpactRim, 8);
        }

        private static void SlamFx(NPC captive, float force)
        {
            SoundEngine.PlaySound(SoundID.Item14 with { Pitch = 0.1f, Volume = 0.35f * force }, captive.Center);
            SoundEngine.PlaySound(SoundID.Dig with { Pitch = -0.4f }, captive.Center);
            ScreenShake.Punch(captive.Center, Vector2.UnitY, 4.5f * force, 7f, 10, 700f, "SoALiveBait");
            Collision.HitTiles(captive.position - new Vector2(4f), captive.oldVelocity, captive.width + 8, captive.height + 8);
            for (int i = 0; i < 12; i++)
            {
                Dust dust = Dust.NewDustDirect(captive.BottomLeft - new Vector2(8f, 6f), captive.width + 16, 6, DustID.Smoke,
                    Main.rand.NextFloat(-3f, 3f), Main.rand.NextFloat(-1.6f, -0.2f), 120, default, Main.rand.NextFloat(1f, 1.6f));
                dust.noGravity = true;
            }
        }

        // ---------- удочка в руках ----------

        private void HoldRod(Player owner)
        {
            Vector2 toAim = _aim - owner.MountedCenter;
            int dir = Math.Abs(toAim.X) > 8f ? Math.Sign(toAim.X) : owner.direction;
            HeldProjectiles.Hold(Projectile, owner, dir);

            float want = MathHelper.Clamp(WeaponPose.Facing(toAim, dir) - RaiseRod, -2f, 0.7f);
            if (Now == Stage.Thrown)
                want += 0.7f;                               // довод после броска
            _rod = WeaponPose.Spring(_rod, ref _rodVelocity, want, Now == Stage.Fly ? 0.42f : 0.3f);

            float arm = WeaponPose.ArmToward(_rod + 0.25f);
            ArmPose shown = WeaponPose.Apply(owner, ArmPose.Both(arm, arm + 0.3f, 1f, 0.75f));
            _hand = owner.GetFrontHandPosition(WeaponPose.StretchOf(shown.FrontStretch), WeaponPose.World(owner, shown.Front))
                + new Vector2(0f, owner.gfxOffY);
            float facing = shown.Front + MathHelper.PiOver2 - 0.25f;
            _axis = new Vector2(MathF.Cos(facing) * dir, MathF.Sin(facing));

            Vector2 tipRest = ShaftBase + _axis * ShaftLength;
            float load = Now switch
            {
                Stage.Held when Captive is NPC npc => MathHelper.Clamp(0.35f + Vector2.Distance(npc.Center, tipRest) / LineLength * 0.5f
                    + npc.velocity.Length() * 0.02f, 0f, 1f),
                Stage.Fly => 0.15f,
                _ => 0f,
            };
            _bend = MathHelper.Lerp(_bend, load, 0.25f);
            _tip = tipRest + (Projectile.Center - tipRest).SafeNormalize(Vector2.Zero) * ShaftBend * _bend;
        }

        private Vector2 ShaftBase => HeldProjectiles.PointOnSprite(_hand, _axis, HandleGrip, HandleEnd, Owner.direction);

        // ---------- вид ----------

        private void UpdateVisuals()
        {
            Stage stage = Now;
            if (_age == 1)
                _line = new HarpoonRope(LineLight, LineShade, LineDark);
            if (stage != _shown)
            {
                if (stage == Stage.Held)
                {
                    _line.Twang(4f);
                    SoundEngine.PlaySound(SoundID.Item10 with { Pitch = 0.2f, Volume = 0.6f }, Projectile.Center);
                    for (int i = 0; i < 6; i++)
                        Dust.NewDust(Projectile.Center - new Vector2(4f), 8, 8, DustID.Blood, Main.rand.NextFloat(-2f, 2f), -1.5f);
                }
                else if (stage == Stage.Thrown)
                    SoundEngine.PlaySound(SoundID.Item1 with { Pitch = 0.15f }, Projectile.Center);
                _shown = stage;
            }
            if (stage == Stage.Thrown)
                return;

            bool taut = stage == Stage.Held;
            if (taut && Ticks > HoldLimit - StruggleTicks && _age % 8 == 0)
                _line.Twang(2.5f);
            _line.Update(_tip, Projectile.Center, taut ? 1f : stage == Stage.Fly ? 1.04f : 1.1f, taut ? 0.05f : 0.15f, taut);
            if (stage == Stage.Fly)
                Projectile.rotation = Projectile.velocity.ToRotation() - MathHelper.PiOver2;
            else
                Projectile.rotation = (Projectile.Center - _tip).ToRotation() - MathHelper.PiOver2;
        }

        public override bool PreDraw(ref Color lightColor)
        {
            bool rod = Owner.heldProj == Projectile.whoAmI;
            if (rod)
                DrawRod();
            if (Now != Stage.Thrown)
                _line?.Draw();

            Texture2D hook = TextureAssets.Projectile[Type].Value;
            Main.EntitySpriteDraw(hook, (Projectile.Center - Main.screenPosition).Floor(), null, lightColor, Projectile.rotation,
                HookEye, 1f, SpriteEffects.None);
            return false;
        }

        private void DrawRod()
        {
            int dir = Owner.direction;
            Vector2 from = ShaftBase;
            Vector2 middle = from + _axis * ShaftLength * 0.6f;
            Span<Vector2> curve = stackalloc Vector2[12];
            for (int i = 0; i < curve.Length; i++)
            {
                float t = i / (float)(curve.Length - 1);
                curve[i] = Vector2.Lerp(Vector2.Lerp(from, middle, t), Vector2.Lerp(middle, _tip, t), t);
            }
            DrownedHarpooner.RasterizePath(curve, Cells);

            // Древко: у рукояти в две клетки, к кончику в одну, с обмоткой там, где сидят кольца
            Texture2D pixel = TextureAssets.MagicPixel.Value;
            Rectangle one = new(0, 0, 1, 1);
            bool steep = Math.Abs(_axis.Y) > Math.Abs(_axis.X);
            Point side = steep ? new Point(-2 * dir, 0) : new Point(0, 2);
            // Сначала обводка, потом дерево поверх неё
            for (int pass = 0; pass < 2; pass++)
            {
                for (int i = 0; i < Cells.Count; i++)
                {
                    Point cell = Cells[i];
                    Color light = Lighting.GetColor(cell.X / 16, cell.Y / 16);
                    Vector2 at = new Vector2(cell.X, cell.Y) - Main.screenPosition;
                    bool thick = i < Cells.Count * 0.62f;
                    Vector2 across = new(side.X, side.Y);
                    if (pass == 0)
                    {
                        Vector2 rim = new(Math.Abs(side.X), Math.Abs(side.Y));
                        Main.EntitySpriteDraw(pixel, at - rim, one, ShaftRim.MultiplyRGB(light), 0f, Vector2.Zero, Vector2.One * 2f + rim * 2f, SpriteEffects.None);
                        if (thick)
                            Main.EntitySpriteDraw(pixel, at + across * 2f, one, ShaftRim.MultiplyRGB(light), 0f, Vector2.Zero, 2f, SpriteEffects.None);
                        continue;
                    }
                    bool wrap = i % 11 is 9 or 10 || i == Cells.Count - 1;
                    Main.EntitySpriteDraw(pixel, at, one, (wrap ? Binding : ShaftLight).MultiplyRGB(light), 0f, Vector2.Zero, 2f, SpriteEffects.None);
                    if (thick)
                        Main.EntitySpriteDraw(pixel, at + across, one, (wrap ? Color.Lerp(Binding, ShaftRim, 0.4f) : ShaftDark).MultiplyRGB(light), 0f, Vector2.Zero, 2f, SpriteEffects.None);
                }
            }

            Vector2 origin = HandleGrip;
            if (dir < 0)
                origin.Y = _handle.Height() - origin.Y;
            Main.EntitySpriteDraw(_handle.Value, (_hand - Main.screenPosition).Floor(), null, Lighting.GetColor(_hand.ToTileCoordinates()),
                _axis.ToRotation(), origin, 1f, dir < 0 ? SpriteEffects.FlipVertically : SpriteEffects.None);
        }
    }
}
