using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Audio;
using Terraria.GameInput;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.UI;

namespace SoA.Common.Systems.Telescope
{
    // Вид в телескоп (Tiles/Furniture/Telescope_tile): круглый окуляр на весь экран, в нём то же небо, что
    // над головой, — день, закат, ночь, погода, луна со своей фазой. Труба тянется за мышью. Любое движение,
    // ПКМ, Esc или удар — оторваться от окуляра. Обод — часы: по нему ползёт бусина, над двенадцатью
    // выцарапана звезда.
    // Всё только у своего клиента. Что на небе — .Sky.cs, рисунок — .Draw.cs, призыв — .Scene.cs.
    public partial class TelescopeView : ModSystem
    {
        private const float OpenStep = 1f / 26f, CloseStep = 1f / 15f;
        private const int GraceTicks = 12;              // сразу после щелчка ничего не закрывает
        private const float StepAway = 90f;             // игрока сдвинули дальше — оторвался
        private const float AimPull = 0.075f;           // труба тяжёлая: догоняет мышь не сразу

        private static bool _open;
        private static float _show;                     // 0 — мира ничего не закрывает, 1 — смотрит
        private static int _age;
        private static bool _released;                  // ПКМ, которой открыл, уже отпущена
        private static Vector2 _from;                   // где стоял, когда прильнул
        private static Vector2 _aim;                    // точка неба в середине стекла, арт-пиксели

        // Игрок у окуляра: мышь и клавиши заняты
        internal static bool Busy => _open || SceneHush;

        internal static bool Showing => _show > 0f || SceneHush;

        internal static void Look()
        {
            if (Main.dedServ || Busy || _show > 0f)
                return;
            _open = true;
            _released = false;
            _age = 0;
            _from = Main.LocalPlayer.Center;
            _aim = MouseAim;
            Main.playerInventory = false;
            Main.LocalPlayer.SetTalkNPC(-1);
            SoundEngine.PlaySound(SoundID.MenuOpen with { Pitch = -0.5f, Volume = 0.8f });
        }

        internal static void Close()
        {
            if (!_open || SceneHush)
                return;
            _open = false;
            SoundEngine.PlaySound(SoundID.MenuClose with { Pitch = -0.4f, Volume = 0.8f });
        }

        public override void ClearWorld()
        {
            _open = false;
            _show = 0f;
            _scene = -1;
            _caught = 0;
            _gazed = 0;
        }

        // Край экрана — край неба
        private static Vector2 MouseAim
        {
            get
            {
                Vector2 half = new(PlayerInput.RealScreenWidth / 2f, PlayerInput.RealScreenHeight / 2f);
                Vector2 off = (new Vector2(PlayerInput.MouseX, PlayerInput.MouseY) - half) / half;
                off = Vector2.Clamp(off, -Vector2.One, Vector2.One);
                return new Vector2(off.X * AimWide, MathHelper.Lerp(AimTop, AimLow, off.Y * 0.5f + 0.5f));
            }
        }

        public override void PostUpdateEverything()
        {
            if (Main.dedServ)
                return;
            _show = MathHelper.Clamp(_show + (_open ? OpenStep : -CloseStep), 0f, 1f);
            if (_show <= 0f && _scene < 0)
                return;

            Player player = Main.LocalPlayer;
            if (_open && (Main.playerInventory || Main.mapFullscreen || player.dead || Vector2.Distance(player.Center, _from) > StepAway))
            {
                if (!SceneHush || player.dead)
                {
                    _scene = -1;
                    Close();
                }
                Main.playerInventory = false;
                Main.mapFullscreen = false;
            }
            _age++;
            UpdateSky();
            if (_scene >= 0)
                UpdateScene();
            else
            {
                _aim = Vector2.Lerp(_aim, MouseAim, AimPull);
                Watch();
            }
        }

        // ---------- интерфейс ----------

        // Это не рисунок или нужно и сквозь окуляр
        private static bool Keeps(string layer)
            => layer.StartsWith("Vanilla: Interface Logic") || layer is "Vanilla: Player Chat" or "Vanilla: Death Text"
                or "Vanilla: Hide UI Toggle" or "Vanilla: Capture Manager Check" or "Vanilla: Ingame Options" or "Vanilla: Fancy UI";

        public override void ModifyInterfaceLayers(List<GameInterfaceLayer> layers)
        {
            if (_show <= 0f && !HidesInterface)
                return;
            foreach (GameInterfaceLayer layer in layers)
            {
                if (!Keeps(layer.Name))
                    layer.Active = false;
            }
            if (_show <= 0f)
                return;
            int index = layers.FindIndex(layer => layer.Name == "Vanilla: Player Chat");
            layers.Insert(Math.Max(index, 0), new LegacyGameInterfaceLayer("SoA: Telescope", () =>
            {
                Draw(Main.spriteBatch);
                return true;
            }, InterfaceScaleType.None));
            // Свой слой достижений скрыт вместе с остальным интерфейсом, а о находке надо сказать сразу
            if (!SceneHush)
                layers.Insert(Math.Max(index, 0) + 1, new LegacyGameInterfaceLayer("SoA: Telescope Notices", () =>
                {
                    InGameNotificationsTracker.DrawInGame(Main.spriteBatch);
                    return true;
                }, InterfaceScaleType.UI));
        }

        // ---------- игрок ----------

        private class Watcher : ModPlayer
        {
            private bool Mine => Player.whoAmI == Main.myPlayer && Busy;

            public override void SetControls()
            {
                if (!Mine)
                    return;
                _released |= !Player.controlUseTile;
                bool leaves = Player.controlLeft || Player.controlRight || Player.controlUp || Player.controlDown || Player.controlJump
                    || Player.controlHook || Player.controlMount || Player.controlUseTile && _released;
                if (leaves && _age > GraceTicks)
                    Close();
                Player.controlLeft = Player.controlRight = Player.controlUp = Player.controlDown = false;
                Player.controlJump = Player.controlHook = Player.controlMount = false;
                Player.controlUseItem = Player.controlUseTile = Player.controlThrow = false;
                Player.controlSmart = Player.controlTorch = false;
                Player.controlQuickHeal = Player.controlQuickMana = false;
                if (SceneHush)
                    Player.controlInv = Player.controlMap = false;
                Player.mouseInterface = true;
            }

            // Пока он сходит с неба, смотрящий ничего вокруг не видит — и не должен за это платить
            public override void PreUpdate()
            {
                if (Player.whoAmI != Main.myPlayer || !SceneHush)
                    return;
                Player.immune = true;
                Player.immuneNoBlink = true;
                Player.immuneTime = Math.Max(Player.immuneTime, 40);
            }

            public override void OnHurt(Player.HurtInfo info)
            {
                if (Player.whoAmI == Main.myPlayer)
                    Close();
            }
        }
    }
}
