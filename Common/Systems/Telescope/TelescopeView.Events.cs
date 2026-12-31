using System;
using System.IO;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.GameContent.Events;
using Terraria.ModLoader;

namespace SoADev.Common.Systems.Telescope
{
    // Что бывает на небе не каждый день: затмение, кровавая луна, фонарики, метеорит. События в игре
    // включаются разом, здесь каждое проступает само: _age <= 1 (только прильнул) — уже как есть.
    // Метеорит висит звездой с вечера той ночи, когда ему падать, и за последние 20 секунд до полуночи
    // пролетает за холмы — в тот же час, что и ванильный.
    public partial class TelescopeView
    {
        private const float CoverStep = 1f / 170f;      // чёрный диск наползает на солнце
        private const float TintStep = 1f / 90f, LanternStep = 0.01f;
        private const float SkyRises = 0.35f, SkyFalls = 0.03f;     // молния вспыхивает сразу, темнеет не вдруг
        private const float SkyDims = 0.013f;           // в ногу с диском затмения

        private const double FallsFrom = 15000.0, Lands = 16200.0;  // Main.HandleMeteorFall

        private static Vector3 _sky;                    // Main.ColorOfTheSkies без рывков
        private static Vector3 _moonNow;
        private static float _eclipse, _blood, _his, _lanternShare, _meteorShare;
        private static bool _falls;                     // сегодня упадёт или уже упал

        private static float Toward(float value, bool on, float step)
            => _age <= 1 ? (on ? 1f : 0f) : MathHelper.Clamp(value + (on ? step : -step), 0f, 1f);

        private static void UpdateEvents()
        {
            Vector3 sky = Main.ColorOfTheSkies.ToVector3();
            _sky = _age <= 1 ? sky : new Vector3(Follow(_sky.X, sky.X), Follow(_sky.Y, sky.Y), Follow(_sky.Z, sky.Z));
            _moonNow = _age <= 1 ? MoonTint : Vector3.Lerp(_moonNow, MoonTint, 0.03f);
            _eclipse = Toward(_eclipse, Main.eclipse && Main.dayTime, CoverStep);
            _blood = Toward(_blood, Main.bloodMoon && !Main.dayTime, TintStep);
            _his = Toward(_his, TelescopeSummon.InSky, TintStep);
            _lanternShare = Toward(_lanternShare, LanternNight.LanternsUp, LanternStep);

            if (Main.dayTime || _age <= 1)
                _falls = false;
            if (!Main.dayTime && WorldGen.spawnMeteor && Main.time <= Lands)
                _falls = true;
            _meteorShare = Toward(_meteorShare, _falls, TintStep);

            _windDrift += Main.windSpeedCurrent * 0.5f + 0.02f;
            _rise++;
        }

        private static float Follow(float from, float to) => MathHelper.Lerp(from, to, to > from ? SkyRises : Main.eclipse && _eclipse < 1f ? SkyDims : SkyFalls);

        // ---------- метеорит ----------

        private static float FallShare => Ramp((float)Main.time, (float)FallsFrom, (float)Lands);

        // Сторона неба на ночь: по фазе луны, она у всех одна
        private static float MeteorSide => Main.moonPhase % 2 == 0 ? 1f : -1f;

        private static Vector2 MeteorHangs => new(MeteorSide * 330f, -250f);
        private static Vector2 MeteorLands => new(MeteorSide * -180f, 372f);

        private static void SetMeteor(EffectParameterCollection p)
        {
            bool flies = _falls && Main.time < Lands;
            float share = MathF.Pow(FallShare, 2.2f), grown = Ramp((float)Main.time, 0f, (float)FallsFrom);
            Vector2 way = Vector2.Normalize(MeteorLands - MeteorHangs);
            float radius = MathHelper.Lerp(MathHelper.Lerp(1.6f, 3.4f, grown), 17f, share);
            float tail = MathHelper.Lerp(MathHelper.Lerp(5f, 20f, grown), 150f, MathF.Sqrt(share));
            float seen = _meteorShare * MathHelper.Lerp(StarsShown, 1f, Ease(FallShare));     // под конец он уже ниже туч
            p["uMeteor"]?.SetValue(new Vector4(OnGrid(Vector2.Lerp(MeteorHangs, MeteorLands, share)), flies ? radius : 0f, seen));
            p["uFall"]?.SetValue(new Vector3(way, tail));

            float since = (float)(Main.time - Lands), flash = 0f;
            if (_falls && since >= 0f)
                flash = Ramp(since, -1f, 5f) * MathF.Max(MathF.Exp(-since / 80f), 0.22f * (1f - Ramp(since, 0f, 3000f)));
            p["uFlash"]?.SetValue(new Vector2(MeteorLands.X, flash));
        }

        // ---------- фонарики ----------

        private const int LanternTotal = 560;
        private const float LanternWide = 1120f, LanternTop = -690f, LanternLow = 520f;
        private const int LanternCellW = 88, LanternCellH = 96;

        private struct SkyLantern
        {
            public float X, Up, Speed, Phase;
            public byte Size, Color;                    // Size 0 — ближний
        }

        private static SkyLantern[] _lanterns;
        private static float _windDrift, _rise;

        private static SkyLantern[] Lanterns
        {
            get
            {
                if (_lanterns != null)
                    return _lanterns;
                var rand = new Terraria.Utilities.UnifiedRandom(20261223);
                var lanterns = new SkyLantern[LanternTotal];
                for (int i = 0; i < LanternTotal; i++)      // дальние первыми: ближние лягут поверх
                {
                    byte size = (byte)(i < LanternTotal * 0.62f ? 2 : i < LanternTotal * 0.9f ? 1 : 0);
                    lanterns[i] = new SkyLantern
                    {
                        X = rand.NextFloat(LanternWide * 2f), Up = rand.NextFloat(LanternLow - LanternTop),
                        Speed = (size == 2 ? 0.09f : size == 1 ? 0.16f : 0.27f) * rand.NextFloat(0.8f, 1.25f),
                        Phase = rand.NextFloat(MathHelper.TwoPi), Size = size, Color = (byte)(rand.NextBool(3) ? 1 : 0),
                    };
                }
                return _lanterns = lanterns;
            }
        }

        // Чем ближе фонарик, тем быстрее он уходит из стекла, когда ведёшь трубой
        private static void DrawLanterns(SpriteBatch sb, float alpha)
        {
            alpha *= _lanternShare * (1f - Darkness);
            if (alpha <= 0.01f || !_lanternSheet.IsLoaded)
                return;
            float time = Main.GlobalTimeWrappedHourly;
            foreach (SkyLantern lantern in Lanterns)
            {
                float near = lantern.Size == 2 ? 1f : lantern.Size == 1 ? 1.06f : 1.16f;
                float y = LanternLow - (lantern.Up + _rise * lantern.Speed) % (LanternLow - LanternTop);
                float x = lantern.X + _windDrift * lantern.Speed * 3f + MathF.Sin(_rise * 0.006f + lantern.Phase) * (12f - lantern.Size * 4f);
                x = (x % (LanternWide * 2f) + LanternWide * 2f) % (LanternWide * 2f) - LanternWide;
                Vector2 at = Snapped((new Vector2(x, y) - _look / _zoom * near) * _zoom) + _middle;
                if (Vector2.Distance(at, _middle) > _lens + 24f * _zoom)
                    continue;
                float flicker = 0.90f + 0.10f * MathF.Sin(time * (3.1f + lantern.Phase * 0.3f) + lantern.Phase * 5f);
                var source = new Rectangle(lantern.Size * LanternCellW, lantern.Color * LanternCellH, LanternCellW, LanternCellH);
                Color color = new Color(flicker, flicker, flicker, 1f) * (alpha * (lantern.Size == 2 ? 0.8f : 1f));
                sb.Draw(_lanternSheet.Value, at * 2f, source, color, 0f, new Vector2(LanternCellW, LanternCellH) / 2f, _zoom, SpriteEffects.None, 0f);
            }
        }

        // Что ночью упадёт метеорит, в сетевой игре знает только сервер. Самому клиенту флаг ничего не даёт:
        // в полночь ваниль его просто снимает
        private class MeteorNews : ModSystem
        {
            public override void NetSend(BinaryWriter writer) => writer.Write(WorldGen.spawnMeteor);
            public override void NetReceive(BinaryReader reader) => WorldGen.spawnMeteor = reader.ReadBoolean();
        }
    }
}
