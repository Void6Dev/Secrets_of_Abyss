using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Audio;
using Terraria;
using Terraria.Audio;
using Terraria.ModLoader;
using Cue = SoA.Content.NPCs.Bosses.WandererScore.Cue;

namespace SoA.Content.NPCs.Bosses
{
    // Музыка Пустотного скитальца: одна песня на весь бой, части сменяются вместе с ним.
    //   Road     — дорога: ре минор, 168 ударов в минуту; после мешка возвращается на тон выше;
    //   Sack     — внутри мешка: его мотив в зеркале, 174 удара;
    //   Ascent   — вознесение: 160 ударов, доля — ровно ступень (StepTicks);
    //   Farewell — прощание по тикам сцены (_farewell); доигрывает, когда его уже нет.
    // Как части переходят друг в друга — WandererScore. Здесь — его связь с игрой: что сейчас играть, громкость, пауза.
    public class WandererMusic : ModSystem
    {
        private const int FramesPerTick = WandererScore.Rate / 60;
        private const string Path = "Assets/Music/WandererTheme";
        private const int FarewellTicks = 1400;         // дальше в прощании тишина
        private const float Leave = 0.04f;              // как быстро уходит музыка мира
        private const int RainTrack = 28, WindTrack = 45;
        private const float Quiet = 0.05f;              // совсем в ноль нельзя: замолчавший трек ваниль заводит с начала

        private static int _afterglow;                  // тиков прощанию ещё звучать
        private static float _duck;                     // 0 — в полный голос, 1 — почти тишина
        private static Cue _cue;                        // что играть
        private static uint _cueAt;                     // тик игры, на котором эта часть началась
        private static bool _again;                     // дорога — уже после мешка
        private static WandererScore.Map _map;

        internal static int Slot { get; private set; }

        internal static bool Afterglow => _afterglow > 0;

        // Приглушить свою музыку (чёрная дыра на месте солнца). Звать каждый тик: перестали — сразу снова в полный голос
        internal static void Duck(float share) => _duck = MathHelper.Clamp(share, 0f, 1f);

        // Босс зовёт каждый тик: идёт часть cue, с её начала прошло since тиков; меньше нуля — начнётся через столько
        internal static void Play(Cue cue, float since)
        {
            if (cue == _cue)
                return;
            _again = cue == Cue.Road && _cue is Cue.Sack or Cue.Ascent;
            _cue = cue;
            _cueAt = (uint)(Main.GameUpdateCount - (long)since);
        }

        // Сервер: новый бой. Клиент начинает песню заново, когда прошлая ушла (Conduct)
        internal static void Forget() => _cue = Cue.None;

        private static long Since => (int)(Main.GameUpdateCount - _cueAt) * (long)FramesPerTick;

        // Через сколько тиков начнётся фраза из bars тактов, но не раньше чем через least
        internal static int ToPhrase(int bars, int least)
        {
            long ahead = least * (long)FramesPerTick, left = -1;
            if (!Main.dedServ && Main.curMusic == Slot && (Main.audioSystem as LegacyAudioSystem)?.AudioTracks[Slot] is WandererTrack track)
                left = track.ToPhrase(ahead, bars);
            if (left < 0)
                left = _cue == Cue.None ? 0 : _map.ToPhrase(_cue, _again, Since + ahead, bars);
            return least + (int)Math.Round(left / (double)FramesPerTick);
        }

        // Прощание дозвучит, даже когда босса уже нет. played — сколько тиков оно идёт
        internal static void KeepFarewell(int played) => _afterglow = FarewellTicks - played;

        public override void Load()
        {
            if (!Main.dedServ)
                On_Main.UpdateAudio += Conduct;
        }

        public override void PostSetupContent()
        {
            _map = new WandererScore.Map(Mod.GetFileBytes(Path + ".ogg"));
            if (Main.dedServ)
                return;
            Slot = MusicLoader.GetMusicSlot(Mod, Path);
            if (Main.audioSystem is not LegacyAudioSystem audio)
                return;
            // Игра открыла файл своим проигрывателем: он умеет только петлю. Выгрузит наш она сама, как любой трек мода
            var track = new WandererTrack(Mod.GetFileBytes(Path + ".ogg"));
            audio.AudioTracks[Slot]?.Dispose();
            audio.AudioTracks[Slot] = track;
        }

        public override void Unload() => _map = null;

        public override void OnWorldUnload()
        {
            _afterglow = 0;
            _duck = 0f;
            _cue = Cue.None;
        }

        // До снарядов: кто хочет тишины, попросит о ней в этом же тике
        public override void PreUpdateProjectiles() => _duck = 0f;

        public override void PostUpdateEverything()
        {
            if (_afterglow > 0)
                _afterglow--;
        }

        private static void Conduct(On_Main.orig_UpdateAudio orig, Main self)
        {
            var audio = Main.audioSystem as LegacyAudioSystem;
            var track = audio?.AudioTracks[Slot] as WandererTrack;
            // Игра на паузе — вознесение, прощание и любой переход тоже: иначе доли разойдутся со сценой. Ваниль каждый кадр
            // будит треки, которые слышно, а молчащий запускает с начала — от этого нулевая громкость и задержка
            bool hold = Main.gamePaused && !Main.gameMenu && Main.curMusic == Slot && track is { Timed: true };
            if (hold)
            {
                Main.musicFade[Slot] = 0f;
                audio.MusicReplayDelay = Math.Max(audio.MusicReplayDelay, 3);
            }

            orig(self);

            if (track == null)
                return;
            if (Main.gameMenu || Main.curMusic != Slot)
            {
                if (track.IsStopped)
                    _cue = Cue.None;                    // песня ушла; новый бой начнёт её сначала
                return;
            }
            if (hold && track.IsPlaying)
                track.Pause();
            Main.musicFade[Slot] = MathHelper.Lerp(1f, Quiet, _duck);
            for (int i = 1; i < Main.musicFade.Length; i++)
            {
                if (i != Slot && i is not (RainTrack or WindTrack))
                    Main.musicFade[i] = Math.Max(0f, Main.musicFade[i] - Leave);
            }
        }

        // Песня как трек игры: отдаёт ей звук порциями и вовремя узнаёт о смене части
        private sealed class WandererTrack : ASoundEffectBasedAudioTrack
        {
            private readonly WandererScore _score;

            internal WandererTrack(byte[] ogg)
            {
                _score = new WandererScore(ogg);
                CreateSoundEffect(WandererScore.Rate, AudioChannels.Stereo);
            }

            // Звучит то, что обязано совпадать со сценой
            internal bool Timed => _score.Turning || _score.Now is Cue.Ascent or Cue.Farewell;

            // Отдано, но ещё не прозвучало
            private long Queued => _soundEffectInstance.PendingBufferCount * (long)(_temporaryBuffer.Length / 2);

            // Кадров от места «через ahead» до начала фразы; меньше нуля — песню не слышно или она ещё в другой части
            internal long ToPhrase(long ahead, int bars)
                => !IsPlaying || _score.Now != _cue ? -1 : _score.PhraseAfter(Math.Max(_score.Head, _score.Head - Queued + ahead), bars);

            public override void Reuse() => _score.Reset();

            protected override void ReadAheadPutAChunkIntoTheBuffer()
            {
                if (_cue != _score.Now)
                    _score.Play(_cue, Since, Queued);
                _score.Read(_temporaryBuffer);
                for (int i = 0; i < _temporaryBuffer.Length; i++)
                {
                    short sample = (short)(_temporaryBuffer[i] * short.MaxValue);
                    _bufferToSubmit[i * 2] = (byte)sample;
                    _bufferToSubmit[i * 2 + 1] = (byte)(sample >> 8);
                }
                _soundEffectInstance.SubmitBuffer(_bufferToSubmit);
            }

            public override void Dispose()
            {
                _soundEffectInstance.Dispose();
                _score.Dispose();
            }
        }
    }

    // Его уже нет, а шкатулка в мешке ещё доигрывает
    public class WandererAfterglow : ModSceneEffect
    {
        public override int Music => WandererMusic.Slot;
        public override SceneEffectPriority Priority => SceneEffectPriority.BossLow;
        public override bool IsSceneEffectActive(Player player) => WandererMusic.Afterglow;
    }
}
