using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.DataStructures;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Common.Graphics.Particles;

namespace SoADev.Content.Projectiles.Harpooner
{
    // Гарпун-хук: за блоки цепляется как ванильный крюк (aiStyle 7). Попал во врага — колет его
    // и вцепляется. Дальше смотря по врагу:
    //   лёгкий (IsLight) — подсечка: верёвка подтаскивает врага к игроку (HarpoonedNPC ведёт его
    //     вместо его ИИ), у ног игрока враг отпускается;
    //   тяжёлый и боссы — таран: ванильная тяга крюка (Player.GrappleMovement) тащит игрока к врагу,
    //     на прилёте удар RamDamage, отскок назад и короткая неуязвимость, как у Щита Ктулху.
    // Отцепляется на прилёте, если враг умер или кончилось время; прыжок снимает таран как любой крюк.
    // Врага и режим выбирает и отпускает только клиент владельца; номер врага — в ai[2]
    // (синхронизируется, знак минус — подсечка), остальные клиенты лишь держат гарпун на нём.
    // Вид — как у гарпуна Утонувшего гарпунщика: тот же спрайт и та же верёвка (HarpoonRope).
    // В полёте верёвка вытравливается почти прямо, гарпун оставляет шлейф; вцепился — верёвка
    // натягивается со звоном, гарпун в блоке дрожит, во враге — кровь; на возврате верёвка провисает
    public class HarpoonHookProjectile : ModProjectile
    {
        private const int HitDamage = 12;
        private const float LatchRange = 380f;
        private const float RetreatSpeed = 16f;
        private const float PullSpeed = 13f;
        private const int MaxLatchTicks = 90;
        private const float ReelSpeed = 11f;          // с этой скоростью подсечка тащит лёгкого врага
        private const int ReelArrival = 40;           // лёгкий враг ближе этого к игроку — отпускаем, пока не ткнулся в него
        private const int RamDamage = 30;
        private const float RamKnockback = 7f;
        private const float BounceX = 6f;
        private const float BounceY = 5f;
        private const int RamImmuneTicks = 24;
        private const float LightKnockbackResist = 0.3f;
        private const int LightMaxArea = 56 * 56;
        private const int ArrivalReach = 8;           // насколько расширен хитбокс игрока при проверке «дотянулся»
        private const float ArrivalSpeedLimit = 3f;   // скорость игрока после рывка, чтобы не проносило сквозь врага
        private const int TipInset = 2;               // от правого края спрайта до острия
        private const int TrailLength = 5;
        private const int QuiverTicks = 30;
        private const float NearHand = 24f;

        private static readonly Color RamCore = new(255, 246, 220);
        private static readonly Color RamRim = new(120, 200, 255);

        private enum Look { Fly, Return, Stuck, InEnemy }

        private HarpoonRope _rope;
        private Look _shownLook = Look.Fly;
        private int _quiverTicks = QuiverTicks;

        public override string Texture => HarpoonerHarpoon.TexturePath;

        private int LatchedNpc => (int)MathF.Abs(Projectile.ai[2]) - 1;

        private bool Reeling => Projectile.ai[2] < 0f;

        private void Latch(int npc, bool reel) => Projectile.ai[2] = (npc + 1) * (reel ? -1 : 1);

        // Лёгкий — то, что ванильный удар заметно отбрасывает, и не крупнее слизня-переростка.
        // Боссы, сегменты червей и манекены — всегда тяжёлые
        public static bool IsLight(NPC npc) => !npc.boss && npc.realLife < 0 && !npc.immortal
            && npc.knockBackResist >= LightKnockbackResist && npc.width * npc.height <= LightMaxArea;

        private ref float LatchTicks => ref Projectile.localAI[1];

        private Player Owner => Main.player[Projectile.owner];

        private Look CurrentLook => LatchedNpc >= 0 ? Look.InEnemy : Projectile.ai[0] switch
        {
            0f => Look.Fly,
            2f => Look.Stuck,
            _ => Look.Return,
        };

        // Воткнулся — дрожит, затухая
        private float DrawnRotation => _quiverTicks < QuiverTicks
            ? Projectile.rotation + MathF.Sin(_quiverTicks * 1.9f) * 0.16f * MathF.Exp(-_quiverTicks / 6f)
            : Projectile.rotation;

        private Vector2 Tail
        {
            get
            {
                int length = TextureAssets.Projectile[Type].Value.Width - TipInset;
                return Projectile.Center - DrawnRotation.ToRotationVector2() * length;
            }
        }

        public override void SetStaticDefaults()
        {
            ProjectileID.Sets.TrailCacheLength[Type] = TrailLength;
            ProjectileID.Sets.TrailingMode[Type] = 2;
        }

        public override void SetDefaults()
        {
            Projectile.CloneDefaults(ProjectileID.GemHookAmethyst);
            Projectile.width = 12;
            Projectile.height = 12;
        }

        public override float GrappleRange() => LatchRange;

        public override void NumGrappleHooks(Player player, ref int numHooks) => numHooks = 1;

        public override void GrappleRetreatSpeed(Player player, ref float speed) => speed = RetreatSpeed;

        public override void GrapplePullSpeed(Player player, ref float speed) => speed = PullSpeed;

        public override bool PreAI()
        {
            if (LatchedNpc < 0 && Projectile.ai[0] == 0f && Projectile.owner == Main.myPlayer)
                TryLatch();
            if (LatchedNpc < 0)
                return true;

            Player player = Owner;
            NPC npc = Main.npc[LatchedNpc];
            if (Projectile.owner == Main.myPlayer)
            {
                LatchTicks++;
                bool lost = !npc.active || npc.life <= 0 || player.dead || player.stoned || player.webbed || player.frozen;
                bool arrived = !lost && player.Hitbox.Intersects(Inflate(npc.Hitbox, Reeling ? ReelArrival : ArrivalReach));
                if (lost || arrived || LatchTicks > MaxLatchTicks)
                {
                    Unlatch(player, npc, arrived);
                    return true;
                }
            }
            else if (!npc.active)
            {
                return false; // ждём, что скажет владелец
            }

            Projectile.Center = npc.Center;
            Projectile.velocity = Vector2.Zero;
            Projectile.ai[0] = 2f;
            if (Reeling)
            {
                // Тащит врага сервер (и одиночка); клиенты делают то же, чтобы враг не дёргался до синхронизации
                // Доехал — тормозит у всех: владелец отпустит его, но пакет об этом ещё в пути
                bool close = player.Hitbox.Intersects(Inflate(npc.Hitbox, ReelArrival));
                npc.GetGlobalNPC<HarpoonedNPC>().Reel(player.MountedCenter, close ? 0f : ReelSpeed);
                return false;
            }
            // То же, что делает ванильный AI крюка, вцепившегося в блок: без этого тяги нет
            if (player.grapCount < player.grappling.Length)
            {
                player.grappling[player.grapCount] = Projectile.whoAmI;
                player.grapCount++;
            }
            return false; // PostAI tML зовёт и так
        }

        // Сразу смотрит туда, куда летит: иначе первый кадр рисуется с rotation 0 — поперёк героя
        public override void OnSpawn(IEntitySource source) => Projectile.rotation = Projectile.velocity.ToRotation();

        public override void PostAI()
        {
            // Пока гарпун у самой руки, направление «от героя» — шум (на вылете вектор почти нулевой),
            // и гарпун крутился бы в герое; там его ведёт скорость
            Vector2 fromHand = Projectile.Center - Owner.MountedCenter;
            if (fromHand.LengthSquared() > NearHand * NearHand || Projectile.velocity == Vector2.Zero)
                Projectile.rotation = fromHand.ToRotation();
            else if (Projectile.ai[0] == 0f)
                Projectile.rotation = Projectile.velocity.ToRotation();
            if (!Main.dedServ)
                UpdateVisuals();
        }

        private void TryLatch()
        {
            Player player = Owner;
            Rectangle tip = Projectile.Hitbox;
            foreach (NPC npc in Main.ActiveNPCs)
            {
                if (npc.friendly || npc.townNPC || npc.dontTakeDamage || !npc.Hitbox.Intersects(tip))
                    continue;
                int direction = Math.Sign(npc.Center.X - player.Center.X);
                player.ApplyDamageToNPC(npc, HitDamage, 0f, direction == 0 ? player.direction : direction);
                if (!npc.active)
                    return; // добил уколом — гарпун летит дальше
                Latch(npc.whoAmI, IsLight(npc));
                LatchTicks = 0;
                Projectile.netUpdate = true;
                return;
            }
        }

        private void Unlatch(Player player, NPC npc, bool arrived)
        {
            bool reeling = Reeling;
            Projectile.ai[2] = 0f;
            Projectile.ai[0] = 1f;
            Projectile.netUpdate = true;
            if (!arrived)
                return;
            if (reeling)
            {
                // Подтащил — враг шлёпается у ног, а не пролетает насквозь
                npc.velocity *= 0.2f;
                npc.GetGlobalNPC<HarpoonedNPC>().Reel(player.MountedCenter, 0f); // иначе удержание ещё тик разгоняло бы его обратно
                npc.netUpdate = true;
                return;
            }
            Ram(player, npc);
        }

        // Таран: удар с налёта и отскок от врага, как от Щита Ктулху
        private void Ram(Player player, NPC npc)
        {
            int dir = npc.Center.X >= player.Center.X ? 1 : -1;
            player.ApplyDamageToNPC(npc, RamDamage, RamKnockback, dir);
            player.velocity = new Vector2(-dir * BounceX, -BounceY);
            player.SetImmuneTimeForAllTypes(Math.Max(player.immuneTime, RamImmuneTicks));
            player.immuneNoBlink = true;
            if (Main.netMode == NetmodeID.MultiplayerClient)
                NetMessage.SendData(MessageID.SyncPlayer, number: player.whoAmI);
            RamFx(Vector2.Lerp(player.Center, npc.Center, 0.5f), dir);
        }

        private static void RamFx(Vector2 at, int dir)
        {
            if (Main.dedServ)
                return;
            SoundEngine.PlaySound(SoundID.Item10 with { Pitch = -0.7f }, at);
            SoundEngine.PlaySound(SoundID.NPCHit1 with { Pitch = -0.3f, Volume = 0.8f }, at);
            ScreenShake.Punch(at, new Vector2(dir, 0f), 4f, 8f, 8, 700f, "SoAHarpoonRam");
            SoAImpactFx.Burst(at, 46f, RamCore, RamRim, 8);
            for (int i = 0; i < 8; i++)
                SoAParticles.SpawnStreak(at, new Vector2(dir, 0f).RotatedByRandom(1.2f) * Main.rand.NextFloat(3f, 7f),
                    RamCore, 2f, 0.15f, Main.rand.Next(10, 18), 2f);
            for (int i = 0; i < 6; i++)
                Dust.NewDust(at - new Vector2(6f), 12, 12, DustID.Blood, dir * Main.rand.NextFloat(1f, 4f), Main.rand.NextFloat(-3f, 0f));
        }

        private static Rectangle Inflate(Rectangle box, int amount)
        {
            box.Inflate(amount, amount);
            return box;
        }

        // ---------- вид (только клиент) ----------

        private void UpdateVisuals()
        {
            Look look = CurrentLook;
            if (look != _shownLook)
            {
                OnLookChanged(_shownLook, look);
                _shownLook = look;
            }
            if (_quiverTicks < QuiverTicks)
                _quiverTicks++;

            bool taut = look is Look.Stuck or Look.InEnemy;
            float slack = taut ? 0.985f : look == Look.Fly ? 1.02f : 1.15f;
            float weight = taut ? 0.05f : look == Look.Fly ? 0.1f : 0.3f;
            _rope ??= new HarpoonRope();
            // После PostAI гарпун ещё сдвинется на скорость: верёвка ждёт хвост там, где его нарисуют
            _rope.Update(Owner.MountedCenter, Tail + Projectile.velocity, slack, weight, taut);

            if (taut && Main.rand.NextBool(7))
                _rope.Drip();
            if (look == Look.InEnemy && Main.GameUpdateCount % 14 == 0)
                Dust.NewDust(Projectile.Center - new Vector2(3f), 6, 6, DustID.Blood, 0f, 0.5f);
            if (look == Look.Fly && Projectile.wet && Main.rand.NextBool(3))
            {
                Dust bubble = Dust.NewDustPerfect(Tail, DustID.BreatheBubble, -Projectile.velocity * 0.05f);
                bubble.noGravity = true;
            }
        }

        private void OnLookChanged(Look from, Look to)
        {
            switch (to)
            {
                case Look.Stuck:
                    _quiverTicks = 0;
                    _rope?.Twang(3.2f);
                    break;
                case Look.InEnemy:
                    _rope?.Twang(3.5f);
                    SoundEngine.PlaySound(SoundID.Item10 with { Pitch = -0.4f, Volume = 0.6f }, Projectile.Center);
                    break;
                case Look.Return when from == Look.InEnemy:
                    // Вырвали из врага: верёвка хлещет, гарпун выходит с кровью
                    _rope?.Twang(6f);
                    for (int i = 0; i < 6; i++)
                        Dust.NewDust(Projectile.Center - new Vector2(4f), 8, 8, DustID.Blood,
                            Main.rand.NextFloat(-2f, 2f), Main.rand.NextFloat(-3f, -1f));
                    break;
            }
        }

        // Ванильную цепь не рисуем — верёвку и гарпун рисует PreDraw
        public override bool PreDrawExtras() => false;

        public override bool PreDraw(ref Color lightColor)
        {
            _rope?.Draw();

            Texture2D tex = TextureAssets.Projectile[Type].Value;
            float rotation = DrawnRotation;
            SpriteEffects fx = Math.Cos(rotation) < 0 ? SpriteEffects.FlipVertically : SpriteEffects.None;
            Vector2 origin = new(tex.Width - TipInset, tex.Height / 2f);

            // Шлейф: только в полёте — гарпун режет воздух/воду
            if (CurrentLook == Look.Fly)
            {
                for (int i = TrailLength - 1; i >= 1; i--)
                {
                    if (Projectile.oldPos[i] == Vector2.Zero)
                        continue;
                    Vector2 old = Projectile.oldPos[i] + Projectile.Size / 2f;
                    float fade = (1f - i / (float)TrailLength) * 0.45f;
                    Color c = Lighting.GetColor(old.ToTileCoordinates()) * fade;
                    Main.EntitySpriteDraw(tex, (old - Main.screenPosition).Floor(), null, c, rotation, origin, 1f, fx, 0);
                }
            }

            Main.EntitySpriteDraw(tex, (Projectile.Center - Main.screenPosition).Floor(), null, lightColor,
                rotation, origin, 1f, fx, 0);
            return false;
        }
    }

    // Враг на верёвке подсечки: пока гарпун тащит его (Reel каждый тик), свой ИИ не думает —
    // иначе ИИ тут же перебил бы скорость. Движение и столкновения с блоками — ванильные.
    // Гарпун перестал звать Reel — через тик враг снова сам по себе
    public class HarpoonedNPC : GlobalNPC
    {
        private const int HoldTicks = 2;
        private const float Steer = 0.35f;

        private int _held;
        private Vector2 _toward;
        private float _speed;

        public override bool InstancePerEntity => true;

        public void Reel(Vector2 toward, float speed)
        {
            _held = HoldTicks;
            _toward = toward;
            _speed = speed;
        }

        public override bool PreAI(NPC npc)
        {
            if (_held <= 0)
                return true;
            _held--;
            Vector2 want = (_toward - npc.Center).SafeNormalize(Vector2.Zero) * _speed;
            npc.velocity = Vector2.Lerp(npc.velocity, want, Steer);
            if (Main.netMode == NetmodeID.Server && Main.GameUpdateCount % 4 == 0)
                npc.netUpdate = true;
            return false;
        }
    }
}
