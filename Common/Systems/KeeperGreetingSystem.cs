using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Audio;
using Terraria.DataStructures;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Common.Players;
using SoADev.Content.NPCs.Town;
using SoADev.Content.Tiles.Lighthouse;

namespace SoADev.Common.Systems
{
    // Первая встреча с маяком, без слов, ~4 секунды. Игрок впервые видит маяк (башня в кадре по
    // горизонтали, сам он не вплотную; лампа высоко и с берега часто над краем экрана) — луч поворачивается на него и задерживается на нём. Камера плавно уходит
    // к Смотрительнице (она встаёт и смотрит на игрока) и возвращается, потом луч отпускает.
    // Маяк живой, и в нём кто-то есть.
    //
    // Днём лампа погашена — на время сцены она загорается сама и потом гаснет: в мире её состояние
    // не меняется, это только отрисовка (LighthouseBeamRenderer спрашивает Forces / TryGetAngle).
    // Чисто клиентская сцена, у каждого игрока своя; что он её видел, хранит LighthouseKeeperPlayer.SawLight.
    // Управление на время сцены забирается (LighthouseKeeperPlayer.SetControls), игрок неуязвим.
    // Камеру ведёт CameraFocusFx: если кинокамера выключена в настройках, остаётся только луч.
    public class KeeperGreetingSystem : ModSystem
    {
        private const int CheckEvery = 10;
        private const int SeenTicksNeeded = 30;       // столько игрок должен видеть маяк, чтобы сцена началась
        private const float ScreenInset = 160f;       // башня не у самого края экрана
        private const float MinDistanceX = 14f * 16f; // уже стоит у маяка — сцены нет
        private const float MaxDistanceY = 70f * 16f; // далеко выше или ниже — маяка не видно
        private const float AbortDistance = 140f * 16f;
        private const float LampSearch = 45f * 16f;

        private const int BoostIn = 20;
        private const int SwingTicks = 50;
        private const int CameraAt = 90;
        private const int CameraTicks = 130;
        private const int CameraEase = 40;
        private const int ReleaseAt = 230;
        private const int BoostOut = 30;
        private const int UnlockAt = ReleaseAt - 5;
        private const float CloseUpZoom = 1.2f;

        // Механизм щёлкает, пока луч доворачивается, и стихает вместе с ним (SwingTicks)
        private static readonly SoundStyle LampTurn = new("SoADev/Assets/Sounds/Lighthouse/LampTurn") { Volume = 0.65f, MaxInstances = 1 };

        private static int _timer = -1;
        private static int _seen;
        private static int _check;
        private static int _lampId = -1;
        private static int _keeper = -1;
        private static float _fromAngle;
        private static float _angle;

        public static bool Active => _timer >= 0;
        public static bool LocksControls => _timer >= 0 && _timer < UnlockAt;
        public static int Keeper => Active ? _keeper : -1;

        // Насколько сцена усиливает луч: 0..1, въезд и выезд плавные
        public static float Boost
        {
            get
            {
                if (_timer < 0)
                    return 0f;
                if (_timer < BoostIn)
                    return _timer / (float)BoostIn;
                if (_timer > ReleaseAt)
                    return Math.Max(0f, 1f - (_timer - ReleaseAt) / (float)BoostOut);
                return 1f;
            }
        }

        public static bool Forces(LighthouseLampEntity lamp) => _timer >= 0 && lamp.ID == _lampId;

        public static bool TryGetAngle(LighthouseLampEntity lamp, out float angle)
        {
            angle = _angle;
            return _timer >= 0 && _timer <= ReleaseAt && lamp.ID == _lampId;
        }

        public override void ClearWorld()
        {
            _timer = -1;
            _seen = 0;
            _lampId = -1;
        }

        public override void PostUpdateEverything()
        {
            if (Main.dedServ || Main.gameMenu)
                return;

            Player player = Main.LocalPlayer;
            if (_timer < 0)
            {
                if (++_check >= CheckEvery)
                {
                    _check = 0;
                    _seen = Ready(player, out _, out _) ? _seen + CheckEvery : 0;
                    if (_seen >= SeenTicksNeeded)
                        Start(player);
                }
                return;
            }

            if (!TileEntity.ByID.TryGetValue(_lampId, out TileEntity entity) || entity is not LighthouseLampEntity lamp
                || player.dead || Vector2.Distance(player.Center, lamp.Center) > AbortDistance)
            {
                _timer = -1;
                return;
            }

            _timer++;
            if (_timer <= UnlockAt)
            {
                player.immune = true;
                player.immuneTime = Math.Max(player.immuneTime, 2);
            }

            float target = (player.Center - lamp.Center).ToRotation();
            float t = Math.Min(1f, _timer / (float)SwingTicks);
            float eased = t * t * (3f - 2f * t);
            _angle = Terraria.Utils.AngleLerp(_fromAngle, target, eased);

            if (_timer == CameraAt && _keeper >= 0 && Main.npc[_keeper].active)
                CameraFocusFx.Focus(Main.npc[_keeper], CameraTicks, CameraEase);
            // пока камера у неё — чуть крупнее
            if (_timer > CameraAt + CameraEase / 2 && _timer < CameraAt + CameraTicks - CameraEase)
                CameraFocusFx.HoldZoom(CloseUpZoom);

            if (_timer >= ReleaseAt + BoostOut)
                _timer = -1;
        }

        private static bool Ready(Player player, out LighthouseLampEntity lamp, out NPC keeper)
        {
            lamp = null;
            keeper = null;
            if (!player.active || player.dead || player.talkNPC >= 0 || player.GetModPlayer<LighthouseKeeperPlayer>().SawLight)
                return false;
            if (Main.CurrentFrameFlags.AnyActiveBossNPC || Main.mapFullscreen)
                return false;

            int index = NPC.FindFirstNPC(ModContent.NPCType<LighthouseKeeper>());
            if (index < 0)
                return false;
            keeper = Main.npc[index];
            var home = new Vector2(keeper.homeTileX * 16f, keeper.homeTileY * 16f);

            float best = LampSearch;
            foreach (TileEntity entity in TileEntity.ByID.Values)
            {
                if (entity is LighthouseLampEntity l && Vector2.Distance(l.Center, home) < best)
                {
                    best = Vector2.Distance(l.Center, home);
                    lamp = l;
                }
            }
            if (lamp == null)
                return false;

            float screenX = lamp.Center.X - Main.screenPosition.X;
            Vector2 off = player.Center - lamp.Center;
            return screenX > ScreenInset && screenX < Main.screenWidth - ScreenInset
                && Math.Abs(off.X) > MinDistanceX && Math.Abs(off.Y) < MaxDistanceY;
        }

        private static void Start(Player player)
        {
            if (!Ready(player, out LighthouseLampEntity lamp, out NPC keeper))
                return;
            player.GetModPlayer<LighthouseKeeperPlayer>().SawLight = true;
            _lampId = lamp.ID;
            _keeper = keeper.whoAmI;
            _fromAngle = float.IsNaN(lamp.DisplayAngle) ? lamp.BeamAngle : lamp.DisplayAngle;
            _angle = _fromAngle;
            _timer = 0;
            _seen = 0;
            SoundEngine.PlaySound(LampTurn, lamp.Center);
        }

        // Для проверки (dev-команда): сцену можно показать ещё раз
        public static void ResetForTesting(Player player)
        {
            player.GetModPlayer<LighthouseKeeperPlayer>().SawLight = false;
            _timer = -1;
            _seen = 0;
        }
    }
}
