using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Terraria;
using Terraria.DataStructures;
using Terraria.GameInput;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Content.Buffs;
using SoADev.Content.Items.Accessories;
using SoADev.Content.NPCs.Bosses;
using SoADev.Content.NPCs.Bosses.KingCrab;
using SoADev.Content.Projectiles;

namespace SoADev.Common.Players
{
    // КРАБЬЯ КОРОНА (Т14, предмет Expert из мешка Короля-краба) и её апгрейд «Золочёная эгида»
    // (Крабья корона + Щит Ктулху). Струя воды из-под ног — как король уходит ракетой в «Королевском взлёте».
    //   • Подъём: пока держишь клавишу (по умолчанию Alt) или «вверх» после двойного нажатия, струя
    //     поднимает — до ~15 блоков за раз. Отпустил раньше — подъём кончился там же.
    //   • Апгрейд: клавиша + направление (WASD, диагонали тоже) — рывок на те же ~15 блоков в эту сторону.
    //     Клавиша без направления — рывок туда, куда смотрит персонаж (2026-11-30, пользователь);
    //     подъём остаётся на двойном «вверх». Двойное «влево/вправо» — рывок струёй в ту сторону.
    //   • На струе и чуть после — неуязвимость; падение считается от конца струи.
    //   • Откат после струи 1/3 с, как у Щита Ктулху; подъём и рывки вверх — 1 с.
    //   • Безопасная высота падения ×2.5 (25 → 63 блока).
    // 2026-11-22: рывок 240 px, две штуки в воздухе. 2026-11-29 (пользователь): подъём по удержанию
    // вместо рывка, падение ×2.5, апгрейд со щитом Ктулху.
    // Скорость правит только владелец персонажа. Эффекты видят все: владелец выпускает
    // снаряд-эффект ShellfishCrownDashFx, он приходит по сети сам.
    public class ShellfishCrownPlayer : AccessoryPlayer
    {
        public const float JetDistance = 240f;    // предел одного подъёма или рывка, ~15 блоков
        public const int SafeFallBonus = 38;      // 25 ванильных блоков + 38 = 63, в 2.5 раза выше
        public const int DashTicks = 15;          // рывок апгрейда
        private const float LiftSpeed = 14f;      // px за тик на подъёме
        private const int MinLiftTicks = 4;       // короткое нажатие всё равно подбрасывает
        public const int IFrameTail = 9;          // неуязвимость ещё столько тиков после струи
        // Откат считается от конца струи, как dashDelay у Щита Ктулху (20 тиков после рывка).
        // Подъём и рывки с составляющей вверх — втрое дольше (2026-11-29, пользователь:
        // вместо «одна струя до приземления»; 2026-11-30 — ещё дольше, было 40)
        private const int CooldownTicks = 20;
        private const int UpCooldownTicks = 60;
        private const int DoubleTapWindow = 15;   // как у ванильных рывков
        private const float CarrySpeed = 4f;      // после подъёма ещё несёт вверх, как после прыжка
        private const float DashCarry = 6f;       // после рывка апгрейда
        private const int DashUpTimer = 1;        // индекс «вверх» в Player.doubleTapCardinalTimer
        private const int DashRightTimer = 2, DashLeftTimer = 3;

        private enum Jet { None, Lift, Dash }

        private bool _wantJet;
        private bool _keyHeld;
        private bool _byUp;          // подъём начат двойным «вверх»: держится, пока держат «вверх»
        private Jet _jet;
        private int _jetTick;
        private float _travel;       // сколько уже пройдено струёй
        private Vector2 _dir;        // направление рывка апгрейда
        private Vector2 _lastPos;
        private int _fx = -1;        // снаряд-эффект текущей струи
        private int _cooldown;
        private int _iframes;
        private bool _noFall;        // после струи: высота падения отсчитывается от её конца

        // Надет апгрейд «Золочёная эгида»: рывки во все стороны
        public bool AllDirections { get; private set; }

        public bool Dashing => _jet != Jet.None;
        private bool IsLocal => Player.whoAmI == Main.myPlayer;

        public void EquipUpgrade(Item item, bool hideVisual)
        {
            Equip(item, hideVisual);
            AllDirections = true;
        }

        protected override void OnResetEffects()
        {
            // Флаг этого тика ещё не выставлен (UpdateAccessory позже) — смотрим прошлый
            bool upgrade = AllDirections;
            AllDirections = false;
            // С апгрейдом двойное «влево/вправо» — рывок струёй в ту сторону (вместо ванильного тарана щита)
            if (upgrade && IsLocal && !Player.controlUp && !Player.controlDown
                && (DoubleTapped(Player.controlRight, Player.releaseRight, DashRightTimer)
                    || DoubleTapped(Player.controlLeft, Player.releaseLeft, DashLeftTimer)))
            {
                _wantJet = true;
                _byUp = false;
            }
            // Двойное «вверх»: тот же приём, что у ванильных рывков (ExampleMod Dash)
            // Первое нажатие ставит таймер в 15, второе в пределах окна застаёт его меньше 15
            if (IsLocal && Player.controlUp && Player.releaseUp && Player.doubleTapCardinalTimer[DashUpTimer] < DoubleTapWindow)
            {
                _wantJet = true;
                _byUp = true;
            }
        }

        private bool DoubleTapped(bool held, bool released, int timer) =>
            held && released && Player.doubleTapCardinalTimer[timer] < DoubleTapWindow;

        public override void ProcessTriggers(TriggersSet triggersSet)
        {
            ModKeybind key = ShellfishCrownSystem.JetKey;
            _keyHeld = key?.Current == true;
            if (key?.JustPressed == true)
            {
                _wantJet = true;
                _byUp = false;
            }
        }

        // Один раз, сколько бы таких предметов ни было надето
        public override void PostUpdateEquips()
        {
            if (Equipped)
                Player.extraFall += SafeFallBonus;
        }

        public override void PreUpdateMovement()
        {
            bool want = _wantJet;
            _wantJet = false;

            if (_cooldown > 0)
                _cooldown--;
            if (_iframes > 0)
                _iframes--;

            if (Player.dead || !Equipped || Restrained)
            {
                if (Dashing)
                {
                    EndJet(false);
                    // Схватили посреди рывка: остаток его скорости дальше не несёт
                    if (IsLocal && Player.velocity.Length() > DashCarry)
                        Player.velocity = Vector2.Normalize(Player.velocity) * DashCarry;
                }
                _noFall = false;
                return;
            }

            // Здесь гравитация этого тика уже в скорости: стоящий на земле приходит с vy > 0, а не с 0
            bool grounded = Player.velocity.Y * Player.gravDir >= 0f && Collision.SolidCollision(
                Player.gravDir > 0f ? Player.BottomLeft : Player.position - new Vector2(0f, 4f), Player.width, 4, Player.gravDir > 0f);
            bool reset = grounded || Player.wet || Player.pulley || Player.mount.Active || Player.grappling[0] >= 0;
            if (reset && !Dashing)
            {
                _noFall = false;
            }

            // Пока после струи летим вверх — точка отсчёта падения поднимается вместе с нами.
            // Пошли вниз — дальше как обычно: высота падения от вершины
            if (_noFall && Player.velocity.Y * Player.gravDir <= 0f)
                Player.fallStart = (int)(Player.position.Y / 16f);

            if (want && IsLocal && CanJet())
                StartJet(grounded);

            if (_jet == Jet.Lift)
                LiftTick();
            else if (_jet == Jet.Dash)
                DashTick();
        }

        // Мёртвому PreUpdateMovement не зовётся: струя доигрывала бы после возрождения,
        // а нажатая за время ожидания клавиша срабатывала бы на точке появления
        public override void UpdateDead()
        {
            _jet = Jet.None;
            _wantJet = _noFall = false;
            _iframes = _cooldown = 0;
            _fx = -1;
        }

        // Героя держат или несут: ни рваться, ни прятаться в неуязвимость струи
        private bool Restrained => Player.GetModPlayer<CrabTransitPlayer>().Held || Player.GetModPlayer<KingCrabGripPlayer>().Held
            || Player.GetModPlayer<WandererHoldPlayer>().Pinned || Player.HasBuff<NettedDebuff>()
            || Player.GetModPlayer<WarmShardPlayer>().Sink > 0f;

        private bool CanJet() => !Dashing && _cooldown <= 0
            && !Player.mount.Active && !Player.CCed && !Player.frozen && !Player.webbed && !Player.stoned
            && Player.grapCount == 0 && !Player.pulley;

        // Без апгрейда или двойным «вверх» — подъём. С апгрейдом — рывок по стрелкам/WASD,
        // без направления — туда, куда смотрит персонаж
        private void StartJet(bool grounded)
        {
            Vector2 dir = Vector2.Zero;
            if (AllDirections && !_byUp)
            {
                dir.X = (Player.controlRight ? 1f : 0f) - (Player.controlLeft ? 1f : 0f);
                dir.Y = ((Player.controlDown ? 1f : 0f) - (Player.controlUp ? 1f : 0f)) * Player.gravDir; // вверх — по экрану
                if (grounded && dir.Y * Player.gravDir > 0f)
                    dir.Y = 0f; // вниз в землю рваться некуда
                if (dir == Vector2.Zero)
                    dir.X = Player.direction;
            }

            _jet = dir == Vector2.Zero ? Jet.Lift : Jet.Dash;
            _dir = dir == Vector2.Zero ? new Vector2(0f, -Player.gravDir) : Vector2.Normalize(dir);
            _jetTick = 0;
            _travel = 0f;
            _lastPos = Player.position;
            _noFall = true;
            _iframes = IFrameTail;
            Player.RemoveAllGrapplingHooks();
            if (_jet == Jet.Lift)
                Player.velocity.Y = AirZero;

            _fx = Projectile.NewProjectile(AccessorySource, Player.Center, Vector2.Zero,
                ModContent.ProjectileType<ShellfishCrownDashFx>(), 0, 0f, Player.whoAmI, _dir.ToRotation());
        }

        // Подъём: ровная скорость, к пределу пути мягко гаснет
        private void LiftTick()
        {
            if (IsLocal)
            {
                bool held = _keyHeld || (_byUp && Player.controlUp);
                float remaining = JetDistance - _travel;
                bool ceiling = HitCeiling();
                if ((!held && _jetTick >= MinLiftTicks) || remaining < CarrySpeed || ceiling)
                {
                    EndJet(!ceiling);
                    return;
                }
                float speed = MathF.Min(LiftSpeed, MathF.Max(CarrySpeed, remaining * 0.3f));
                Player.velocity.Y = -speed * Player.gravDir;
                _travel += speed;
                Player.fallStart = (int)(Player.position.Y / 16f);
            }
            _jetTick++;
            _iframes = Math.Max(_iframes, IFrameTail);
        }

        // Рывок апгрейда: путь JetDistance по кривой ease-out — резкий старт, мягкий конец
        private void DashTick()
        {
            if (IsLocal)
            {
                // Застрял в стене: сдвинулся меньше трети ожидаемого
                bool blocked = _jetTick > 2 && Vector2.Distance(Player.position, _lastPos) < DashSpeed(_jetTick - 1) * 0.33f;
                if (_jetTick >= DashTicks || blocked)
                {
                    EndJet(!blocked);
                    return;
                }
                _lastPos = Player.position;
                Vector2 v = NoGroundY(_dir * DashSpeed(_jetTick));
                if (MathF.Abs(_dir.Y) < 0.1f)
                    v = StepOverLedges(v);
                Player.velocity = v;
                Player.fallStart = (int)(Player.position.Y / 16f);
            }
            _jetTick++;
            _iframes = Math.Max(_iframes, IFrameTail);
        }

        // Горизонтальный рывок через ступеньки, полублоки и склоны — как таран Щита Ктулху.
        // Ванильный шаг на ступеньку (Collision.StepUp) смотрит в тайл, куда персонаж попадёт за тик,
        // и только на медленном пути (скорость ≤ 16): быстрее 16 px/тик ваниль делит движение на шаги,
        // но шагает вверх лишь при падении (velocity.Y ≥ gravity). Рывок начинается с ~31 px/тик и
        // держит velocity.Y почти нулём — ступенька ближе одного тика пути пропускалась, персонаж
        // упирался в неё и рывок гас. Поэтому путь тика делим сами на шаги ≤ 16 px: на каждом — ступенька,
        // столкновение и склоны, как у ванили. Последний шаг оставляем ванили в velocity
        private Vector2 StepOverLedges(Vector2 v)
        {
            int steps = (int)MathF.Ceiling(MathF.Abs(v.X) / 16f);
            if (steps < 1 || Player.gravDir != 1f)
                return v;
            Vector2 step = v / steps;
            for (int k = 0; k < steps; k++)
            {
                Collision.StepUp(ref Player.position, ref step, Player.width, Player.height,
                    ref Player.stepSpeed, ref Player.gfxOffY, 1, Player.controlUp);
                if (k == steps - 1)
                    break;
                Vector2 moved = Collision.TileCollision(Player.position, step, Player.width, Player.height);
                Player.position += moved;
                Player.velocity = moved;
                Player.SlopingCollision(false, false);
                if (MathF.Abs(Player.velocity.X) < 0.01f)
                    return NoGroundY(Vector2.Zero); // стена выше ступеньки
                step = new Vector2(step.X, AirZero);
            }
            return step;
        }

        private bool HitCeiling() => _jetTick > 2 && Collision.SolidCollision(
            Player.gravDir > 0f ? Player.position - new Vector2(0f, 4f) : Player.BottomLeft, Player.width, 4);

        private void EndJet(bool carry)
        {
            Jet was = _jet;
            _jet = Jet.None;
            _cooldown = was == Jet.Lift || _dir.Y * Player.gravDir < -0.1f ? UpCooldownTicks : CooldownTicks;
            if (!IsLocal)
                return;

            if (carry)
            {
                if (was == Jet.Lift)
                    Player.velocity.Y = -CarrySpeed * Player.gravDir;
                else
                {
                    Player.velocity = NoGroundY(_dir * DashCarry);
                    if (_dir.Y * Player.gravDir > 0.5f) // вниз — дальше просто падаем
                        Player.velocity.Y = Player.gravDir > 0f ? Math.Max(Player.velocity.Y, 8f) : Math.Min(Player.velocity.Y, -8f);
                }
            }
            else if (was == Jet.Lift)
                Player.velocity.Y = AirZero;

            // Эффекту — что струя кончилась: хвост втягивается, гребень рассыпается
            if (_fx >= 0 && _fx < Main.maxProjectiles)
            {
                Projectile p = Main.projectile[_fx];
                if (p.active && p.owner == Player.whoAmI && p.type == ModContent.ProjectileType<ShellfishCrownDashFx>())
                {
                    p.ai[1] = 1f;
                    p.netUpdate = true;
                }
            }
            _fx = -1;
        }

        // Ванилла считает velocity.Y == 0 стоянием на земле: тут же восстанавливает время крыльев,
        // ракетных ботинок и доп. прыжки (Player.JumpMovement / WingMovement). Струя в воздухе не должна
        // их обновлять, поэтому вместо ровного нуля — крошечная скорость вниз. Если персонаж на самом
        // деле стоит на земле, столкновение с тайлами само обнулит её, и обычное восстановление сработает
        private const float AirZero = 0.001f;

        private static Vector2 NoGroundY(Vector2 v)
        {
            if (v.Y == 0f)
                v.Y = AirZero;
            return v;
        }

        private static float DashSpeed(int tick)
        {
            float a = Ease(tick / (float)DashTicks);
            float b = Ease((tick + 1) / (float)DashTicks);
            return JetDistance * (b - a);
        }

        private static float Ease(float t)
        {
            t = MathHelper.Clamp(t, 0f, 1f);
            return 1f - (1f - t) * (1f - t);
        }

        public override bool ImmuneTo(PlayerDeathReason damageSource, int cooldownCounter, bool dodgeable)
            => _iframes > 0 && Equipped;
    }

    // Своя клавиша струи (по умолчанию левый Alt) — вдобавок к двойному «вверх»
    public class ShellfishCrownSystem : ModSystem
    {
        public static ModKeybind JetKey { get; private set; }

        public override void Load()
        {
            JetKey = KeybindLoader.RegisterKeybind(Mod, "ShellfishCrownJet", Keys.LeftAlt);
        }

        public override void Unload()
        {
            JetKey = null;
        }

        // Клавиша, назначенная сейчас, — для подсказок
        public static string KeyName()
        {
            var keys = JetKey?.GetAssignedKeys();
            return keys is { Count: > 0 } ? keys[0] : "-";
        }
    }
}
