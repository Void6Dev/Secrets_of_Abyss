using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.GameContent;
using Terraria.Localization;
using Terraria.ModLoader;
using Terraria.UI;
using SoADev.Common.Graphics.Atmosphere;
using SoADev.Common.Systems.Verses;
using SoADev.Common.Utils;

namespace SoADev.Common.Graphics
{
    // Алтарь Чёрного леса ответил на куплет. Стража второй печати в моде ещё нет, и вместо него — сцена:
    // гаснет свет, из темноты в экран бросается змей, на чёрном остаётся «Work in progress». Урона нет.
    // Идёт у каждого, кто рядом с алтарём, когда куплет спет; потом её повторяет ПКМ по алтарю.
    // Появится страж — этот файл и DeepBeast.Scare.cs не нужны
    public class AltarScare : ModSystem
    {
        private const float RangePx = 60f * 16f;

        // Такты сцены
        private const int DarkAt = 40, DarkTicks = 60;
        private const int StrikeAt = 190, StrikeTicks = 11, SnapAt = StrikeAt + 30, SnapTicks = 3;
        private const int TextAt = SnapAt + 50, TextTicks = 24, FadeAt = TextAt + 170, EndAt = FadeAt + 60;
        private static readonly int[] HeartAt = { 104, 138 };

        // Бросок: из глубины сбоку — к середине экрана
        private const float HeadReach = 84f, HeadRise = 40f;    // от шеи до середины раскрытой головы, px
        private const float FromX = 1500f, FromY = -170f, FromZ = 1100f, NearZ = -400f;
        private const float ZoomFrom = 0.8f, ZoomNear = 2.9f, ZoomPush = 0.8f;
        private const int PathSteps = 6;
        private const float ShakePx = 14f;

        private const float TextScale = 1f;
        private static readonly Color TextColor = new(170, 205, 205);

        private static readonly SoundStyle Heart = new("SoADev/Assets/Sounds/Tide/Heartbeat") { Volume = 0.8f, Pitch = -0.15f };
        private static readonly SoundStyle Roar = new("SoADev/Assets/Sounds/Tide/SeaBeastHunt") { Volume = 1f, MaxInstances = 1 };
        private static readonly SoundStyle Snap = new("SoADev/Assets/Sounds/Tide/SeaBeastBite") { Volume = 1f, MaxInstances = 1 };

        private static int _age = -1;
        private static bool _waiting;
        private static float _side;         // 1 — бросается слева направо

        public static bool Running => _age >= 0;

        internal static void Start()
        {
            if (!Main.dedServ && !Running && Near(Main.LocalPlayer))
                _waiting = true;
        }

        private static bool Near(Player player)
            => player.active && !player.dead && player.WithinRange(VerseSystem.AltarCenter, RangePx);

        private static void Stop()
        {
            _age = -1;
            _waiting = false;
            DeepBeast.Scare = null;
        }

        public override void ClearWorld() => Stop();

        public override void OnWorldUnload() => Stop();

        public override void PostUpdateEverything()
        {
            if (Main.dedServ)
                return;
            Player player = Main.LocalPlayer;
            if (_waiting)
            {
                if (!Near(player))
                    _waiting = false;
                else if (!DeepBeast.Hunting)
                {
                    _waiting = false;
                    _age = 0;
                    _side = -player.direction;
                }
            }
            if (!Running)
                return;
            // Погиб или телепортировался прочь — сцена остаётся у алтаря
            if (!Near(player) || ++_age >= EndAt)
            {
                Stop();
                return;
            }

            // Пока темно, воздух не тратится
            player.breathCD = 0;
            if (Array.IndexOf(HeartAt, _age) >= 0)
                SoundEngine.PlaySound(Heart);
            else if (_age == StrikeAt)
                SoundEngine.PlaySound(Roar);
            else if (_age == SnapAt)
                SoundEngine.PlaySound(Snap);
            MoveBeast();
        }

        // Шея ставится так, чтобы середина экрана пришлась между глазом и пастью
        private static Vector3 PathAt(float u)
        {
            var end = new Vector3(-_side * HeadReach, -HeadRise, NearZ);
            var start = new Vector3(end.X - _side * FromX, end.Y + FromY, FromZ);
            float along = 1f - (1f - u) * (1f - u);
            return new Vector3(MathHelper.Lerp(start.X, end.X, along), MathHelper.Lerp(start.Y, end.Y, along), MathHelper.Lerp(start.Z, end.Z, u));
        }

        private static void MoveBeast()
        {
            if (_age < StrikeAt || _age >= SnapAt + SnapTicks)
            {
                DeepBeast.Scare = null;
                return;
            }
            float from = (_age - StrikeAt) / (float)StrikeTicks, to = from + 1f / StrikeTicks;
            if (DeepBeast.Scare == null)
            {
                Vector3 start = PathAt(0f), ahead = PathAt(0.01f) - start;
                ahead.Normalize();
                DeepBeast.Scare = new DeepBeast.Phantom(VerseSystem.AltarCenter, start, ahead);
            }
            DeepBeast.Phantom beast = DeepBeast.Scare;
            for (int i = 1; i <= PathSteps && from < 1f; i++)
                beast.MoveTo(PathAt(Math.Min(MathHelper.Lerp(from, to, i / (float)PathSteps), 1f)));
            beast.Jaw = _age < SnapAt ? MathHelper.Clamp(0.25f + from, 0f, 1f) : 1f - (_age - SnapAt + 1f) / SnapTicks;
            beast.Tilt = from < 1f ? 0f : 0.05f * MathF.Sin(_age * 1.9f);
        }

        // Последним слоем: темнота закрывает и мир, и интерфейс. Под паузой её нет, иначе не видно меню
        public override void ModifyInterfaceLayers(List<GameInterfaceLayer> layers)
        {
            if (Running && !Main.gamePaused)
                layers.Add(new LegacyGameInterfaceLayer("SoADev: Altar Scare", Draw, InterfaceScaleType.None));
        }

        private static bool Draw()
        {
            SpriteBatch sb = Main.spriteBatch;
            var screen = new Vector2(Main.screenWidth, Main.screenHeight);
            float dark = _age < FadeAt ? SoAEasing.SmoothStep(MathHelper.Clamp((_age - DarkAt) / (float)DarkTicks, 0f, 1f))
                : 1f - SoAEasing.SmoothStep((_age - FadeAt) / (float)(EndAt - FadeAt));
            sb.Draw(TextureAssets.MagicPixel.Value, new Rectangle(0, 0, Main.screenWidth, Main.screenHeight), Color.Black * dark);

            if (_age >= StrikeAt && _age < SnapAt + SnapTicks)
            {
                float rush = Math.Min((_age - StrikeAt) / (float)StrikeTicks, 1f), held = Math.Max(_age - StrikeAt - StrikeTicks, 0f) / (SnapAt - StrikeAt - StrikeTicks);
                float fit = Math.Max(screen.X / 1920f, screen.Y / 1080f);
                float zoom = (MathHelper.Lerp(ZoomFrom, ZoomNear, rush * rush) + ZoomPush * held) * fit;
                Vector2 shake = rush < 1f ? Vector2.Zero : new Vector2(MathF.Sin(_age * 2.7f), MathF.Cos(_age * 3.4f)) * ShakePx * fit;
                DeepBeast.DrawScare(sb, screen / 2f + shake, zoom);
            }

            float shown = MathHelper.Clamp((_age - TextAt) / (float)TextTicks, 0f, 1f) * dark;
            if (shown > 0f)
            {
                DynamicSpriteFont font = FontAssets.DeathText.Value;
                string text = Language.GetTextValue("Mods.SoADev.Misc.WorkInProgress");
                sb.DrawString(font, text, screen / 2f, TextColor * shown, 0f, font.MeasureString(text) / 2f, TextScale, SpriteEffects.None, 0f);
            }
            return true;
        }
    }
}
