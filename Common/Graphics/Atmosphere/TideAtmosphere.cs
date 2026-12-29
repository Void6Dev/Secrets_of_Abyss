using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Audio;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Utils;
using SoADev.Content.Biomes;

namespace SoADev.Common.Graphics.Atmosphere
{
    // Настроение воды в данной зоне. Значения — для середины зоны, между серединами
    // соседних зон профиль смешивается по непрерывной глубине
    public struct TideAtmosphereProfile
    {
        public Vector3 Tint;            // оттенок толщи воды, 0..1
        public float TintStrength;      // насколько сильно кадр уходит в оттенок
        public float Vignette;          // затемнение краёв, 0..1
        public float Warp;              // колыхание картинки, px экрана
        public float SnowDensity;       // морской снег, штук на экран 1920x1080
        public float PlanktonDensity;   // светящийся планктон
        public float EyeDensity;        // пары «глаз» в темноте
        public float VentRate;          // шанс за тик найти новый источник пузырей

        public static TideAtmosphereProfile Lerp(in TideAtmosphereProfile a, in TideAtmosphereProfile b, float t)
        {
            return new TideAtmosphereProfile
            {
                Tint = Vector3.Lerp(a.Tint, b.Tint, t),
                TintStrength = MathHelper.Lerp(a.TintStrength, b.TintStrength, t),
                Vignette = MathHelper.Lerp(a.Vignette, b.Vignette, t),
                Warp = MathHelper.Lerp(a.Warp, b.Warp, t),
                SnowDensity = MathHelper.Lerp(a.SnowDensity, b.SnowDensity, t),
                PlanktonDensity = MathHelper.Lerp(a.PlanktonDensity, b.PlanktonDensity, t),
                EyeDensity = MathHelper.Lerp(a.EyeDensity, b.EyeDensity, t),
                VentRate = MathHelper.Lerp(a.VentRate, b.VentRate, t),
            };
        }
    }

    // Атмосфера Ничьего берега по глубине игрока. Сама ничего не рисует: считает сглаженное
    // состояние, которое читают экранный фильтр (TideUnderwaterFx) и частицы (TideAmbience).
    //
    // Глубина по концепту передаётся не общей темнотой (сумрак над биомом убран намеренно),
    // а оттенком, виньеткой по краям, светом с поверхности и тем, что плавает в воде.
    //
    // Только клиент, только локальный игрок: всё выводится из позиции и синхронных
    // обмеров биома, по сети ничего не шлётся
    public class TideAtmosphere : ModSystem
    {
        private static readonly TideAtmosphereProfile[] ZoneProfiles =
        {
            // I. Затопленный порт: бирюза, свет сверху, почти чисто
            new() { Tint = new Vector3(0.27f, 0.74f, 0.78f), TintStrength = 0.20f, Vignette = 0.14f, Warp = 1.2f,
                SnowDensity = 45f, PlanktonDensity = 4f, EyeDensity = 0f, VentRate = 0.020f },
            // II. Чёрный лес: сине-фиолетовая толща, биолюминесценция
            new() { Tint = new Vector3(0.28f, 0.34f, 0.72f), TintStrength = 0.36f, Vignette = 0.28f, Warp = 1.0f,
                SnowDensity = 80f, PlanktonDensity = 70f, EyeDensity = 0f, VentRate = 0.015f },
            // III. Погружённый город: холодная серая синева, планктон редеет
            new() { Tint = new Vector3(0.34f, 0.40f, 0.62f), TintStrength = 0.40f, Vignette = 0.34f, Warp = 0.8f,
                SnowDensity = 70f, PlanktonDensity = 22f, EyeDensity = 0f, VentRate = 0.010f },
            // IV. Разлом: биолюминесценцию сменяют красные точки
            new() { Tint = new Vector3(0.46f, 0.24f, 0.32f), TintStrength = 0.42f, Vignette = 0.42f, Warp = 0.6f,
                SnowDensity = 40f, PlanktonDensity = 4f, EyeDensity = 10f, VentRate = 0.006f },
            // V. Бездна: пусто. Почти ничего не плавает — пустота читается как масштаб
            new() { Tint = new Vector3(0.16f, 0.17f, 0.32f), TintStrength = 0.48f, Vignette = 0.50f, Warp = 0.5f,
                SnowDensity = 10f, PlanktonDensity = 0f, EyeDensity = 1.5f, VentRate = 0.001f },
        };

        private const float PresenceFadePerTick = 0.025f;   // вход/выход из биома, ~40 тиков
        private const float SubmergeFadePerTick = 0.06f;    // нырок/всплытие, ~16 тиков
        private const float DepthFollowRate = 0.04f;        // доля разрыва глубины за тик
        private const float HeadOffsetPx = 12f;             // голова игрока от центра

        // 0..1: игрок в биоме
        public static float Presence { get; private set; }

        // 0..1: голова под водой — оттенок, виньетка и колыхание кадра
        public static float Submersion { get; private set; }

        // Непрерывная глубина игрока 0..5 (см. DepthLevelAt), сглаженная
        public static float DepthLevel { get; private set; }

        // Профиль на текущей глубине
        public static TideAtmosphereProfile Profile { get; private set; } = ZoneProfiles[0];

        public static bool IsActive => Presence > 0.001f;

        // С Чёрного леса и глубже музыка биома уходит, остаётся только звук глубины.
        // Порог с запасом: на границе зон музыка не дёргается.
        // Гасим сами: ваниль на «тишине» (музыка 0) обрывает трек сразу, без затухания. Пока
        // MusicLevel > 0, биом держит свой трек, а громкость его прижимается сверху (ClampTideMusic);
        // тишину биом просит, только когда трек уже беззвучен
        public static bool MusicHushed { get; private set; }
        public static float MusicLevel { get; private set; } = 1f;
        public static bool MusicSilent => MusicLevel <= 0f;
        private const float HushDepth = 1.0f;       // вход во II зону
        private const float UnhushDepth = 0.8f;     // назад — уже в верхней зоне
        private const float MusicFadePerTick = 1f / 240f;   // ~4 с
        private static int _tideMusicSlot;

        public override void Load()
        {
            if (!Main.dedServ)
                On_Main.UpdateAudio += ClampTideMusic;
        }

        public override void PostSetupContent()
        {
            _tideMusicSlot = MusicLoader.GetMusicSlot(Mod, NobodysShoreBiome.MusicPath);
        }

        // musicFade трека — его громкость в этом кадре; ваниль поднимает её на 0.005 за тик,
        // мы каждый тик прижимаем обратно к своему уровню
        private static void ClampTideMusic(On_Main.orig_UpdateAudio orig, Main self)
        {
            if (MusicLevel < 1f && !Main.gameMenu && _tideMusicSlot > 0 && _tideMusicSlot < Main.musicFade.Length)
                Main.musicFade[_tideMusicSlot] = Math.Min(Main.musicFade[_tideMusicSlot], MusicLevel);

            // Охотится чудовище — смолкает любая музыка, какая бы ни играла
            float hush = 1f - DeepBeast.Hush, calm = 1f - DeepBeast.Dread;
            if (hush < 1f && !Main.gameMenu)
            {
                for (int i = 0; i < Main.musicFade.Length; i++)
                    Main.musicFade[i] = Math.Min(Main.musicFade[i], IsWeatherTrack(i) ? calm : hush);
            }

            // Ветер и дождь у ванили — тоже треки, но на громкости окружения: на нуле она их честно останавливает
            float ambient = Main.ambientVolume;
            if (!Main.gameMenu)
                Main.ambientVolume = calm < 0.02f ? 0f : ambient * calm;
            try
            {
                orig(self);
            }
            finally
            {
                Main.ambientVolume = ambient;
            }
            SilenceMusic(Main.gameMenu ? 1f : hush, calm);
        }

        // Громкость 0 у ванили — ещё не тишина: её кривая (ReMapVolumeToMatchXact) кончается на −37 дБ, и в
        // полной тишине охоты трек слышно. Свои треки дожимаем до настоящего нуля напрямую, ванильные
        // (они идут через XACT) на нуле останавливаем, а задержка повтора не даёт им начаться заново.
        // Общую громкость движка (AudioEngine.GetCategory) не трогать: она копится, и после охоты вся
        // ванильная музыка играла вчетверо громче, с хрипом
        private const float SilentLevel = 0.02f;
        private const int WindTrack = 45;

        private static bool IsWeatherTrack(int i) => i is MusicID.RainSoundEffect or WindTrack;

        private static void SilenceMusic(float level, float weather)
        {
            if (level >= 1f || Main.audioSystem is not LegacyAudioSystem audio)
                return;

            bool silent = level < SilentLevel;
            if (silent)
                audio.MusicReplayDelay = Math.Max(audio.MusicReplayDelay, 2);
            for (int i = 1; i < Math.Min(audio.AudioTracks.Length, Main.musicFade.Length); i++)
            {
                IAudioTrack track = audio.AudioTracks[i];
                if (track is not { IsPlaying: true })
                    continue;
                if (track is ASoundEffectBasedAudioTrack)
                {
                    float volume = Main.musicFade[i] * Main.musicVolume;
                    if (!MusicID.Sets.SkipsVolumeRemap[i])
                        volume = MathF.Pow(10f, (31f * volume - 36.94f) / 20f);
                    track.SetVariable("VolumeDirect", volume * level);
                }
                else if (silent && !(IsWeatherTrack(i) && weather >= SilentLevel))
                    track.Stop(AudioStopOptions.Immediate);
            }
        }

        public override void OnWorldUnload()
        {
            Presence = 0f;
            Submersion = 0f;
            MusicHushed = false;
            MusicLevel = 1f;
            DepthLevel = 0f;
            Profile = ZoneProfiles[0];
        }

        public override void PostUpdateEverything()
        {
            if (Main.dedServ)
                return;

            Player player = Main.LocalPlayer;
            // Погибшего в пасти вода не отпускает, пока чудовище не уплывёт: кадр не светлеет у него на глазах
            bool inBiome = player.active && (!player.dead || DeepBeast.Active) && player.InModBiome<NobodysShoreBiome>();
            Vector2 head = player.Center - new Vector2(0f, HeadOffsetPx * player.gravDir);
            bool submerged = inBiome && SoACombat.IsInWater(head);

            Presence = Approach(Presence, inBiome ? 1f : 0f, PresenceFadePerTick);
            Submersion = Approach(Submersion, submerged ? 1f : 0f, SubmergeFadePerTick);

            Point tile = player.Center.ToTileCoordinates();
            float targetDepth = NobodysShoreWorldData.DepthLevelAt(tile.X, tile.Y);
            if (targetDepth >= 0f)
                DepthLevel += (targetDepth - DepthLevel) * DepthFollowRate;

            Profile = SampleProfile(DepthLevel);

            if (!inBiome)
                MusicHushed = false;
            else if (DepthLevel >= HushDepth)
                MusicHushed = true;
            else if (DepthLevel < UnhushDepth)
                MusicHushed = false;

            // Вне биома трек и так уходит ванильным затуханием — отпускаем сразу
            MusicLevel = inBiome ? Approach(MusicLevel, MusicHushed ? 0f : 1f, MusicFadePerTick) : 1f;
        }

        // Середина зоны N (0-based) лежит на глубине N + 0.5
        private static TideAtmosphereProfile SampleProfile(float depthLevel)
        {
            float position = Math.Clamp(depthLevel - 0.5f, 0f, ZoneProfiles.Length - 1);
            int lower = Math.Min((int)position, ZoneProfiles.Length - 2);
            float t = MathHelper.SmoothStep(0f, 1f, position - lower);
            return TideAtmosphereProfile.Lerp(ZoneProfiles[lower], ZoneProfiles[lower + 1], t);
        }

        private static float Approach(float value, float target, float step)
            => value < target ? Math.Min(value + step, target) : Math.Max(value - step, target);
    }
}
