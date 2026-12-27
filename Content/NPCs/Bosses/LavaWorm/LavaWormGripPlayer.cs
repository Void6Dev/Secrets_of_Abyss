using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using System.Collections.Generic;
using Terraria;
using Terraria.Audio;
using Terraria.GameContent;
using Terraria.GameInput;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.UI;
using SoA.Common.Graphics.Particles;

namespace SoA.Content.NPCs.Bosses
{
    // Игрок в крючьях лавового червя: рвётся любыми клавишами движения. Держит и таскает его сам червь
    // (LavaWorm.CarryHeld), здесь — нажатия, запрет управления и полёт на берег, когда отпустили
    public class LavaWormGripPlayer : ModPlayer
    {
        private const int EscapeGraceTicks = 60;
        private const int ScorchproofTicks = 75;        // выброшенный из лавы успевает долететь до берега
        private const int ShoreReachTiles = 26;
        private const float TossUp = 9.5f, BlindTossSpeed = 5f, MaxTossSpeed = 11f;
        private static int PullsNeeded => Main.masterMode ? 11 : 9;

        private uint _heldAt;
        private bool _held;
        private int _side;
        private float _lavaY;
        private int _pulls;
        private int _grace;
        private int _scorchproof;
        private float _hint;

        internal bool CanBeCaught => !_held && _grace <= 0;
        internal float Hint => _hint;
        internal float PullShare => _pulls / (float)PullsNeeded;

        internal void MarkHeld(int side, float lavaY)
        {
            if (!_held)
                _pulls = 0;
            _held = true;
            _side = side;
            _lavaY = lavaY;
            _heldAt = Main.GameUpdateCount;
        }

        public override void PreUpdate()
        {
            if (_grace > 0)
                _grace--;
            if (_scorchproof > 0)
                _scorchproof--;
            _hint = MathHelper.Clamp(_hint + (_held ? 0.15f : -0.2f), 0f, 1f);
            if (_held && Main.GameUpdateCount - _heldAt > 1)
                Release();
        }

        // Червь перестал держать: вырвался, отбили или окунул в лаву
        private void Release()
        {
            _held = false;
            _grace = EscapeGraceTicks;
            _scorchproof = ScorchproofTicks;
            Player.fullRotation = 0f;
            if (Player.whoAmI != Main.myPlayer || Player.dead)
                return;
            Vector2 spot = Player.Center;
            spot.Y = Math.Min(spot.Y, _lavaY - 30f);
            for (int i = 0; i < 20 && Collision.SolidCollision(spot - Player.Size / 2f, Player.width, Player.height); i++)
                spot.Y -= 8f;
            Player.Center = spot;
            Player.velocity = TossToShore();
            Player.fallStart = Player.fallStart2 = (int)(Player.position.Y / 16f);
            Player.SetImmuneTimeForAllTypes(Math.Max(Player.immuneTime, 40));
        }

        // Дуга до ближайшего берега: в полёте без клавиш игрок теряет по runSlowdown / 2 за тик
        private Vector2 TossToShore()
        {
            if (!LavaPools.TryFindShore(Player.Center, _lavaY, -_side, ShoreReachTiles, out Vector2 feet))
                return new Vector2(-_side * BlindTossSpeed, -TossUp);
            float gravity = Player.defaultGravity;
            float up = Math.Max(TossUp, MathF.Sqrt(Math.Max(0f, 2f * gravity * (Player.Bottom.Y - feet.Y + 48f))));
            float flight = (up + MathF.Sqrt(Math.Max(0f, up * up + 2f * gravity * (feet.Y - Player.Bottom.Y)))) / gravity;
            float distance = feet.X - Player.Center.X, drag = Player.runSlowdown / 2f;
            float path = Math.Abs(distance);
            // Доедет раньше, чем упадёт, — тогда скорость гаснет по пути
            float speed = path < drag * flight * flight / 2f ? MathF.Sqrt(2f * drag * path) : path / flight + drag * flight / 2f;
            return new Vector2(Math.Sign(distance) * Math.Min(speed, MaxTossSpeed), -up);
        }

        public override void PostUpdateEquips()
        {
            if (_held || _scorchproof > 0)
                Player.lavaImmune = true;
        }

        public override void SetControls()
        {
            if (!_held || Player.whoAmI != Main.myPlayer)
                return;
            TriggersSet pressed = PlayerInput.Triggers.JustPressed;
            if (pressed.Left || pressed.Right || pressed.Up || pressed.Down || pressed.Jump)
                Pull();
            Player.controlLeft = Player.controlRight = Player.controlUp = Player.controlDown = false;
            Player.controlJump = Player.controlHook = Player.controlMount = false;
            if (Player.dashDelay >= 0)
                Player.dashDelay = Math.Max(Player.dashDelay, 2);
        }

        private void Pull()
        {
            _pulls++;
            SoundEngine.PlaySound(SoundID.NPCHit41 with { Pitch = 0.1f + 0.5f * PullShare, Volume = 0.45f, MaxInstances = 3 }, Player.Center);
            for (int i = 0; i < 4; i++)
                SoAParticles.SpawnEmber(Player.Center, Main.rand.NextVector2Circular(4f, 4f), LavaWorm.EmberColor, 2f, 24);
            if (_pulls < PullsNeeded)
                return;
            LavaWorm.HolderOf(Player.whoAmI)?.BreakFreeLocal();
            Release();
        }
    }

    // Шкала над схваченным: сколько осталось рвануть
    public class LavaWormGripHint : ModSystem
    {
        private const int Width = 64, Height = 8;

        public override void ModifyInterfaceLayers(List<GameInterfaceLayer> layers)
        {
            int at = layers.FindIndex(layer => layer.Name == "Vanilla: Entity Health Bars");
            if (at >= 0)
                layers.Insert(at + 1, new LegacyGameInterfaceLayer("SoA: Lava Worm Grip", () =>
                {
                    Draw(Main.spriteBatch);
                    return true;
                }, InterfaceScaleType.Game));
        }

        private static void Draw(SpriteBatch sb)
        {
            if (Main.gameMenu || Main.LocalPlayer is not { active: true } me)
                return;
            var grip = me.GetModPlayer<LavaWormGripPlayer>();
            if (grip.Hint <= 0.01f)
                return;
            Texture2D pixel = TextureAssets.MagicPixel.Value;
            var one = new Rectangle(0, 0, 1, 1);
            Point at = (me.Center - Main.screenPosition + new Vector2(-Width / 2f, -70f)).ToPoint();
            var bar = new Rectangle(at.X, at.Y, Width, Height);
            int filled = (int)(Width * MathHelper.Clamp(grip.PullShare, 0f, 1f)) / 2 * 2;
            sb.Draw(pixel, new Rectangle(bar.X - 2, bar.Y - 2, Width + 4, Height + 4), one, new Color(20, 13, 26) * grip.Hint);
            sb.Draw(pixel, bar, one, new Color(58, 10, 20) * grip.Hint);
            sb.Draw(pixel, bar with { Width = filled }, one, new Color(251, 122, 18) * grip.Hint);
            sb.Draw(pixel, bar with { Width = filled, Height = 2 }, one, new Color(255, 224, 100) * grip.Hint);
        }
    }
}
