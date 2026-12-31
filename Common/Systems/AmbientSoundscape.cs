using System;
using Microsoft.Xna.Framework;
using ReLogic.Utilities;
using Terraria;
using Terraria.Audio;
using Terraria.ModLoader;
using SoADev.Common.Graphics.Atmosphere;
using SoADev.Common.Systems.BlackForest;
using SoADev.Common.Systems.JungleLake;
using SoADev.Common.Systems.Tide;
using SoADev.Content.Biomes;

namespace SoADev.Common.Systems
{
    // Звуковой фон мест мода. Фоновые петли (Bed) не включаются и не выключаются, а всё время
    // плавно идут к своей целевой громкости: день перетекает в ночь, берег — в глубину.
    // Разовые звуки звучат в случайных точках вокруг игрока и панорамируются.
    //   Болото у деревни: птицы и насекомые днём, влажная ночь джунглей, плеск у свай, лягушки.
    //   Ничей берег: прибой у берега, тёмный гул в глубине, гул Бездны и далёкий рёв снизу.
    //   Чёрный лес: свой низкий гул, скрип стволов, изредка голоса издалека.
    // Громкость — ванильный ползунок «Окружение» (SoundType.Ambient). Только клиент.
    // Исходники и сборка: Docs/art_refs/audio/make_ambience.py, лес — make_forest.py
    public class AmbientSoundscape : ModSystem
    {
        private sealed class Bed
        {
            private const float FadePerTick = 1f / 90f;     // полный переход ~1.5 с

            private readonly SoundStyle _style;
            private readonly float _volume;
            private SlotId _slot = SlotId.Invalid;
            private float _level;

            // pitch < 0 — ниже и медленнее: звук отходит на задний план и не спорит с игрой
            public Bed(string path, float volume, float pitch)
            {
                // Прибой и шторм — один файл: с пределом в одну копию они глушили бы друг друга
                _style = new SoundStyle(path) { IsLooped = true, Type = SoundType.Ambient, Pitch = pitch, MaxInstances = 0 };
                _volume = volume;
            }

            public void Update(float target)
            {
                target = MathHelper.Clamp(target, 0f, 1f);
                _level = _level < target ? Math.Min(_level + FadePerTick, target) : Math.Max(_level - FadePerTick, target);

                bool playing = SoundEngine.TryGetActiveSound(_slot, out _);
                if (_level > 0.001f && !playing)
                    _slot = SoundEngine.PlaySound(_style, null, KeepAlive);
            }

            // Громкость ставится здесь: колбэк зовёт сам звук каждый кадр
            private bool KeepAlive(ActiveSound sound)
            {
                sound.Volume = _level * _volume;
                return _level > 0.001f && !Main.gameMenu;
            }

            public void Stop()
            {
                _level = 0f;
                if (SoundEngine.TryGetActiveSound(_slot, out ActiveSound sound))
                    sound.Stop();
                _slot = SlotId.Invalid;
            }
        }

        private const string Path = "SoADev/Assets/Sounds/";

        private static Bed _swampDay, _swampNight, _swampWater;
        private static Bed _tideWaves, _tideStorm, _tideForest, _tideDeep, _tideAbyss;
        private static Bed[] _beds;

        private static readonly SoundStyle Frog = new(Path + "Swamp/Frog")
        {
            Type = SoundType.Ambient, Volume = 0.4f, Pitch = -0.35f, PitchVariance = 0.3f, MaxInstances = 3,
        };

        private static readonly SoundStyle SeaBeast = new(Path + "Tide/SeaBeastDistant")
        {
            Type = SoundType.Ambient, Volume = 0.6f, Pitch = -0.2f, PitchVariance = 0.15f, MaxInstances = 1,
        };

        private static readonly SoundStyle ForestCreak = new(Path + "Tide/ForestCreak", 5)
        {
            Type = SoundType.Ambient, Volume = 0.45f, Pitch = -0.35f, PitchVariance = 0.17f, MaxInstances = 1,
        };

        private static readonly SoundStyle ForestWhale = new(Path + "Tide/ForestWhale", 5)
        {
            Type = SoundType.Ambient, Volume = 0.5f, Pitch = -0.35f, PitchVariance = 0.17f, MaxInstances = 1,
        };

        private static readonly SoundStyle ForestGroan = new(Path + "Tide/ForestGroan")
        {
            Type = SoundType.Ambient, Volume = 0.5f, Pitch = -0.35f, PitchVariance = 0.1f, MaxInstances = 1,
        };

        // Болото
        private const float WaterNearTiles = 12f;           // у самой воды плеск в полную силу
        private const float WaterFadeTiles = 30f;           // дальше стихает за столько тайлов
        private const float RainHushesBirds = 0.6f;         // в дождь птицы примолкают
        private const int FrogNightTicks = 240;             // средняя пауза между кваками ночью
        private const int FrogDayTicks = 1500;              // и днём
        private const float FrogRangeTiles = 45f;

        // Ничей берег
        private const float SurfFarTiles = 40f;             // выше воды на столько тайлов прибой гаснет
        private const float UnderwaterSurf = 0.35f;         // под водой прибой слышен глухо
        private const float DreadHush = 1f;                 // рядом чудовище — море смолкает совсем
        private const int BeastMinTicks = 60 * 70;
        private const int BeastMaxTicks = 60 * 160;

        // Чёрный лес: чаще всего скрип, голос — в среднем раз в две-три минуты и никогда два подряд
        private const int ForestMinTicks = 60 * 20;
        private const int ForestMaxTicks = 60 * 55;
        private const float ForestVoiceChance = 0.35f;
        private const float ForestGroanShare = 0.33f;       // доля стонов среди голосов, остальное — кит

        private static int _frogTimer;
        private static int _beastTimer;
        private static int _forestTimer;
        private static bool _forestVoiced;

        public override void Load()
        {
            if (Main.dedServ)
                return;

            _swampDay = new Bed(Path + "Swamp/SwampDay", 0.5f, -0.3f);
            _swampNight = new Bed(Path + "Swamp/SwampNight", 0.55f, -0.3f);
            _swampWater = new Bed(Path + "Swamp/SwampWater", 0.45f, -0.25f);
            _tideWaves = new Bed(Path + "Tide/TideWaves", 0.55f, -0.25f);
            _tideStorm = new Bed(Path + "Tide/TideWaves", 0.8f, -0.6f);
            _tideForest = new Bed(Path + "Tide/ForestDeep", 0.45f, -0.15f);
            _tideDeep = new Bed(Path + "Tide/TideDeep", 0.45f, -0.15f);
            _tideAbyss = new Bed(Path + "Tide/TideAbyss", 0.5f, -0.15f);
            _beds = new[] { _swampDay, _swampNight, _swampWater, _tideWaves, _tideStorm, _tideForest, _tideDeep, _tideAbyss };
        }

        public override void Unload()
        {
            _beds = null;
        }

        public override void OnWorldUnload()
        {
            if (_beds == null)
                return;
            foreach (Bed bed in _beds)
                bed.Stop();
        }

        public override void PostUpdateEverything()
        {
            if (Main.dedServ || _beds == null)
                return;

            Player player = Main.LocalPlayer;
            if (!player.active)
                return;

            UpdateSwamp(player);
            UpdateTide(player);
        }

        private static void UpdateSwamp(Player player)
        {
            // Под землёй и под водой болота не слышно
            float presence = JungleLakeWorldData.Exists ? SwampAtmosphere.Presence * SwampAtmosphere.AboveWater : 0f;
            float day = MathHelper.SmoothStep(0f, 1f, MathHelper.Clamp((SwampAtmosphere.Daylight - 0.35f) / 0.45f, 0f, 1f));

            // Затишье (AmbientMoments): насекомые и птицы смолкают, вода плещет как прежде
            float hush = AmbientMoments.SwampHush;
            _swampDay.Update(presence * day * (1f - RainHushesBirds * SwampAtmosphere.Rain) * hush);
            _swampNight.Update(presence * (1f - day) * hush);
            _swampWater.Update(presence * NearLake(player));

            if (presence > 0.5f && hush > 0.95f && !Main.gamePaused && --_frogTimer <= 0)
            {
                int mean = (int)MathHelper.Lerp(FrogNightTicks, FrogDayTicks, day);
                _frogTimer = Main.rand.Next(mean / 2, mean * 3 / 2);
                PlayFrog(player);
            }
        }

        // 1 у зеркала озера, 0 далеко от него вбок или вверх
        private static float NearLake(Player player)
        {
            Point tile = player.Center.ToTileCoordinates();
            int left = JungleLakeWorldData.LeftX, right = JungleLakeWorldData.RightX;
            float aside = tile.X < left ? left - tile.X : tile.X > right ? tile.X - right : 0f;
            float above = Math.Max(0f, JungleLakeWorldData.WaterTopY - tile.Y);
            float distance = MathF.Sqrt(aside * aside + above * above);
            return 1f - MathHelper.Clamp((distance - WaterNearTiles) / WaterFadeTiles, 0f, 1f);
        }

        // Лягушка квакает у воды где-то рядом — слева или справа, ближе или дальше
        private static void PlayFrog(Player player)
        {
            int x = (int)(player.Center.X / 16f + Main.rand.NextFloat(-FrogRangeTiles, FrogRangeTiles));
            if (x < JungleLakeWorldData.LeftX - 20 || x > JungleLakeWorldData.RightX + 20)
                return;

            Vector2 at = new(x * 16f, SwampSurface.At(x) * 16f - 8f);
            SoundEngine.PlaySound(Frog, at);
        }

        private static void UpdateTide(Player player)
        {
            float presence = TideAtmosphere.Presence * (1f - DreadHush * DeepBeast.Dread);
            float submerged = TideAtmosphere.Submersion;
            float depth = TideAtmosphere.DepthLevel;

            // Прибой: у берега и в верхней зоне; в глубине и высоко над водой его нет
            float aboveWater = NobodysShoreWorldData.WaterTopY - player.Center.Y / 16f;
            float surfNear = 1f - MathHelper.Clamp(aboveWater / SurfFarTiles, 0f, 1f);
            float shallow = 1f - MathHelper.SmoothStep(0f, 1f, MathHelper.Clamp((depth - 0.2f) / 0.5f, 0f, 1f));
            float surf = presence * surfNear * shallow * MathHelper.Lerp(1f, UnderwaterSurf, submerged);
            _tideWaves.Update(surf);
            _tideStorm.Update(surf * TideStorm.Strength);   // в шторм поверх — тот же прибой, низкий и тяжёлый

            // Гул леса встаёт сразу на входе во II зону — вместе с тем, как затихает музыка
            // (TideAtmosphere.MusicHushed). Глубже, в Городе и Разломе, — тёмный гул, в Бездне — свой
            float forest = Band(depth, 0.8f, 1.3f) * (1f - Band(depth, 1.8f, 2.2f));
            float deep = Band(depth, 1.8f, 2.2f) * (1f - Band(depth, 3.6f, 4.4f));
            float abyss = Band(depth, 3.4f, 4.4f);
            _tideForest.Update(presence * submerged * forest);
            _tideDeep.Update(presence * submerged * deep);
            _tideAbyss.Update(presence * submerged * abyss);

            UpdateForest(player, presence * submerged * forest);

            // Рёв откуда-то снизу: редко, только в Разломе и Бездне
            if (presence * submerged * abyss > 0.5f && !Main.gamePaused)
            {
                if (_beastTimer <= 0)
                    _beastTimer = Main.rand.Next(BeastMinTicks / 2, BeastMaxTicks);
                else if (--_beastTimer == 0)
                {
                    Vector2 below = player.Center + new Vector2(Main.rand.NextFloat(-500f, 500f), Main.rand.NextFloat(500f, 800f));
                    SoundEngine.PlaySound(SeaBeast, below);
                }
            }
        }

        private static void UpdateForest(Player player, float level)
        {
            if (level < 0.5f || Main.gamePaused)
                return;
            // Рядом змей, мимо идёт гигант или это логово — там свои звуки, лес их не перебивает
            if (DeepBeast.Dread > 0f || ForestGiants.Active || BlackForestSystem.InLair(player.Center))
                return;

            if (_forestTimer <= 0)
                _forestTimer = Main.rand.Next(ForestMinTicks, ForestMaxTicks);
            else if (--_forestTimer == 0)
            {
                _forestVoiced = !_forestVoiced && Main.rand.NextFloat() < ForestVoiceChance;
                float side = Main.rand.NextBool() ? 1f : -1f;
                if (!_forestVoiced)
                    SoundEngine.PlaySound(ForestCreak, player.Center + new Vector2(side * Main.rand.NextFloat(250f, 650f), Main.rand.NextFloat(-250f, 250f)));
                else
                    SoundEngine.PlaySound(Main.rand.NextFloat() < ForestGroanShare ? ForestGroan : ForestWhale,
                        player.Center + new Vector2(side * Main.rand.NextFloat(700f, 1000f), Main.rand.NextFloat(-100f, 300f)));
            }
        }

        private static float Band(float value, float from, float to)
            => MathHelper.SmoothStep(0f, 1f, MathHelper.Clamp((value - from) / (to - from), 0f, 1f));
    }
}
