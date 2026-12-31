using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.Audio;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Common.Graphics.Atmosphere;
using SoADev.Common.Utils;
using SoADev.Common.Weapons;

namespace SoADev.Content.Projectiles
{
    // «Дурной глаз» в руках. Светит (ЛКМ зажата) конусом из лучей, которые кончаются на блоках, как у
    // зверя (DeepBeast.Light.cs), и рисует его тем же шейдером. Ведёшь по сторонам — конус широкий и короткий,
    // держишь на месте — узкий и длинный. Свет бьёт сам снаряд: хитбокс — конус.
    // У каждого врага свой счёт света, его ведёт только владелец. Дошёл до конца — зовёт EvilEyeBite,
    // пока тот не укусит, остальные не копят. Чем ближе, тем краснее свет и чаще сердце.
    // В покое глаз полуприкрыт, моргает и косится на ближайшего врага.
    // ai[0] — светит, ai[1] — тревога 0..1, velocity — куда целится владелец
    public class EvilEyeHoldout : ModProjectile
    {
        public override string Texture => "SoADev/Content/Projectiles/EvilEye/EvilEyeHoldout";

        private const float LightShare = 0.2f;          // урон света от урона укуса, раз в LightHitTicks
        private const int LightHitTicks = 60;
        private const int LightPenetration = 10;
        public const int ManaTicks = 10;

        private const int Rays = 48;
        private const float WideLength = 430f, NarrowLength = 640f;     // px мира
        private const float WideHalf = 0.40f, NarrowHalf = 0.22f;       // половина угла, рад
        private const float RayStep = 8f;
        private const float FocusEase = 0.05f;
        private const float StillTurn = 0.035f;         // поворачивает медленнее — всматривается, рад за тик
        private const float GazeEase = 0.22f, GazeTurn = 0.11f;
        private const float Kindle = 0.08f, Fade = 0.12f, HurtLight = 0.7f;

        private const int ExposeTicks = 80;
        private const int ForgiveTicks = 110;
        private const float NoticedLeft = 0.4f;         // сколько счёта остаётся у остальных после вызова
        private const float SyncAlarmStep = 0.2f;

        private const float IdleSeekPx = 520f;
        private const float AimOmega = 0.45f, IdleOmega = 0.16f;
        private const float IdleArmFacing = 0.28f;      // рука чуть опущена
        private const float HoldAhead = 12f;            // глаз перед ладонью, px
        private const int BlinkMin = 90, BlinkMax = 260, BlinkTicks = 9;

        private const int FrameCount = 4;               // 0 — закрыт, 3 — открыт
        private const float IrisReach = 4f;             // насколько зрачок ходит по шару, px

        private const int NerveNodes = 7;
        private const float NerveStep = 3f;
        private static readonly Color[] NerveColors = { new(194, 96, 90), new(147, 49, 58), new(107, 24, 42), new(147, 49, 58) };

        private static readonly SoundStyle Heart = new("SoADev/Assets/Sounds/Tide/HeartbeatFast") { MaxInstances = 2 };

        private static Asset<Texture2D> _iris;

        private readonly float[] _reach = new float[Rays];
        private readonly float[] _shownReach = new float[Rays];
        private readonly float[] _exposure = new float[Main.maxNPCs];
        private readonly Vector2[] _nerve = new Vector2[NerveNodes], _nervePast = new Vector2[NerveNodes];
        private bool _started;
        private float _light, _focus, _gaze, _armFacing, _armVelocity, _lids, _heart;
        private float _sentAim;                         // угол, который знают остальные
        private int _age, _blinkIn = BlinkMax, _blink, _manaIn;
        private Vector2 _eye;

        private Player Owner => Main.player[Projectile.owner];
        private bool Shining { get => Projectile.ai[0] > 0f; set => Projectile.ai[0] = value ? 1f : 0f; }
        private ref float Alarm => ref Projectile.ai[1];
        private float Half => MathHelper.Lerp(WideHalf, NarrowHalf, _focus);
        private float Length => MathHelper.Lerp(WideLength, NarrowLength, _focus);

        public static Color LightColor(float alarm) => new(Vector3.Lerp(DeepBeast.SeekColor, DeepBeast.FoundColor, alarm));

        public override void Load()
        {
            if (Main.dedServ)
                return;
            _iris = Mod.Assets.Request<Texture2D>("Content/Projectiles/EvilEye/EvilEyeHoldout_Iris");
            On_Main.DrawInfernoRings += DrawLights;
        }

        public override void Unload() => _iris = null;

        public override void SetDefaults()
        {
            Projectile.width = Projectile.height = 20;
            Projectile.friendly = true;
            Projectile.DamageType = DamageClass.Magic;
            Projectile.penetrate = -1;
            Projectile.tileCollide = false;
            Projectile.ignoreWater = true;
            Projectile.netImportant = true;
            Projectile.usesLocalNPCImmunity = true;
            Projectile.localNPCHitCooldown = LightHitTicks;
            Projectile.ArmorPenetration = LightPenetration;
            Projectile.timeLeft = 10;
        }

        public override bool ShouldUpdatePosition() => false;

        public override bool? CanCutTiles() => false;

        public override bool? CanDamage() => _light > HurtLight ? null : false;

        public override bool? Colliding(Rectangle projHitbox, Rectangle targetHitbox) => Lit(targetHitbox);

        public override void AI()
        {
            Player owner = Owner;
            if (!owner.active || owner.dead || owner.HeldItem.ModItem is not Items.Weapons.EvilEye)
            {
                Projectile.Kill();
                return;
            }
            Projectile.timeLeft = 10;
            owner.heldProj = Projectile.whoAmI;
            _age++;

            if (Projectile.owner == Main.myPlayer)
                Command(owner);
            if (Shining)
            {
                owner.itemTime = owner.itemAnimation = 2;
                if (Math.Abs(Projectile.velocity.X) > 0.05f)
                    owner.ChangeDir(Projectile.velocity.X > 0f ? 1 : -1);
            }

            Hold(owner);
            Look(owner);
            Shine();
            if (Projectile.owner == Main.myPlayer)
                Watch(owner);
            if (!Main.dedServ)
            {
                MoveLids();
                MoveNerve();
                Beat();
            }
        }

        // ---------- владелец ----------

        private void Command(Player owner)
        {
            Vector2 aim = (Main.MouseWorld - owner.MountedCenter).SafeNormalize(Vector2.UnitX * owner.direction);
            // Сравниваем с отправленным, а не с прошлым тиком: медленный поворот тоже должен дойти
            float angle = aim.ToRotation();
            if (Shining && _age % 3 == 0 && Math.Abs(MathHelper.WrapAngle(angle - _sentAim)) > 0.03f)
            {
                _sentAim = angle;
                Projectile.netUpdate = true;
            }
            Projectile.velocity = aim;

            bool wants = owner.channel && !owner.noItems && !owner.CCed;
            if (wants && Shining && --_manaIn <= 0)
            {
                _manaIn = ManaTicks;
                wants = owner.CheckMana(owner.HeldItem, -1, pay: true);
            }
            if (wants != Shining)
            {
                _manaIn = ManaTicks;            // первую порцию взяла ваниль при нажатии
                Shining = wants;
                Projectile.netUpdate = true;
                if (wants)
                    SoundEngine.PlaySound(SoundID.NPCHit13 with { Volume = 0.45f, Pitch = -0.5f, PitchVariance = 0.15f }, _eye);
                else
                {
                    SoundEngine.PlaySound(SoundID.NPCHit13 with { Volume = 0.3f, Pitch = -0.85f, PitchVariance = 0.1f }, _eye);
                    owner.channel = false;
                }
            }
            Projectile.damage = Math.Max((int)(owner.GetWeaponDamage(owner.HeldItem) * LightShare), 1);
            Projectile.CritChance = owner.GetWeaponCrit(owner.HeldItem);
        }

        private static bool CanBeNoticed(NPC npc)
            => npc.active && !npc.friendly && !npc.dontTakeDamage && !npc.CountsAsACritter;

        // Кто сколько пробыл в свету. Пока зверь плывёт кусать, счёт стоит
        private void Watch(Player owner)
        {
            EvilEyeBite hunt = FindBite(owner);
            bool busy = hunt is { Bitten: false };
            float highest = 0f;
            int noticed = -1;
            for (int i = 0; i < Main.maxNPCs; i++)
            {
                NPC npc = Main.npc[i];
                if (!CanBeNoticed(npc))
                {
                    _exposure[i] = 0f;
                    continue;
                }
                bool lit = _light > HurtLight && Lit(npc.Hitbox);
                if (lit && !busy)
                    _exposure[i] = Math.Min(_exposure[i] + 1f / ExposeTicks, 1f);
                else if (!lit)
                    _exposure[i] = Math.Max(_exposure[i] - 1f / ForgiveTicks, 0f);
                if (_exposure[i] <= highest)
                    continue;
                highest = _exposure[i];
                noticed = i;
            }

            if (highest >= 1f && !busy)
            {
                Call(owner, Main.npc[noticed]);
                busy = true;
            }
            float alarm = busy ? 1f : highest * 0.6f;
            float shown = MathHelper.Lerp(Alarm, alarm, 0.15f);
            if ((int)(shown / SyncAlarmStep) != (int)(Alarm / SyncAlarmStep))
                Projectile.netUpdate = true;
            Alarm = shown;
        }

        private void Call(Player owner, NPC target)
        {
            for (int i = 0; i < _exposure.Length; i++)
                _exposure[i] *= NoticedLeft;
            _exposure[target.whoAmI] = 0f;
            int side = target.Center.X >= owner.Center.X ? 1 : -1;
            Projectile.NewProjectile(Projectile.GetSource_FromThis(), target.Center, Vector2.Zero, ModContent.ProjectileType<EvilEyeBite>(),
                owner.GetWeaponDamage(owner.HeldItem), owner.GetWeaponKnockback(owner.HeldItem), Projectile.owner, target.whoAmI, side);
        }

        private static EvilEyeBite FindBite(Player owner)
        {
            EvilEyeBite latest = null;
            foreach (Projectile projectile in Main.ActiveProjectiles)
                if (projectile.owner == owner.whoAmI && projectile.ModProjectile is EvilEyeBite bite && (latest == null || !bite.Bitten))
                    latest = bite;
            return latest;
        }

        // ---------- поза и взгляд ----------

        private void Hold(Player owner)
        {
            int dir = owner.direction;
            float target = Shining ? WeaponPose.Facing(Projectile.velocity, dir) : IdleArmFacing;
            if (!_started)
                _armFacing = target;
            _armFacing = WeaponPose.Spring(_armFacing, ref _armVelocity, target, Shining ? AimOmega : IdleOmega);

            float arm = WeaponPose.ArmToward(_armFacing);
            // Задняя рука поддерживает снизу
            ArmPose shown = WeaponPose.Apply(owner, ArmPose.Both(arm, arm + 0.35f, 0.75f, 0.75f));
            Vector2 hand = owner.GetFrontHandPosition(WeaponPose.StretchOf(shown.FrontStretch), WeaponPose.World(owner, shown.Front));
            float facing = shown.Front + MathHelper.PiOver2;
            var axis = new Vector2(MathF.Cos(facing) * dir, MathF.Sin(facing));
            _eye = hand + axis * HoldAhead + new Vector2(0f, owner.gfxOffY);
            Projectile.Center = _eye;
            Projectile.direction = Projectile.spriteDirection = dir;
            owner.itemRotation = MathF.Atan2(axis.Y * dir, axis.X * dir);
        }

        private void Look(Player owner)
        {
            float want = Projectile.velocity.ToRotation();
            if (!Shining)
            {
                // Косится на ближайшего врага, а если никого — лениво водит взглядом
                int near = Projectile.FindTargetWithLineOfSight(IdleSeekPx);
                want = near >= 0 ? (Main.npc[near].Center - _eye).ToRotation()
                    : (owner.direction > 0 ? 0f : MathHelper.Pi) + 0.7f * MathF.Sin(_age * 0.013f) * owner.direction;
            }
            if (!_started)
            {
                _gaze = want;
                _started = true;
                for (int i = 0; i < NerveNodes; i++)
                    _nerve[i] = _nervePast[i] = _eye + new Vector2(0f, 10f + i * NerveStep);
            }
            float delta = MathHelper.WrapAngle(want - _gaze);
            float turn = MathHelper.Clamp(delta * GazeEase, -GazeTurn, GazeTurn);
            _gaze = MathHelper.WrapAngle(_gaze + turn);
            _focus = MathHelper.Lerp(_focus, Shining && Math.Abs(turn) < StillTurn ? 1f : 0f, FocusEase);
        }

        // ---------- свет ----------

        private void Shine()
        {
            Point cell = _eye.ToTileCoordinates();
            bool on = Shining && !SightVision.BlocksSight(cell.X, cell.Y);
            _light = on ? Math.Min(_light + Kindle, 1f) : Math.Max(_light - Fade, 0f);
            if (_light <= 0f)
            {
                Array.Clear(_reach);
                Array.Clear(_shownReach);
                return;
            }
            for (int i = 0; i < Rays; i++)
            {
                _reach[i] = Cast((_gaze + MathHelper.Lerp(-Half, Half, i / (Rays - 1f))).ToRotationVector2());
                _shownReach[i] = MathHelper.Lerp(_shownReach[i], _reach[i], _reach[i] < _shownReach[i] ? 0.6f : 0.35f);
            }
            if (Main.dedServ)
                return;
            Vector3 color = LightColor(Alarm).ToVector3() * (0.75f * _light);
            for (int i = 3; i < Rays; i += 7)
            {
                Vector2 ray = (_gaze + MathHelper.Lerp(-Half, Half, i / (Rays - 1f))).ToRotationVector2();
                for (float at = 16f; at <= _reach[i] + 12f; at += 44f)
                    Lighting.AddLight(_eye + ray * at, color * (1f - 0.6f * at / Length));
            }
        }

        private float Cast(Vector2 ray)
        {
            float length = Length;
            for (float at = RayStep; at < length; at += RayStep)
            {
                Vector2 p = _eye + ray * at;
                if (SightVision.BlocksSight((int)(p.X / 16f), (int)(p.Y / 16f)))
                    return at;
            }
            return length;
        }

        private bool Lit(Vector2 at)
        {
            Vector2 d = at - _eye;
            float off = MathHelper.WrapAngle(d.ToRotation() - _gaze) / Half;
            if (Math.Abs(off) > 1f)
                return false;
            int ray = Math.Clamp((int)((off * 0.5f + 0.5f) * (Rays - 1)), 0, Rays - 2);
            return d.Length() < Math.Min(_reach[ray], _reach[ray + 1]) + 2f;
        }

        // Мелкий враг целиком между пробами не проскочит: шаг сетки — не крупнее самого мелкого хитбокса
        private bool Lit(Rectangle box)
        {
            if (_light <= 0f || Vector2.Distance(_eye, box.ClosestPointInRect(_eye)) > Length)
                return false;
            int columns = Math.Clamp(box.Width / 16 + 1, 2, 12), rows = Math.Clamp(box.Height / 16 + 1, 2, 12);
            for (int x = 0; x <= columns; x++)
                for (int y = 0; y <= rows; y++)
                    if (Lit(new Vector2(box.X + box.Width * x / (float)columns, box.Y + box.Height * y / (float)rows)))
                        return true;
            return false;
        }

        // ---------- мелочи (клиент) ----------

        private void MoveLids()
        {
            if (--_blinkIn <= 0)
            {
                _blinkIn = Main.rand.Next(BlinkMin, BlinkMax);
                _blink = BlinkTicks;
            }
            if (_blink > 0)
                _blink--;
            float target = Shining ? 3f : _blink > 0 ? 0f : 2f;
            _lids = MathHelper.Lerp(_lids, target, 0.3f);
        }

        // Обрывок нерва: висит и раскачивается, а когда зверь близко — извивается сам
        private void MoveNerve()
        {
            _nerve[0] = _eye + new Vector2(0f, 10f);
            for (int i = 1; i < NerveNodes; i++)
            {
                Vector2 moved = (_nerve[i] - _nervePast[i]) * 0.88f;
                _nervePast[i] = _nerve[i];
                float writhe = MathF.Sin(_age * 0.32f - i * 0.9f) * 0.5f * Alarm;
                _nerve[i] += moved + new Vector2(writhe, 0.32f);
            }
            for (int pass = 0; pass < 3; pass++)
                for (int i = 1; i < NerveNodes; i++)
                {
                    Vector2 link = _nerve[i] - _nerve[i - 1];
                    float length = link.Length();
                    if (length > 0.01f)
                        _nerve[i] = _nerve[i - 1] + link / length * NerveStep;
                }
        }

        private void Beat()
        {
            if (Projectile.owner != Main.myPlayer || _light < HurtLight || Alarm < 0.08f)
            {
                _heart = 0f;
                return;
            }
            _heart += 1f / MathHelper.Lerp(52f, 18f, Alarm);
            if (_heart < 1f)
                return;
            _heart = 0f;
            SoundEngine.PlaySound(Heart with { Volume = MathHelper.Lerp(0.25f, 0.65f, Alarm), Pitch = 0.15f * Alarm }, _eye);
        }

        // ---------- рисунок ----------

        public override bool PreDraw(ref Color lightColor)
        {
            Color light = Lighting.GetColor(_eye.ToTileCoordinates());
            Texture2D pixel = TextureAssets.MagicPixel.Value;
            for (int i = NerveNodes - 1; i > 0; i--)
                for (int half = 0; half < 2; half++)
                {
                    Vector2 at = Vector2.Lerp(_nerve[i], _nerve[i - 1], half / 2f) - Main.screenPosition;
                    at = new Vector2(MathF.Floor(at.X / 2f) * 2f, MathF.Floor(at.Y / 2f) * 2f);
                    Color color = NerveColors[(i * 2 + half) % NerveColors.Length].MultiplyRGB(light);
                    int width = i < 4 ? 4 : 2;
                    Main.EntitySpriteDraw(pixel, at, new Rectangle(0, 0, 1, 1), color, 0f, Vector2.Zero, new Vector2(width, 2f), SpriteEffects.None);
                }
            DrawEye(_eye, _gaze.ToRotationVector2(), (int)MathF.Round(_lids), Alarm, Projectile.direction, light, _light);
            return false;
        }

        // Глаз: веки и белок — кадр листа, зрачок ходит по шару отдельно и светится сам
        public static void DrawEye(Vector2 world, Vector2 look, int frame, float alarm, int direction, Color light, float shine = 0f)
        {
            Texture2D ball = ModContent.Request<Texture2D>("SoADev/Content/Projectiles/EvilEye/EvilEyeHoldout").Value;
            frame = Math.Clamp(frame, 0, FrameCount - 1);
            Rectangle source = ball.Frame(1, FrameCount, 0, frame);
            SpriteEffects flip = direction < 0 ? SpriteEffects.FlipHorizontally : SpriteEffects.None;
            Vector2 at = (world - Main.screenPosition).Floor();
            Main.EntitySpriteDraw(ball, at, source, Color.Lerp(light, Color.White, 0.5f * shine), 0f, source.Size() / 2f, 1f, flip);
            if (frame == 0)
                return;

            // По вертикали веки держат зрачок, пока глаз не открыт; у щели видна только его середина
            Texture2D iris = _iris.Value;
            Vector2 step = new(MathF.Round(look.X * IrisReach / 2f) * 2f, frame == 3 ? MathF.Round(look.Y * IrisReach / 2f) * 2f : 0f);
            int hidden = frame == 1 ? 2 : 0;
            var slit = new Rectangle(0, hidden * 2, iris.Width, iris.Height - hidden * 4);
            Color glow = Color.Lerp(Color.Lerp(light, Color.White, 0.75f), new Color(255, 96, 76), alarm);
            Main.EntitySpriteDraw(iris, at + step, slit, glow, 0f, slit.Size() / 2f, 1f, flip);
        }

        // Конусы всех глаз и глаза, что лежат в мире, — поверх мира и мобов. Ванильный батч открыт
        private static void DrawLights(On_Main.orig_DrawInfernoRings orig, Main self)
        {
            orig(self);
            if (Main.gameMenu)
                return;
            SpriteBatch sb = Main.spriteBatch;
            bool opened = true;
            foreach (Projectile projectile in Main.ActiveProjectiles)
            {
                if (projectile.ModProjectile is not EvilEyeHoldout eye || eye._light <= 0.01f)
                    continue;
                if (opened)
                    sb.End();
                opened = false;
                eye.DrawLight();
            }
            if (!opened)
                sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, Main.DefaultSamplerState, DepthStencilState.None,
                    Main.Rasterizer, null, Main.Transform);
            foreach (Item item in Main.ActiveItems)
                if (item.ModItem is Items.Weapons.EvilEye eye)
                    eye.DrawWatching(sb);
        }

        private void DrawLight()
        {
            float flicker = 0.92f + 0.08f * MathF.Sin(_age * 0.9f) * MathF.Sin(_age * 0.23f);
            if (_light < 1f)
                flicker *= 0.55f + 0.45f * MathF.Sin(_age * 1.7f);
            DeepBeast.DrawCone(Main.graphics.GraphicsDevice, _eye, _gaze, Half, Length, _shownReach, LightColor(Alarm).ToVector3(),
                _light * flicker * (1f + 0.9f * Alarm));
        }
    }
}
