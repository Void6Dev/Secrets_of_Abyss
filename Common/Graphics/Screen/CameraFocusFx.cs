using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Graphics;
using Terraria.ModLoader;
using SoADev.Common.Config;

namespace SoADev.Common.Graphics
{
    // Кинематографический захват камеры. Три независимых слоя:
    //   • Focus  — плавно уводит взгляд на точку в мире, держит и возвращает игроку (кат-сцены);
    //   • Frame  — кадрирование в бою: камера тянется к точке интереса (босс, волна), но игрок
    //              всегда остаётся в кадре. Запрос живёт один тик — его надо обновлять каждый тик;
    //   • Zoom   — толчок зумом на тяжёлом ударе и удержание крупного/общего плана.
    // Чистая косметика, работает только на клиенте; игрок выключает её в настройках
    // (SoAClientConfig.CinematicCamera).
    public class CameraFocusFx : ModSystem
    {
        private static Vector2 _target;
        private static int _timer;
        private static int _duration;  // полная длительность, тиков
        private static int _ease;      // длительность въезда/выезда камеры
        private static int _trackNpc = -1; // whoAmI NPC — фокус едет за движущимся боссом
        private static int _trackNpcType;

        // ---------- КАДРИРОВАНИЕ ----------
        private const float FrameMaxShiftX = 0.3f;  // дальше этой доли экрана от игрока камера не уходит
        private const float FrameMaxShiftY = 0.22f;
        private const float FrameEase = 0.06f;      // скорость въезда в кадр и выхода из него
        private static Vector2 _framePoint;
        private static float _frameWeight;          // текущий, сглаженный
        private static float _frameRequest;         // запрошенный на этот тик
        private static Vector2 _frameRequestPoint;
        private static float _frameMaxY = FrameMaxShiftY;        // предел сдвига по вертикали, сглаженный
        private static float _frameRequestMaxY = FrameMaxShiftY;

        // ---------- ЗУМ ----------
        private const float ZoomPunchDecay = 0.84f;
        private const float ZoomHoldEase = 0.04f;
        private const float ZoomPunchCap = 0.08f;
        private static float _zoomPunch;            // доля, затухает по экспоненте
        private static float _zoomHold = 1f;        // текущий множитель плана, сглаженный
        private static float _zoomHoldRequest = 1f;

        private static bool Enabled => !Main.dedServ && SoAClientConfig.Instance.CinematicCamera;

        public static void Focus(Vector2 worldTarget, int durationTicks = 120, int easeTicks = 40)
        {
            if (!Enabled)
                return;
            _target = worldTarget;
            _duration = durationTicks;
            _ease = Math.Max(1, easeTicks);
            _timer = 0;
            _trackNpc = -1;
        }

        // Вариант с привязкой к NPC: камера следует за боссом, пока тот жив
        public static void Focus(NPC npc, int durationTicks = 120, int easeTicks = 40)
        {
            if (!Enabled)
                return;
            Focus(npc.Center, durationTicks, easeTicks);
            _trackNpc = npc.whoAmI;
            _trackNpcType = npc.type;
        }

        // Камера тянется к point с весом weight (0 — за игроком, 1 — на точке, но не дальше
        // FrameMaxShift от игрока). Звать каждый тик, пока нужно; при нескольких запросах
        // за тик побеждает самый сильный. maxShiftY — свой предел по вертикали (доля экрана)
        // для высоких сцен: король на гребне волны выше обычного кадра
        public static void Frame(Vector2 point, float weight, float maxShiftY = FrameMaxShiftY)
        {
            if (!Enabled || weight <= _frameRequest)
                return;
            _frameRequest = weight;
            _frameRequestPoint = point;
            _frameRequestMaxY = maxShiftY;
        }

        // Игрока перенесло на shift: точки едут с ним, иначе камеру рвануло бы к старому месту
        public static void Carry(Vector2 shift)
        {
            _framePoint += shift;
            _target += shift;
        }

        // Короткий наезд: amount — доля зума (0.03 = +3%), гаснет сам
        public static void ZoomPunch(float amount)
        {
            if (!Enabled)
                return;
            _zoomPunch = Math.Min(ZoomPunchCap, Math.Max(_zoomPunch, amount));
        }

        // Удержание плана на этот тик: >1 — крупнее, <1 — общий план. Звать каждый тик.
        // Общий план упирается в зум игрока: дальше 100% Террария мир не дорисовывает
        public static void HoldZoom(float factor)
        {
            if (!Enabled)
                return;
            _zoomHoldRequest = factor;
        }

        public override void PostUpdateEverything()
        {
            if (Main.dedServ)
                return;

            // Часы плана — по тикам: кадров на быстром экране больше, и на паузе они тоже идут
            if (_duration > 0 && ++_timer >= _duration)
                _duration = 0;

            // Кадра не было — точка встаёт сразу на место. Проверять до разгона веса: иначе камера
            // несколько тиков тянется к старой точке (прошлый бой или угол мира) — рывок на появлении
            bool fresh = _frameWeight < 0.01f;
            _frameWeight = MathHelper.Lerp(_frameWeight, _frameRequest, FrameEase);
            if (_frameRequest > 0f)
                _framePoint = fresh ? _frameRequestPoint : Vector2.Lerp(_framePoint, _frameRequestPoint, 0.2f);
            _frameMaxY = MathHelper.Lerp(_frameMaxY, _frameRequest > 0f ? _frameRequestMaxY : FrameMaxShiftY, FrameEase);
            _frameRequest = 0f;
            _frameRequestMaxY = FrameMaxShiftY;

            _zoomHold = MathHelper.Lerp(_zoomHold, _zoomHoldRequest, ZoomHoldEase);
            _zoomHoldRequest = 1f;
            _zoomPunch *= ZoomPunchDecay;
        }

        public override void OnWorldUnload()
        {
            _duration = 0;
            _frameWeight = _frameRequest = 0f;
            _frameMaxY = _frameRequestMaxY = FrameMaxShiftY;
            _zoomPunch = 0f;
            _zoomHold = _zoomHoldRequest = 1f;
        }

        public override void ModifyTransformMatrix(ref SpriteViewMatrix transform)
        {
            float factor = _zoomHold * (1f + _zoomPunch);
            if (Math.Abs(factor - 1f) < 0.0005f || !Enabled)
                return;
            // Меньше 100% не опускаемся: за краем экрана тайлы не рисуются, будет чёрная рамка
            float zoom = Math.Max(transform.Zoom.X * factor, Main.ForcedMinimumZoom);
            transform.Zoom = new Vector2(zoom);
        }

        public override void ModifyScreenPosition()
        {
            if (!Enabled)
                return;

            Vector2 half = new Vector2(Main.screenWidth, Main.screenHeight) / 2f;

            if (_frameWeight > 0.002f)
            {
                Vector2 center = Main.screenPosition + half;
                Vector2 shift = (_framePoint - center) * _frameWeight;
                shift.X = MathHelper.Clamp(shift.X, -Main.screenWidth * FrameMaxShiftX, Main.screenWidth * FrameMaxShiftX);
                shift.Y = MathHelper.Clamp(shift.Y, -Main.screenHeight * _frameMaxY, Main.screenHeight * _frameMaxY);
                Vector2 framed = Main.screenPosition + shift;
                // Бой у океана — это бой у края мира: дальше ванильной рамки камеру не пускаем
                framed.X = MathHelper.Clamp(framed.X, Main.leftWorld + 656f, Main.rightWorld - Main.screenWidth - 656f);
                framed.Y = MathHelper.Clamp(framed.Y, Main.topWorld + 656f, Main.bottomWorld - Main.screenHeight - 656f);
                Main.screenPosition = framed;
            }

            if (_duration <= 0)
                return;

            if (_trackNpc >= 0)
            {
                NPC npc = Main.npc[_trackNpc];
                if (npc.active && npc.type == _trackNpcType)
                    _target = npc.Center;
                else
                    _trackNpc = -1;
            }

            float weight;
            if (_timer < _ease)
                weight = MathHelper.SmoothStep(0f, 1f, _timer / (float)_ease);
            else if (_timer > _duration - _ease)
                weight = MathHelper.SmoothStep(0f, 1f, (_duration - _timer) / (float)_ease);
            else
                weight = 1f;

            Vector2 desired = _target - half;
            Vector2 pos = Vector2.Lerp(Main.screenPosition, desired, weight);

            pos.X = MathHelper.Clamp(pos.X, 16f, Main.maxTilesX * 16f - Main.screenWidth - 16f);
            pos.Y = MathHelper.Clamp(pos.Y, 16f, Main.maxTilesY * 16f - Main.screenHeight - 16f);
            Main.screenPosition = pos;
        }
    }
}
