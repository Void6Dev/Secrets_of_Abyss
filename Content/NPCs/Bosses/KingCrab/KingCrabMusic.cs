using System;
using SoADev.Common.Audio;
using Terraria;
using Terraria.ModLoader;
using Cue = SoADev.Content.NPCs.Bosses.KingCrab.KingCrabScore.Cue;

namespace SoADev.Content.NPCs.Bosses.KingCrab
{
    // Музыка Короля-краба: одна песня на весь бой, с каждой фазой быстрее, и гитара забирает в ней больше.
    //   Crawl    — ползёт под песком;                 Arrive — встаёт корона, вырвался, рифф до рёва;
    //   Shore    — с рёва, 172 удара в минуту;        Court  — свита: гитара за паладина, скрипка за мага, 178;
    //   Storm    — король вернулся, 184;              CrownWar — молния в корону и борьба за неё, 192;
    //   Death    — по тикам сцены; доигрывает, когда короля уже нет.
    // Как части переходят друг в друга — KingCrabScore, что играть — King_crab.Song.cs, общее с игрой — SongTrack.
    public class KingCrabMusic : ModSystem
    {
        private const int FramesPerTick = PartedSong.Rate / 60;
        private const string Path = "Assets/Music/KingCrabTheme";
        private const int DeathTicks = 650;             // дальше в сцене смерти тишина

        private static int _afterglow;                  // тиков смерти ещё звучать
        private static Cue _cue;                        // что играть
        private static uint _cueAt;                     // тик игры, на котором случилось событие этой части
        private static KingCrabScore.Map _map;

        internal static int Slot { get; private set; }

        internal static bool Afterglow => _afterglow > 0;

        // Король зовёт каждый тик: идёт часть cue, с её события прошло since тиков; меньше нуля — случится через столько
        internal static void Play(Cue cue, float since)
        {
            if (cue == _cue)
                return;
            _cue = cue;
            _cueAt = (uint)(Main.GameUpdateCount - (long)since);
            if (cue != Cue.Death)
                _afterglow = 0;
        }

        private static long Since => (int)(Main.GameUpdateCount - _cueAt) * (long)FramesPerTick;

        // Через сколько тиков тактовая черта, но не раньше чем через least
        internal static int ToBar(int least)
        {
            long ahead = least * (long)FramesPerTick, left = -1;
            if (!Main.dedServ && Main.curMusic == Slot && SongTrack.At(Slot) is KingCrabTrack track)
                left = track.ToBar(ahead);
            if (left < 0)
                left = _cue == Cue.None || _map == null ? 0 : _map.ToBar(_cue, Since + ahead, 1);
            return least + (int)Math.Round(left / (double)FramesPerTick);
        }

        // Тема договаривает уже над добычей. played — сколько тиков идёт сцена
        internal static void KeepDeath(int played) => _afterglow = DeathTicks - played;

        public override void Load()
        {
            if (!Main.dedServ)
                On_Main.UpdateAudio += Conduct;
        }

        public override void PostSetupContent()
        {
            _map = new KingCrabScore.Map(Mod.GetFileBytes(Path + ".ogg"));
            if (!Main.dedServ)
                Slot = SongTrack.Install(Mod, Path, ogg => new KingCrabTrack(ogg));
        }

        public override void Unload() => _map = null;

        public override void OnWorldUnload()
        {
            _afterglow = 0;
            _cue = Cue.None;
        }

        public override void PostUpdateEverything()
        {
            if (_afterglow > 0)
                _afterglow--;
        }

        private static void Conduct(On_Main.orig_UpdateAudio orig, Main self)
        {
            if (!SongTrack.Conduct(orig, self, Slot, 1f))
                _cue = Cue.None;
        }

        private sealed class KingCrabTrack : SongTrack
        {
            private readonly KingCrabScore _score;

            internal KingCrabTrack(byte[] ogg) : this(new KingCrabScore(ogg))
            {
            }

            private KingCrabTrack(KingCrabScore score) : base(score) => _score = score;

            internal override bool Timed => base.Timed || _score.Now is Cue.Arrive or Cue.Death;

            internal long ToBar(long ahead) => !IsPlaying || _score.Now != _cue ? -1 : PhraseAfter(ahead, 1);

            protected override void Follow()
            {
                if (_cue != _score.Now)
                    _score.Play(_cue, Since, Queued);
            }
        }
    }

    // Короля уже нет, а тема ещё договаривает
    public class KingCrabAfterglow : ModSceneEffect
    {
        public override int Music => KingCrabMusic.Slot;
        public override SceneEffectPriority Priority => SceneEffectPriority.BossLow;
        public override bool IsSceneEffectActive(Player player) => KingCrabMusic.Afterglow;
    }
}
