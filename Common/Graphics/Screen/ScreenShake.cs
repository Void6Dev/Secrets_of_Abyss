using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Graphics.CameraModifiers;
using SoADev.Common.Config;

namespace SoADev.Common.Graphics
{
    // Единственный вход для тряски экрана в моде: игрок может выключить её в настройках
    // (SoAClientConfig.ScreenShake). Новую тряску добавлять только через Punch
    public static class ScreenShake
    {
        public static void Punch(Vector2 startPosition, Vector2 direction, float strength,
            float vibrationCyclesPerSecond, int frames, float distanceFalloff = -1f, string uniqueIdentity = null)
        {
            if (Main.dedServ || !SoAClientConfig.Instance.ScreenShake)
                return;

            Main.instance.CameraModifiers.Add(new TickPunch(startPosition, direction, strength,
                vibrationCyclesPerSecond, frames, distanceFalloff, uniqueIdentity));
        }

        // Тот же толчок, что ванильный PunchCameraModifier, но по тактам игры. Ванильный считает кадры: на 144 Гц
        // с FrameSkip Off он пролетает в 2,4 раза быстрее, а под паузой экран продолжает трястись
        private sealed class TickPunch(Vector2 start, Vector2 direction, float strength, float cyclesPerSecond,
            int ticks, float falloff, string identity) : ICameraModifier
        {
            private readonly uint _born = Main.GameUpdateCount;

            public string UniqueIdentity => identity;
            public bool Finished => Age >= ticks;

            private int Age => (int)(Main.GameUpdateCount - _born);

            public void Update(ref CameraInfo camera)
            {
                float swing = MathF.Cos(Age / 60f * cyclesPerSecond * MathHelper.TwoPi);
                float fade = Terraria.Utils.Remap(Age, 0f, ticks, 1f, 0f);
                if (falloff > 0f)
                    fade *= Terraria.Utils.Remap(Vector2.Distance(start, camera.OriginalCameraCenter), 0f, falloff, 1f, 0f);
                camera.CameraPosition += direction * swing * strength * fade;
            }
        }
    }
}
