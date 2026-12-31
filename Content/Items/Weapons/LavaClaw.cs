using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Audio;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics.Particles;
using SoADev.Common.Weapons;
using SoADev.Content.Items.Materials.Ores;
using SoADev.Content.Projectiles;

namespace SoADev.Content.Items.Weapons
{
    // Лавовые когти: быстрые когтистые рывки к курсору, попеременно правой и левой
    // рукой (LavaClawSlash); каждый четвёртый удар — тяжёлый. Попадания копят урон в лавовой
    // метке, и она взрывается, когда удары прекращаются. ПКМ — огненный рывок с неуязвимостью.
    [LegacyName("ClawsOfLavaShadow")]
    public class LavaClaw : ModItem
    {
        private const int DashCooldownTicks = 120;
        private const float HeavyDamageMultiplier = 1.4f;
        private const float HeavyKnockbackMultiplier = 2f;

        private int _dashCooldown;
        private bool _dashReady = true;

        public override void SetDefaults()
        {
            Item.damage = 20;
            Item.DamageType = DamageClass.Melee;
            Item.width = 44;
            Item.height = 46;
            Item.useTime = 8;
            Item.useAnimation = 8;
            Item.useStyle = ItemUseStyleID.Shoot;
            Item.knockBack = 2;
            Item.value = Item.sellPrice(gold: 3);
            Item.rare = ItemRarityID.Orange; 
            Item.autoReuse = true;
            Item.noMelee = true;       
            Item.noUseGraphic = true;  
            Item.shoot = ModContent.ProjectileType<LavaClawSlash>();
            Item.shootSpeed = 1f;    
        }

        public override void AddRecipes()
        {
            // Раньше здесь дважды стояли осколки (опечатка) и крафт шёл у простой печи
            CreateRecipe()
                .AddIngredient(ModContent.ItemType<LavaShard>(), 12)
                .AddIngredient(ItemID.HellstoneBar, 10)
                .AddTile(TileID.Hellforge)
                .Register();
        }

        public override bool AltFunctionUse(Player player) => true;

        public override bool CanUseItem(Player player) => player.altFunctionUse != 2 || _dashReady;

        public override bool? UseItem(Player player)
        {
            if (player.altFunctionUse == 2 && _dashReady)
            {
                _dashReady = false;
                _dashCooldown = DashCooldownTicks;
                // Направление берётся от курсора — оно есть только у самого игрока
                if (player.whoAmI == Main.myPlayer)
                    player.GetModPlayer<LavaClawsPlayer>().StartDash();
                return true;
            }
            return null;
        }

        public override bool Shoot(Player player, EntitySource_ItemUse_WithAmmo source, Vector2 position,
            Vector2 velocity, int type, int damage, float knockback)
        {
            if (player.altFunctionUse == 2)
                return false; // ПКМ — рывок, взмаха нет

            LavaClawsPlayer claws = player.GetModPlayer<LavaClawsPlayer>();
            claws.NextSlash(out float side, out bool heavy);
            if (heavy)
            {
                damage = (int)(damage * HeavyDamageMultiplier);
                knockback *= HeavyKnockbackMultiplier;
            }

            Projectile.NewProjectile(source, player.MountedCenter, Vector2.Zero, type, damage, knockback,
                player.whoAmI, side, heavy ? 1f : 0f, velocity.ToRotation());
            return false;
        }

        public override void UpdateInventory(Player player)
        {
            if (_dashCooldown > 0)
                _dashCooldown--;

            // Рывок перезаряжается только на земле: иначе цепочка рывков заменяет крылья
            if (!_dashReady && _dashCooldown == 0 && player.velocity.Y == 0f)
            {
                _dashReady = true;
                OnDashReady(player);
            }
        }

        public override void HoldItem(Player player)
        {
            LavaClawsPlayer claws = player.GetModPlayer<LavaClawsPlayer>();

            // Вне взмаха смотрим туда, куда бежим; во взмахе направление ведёт LavaClawSlash
            if (!claws.isDashing && (player.heldProj < 0 || Main.projectile[player.heldProj].type != Item.shoot))
                player.ChangeDir(Math.Sign(player.velocity.X != 0f ? player.velocity.X : player.direction));

            claws.UpdateStance();
        }

        // Рывок снова готов: короткая вспышка на игроке и звон
        private static void OnDashReady(Player player)
        {
            if (!Main.dedServ && player.whoAmI == Main.myPlayer)
            {
                SoAParticles.SpawnGlow(player.Center, Vector2.Zero, new Color(255, 140, 40) * 0.7f, 20f, 90f, 14);
                for (int i = 0; i < 12; i++)
                {
                    Vector2 dir = Main.rand.NextVector2Unit();
                    SoAParticles.SpawnStreak(player.Center + dir * 12f, dir * Main.rand.NextFloat(2f, 5f),
                        new Color(255, 170, 60), 2f, gravity: 0f, life: 16, lengthPerSpeed: 2f);
                }
                SoundEngine.PlaySound(SoundID.Item29 with { Volume = 0.6f }, player.Center);
            }
        }
    }

    // Состояние Когтей на игроке: очередь взмахов (правая/левая, каждый 4-й тяжёлый) и рывок
    public class LavaClawsPlayer : ModPlayer
    {
        private const int ComboResetTicks = 40;   // пауза, после которой серия начинается заново
        private const int HeavyEvery = 4;

        // ---------- РЫВОК ----------
        // Почти мгновенный: вся дистанция за несколько тиков, в конце — почти полная остановка.
        // Путь прощупывается заранее: на такой скорости ванильные столкновения пропускают
        // тонкие стены, и игрок проскакивал бы сквозь них.
        // Упёрся в пол, потолок или стену — не обрывается, а скользит вдоль них (PlanDashPath):
        // целиться точно в просвет не нужно, рывок вниз-вбок стелется по полу, вверх в стену — по стене.
        // По полу перешагивает уступы до блока, как ходьба
        private const float DashDistance = 260f;    // ~16 блоков
        private const int DashTicks = 5;
        private const float DashSpeed = DashDistance / DashTicks; // постоянная: короткий путь кончается раньше
        private const float DashSweepStep = 4f;
        private const float SlideMinAxis = 0.2f;    // доля направления вдоль поверхности, с которой скользим
        private const float StepOverMax = 16f;      // уступ, который перешагиваем, скользя вдоль поверхности
        private const float DashExitSpeed = 3f;     // остаток скорости после рывка — почти без инерции
        private const int DashGraceTicks = 10;      // неуязвимость держится чуть дольше самого рывка
        private const float RibbonStep = 10f;       // шаг искр вдоль пути; саму ленту рисует LavaClawDashTrail
        private const float DashBodyDarken = 0.12f; // игрок в рывке — тень, огонь остаётся у когтей

        // ---------- СТОЙКА ----------
        // Повороты рук для взгляда вправо: 0 — вниз, минус — вперёд
        private const float IdleFront = -1.15f;
        private const float IdleBack = -0.7f;
        private const float RunFront = 1.0f;        // на бегу руки с когтями отведены назад
        private const float RunBack = 0.75f;
        private const float RiseFront = -2.0f;      // прыжок: руки вскинуты вперёд-вверх
        private const float RiseBack = -1.6f;
        private const float FallFront = -2.6f;      // падение: подняты над головой
        private const float FallBack = -2.2f;
        private const float BreatheAmount = 0.06f;
        private const float StrideAmount = 0.18f;
        private const float StanceStiffness = 0.3f;
        private const float DashStiffness = 0.5f;
        private const float StretchEase = 0.22f;
        private const float StanceStretch = 0.75f;
        private const float MinDirStep = 1f;
        private const float RunThreshold = 1f;      // px/тик, с которых игрок считается бегущим
        private const float LeanDecay = 0.8f;
        private const float LeanFollow = 0.55f;
        private const float LeanEpsilon = 0.003f;
        private const float FlareDecay = 0.72f;
        private const int IdleEmberChance = 14;

        private static readonly Color DashFire = new(255, 130, 35);
        private static readonly Color DashCore = new(255, 230, 170);
        private static readonly Color DashEmber = new(200, 50, 20);

        private float _slashSide = -1f;
        private int _slashCount;
        private ulong _lastSlashTick;

        public bool isDashing;
        private Vector2 _dashDir;                               // направление движения в этот тик
        private readonly List<Vector2> _dashPath = new();       // позиции игрока через DashSweepStep
        private float _dashTravel;                              // пройдено по пути, px

        private float _stanceFront = IdleFront;
        private float _stanceBack = IdleBack;
        private float _stanceStretch = StanceStretch;
        private float _stanceFrontSpeed;
        private float _stanceBackSpeed;
        private bool _frontHandBusy;
        private bool _backHandBusy;
        private float _lean;
        private bool _leaning;
        private float _frontFlare;
        private float _backFlare;

        public override void ResetEffects()
        {
            _frontHandBusy = false;
            _backHandBusy = false;
        }

        public void MarkHandBusy(bool front)
        {
            if (front)
                _frontHandBusy = true;
            else
                _backHandBusy = true;
        }

        public bool IsHandBusy(bool front) => front ? _frontHandBusy : _backHandBusy;

        // Руки в стойке, пока Когти выбраны: хищная готовность, на бегу назад, в прыжке вверх.
        // Удар заменит руку сам: его AI идёт позже этого вызова
        public void UpdateStance()
        {
            float time = Main.GlobalTimeWrappedHourly;
            float breathe = (float)Math.Sin(time * 2.4f) * BreatheAmount;
            float stride = (float)Math.Sin(time * 12f) * StrideAmount;
            float front;
            float back;

            if (isDashing)
            {
                Player.ChangeDir(_dashDir.X >= 0f ? 1 : -1);
                front = back = HeldProjectiles.Mirror(_dashDir.ToRotation() * Player.gravDir - MathHelper.PiOver2, Player.direction);
            }
            else if (Player.velocity.Y != 0f)
            {
                bool rising = Player.velocity.Y * Player.gravDir < 0f;
                front = rising ? RiseFront : FallFront;
                back = rising ? RiseBack : FallBack;
            }
            else if (Math.Abs(Player.velocity.X) > RunThreshold)
            {
                front = RunFront + stride;
                back = RunBack - stride;
            }
            else
            {
                front = IdleFront + breathe;
                back = IdleBack - breathe;
            }

            // Руки догоняют позу пружиной: смена позы (прыжок, бег, рывок) не дёргает. Углы — без
            // зеркала и без перехода через ±π, поэтому руки идут через перед, а не через голову
            float stiffness = isDashing ? DashStiffness : StanceStiffness;
            _stanceFront = WeaponPose.Spring(_stanceFront, ref _stanceFrontSpeed, WeaponPose.Natural(front), stiffness);
            _stanceBack = WeaponPose.Spring(_stanceBack, ref _stanceBackSpeed, WeaponPose.Natural(back), stiffness);

            _stanceStretch = MathHelper.Lerp(_stanceStretch, isDashing ? 1f : StanceStretch, StretchEase);
            WeaponPose.Apply(Player, ArmPose.Both(_stanceFront, _stanceBack, _stanceStretch, _stanceStretch));

            if (!Main.dedServ)
                SpawnStanceEmbers();
        }

        // С когтей тянет жаром: редкие угольки и слабый свет у кистей
        private void SpawnStanceEmbers()
        {
            // Вверх ногами угол руки уже перевёрнут, а сама она нарисована зеркально (как в LavaClawHandLayers)
            Vector2 front = WeaponPose.OnDrawnArm(Player, Player.GetFrontHandPosition(Player.compositeFrontArm.stretch, Player.compositeFrontArm.rotation * Player.gravDir));
            Vector2 back = WeaponPose.OnDrawnArm(Player, Player.GetBackHandPosition(Player.compositeBackArm.stretch, Player.compositeBackArm.rotation * Player.gravDir));
            Lighting.AddLight(front, DashFire.ToVector3() * 0.22f);
            Lighting.AddLight(back, DashFire.ToVector3() * 0.14f);

            if (!Main.rand.NextBool(IdleEmberChance))
                return;
            Vector2 at = (Main.rand.NextBool() ? front : back) + Main.rand.NextVector2Circular(6f, 6f);
            SoAParticles.SpawnEmber(at, new Vector2(Main.rand.NextFloatDirection() * 0.3f, -Main.rand.NextFloat(0.4f, 1.2f)),
                DashFire, 2f, Main.rand.Next(26, 48));
        }

        // Наклон корпуса в удар. Через fullRotation: вся отрисовка игрока им уже пользуется
        public void PushLean(float target) => _lean = MathHelper.Lerp(_lean, target, LeanFollow);

        // Коготь после удара ещё большой и опадает до размера стойки. amount — доля сверх размера стойки
        public void FlareHand(bool front, float amount)
        {
            if (front)
                _frontFlare = amount;
            else
                _backFlare = amount;
        }

        public float HandFlare(bool front) => front ? _frontFlare : _backFlare;

        public override void PostUpdate()
        {
            _frontFlare *= FlareDecay;
            _backFlare *= FlareDecay;
            _lean *= LeanDecay;

            if (Math.Abs(_lean) > LeanEpsilon && !Player.mount.Active)
            {
                Player.fullRotation = _lean;
                Player.fullRotationOrigin = Player.Size / 2f;
                _leaning = true;
            }
            else if (_leaning)
            {
                Player.fullRotation = 0f;
                _leaning = false;
            }
        }

        // Пока идёт рывок, тело — тень: виден только огонь следа и когтей
        public override void DrawEffects(PlayerDrawSet drawInfo, ref float r, ref float g, ref float b, ref float a, ref bool fullBright)
        {
            if (!isDashing)
                return;
            r *= DashBodyDarken;
            g *= DashBodyDarken;
            b *= DashBodyDarken;
        }

        public void NextSlash(out float side, out bool heavy)
        {
            if (Main.GameUpdateCount - _lastSlashTick > ComboResetTicks)
                _slashCount = 0;
            _lastSlashTick = Main.GameUpdateCount;

            _slashCount++;
            _slashSide = -_slashSide;
            side = _slashSide;
            heavy = _slashCount % HeavyEvery == 0;
        }

        public void StartDash()
        {
            Vector2 aim = (Main.MouseWorld - Player.Center).SafeNormalize(Vector2.UnitX * Player.direction);
            Vector2 startCenter = Player.Center;
            float length = PlanDashPath(aim, out int cornerIndex);
            _dashTravel = 0f;
            _dashDir = aim;
            isDashing = length > 1f;

            SoundEngine.PlaySound(SoundID.Item74 with { Pitch = 0.2f }, Player.Center);
            if (!Main.dedServ)
                SpawnIgnition(Player.Center);
            if (!isDashing)
                return;

            // След — прямыми отрезками: до касания и вдоль поверхности. Второй разгорается, когда
            // до него долетел игрок (ai[2] — задержка в тиках)
            Vector2 half = Player.Size / 2f;
            Vector2 endCenter = _dashPath[^1] + half;
            if (cornerIndex > 0)
            {
                Vector2 cornerCenter = _dashPath[cornerIndex] + half;
                SpawnTrail(startCenter, cornerCenter, 0f);
                SpawnTrail(cornerCenter, endCenter, cornerIndex * DashSweepStep / DashSpeed);
            }
            else
                SpawnTrail(startCenter, endCenter, 0f);
        }

        private void SpawnTrail(Vector2 from, Vector2 to, float delayTicks)
        {
            Vector2 segment = to - from;
            if (segment.Length() < 2f)
                return;
            Projectile.NewProjectile(Player.GetSource_FromThis(), from, Vector2.Zero,
                ModContent.ProjectileType<LavaClawDashTrail>(), 0, 0f, Player.whoAmI,
                segment.ToRotation(), segment.Length(), delayTicks);
        }

        // Путь рывка: позиции игрока через DashSweepStep, ни одна не задевает сплошной блок.
        // Летим по прицелу; упёрлись — один раз сворачиваем вдоль поверхности (по той оси прицела,
        // которая свободна, сначала по большей) и скользим дальше, перешагивая уступы до блока.
        // cornerIndex — где свернули (0 — не сворачивали). Возвращает длину пути
        private float PlanDashPath(Vector2 aim, out int cornerIndex)
        {
            _dashPath.Clear();
            cornerIndex = 0;
            Vector2 pos = Player.position;
            _dashPath.Add(pos);
            Vector2 move = aim;
            Vector2 away = Vector2.Zero; // куда шагать через уступ: от поверхности, вдоль которой скользим
            bool slid = false;

            while ((_dashPath.Count - 1) * DashSweepStep + DashSweepStep <= DashDistance)
            {
                Vector2 next = pos + move * DashSweepStep;
                if (!Solid(next))
                {
                    pos = next;
                    _dashPath.Add(pos);
                    continue;
                }
                if (!slid)
                {
                    if (TrySlide(pos, aim, out Vector2 tangent, out Vector2 awayFrom))
                    {
                        move = tangent;
                        away = awayFrom;
                        slid = true;
                        cornerIndex = _dashPath.Count - 1;
                        continue;
                    }
                    // Рывок вдоль пола почти горизонтально: свернуть некуда, но кочку перешагнём
                    if (Math.Abs(aim.X) >= Math.Abs(aim.Y) && TryStepOver(pos, next, -Vector2.UnitY, out Vector2 over))
                    {
                        pos = over;
                        _dashPath.Add(pos);
                        continue;
                    }
                    break;
                }
                if (!TryStepOver(pos, next, away, out Vector2 stepped))
                    break;
                pos = stepped;
                _dashPath.Add(pos);
            }
            if (cornerIndex == _dashPath.Count - 1)
                cornerIndex = 0; // свернули, но вдоль поверхности не прошли ни шага
            return (_dashPath.Count - 1) * DashSweepStep;
        }

        private bool Solid(Vector2 position) => Collision.SolidCollision(position, Player.width, Player.height);

        // Вдоль чего скользить: по горизонтали (пол, потолок) или по вертикали (стена).
        // Пробуем ту ось прицела, что длиннее, потом вторую; слишком малую долю оси не берём —
        // прицел почти прямо в пол не превращается в рывок вбок
        private bool TrySlide(Vector2 pos, Vector2 aim, out Vector2 tangent, out Vector2 away)
        {
            Vector2 horizontal = new(Math.Sign(aim.X), 0f);
            Vector2 vertical = new(0f, Math.Sign(aim.Y));
            bool hOk = Math.Abs(aim.X) >= SlideMinAxis && !Solid(pos + horizontal * DashSweepStep);
            bool vOk = Math.Abs(aim.Y) >= SlideMinAxis && !Solid(pos + vertical * DashSweepStep);
            bool preferH = Math.Abs(aim.X) >= Math.Abs(aim.Y);

            if (hOk && (preferH || !vOk))
            {
                tangent = horizontal;
                away = new Vector2(0f, aim.Y > 0f ? -1f : aim.Y < 0f ? 1f : -1f); // от пола — вверх, от потолка — вниз
                return true;
            }
            if (vOk)
            {
                tangent = vertical;
                away = new Vector2(aim.X > 0f ? -1f : 1f, 0f);                   // от стены — наружу
                return true;
            }
            tangent = away = Vector2.Zero;
            return false;
        }

        // Уступ на пути вдоль поверхности: поднимаемся (или отходим от стены) до StepOverMax
        private bool TryStepOver(Vector2 pos, Vector2 next, Vector2 away, out Vector2 stepped)
        {
            for (float lift = 2f; lift <= StepOverMax; lift += 2f)
            {
                Vector2 offset = away * lift;
                if (!Solid(pos + offset) && !Solid(next + offset))
                {
                    stepped = next + offset;
                    return true;
                }
            }
            stepped = pos;
            return false;
        }

        // Скорость ставим прямо перед сдвигом игрока: гравитация и ограничения скорости
        // этого тика уже отработали и рывок не срежут
        public override void PreUpdateMovement()
        {
            if (!isDashing)
                return;

            // Если сеть или что-то ещё сдвинуло игрока — путь всё равно ведём от плана
            float total = (_dashPath.Count - 1) * DashSweepStep;
            _dashTravel = Math.Min(_dashTravel + DashSpeed, total);
            Vector2 target = PathPoint(_dashTravel);
            Vector2 from = Player.Center;
            Player.velocity = target - Player.position;
            // Последний шаг пути бывает в доли пикселя: его направление — шум, руки бы дёрнулись
            if (Player.velocity.LengthSquared() > MinDirStep * MinDirStep)
                _dashDir = Player.velocity.SafeNormalize(_dashDir);

            Player.fallStart = (int)(Player.position.Y / 16f); // рывок вниз — не падение
            Player.immune = true;
            Player.immuneTime = Math.Max(Player.immuneTime, DashGraceTicks);

            if (!Main.dedServ)
                SpawnFireRibbon(from, from + Player.velocity);

            if (_dashTravel >= total - 0.5f)
                EndDash();
        }

        // Смерть посреди рывка: иначе остаток пути доиграется уже после возрождения
        public override void UpdateDead() => isDashing = false;

        private Vector2 PathPoint(float travel)
        {
            float f = travel / DashSweepStep;
            int i = Math.Clamp((int)f, 0, _dashPath.Count - 1);
            int j = Math.Min(i + 1, _dashPath.Count - 1);
            return Vector2.Lerp(_dashPath[i], _dashPath[j], f - i);
        }

        private void EndDash()
        {
            isDashing = false;
            Player.velocity = _dashDir * DashExitSpeed;
            SoundEngine.PlaySound(SoundID.Item20 with { Volume = 0.4f, Pitch = 0.3f }, Player.Center);
            if (!Main.dedServ)
                SpawnDashEnd(Player.Center + Player.velocity);
        }

        // Воспламенение на старте: кольцо раскалённых брызг и вспышка
        private void SpawnIgnition(Vector2 at)
        {
            for (int i = 0; i < 18; i++)
            {
                Vector2 dir = Main.rand.NextVector2Unit();
                SoAParticles.SpawnStreak(at + dir * 8f, dir * Main.rand.NextFloat(3f, 8f),
                    Color.Lerp(DashFire, DashCore, Main.rand.NextFloat(0.5f)), Main.rand.NextFloat(2f, 3.2f),
                    gravity: 0.05f, life: Main.rand.Next(14, 24), lengthPerSpeed: 2.2f);
            }
            SoAParticles.SpawnGlow(at, Vector2.Zero, DashCore, 30f, 130f, 10);
            SoAParticles.AddLight(at, DashFire, 1.8f, 12);
        }

        // Сам след рисует LavaClawDashTrail; здесь только то, что разлетается в стороны:
        // искры вверх и капли, срывающиеся вниз
        private void SpawnFireRibbon(Vector2 from, Vector2 to)
        {
            Vector2 segment = to - from;
            float length = segment.Length();
            int points = Math.Max(1, (int)(length / RibbonStep));
            for (int i = 0; i < points; i++)
            {
                Vector2 at = from + segment * (i / (float)points) + Main.rand.NextVector2Circular(6f, 6f);

                SoAParticles.SpawnStreak(at, new Vector2(Main.rand.NextFloatDirection() * 0.6f, -Main.rand.NextFloat(1f, 2.6f)),
                    Color.Lerp(DashFire, DashEmber, Main.rand.NextFloat()), Main.rand.NextFloat(2f, 3.4f),
                    gravity: -0.04f, life: Main.rand.Next(30, 55), lengthPerSpeed: 2.4f);

                if (i % 2 == 0)
                {
                    SoAParticles.SpawnMolten(at, segment.SafeNormalize(Vector2.UnitX) * Main.rand.NextFloat(0.5f, 2.5f)
                        + new Vector2(0f, Main.rand.NextFloat(-0.5f, 1.5f)), Main.rand.NextBool(3) ? 4f : 2f, Main.rand.Next(50, 90));
                }
            }
            SoAParticles.AddLight(Vector2.Lerp(from, to, 0.5f), DashFire, 1.6f, 40);
        }

        private void SpawnDashEnd(Vector2 at)
        {
            for (int i = 0; i < 14; i++)
            {
                Vector2 dir = _dashDir.RotatedByRandom(1.1f);
                SoAParticles.SpawnStreak(at, dir * Main.rand.NextFloat(3f, 8f), DashFire,
                    Main.rand.NextFloat(2f, 3f), gravity: 0.12f, life: Main.rand.Next(14, 24), lengthPerSpeed: 2.2f);
            }
            SoAParticles.SpawnGlow(at, Vector2.Zero, DashFire * 0.6f, 30f, 80f, 10);
        }
    }
}
