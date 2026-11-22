using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Terraria;
using Terraria.DataStructures;
using Terraria.GameInput;
using Terraria.ID;
using Terraria.ModLoader;
using SoA.Content.Items.Accessories;
using SoA.Content.Projectiles;

namespace SoA.Common.Players
{
    // КОРОНА ПРИЛИВА (Т14, предмет Expert из мешка Короля-краба). Рывок вверх на ~10 блоков
    // на струе воды — как король уходит ракетой в «Королевском взлёте».
    //   • включается двойным «вверх» и своей клавишей (Настройки → Управление → SoA);
    //   • на рывке и чуть после — неуязвимость; урона от падения нет, пока не коснёшься земли;
    //   • один рывок до касания земли (или воды, верёвки), и не чаще раза в 1.5 с.
    // Скорость правит только владелец персонажа. Эффекты видят все: владелец выпускает
    // снаряд-эффект TideCrownDashFx, он приходит по сети сам.
    public class TideCrownPlayer : ModPlayer
    {
        public const float DashDistance = 160f;   // ~10 блоков
        public const int DashTicks = 14;
        private const int IFrameTicks = 24;       // короткая неуязвимость: рывок + чуть после
        private const int CooldownTicks = 90;     // ~1.5 с
        private const int DoubleTapWindow = 15;   // как у ванильных рывков
        private const float CarrySpeed = 1.5f;    // после рывка ещё немного несёт вверх
        private const int DashUpTimer = 1;        // индекс «вверх» в Player.doubleTapCardinalTimer

        public bool hasTideCrown;
        public Item crownItem;

        private bool _wantDash;
        private int _dashTick = -1;
        private int _cooldown;
        private int _iframes;
        private bool _airUsed;     // рывок уже потрачен до касания земли
        private bool _noFall;      // не бьётся о землю, пока не приземлится после рывка

        public bool Dashing => _dashTick >= 0;
        private bool IsLocal => Player.whoAmI == Main.myPlayer;

        public override void ResetEffects()
        {
            hasTideCrown = false;
            crownItem = null;

            // Двойное «вверх»: тот же приём, что у ванильных рывков (ExampleMod Dash)
            // Первое нажатие ставит таймер в 15, второе в пределах окна застаёт его меньше 15
            if (IsLocal && Player.controlUp && Player.releaseUp && Player.doubleTapCardinalTimer[DashUpTimer] < DoubleTapWindow)
                _wantDash = true;
        }

        public override void ProcessTriggers(TriggersSet triggersSet)
        {
            if (TideCrownSystem.DashKey?.JustPressed == true)
                _wantDash = true;
        }

        public override void PreUpdateMovement()
        {
            bool want = _wantDash;
            _wantDash = false;

            if (_cooldown > 0)
                _cooldown--;
            if (_iframes > 0)
                _iframes--;

            if (Player.dead || !hasTideCrown)
            {
                _dashTick = -1;
                _noFall = false;
                return;
            }

            // Здесь гравитация этого тика уже в скорости: стоящий на земле приходит с vy > 0, а не с 0
            bool grounded = Player.velocity.Y >= 0f && Collision.SolidCollision(Player.BottomLeft, Player.width, 4, true);
            bool reset = grounded || Player.wet || Player.pulley || Player.mount.Active || Player.grappling[0] >= 0;
            if (reset && !Dashing)
            {
                _airUsed = false;
                _noFall = false;
            }

            if (_noFall)
            {
                Player.noFallDmg = true;
                Player.fallStart = (int)(Player.position.Y / 16f);
            }

            if (want && IsLocal && CanDash())
                StartDash();

            if (Dashing)
                DashTick();
        }

        private bool CanDash() => !Dashing && _cooldown <= 0 && !_airUsed
            && !Player.mount.Active && !Player.CCed && !Player.frozen && !Player.webbed && !Player.stoned
            && Player.grapCount == 0 && !Player.pulley;

        private void StartDash()
        {
            _dashTick = 0;
            _airUsed = true;
            _noFall = true;
            _cooldown = CooldownTicks;
            _iframes = IFrameTicks;
            Player.RemoveAllGrapplingHooks();
            Player.velocity.Y = 0f;

            IEntitySource source = crownItem != null ? Player.GetSource_Accessory(crownItem) : Player.GetSource_FromThis();
            Projectile.NewProjectile(source, Player.Center, Vector2.Zero,
                ModContent.ProjectileType<TideCrownDashFx>(), 0, 0f, Player.whoAmI);
        }

        // Скорость рывка: путь DashDistance по кривой ease-out — резкий старт, мягкий конец
        private static float DashSpeed(int tick)
        {
            float a = Ease(tick / (float)DashTicks);
            float b = Ease((tick + 1) / (float)DashTicks);
            return DashDistance * (b - a);
        }

        private static float Ease(float t)
        {
            t = MathHelper.Clamp(t, 0f, 1f);
            return 1f - (1f - t) * (1f - t);
        }

        private void DashTick()
        {
            if (IsLocal)
            {
                Player.velocity.Y = -DashSpeed(_dashTick);
                Player.velocity.X *= 0.92f; // струя бьёт вверх, бег почти гасит
                Player.fallStart = (int)(Player.position.Y / 16f);
            }

            _dashTick++;
            // Упёрся в потолок — струя кончилась раньше
            bool blocked = _dashTick > 2 && Collision.SolidCollision(Player.position - new Vector2(0f, 4f), Player.width, 4);
            if (_dashTick >= DashTicks || blocked)
            {
                _dashTick = -1;
                if (IsLocal && !blocked)
                    Player.velocity.Y = -CarrySpeed;
            }
        }

        public override bool ImmuneTo(PlayerDeathReason damageSource, int cooldownCounter, bool dodgeable)
            => _iframes > 0 && hasTideCrown;
    }

    // Своя клавиша рывка (по умолчанию F) — вдобавок к двойному «вверх»
    public class TideCrownSystem : ModSystem
    {
        public static ModKeybind DashKey { get; private set; }

        public override void Load()
        {
            DashKey = KeybindLoader.RegisterKeybind(Mod, "TideCrownDash", Keys.F);
        }

        public override void Unload()
        {
            DashKey = null;
        }
    }
}
