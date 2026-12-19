using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Audio;
using Terraria.DataStructures;
using Terraria.GameContent;
using Terraria.GameInput;
using Terraria.ID;
using Terraria.ModLoader;
using SoA.Common.Graphics.Screen;

namespace SoA.Content.NPCs.Bosses
{
    // Игрок в атаке скитальца, из которой нельзя просто уйти: клетка созвездия, петля шнурка, круг Полярной
    // звезды, вознесение. Что именно делать, говорит босс (VoidWanderer.Hold.cs); здесь — полёт без
    // предела, мягкая посадка и узлы на петле.
    //
    // УЗЛЫ. На шнурке висит Knots клавиш, все видны сразу; распускать их надо по порядку, слева направо.
    // Не та клавиша — узел затянулся: WrongLock тиков шнурок не поддаётся. Уже распущенное не теряется
    public class WandererHoldPlayer : ModPlayer
    {
        internal const int Knots = 6;
        private const int WrongLock = 18;
        private const int ReadTicks = 10;       // первые тики петли нажатия не в счёт: игрок ещё бежал
        private const float FlySpeed = 8.5f, FlyAccel = 0.55f;

        internal enum Key { Left, Right, Up, Down, Jump }

        private readonly Key[] _keys = new Key[Knots];
        private int _since;                     // тики в петле
        private bool _freed;

        internal int Done { get; private set; }
        internal int Locked { get; private set; }
        internal int Pop { get; private set; }
        internal float HintAlpha { get; private set; }
        internal Vector2 Jerk { get; private set; }
        internal float HeldShare { get; private set; }

        internal Key KeyAt(int i) => _keys[i];
        internal bool InNoose => _since > 0;

        private VoidWanderer _boss;
        private int _aloft;                     // был на звёздном круге и ещё не приземлился

        // --- Общее для стенок ---

        // Отбрасывает от стенки: along — куда от неё
        internal static void Bounce(Player me, Vector2 along, float kick)
        {
            float push = Vector2.Dot(me.velocity, along);
            if (push < kick)
                me.velocity += along * (kick - push);
            me.RemoveAllGrapplingHooks();
            if (me.dashDelay < 0)
                me.dashDelay = 20;              // рывок о стенку кончился
        }

        // Телепорт за стенку: возвращает к ней, а если там блок — ближе к середине
        internal static void Return(Player me, Vector2 spot, Vector2 middle)
        {
            for (int i = 0; i < 24 && Collision.SolidCollision(spot - me.Size / 2f, me.width, me.height); i++)
                spot = Vector2.Lerp(spot, middle, 0.12f);
            if (Collision.SolidCollision(spot - me.Size / 2f, me.width, me.height))
                return;
            for (int i = 0; i < 12; i++)
                VoidWanderer.Spark(me.Center, Main.rand.NextVector2Circular(4f, 4f), 1.2f);
            me.Center = spot;
            me.velocity *= 0.3f;
            me.fallStart = me.fallStart2 = (int)(me.position.Y / 16f);
        }

        // --- Каждый тик ---

        public override void PreUpdate()
        {
            if (Player.whoAmI != Main.myPlayer)
                return;
            _boss = Player.dead || Player.ghost ? null : VoidWanderer.Fighting(Player);
            bool held = _boss != null && _boss.Holds(Player);
            if (held && _since == 0)
                Tie();
            _since = held ? _since + 1 : 0;
            HintAlpha = MathHelper.Clamp(HintAlpha + (held && !_freed ? 0.15f : -0.12f), 0f, 1f);
            HeldShare = held ? _boss.HeldShare : 0f;
            if (Locked > 0)
                Locked--;
            if (Pop > 0)
                Pop--;
            Jerk *= 0.8f;
            if (held)
                BreathVignette.Request(0.35f + 0.5f * HeldShare);
        }

        private void Tie()
        {
            Done = 0;
            Locked = 0;
            _freed = false;
            for (int i = 0; i < Knots; i++)
            {
                do
                    _keys[i] = (Key)Main.rand.Next(PlayerInput.UsingGamepad ? 4 : 5);
                while (i > 0 && _keys[i] == _keys[i - 1]);
            }
        }

        public override void SetControls()
        {
            if (Player.whoAmI != Main.myPlayer || _boss == null)
                return;
            if (_boss.Rides(Player))
            {
                Player.controlHook = false;
                Player.RemoveAllGrapplingHooks();
            }
            if (!InNoose)
                return;

            if (!_freed && _since > ReadTicks)
                Pull();
            Player.controlLeft = Player.controlRight = Player.controlUp = Player.controlDown = false;
            Player.controlJump = Player.controlUseItem = Player.controlUseTile = false;
            Player.controlHook = Player.controlMount = Player.controlThrow = false;
            if (Player.dashDelay >= 0)
                Player.dashDelay = Math.Max(Player.dashDelay, 2);
        }

        private void Pull()
        {
            TriggersSet pressed = PlayerInput.Triggers.JustPressed;
            int count = 0;
            Key hit = Key.Left;
            for (Key key = Key.Left; key <= Key.Jump; key++)
            {
                if (!JustPressed(pressed, key))
                    continue;
                count++;
                hit = key;
            }
            if (count == 0 || Locked > 0)
                return;
            // Прыжок и «вверх» часто на одной клавише: нажато оба — засчитываем нужную
            if (count == 2 && pressed.Up && pressed.Jump && _keys[Done] is Key.Up or Key.Jump)
                hit = _keys[Done];
            else if (count > 1)
                hit = (Key)(-1);

            if (hit != _keys[Done])
            {
                Locked = WrongLock;
                SoundEngine.PlaySound(SoundID.Tink with { Pitch = -0.8f, Volume = 0.7f, MaxInstances = 2 }, Player.Center);
                return;
            }
            Done++;
            Pop = 10;
            Jerk += Way(hit) * 26f;
            SoundEngine.PlaySound(SoundID.Item37 with { Pitch = 0.1f + Done * 0.12f, Volume = 0.6f, MaxInstances = 3 }, Player.Center);
            for (int i = 0; i < 7; i++)
                Dust.NewDustPerfect(Player.Center - new Vector2(0f, 8f), DustID.GoldCoin, Main.rand.NextVector2Circular(4f, 3f), 0, default, 1.1f).noGravity = true;
            if (Done < Knots)
                return;
            _freed = true;
            Player.SetImmuneTimeForAllTypes(50);
            SoundEngine.PlaySound(SoundID.Item153 with { Pitch = 0.4f, Volume = 1f }, Player.Center);
            for (int i = 0; i < 34; i++)
                Dust.NewDustPerfect(Player.Center - new Vector2(0f, 8f), DustID.GoldCoin, Main.rand.NextVector2Circular(8f, 8f), 0, default, 1.5f).noGravity = true;
            Player.velocity = new Vector2(Player.direction * -5f, -6f);
            _boss.Unravel(Player);
        }

        private static bool JustPressed(TriggersSet pressed, Key key) => key switch
        {
            Key.Left => pressed.Left,
            Key.Right => pressed.Right,
            Key.Up => pressed.Up,
            Key.Down => pressed.Down,
            _ => pressed.Jump,
        };

        private static Vector2 Way(Key key) => key switch
        {
            Key.Left => -Vector2.UnitX,
            Key.Right => Vector2.UnitX,
            Key.Down => Vector2.UnitY,
            _ => -Vector2.UnitY,
        };

        public override void PostUpdateEquips()
        {
            if (Player.whoAmI != Main.myPlayer)
                return;
            // Вознесение кончилось высоко в небе: до самой земли падать не больно
            if (_boss != null && _boss.Rides(Player))
                _aloft = 12;
            else if (_aloft > 0)
            {
                Player.noFallDmg = true;
                _aloft = Player.velocity.Y == 0f ? _aloft - 1 : 12;
            }
            if (_boss != null && _boss.GivesFlight(Player))
            {
                Player.wingTime = Math.Max(Player.wingTime, Player.wingTimeMax);
                Player.rocketTime = Player.rocketTimeMax;
                Player.noFallDmg = true;
            }
        }

        public override void PreUpdateMovement()
        {
            if (Player.whoAmI != Main.myPlayer || _boss == null || Player.dead)
                return;
            // Без крыльев держит сам воздух
            if (_boss.GivesFlight(Player) && Player.wingsLogic == 0 && Player.controlJump && Player.velocity.Y > -FlySpeed)
            {
                Player.velocity.Y -= FlyAccel + Player.gravity;
                Player.fallStart = Player.fallStart2 = (int)(Player.position.Y / 16f);
                if (Main.rand.NextBool(3))
                    VoidWanderer.Spark(Player.Bottom + new Vector2(Main.rand.NextFloat(-8f, 8f), 0f), new Vector2(0f, 2f));
            }
            _boss.HoldPlayer(Player, this);
        }
    }

    // Петли на шее, поверх игрока: сколько узлов осталось, столько и витков
    public class WandererNooseLayer : PlayerDrawLayer
    {
        public override Position GetDefaultPosition() => PlayerDrawLayers.AfterLastVanillaLayer;

        public override bool GetDefaultVisibility(PlayerDrawSet drawInfo)
            => !drawInfo.headOnlyRender && drawInfo.shadow == 0f && VoidWanderer.Fighting(drawInfo.drawPlayer) is { } boss && boss.Holds(drawInfo.drawPlayer);

        protected override void Draw(ref PlayerDrawSet drawInfo)
        {
            Player player = drawInfo.drawPlayer;
            var hold = player.GetModPlayer<WandererHoldPlayer>();
            int loops = player.whoAmI == Main.myPlayer ? (WandererHoldPlayer.Knots - hold.Done + 1) / 2 : 3;
            var cache = drawInfo.DrawDataCache;
            VoidWanderer.DrawNoose((cell, color) =>
            {
                cell.Offset(-(int)Main.screenPosition.X, -(int)Main.screenPosition.Y);
                cache.Add(new DrawData(TextureAssets.MagicPixel.Value, cell, new Rectangle(0, 0, 1, 1), color));
            }, player.MountedCenter - new Vector2(0f, 7f), loops, hold.Pop * 0.7f);
        }
    }
}
