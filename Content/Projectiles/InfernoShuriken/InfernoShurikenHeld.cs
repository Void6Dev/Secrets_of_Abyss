using System;
using System.IO;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Common.Players;
using SoADev.Common.Utils;
using SoADev.Common.Weapons;
using SoADev.Content.Items.Weapons;

namespace SoADev.Content.Projectiles
{
    // Инферно-сюрикен в руке: весь цикл от зажатия до броска.
    //  1. Зарядка: рука отводится за голову по кривой, свободная рука тянется к цели.
    //     Сюрикен раскаляется и крутится тем быстрее, чем сильнее накал; перед окном
    //     идеального броска к нему сжимается пиксельное кольцо-подсказка, в момент окна —
    //     белая вспышка силуэта и кольцо огня. Передержал — перегрев: дрожь, дым, огонь.
    //  2. Бросок: замах через голову к курсору; на середине дуги сюрикен срывается
    //     с ладони (InfernoShurikenProjectile), рука доводит движение до конца.
    // Вид броска решает момент отпускания: раньше окна — лёгкий, в окне — идеальный,
    // позже — перегрев. Стаки Жара и откат живут на игроке (InfernoShurikenPlayer).
    // На полном баре угольков бросок тратит их на три кометы (InfernoComet).
    // ai[0] — HeldState, ai[1] — направление игрока
    public class InfernoShurikenHeld : ModProjectile
    {
        private enum HeldState { Charging, Throwing }

        public const int PerfectWindowStart = 25;
        public const int PerfectWindowEnd = 40;
        public const int MaxCharge = 60;
        private const int RingLeadTicks = 18;        // кольцо-подсказка появляется за столько тиков до окна
        private const int FlashTicks = 10;
        private const int ThrowTicks = 11;
        private const float ReleaseAt = 0.35f;       // доля замаха, на которой сюрикен срывается с ладони

        // Пауза до следующего замаха. Главный предел — три сюрикена в воздухе (InfernoShuriken.MaxThrown)
        private const int CooldownLight = 10;
        private const int CooldownPerfect = 16;      // пойманный сюрикен обнуляет
        private const int CooldownOverheat = 24;
        private const int OverheatBurnTicks = 120;

        private const float LightMinSpeed = 9f;
        private const float LightMaxSpeed = 17f;
        private const float PerfectSpeed = 21f;
        private const float OverheatSpeed = 24f;
        private const float CometMult = 0.67f;       // урон кометы — доля урона оружия

        // Повороты рук для взгляда вправо: 0 — вниз, -π/2 — вперёд, -π — вверх
        private const float WindupArm = -MathHelper.PiOver4;
        private const float PulledBackArm = -MathHelper.Pi * 0.82f;
        private const float BackArmRest = -MathHelper.Pi * 0.2f;
        private const float BackArmReach = -MathHelper.Pi * 0.48f;   // свободная рука тянется к цели
        private const float BackArmThrown = MathHelper.Pi * 0.15f;   // и уходит назад при броске
        private const float FollowThrough = 0.4f;                     // рука доводит бросок дальше прицела
        private const float MinThrowArc = 0.6f;
        private const float StrainShake = 0.03f;

        // Отрисовка
        private const float RingStartRadius = 72f;
        private const float RingEndRadius = 16f;     // совпадает с краем спрайта
        private const string HeldTexturePath = "SoADev/Content/Items/Weapons/InfernoShuriken";

        private static readonly Color EmberColor = new(120, 22, 10);
        private static readonly Color HeatOrange = new(255, 120, 30);
        private static readonly Color WhiteHot = new(255, 236, 160);
        private static readonly Color OverheatRed = new(255, 60, 30);

        private int _chargeTime;
        private int _throwTimer;
        private float _releasedArm;
        private float _releasedBackArm;
        private Vector2 _aim;
        private ShurikenThrow _kind;
        private float _lightRatio;
        private bool _launched;

        private float _arm;          // поворот передней руки для взгляда вправо
        private float _backArm;
        private float _spin;
        private int _flash;
        private Vector2 _tremble;    // дрожь сюрикена при перегреве, px

        private HeldState State { get => (HeldState)Projectile.ai[0]; set => Projectile.ai[0] = (float)value; }
        private int Direction => Projectile.ai[1] < 0 ? -1 : 1;
        private Player Owner => Main.player[Projectile.owner];

        public override string Texture => HeldTexturePath;

        public override void SetDefaults()
        {
            Projectile.width = 16;
            Projectile.height = 16;
            Projectile.friendly = false;   // бьёт брошенный сюрикен, а не этот
            Projectile.tileCollide = false;
            Projectile.ignoreWater = true;
            Projectile.timeLeft = 2;       // продлевается каждый тик, пока цикл не кончится
        }

        #region Накал

        // Отвод руки: 0..1 к началу окна и дальше держится
        private static float ChargeT(int ct) => Math.Min(ct / (float)PerfectWindowStart, 1f);

        // Перегрев: 0 до конца окна, 1 на полной передержке
        private static float OverheatT(int ct)
            => ct <= PerfectWindowEnd ? 0f : Math.Min((ct - PerfectWindowEnd) / (float)(MaxCharge - PerfectWindowEnd), 1f);

        private static bool IsPerfectWindow(int ct) => ct >= PerfectWindowStart && ct <= PerfectWindowEnd;

        // Цвет накала: тёмно-красный → оранжевый → бело-жёлтый в окне → багровое мерцание перегрева
        private static Color HeatColor(int ct)
        {
            if (ct < PerfectWindowStart)
                return Color.Lerp(EmberColor, HeatOrange, ct / (float)PerfectWindowStart);
            if (ct <= PerfectWindowEnd)
                return WhiteHot;
            float flicker = 0.5f + 0.5f * MathF.Sin(Main.GameUpdateCount * 0.9f);
            return Color.Lerp(WhiteHot, OverheatRed, OverheatT(ct) * (0.55f + 0.45f * flicker));
        }

        #endregion

        private Vector2 HandPosition
            => WeaponPose.OnDrawnArm(Owner, Owner.GetFrontHandPosition(Player.CompositeArmStretchAmount.Full, HeldProjectiles.Mirror(_arm, Direction)));

        public override void AI()
        {
            Player owner = Owner;
            bool holdingShuriken = owner.HeldItem.type == ModContent.ItemType<InfernoShuriken>();
            if (!owner.active || owner.dead || owner.CCed || owner.noItems || (State == HeldState.Charging && !holdingShuriken))
            {
                Projectile.Kill();
                return;
            }

            Projectile.timeLeft = 2;
            HeldProjectiles.Hold(Projectile, owner, Direction);
            if (_flash > 0)
                _flash--;
            float overheat = OverheatT(_chargeTime);
            _tremble = overheat > 0f
                ? new Vector2(Main.rand.Next(-1, 2), Main.rand.Next(-1, 2)) * 2f * (overheat > 0.5f ? 2f : 1f)
                : Vector2.Zero;

            if (State == HeldState.Charging)
                Charging(owner);
            else
                Throwing(owner);

            if (!Projectile.active)
                return;

            // Сюрикен в показанной руке: на входе и выходе руки ведёт WeaponPose
            ArmPose shown = WeaponPose.Apply(owner, ArmPose.Both(_arm, _backArm));
            _arm = shown.Front;
            _backArm = shown.Back;
            Projectile.Center = HandPosition;
        }

        #region Зарядка

        private void Charging(Player owner)
        {
            if (_chargeTime < MaxCharge)
                _chargeTime++;

            float t = ChargeT(_chargeTime);
            float overheat = OverheatT(_chargeTime);
            float pull = SoAEasing.CubicOut(t);
            _arm = MathHelper.Lerp(WindupArm, PulledBackArm, pull);
            _backArm = MathHelper.Lerp(BackArmRest, BackArmReach, pull);

            // Натуга: рука мелко дрожит, при перегреве — ходит ходуном
            _arm += (float)Math.Sin(_chargeTime * 1.9f) * StrainShake * t;
            if (overheat > 0f)
                _arm += Main.rand.NextFloatDirection() * 0.06f * overheat;

            // Крутится в ладони: медленно на старте, быстро в окне, рвано при перегреве
            _spin += 0.04f + 0.3f * t * t + (IsPerfectWindow(_chargeTime) ? 0.15f : 0f) + 0.2f * overheat;

            if (_chargeTime == PerfectWindowStart)
                _flash = FlashTicks;

            if (!Main.dedServ)
                ChargeEffects(t, overheat);

            if (Projectile.owner != Main.myPlayer)
                return;

            // Пока заряжаешь, можно развернуться к курсору
            int facing = Main.MouseWorld.X >= owner.MountedCenter.X ? 1 : -1;
            if (facing != Direction)
            {
                Projectile.ai[1] = facing;
                Projectile.netUpdate = true;
            }

            if (!owner.channel)
                Release(owner);
        }

        // Отпустил: вид броска по моменту, откат и Жар — на игроке. Сам бросок — в Throwing
        private void Release(Player owner)
        {
            var shurikenPlayer = owner.GetModPlayer<InfernoShurikenPlayer>();
            int ct = _chargeTime;

            if (ct < PerfectWindowStart)
            {
                _kind = ShurikenThrow.Light;
                _lightRatio = ct / (float)PerfectWindowStart;
                shurikenPlayer.cooldown = CooldownLight;
            }
            else if (ct <= PerfectWindowEnd)
            {
                _kind = ShurikenThrow.Perfect;
                shurikenPlayer.cooldown = CooldownPerfect;
            }
            else
            {
                _kind = ShurikenThrow.Overheat;
                shurikenPlayer.cooldown = CooldownOverheat;
                owner.AddBuff(BuffID.OnFire, OverheatBurnTicks); // передержал — обжёгся
            }

            _aim = (Main.MouseWorld - owner.MountedCenter).SafeNormalize(Vector2.UnitX * Direction);
            Projectile.ai[1] = _aim.X >= 0f ? 1 : -1;
            _releasedArm = _arm;
            _releasedBackArm = _backArm;
            _throwTimer = 0;
            State = HeldState.Throwing;
            Projectile.netUpdate = true;
        }

        private static Dust Torch(Vector2 at, Vector2 velocity, float scale)
        {
            Dust d = Dust.NewDustPerfect(at, DustID.Torch, velocity, 100, default, scale);
            d.noGravity = true;
            return d;
        }

        private void ChargeEffects(float t, float overheat)
        {
            Vector2 hand = HandPosition;
            Color color = HeatColor(_chargeTime);
            Lighting.AddLight(hand, color.ToVector3() * (0.3f + 0.9f * t));

            if (_chargeTime == PerfectWindowStart)
            {
                SoundEngine.PlaySound(SoundID.MaxMana with { Pitch = 0.3f }, hand);
                SoundEngine.PlaySound(SoundID.Item74 with { Volume = 0.35f, Pitch = 0.6f }, hand);
                for (int i = 0; i < 12; i++)
                {
                    Vector2 dir = (MathHelper.TwoPi * i / 12f).ToRotationVector2();
                    Torch(hand + dir * 8f, dir * 3f, 1.6f);
                }
            }
            if (_chargeTime == PerfectWindowEnd + 1)
            {
                // Окно упущено: сюрикен шипит и начинает дымить
                SoundEngine.PlaySound(SoundID.Item20 with { Volume = 0.5f, Pitch = -0.4f }, hand);
            }

            if (overheat > 0f)
            {
                if (Main.GameUpdateCount % 2 == 0)
                    Torch(hand + Main.rand.NextVector2Circular(6f, 6f), new Vector2(0f, -1f - 1.5f * overheat), 1.4f + overheat);
                if (Main.GameUpdateCount % 5 == 0)
                {
                    // Клубы разной величины и скорости: иначе все встают на одной высоте ровной полосой
                    Dust smoke = Dust.NewDustPerfect(hand, DustID.Smoke, new Vector2(Main.rand.NextFloatDirection() * 0.5f, -Main.rand.NextFloat(0.6f, 1.3f)),
                        100, default, Main.rand.NextFloat(1f, 1.5f) + 0.8f * overheat);
                    smoke.customData = -Main.rand.NextFloat(0.002f, 0.009f); // тянет вверх до конца жизни
                }
            }
            else if (Main.GameUpdateCount % 3 == 0 && _chargeTime > 4)
            {
                // Жар стягивается к руке, в окне — огонь срывается с раскалённых лезвий
                if (IsPerfectWindow(_chargeTime))
                {
                    Vector2 dir = Main.rand.NextVector2Unit();
                    Torch(hand + dir * 12f, dir * 1.5f + new Vector2(0f, -1f), 1.4f);
                }
                else
                {
                    Vector2 offset = Main.rand.NextVector2CircularEdge(26f, 26f);
                    Torch(hand + offset, -offset * 0.1f, 0.9f + t);
                }
            }
        }

        #endregion

        #region Бросок

        // Замах через голову к прицелу; на ReleaseAt сюрикен срывается с ладони
        private void Throwing(Player owner)
        {
            _throwTimer++;
            float p = Math.Min(_throwTimer / (float)ThrowTicks, 1f);

            float target = Math.Max(AimArm(_aim) + FollowThrough, _releasedArm + MinThrowArc);
            _arm = MathHelper.Lerp(_releasedArm, target, SoAEasing.QuadOut(p));
            _backArm = MathHelper.Lerp(_releasedBackArm, BackArmThrown, SoAEasing.QuadOut(p));
            _spin += 0.6f;

            if (!_launched && p >= ReleaseAt)
            {
                _launched = true;
                Launch(owner);
            }

            if (_throwTimer >= ThrowTicks)
                Projectile.Kill();
        }

        // Поворот руки (для взгляда вправо), при котором она смотрит вдоль прицела
        private float AimArm(Vector2 aim)
            => new Vector2(aim.X * Direction, aim.Y * Owner.gravDir).ToRotation() - MathHelper.PiOver2;

        private void Launch(Player owner)
        {
            Vector2 hand = HandPosition;
            if (!Main.dedServ)
            {
                // Огонь срывается с ладони по ходу броска
                for (int i = 0; i < 6; i++)
                    Torch(hand, _aim.RotatedByRandom(0.35f) * Main.rand.NextFloat(3f, 7f), 1.6f);
            }

            if (Projectile.owner != Main.myPlayer)
                return;

            // Из ладони, а не из центра игрока; ладонь в стене — тогда из центра
            Vector2 from = Collision.CanHitLine(owner.MountedCenter, 1, 1, hand, 1, 1) ? hand : owner.MountedCenter;
            float speed = _kind switch
            {
                ShurikenThrow.Light => MathHelper.Lerp(LightMinSpeed, LightMaxSpeed, _lightRatio),
                ShurikenThrow.Perfect => PerfectSpeed,
                _ => OverheatSpeed,
            };
            int index = Projectile.NewProjectile(Projectile.GetSource_FromThis(), from, _aim * speed,
                ModContent.ProjectileType<InfernoShurikenProjectile>(), Projectile.damage, Projectile.knockBack,
                Projectile.owner, (float)_kind, _lightRatio);

            // Полный бар: угольки срываются с ладони тремя кометами вслед за сюрикеном
            var shurikenPlayer = owner.GetModPlayer<InfernoShurikenPlayer>();
            if (shurikenPlayer.Full && index >= 0 && index < Main.maxProjectiles)
            {
                shurikenPlayer.SpendEmbers();
                // Огонь срывается с клыков бара
                for (int i = 0; i < InfernoShurikenPlayer.MaxEmbers; i++)
                {
                    Vector2 claw = InfernoEmberBarLayer.SlotCenter(owner, i);
                    for (int j = 0; j < 4; j++)
                        Torch(claw, _aim.RotatedByRandom(0.5f) * Main.rand.NextFloat(2f, 5f), 1.4f);
                }
                int identity = Main.projectile[index].identity;
                for (int i = 0; i < InfernoComet.Count; i++)
                {
                    Projectile.NewProjectile(Projectile.GetSource_FromThis(), from, _aim * speed * 0.5f,
                        ModContent.ProjectileType<InfernoComet>(), (int)(Projectile.damage * CometMult), Projectile.knockBack,
                        Projectile.owner, identity, i);
                }
                SoundEngine.PlaySound(SoundID.Item74 with { Volume = 0.7f, Pitch = 0.2f }, from);
            }
        }

        #endregion

        #region Сеть

        public override void SendExtraAI(BinaryWriter writer)
        {
            writer.Write((byte)_chargeTime);
            writer.Write((byte)_throwTimer);
            writer.Write((byte)_kind);
            writer.Write(_lightRatio);
            writer.Write(_releasedArm);
            writer.Write(_releasedBackArm);
            writer.WriteVector2(_aim);
        }

        public override void ReceiveExtraAI(BinaryReader reader)
        {
            _chargeTime = reader.ReadByte();
            _throwTimer = reader.ReadByte();
            _kind = (ShurikenThrow)reader.ReadByte();
            _lightRatio = reader.ReadSingle();
            _releasedArm = reader.ReadSingle();
            _releasedBackArm = reader.ReadSingle();
            _aim = reader.ReadVector2();
        }

        #endregion

        #region Отрисовка

        // Сюрикен светится сам: цвет не зависит от освещения. Батч не переключаем — снаряд
        // держится через heldProj; вспышка — цвет с A = 0, в обычном батче это аддитив.
        // Только пиксель-арт: без мягких ореолов и масштабирования спрайта
        public override bool PreDraw(ref Color lightColor)
        {
            if (_launched)
                return false;

            int charge = _chargeTime;
            float t = ChargeT(charge);
            float overheat = OverheatT(charge);
            bool inWindow = IsPerfectWindow(charge);

            Vector2 hand = HandPosition + new Vector2(0f, Owner.gfxOffY) + _tremble;
            Vector2 drawPos = hand - Main.screenPosition;

            Texture2D texNormal = ModContent.Request<Texture2D>(HeldTexturePath).Value;
            Texture2D texActive = ModContent.Request<Texture2D>(InfernoShurikenProjectile.ActiveTexturePath).Value;
            Vector2 origin = texNormal.Size() / 2f;
            float rotation = _spin * Direction;

            DrawTimingRing(drawPos + Main.screenPosition, charge);

            Color cold = Color.Lerp(lightColor, Color.White, 0.25f);
            if (t < 1f)
                Main.EntitySpriteDraw(texNormal, drawPos, null, cold * (1f - t), rotation, origin, 1f, SpriteEffects.None, 0);
            if (t > 0f)
                Main.EntitySpriteDraw(texActive, drawPos, null, Color.White * t, rotation, origin, 1f, SpriteEffects.None, 0);

            // Окно: белый накал пульсирует по силуэту; открылось — вспышка
            float white = inWindow ? 0.2f + 0.15f * MathF.Sin(Main.GameUpdateCount * 0.4f) : 0f;
            if (_flash > 0)
                white = Math.Max(white, SoAEasing.QuadIn(_flash / (float)FlashTicks));
            if (white > 0f)
            {
                Main.EntitySpriteDraw(SilhouetteCache.Get(texActive), drawPos, null, SoAVfx.Additive(Color.White) * white,
                    rotation, origin, 1f, SpriteEffects.None, 0);
            }

            return false;
        }

        // Квадрат на сетке арт-пикселей мира: кольцо и угольки собраны из них, как пиксель-арт
        private static void DrawPixel(Vector2 world, int sizePx, Color color)
        {
            Vector2 snapped = new(MathF.Floor(world.X / 2f) * 2f, MathF.Floor(world.Y / 2f) * 2f);
            Texture2D quad = SoAVfx.Quad;
            Main.EntitySpriteDraw(quad, snapped - new Vector2(sizePx / 2) - Main.screenPosition, null, color, 0f, Vector2.Zero,
                sizePx / (float)quad.Width, SpriteEffects.None, 0);
        }

        // Кольцо из пикселей сжимается к сюрикену и касается его ровно в момент открытия окна:
        // игрок видит, КОГДА откроется окно, а не реагирует на звук постфактум
        private static void DrawTimingRing(Vector2 centerWorld, int charge)
        {
            int ringStart = PerfectWindowStart - RingLeadTicks;
            if (charge < ringStart || charge >= PerfectWindowStart)
                return;

            float p = (charge - ringStart) / (float)RingLeadTicks;
            float radius = MathHelper.Lerp(RingStartRadius, RingEndRadius, p * p);
            Color color = p < 0.5f ? new Color(253, 62, 3) : p < 0.85f ? new Color(254, 121, 2) : new Color(253, 221, 3);
            int dots = Math.Max(8, (int)(MathHelper.TwoPi * radius / 6f));
            float turn = Main.GameUpdateCount * 0.05f;
            for (int i = 0; i < dots; i++)
            {
                float angle = MathHelper.TwoPi * i / dots + turn;
                DrawPixel(centerWorld + angle.ToRotationVector2() * radius, 2, color * (0.5f + 0.5f * p));
            }
        }

        #endregion
    }
}
