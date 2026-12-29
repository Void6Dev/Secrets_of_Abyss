using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Audio;
using Terraria;
using Terraria.Audio;
using Terraria.ModLoader;

namespace SoADev.Common.Audio
{
    // Песня босса как трек игры: отдаёт ей звук порциями и вовремя узнаёт о смене части.
    // Что играть — решает музыка самого босса (WandererMusic, KingCrabMusic).
    internal abstract class SongTrack : ASoundEffectBasedAudioTrack
    {
        private const float Leave = 0.04f;              // как быстро уходит музыка мира
        private const int RainTrack = 28, WindTrack = 45;

        private readonly PartedSong _song;

        protected SongTrack(PartedSong song)
        {
            _song = song;
            CreateSoundEffect(PartedSong.Rate, AudioChannels.Stereo);
        }

        // Звучит то, что обязано совпадать со сценой: на паузе игры замирает и песня
        internal virtual bool Timed => _song.Turning;

        // Сказать песне, какая сейчас часть
        protected abstract void Follow();

        // Отдано, но ещё не прозвучало
        protected long Queued => _soundEffectInstance.PendingBufferCount * (long)(_temporaryBuffer.Length / 2);

        // Кадров от места «через ahead» до начала фразы; меньше нуля — ничего не звучит
        protected long PhraseAfter(long ahead, int bars) => _song.PhraseAfter(Math.Max(_song.Head, _song.Head - Queued + ahead), bars);

        public override void Reuse() => _song.Reset();

        protected override void ReadAheadPutAChunkIntoTheBuffer()
        {
            Follow();
            _song.Read(_temporaryBuffer);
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
            _song.Dispose();
        }

        // Игра открыла файл своим проигрывателем: он умеет только петлю. Ставит на его место наш; выгрузит его
        // она сама, как любой трек мода. Возвращает слот музыки
        internal static int Install(Mod mod, string path, Func<byte[], SongTrack> make)
        {
            int slot = MusicLoader.GetMusicSlot(mod, path);
            if (Main.audioSystem is LegacyAudioSystem audio)
            {
                SongTrack track = make(mod.GetFileBytes(path + ".ogg"));
                audio.AudioTracks[slot]?.Dispose();
                audio.AudioTracks[slot] = track;
            }
            return slot;
        }

        internal static SongTrack At(int slot) => (Main.audioSystem as LegacyAudioSystem)?.AudioTracks[slot] as SongTrack;

        // Вместо Main.UpdateAudio: пауза, громкость и уход музыки мира. false — песня ушла, новый бой начнёт её сначала
        internal static bool Conduct(On_Main.orig_UpdateAudio orig, Main self, int slot, float level)
        {
            SongTrack track = At(slot);
            // Игра на паузе — сцена и любой переход тоже: иначе доли разойдутся с ней. Ваниль каждый кадр
            // будит треки, которые слышно, а молчащий запускает с начала — от этого нулевая громкость и задержка
            bool hold = Main.gamePaused && !Main.gameMenu && Main.curMusic == slot && track is { Timed: true };
            if (hold)
            {
                var audio = (LegacyAudioSystem)Main.audioSystem;
                Main.musicFade[slot] = 0f;
                audio.MusicReplayDelay = Math.Max(audio.MusicReplayDelay, 3);
            }

            orig(self);

            if (track == null)
                return true;
            if (Main.gameMenu || Main.curMusic != slot)
                return !track.IsStopped;
            if (hold && track.IsPlaying)
                track.Pause();
            Main.musicFade[slot] = level;
            for (int i = 1; i < Main.musicFade.Length; i++)
            {
                if (i != slot && i is not (RainTrack or WindTrack))
                    Main.musicFade[i] = Math.Max(0f, Main.musicFade[i] - Leave);
            }
            return true;
        }
    }
}
