using System;
using Microsoft.Xna.Framework;
using SoADev.Common.Audio;
using Terraria;
using Terraria.ModLoader;
using Cue = SoADev.Content.NPCs.Bosses.WandererScore.Cue;

namespace SoADev.Content.NPCs.Bosses
{
    // Музыка Пустотного скитальца: одна песня на весь бой, части сменяются вместе с ним.
    //   Road     — дорога: ре минор, 168 ударов в минуту;
    //   Sack     — внутри мешка: его мотив в зеркале, 174 удара;
    //   Ascent   — вознесение: 160 ударов, доля — ровно ступень (StepTicks);
    //   Road     — снова она, сразу с темы: врата захлопнулись, и до конца танца у полюса;
    //   Farewell — падение по тикам сцены (.End.cs), а с её конца — петля ожидания (.Plea.cs);
    //   Slain, Spared — приговор, тоже по тикам (.Verdict.cs); доигрывают, когда его уже нет.
    // Как части переходят друг в друга — WandererScore. Здесь — что сейчас играть и громкость; общее с игрой — SongTrack.
    public class WandererMusic : ModSystem
    {
        private const int FramesPerTick = WandererScore.Rate / 60;
        private const string Path = "Assets/Music/WandererTheme";
        private const float Quiet = 0.05f;              // совсем в ноль нельзя: замолчавший трек ваниль заводит с начала

        private static int _afterglow;                  // тиков последней части ещё звучать
        private static float _duck;                     // 0 — в полный голос, 1 — почти тишина
        private static float _hush;                     // то же после удара по лежачему: проходит само
        private static Cue _cue;                        // что играть
        private static uint _cueAt;                     // тик игры, на котором эта часть началась
        private static bool _again;                     // дорога — уже вторая, с темы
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
            if (!Main.dedServ && Main.curMusic == Slot && SongTrack.At(Slot) is WandererTrack track)
                left = track.ToPhrase(ahead, bars);
            if (left < 0)
                left = _cue == Cue.None ? 0 : _map.ToPhrase(_cue, _again, Since + ahead, bars);
            return least + (int)Math.Round(left / (double)FramesPerTick);
        }

        // Последняя часть дозвучит, даже когда босса уже нет: ещё ticks тиков
        internal static void Linger(int ticks) => _afterglow = ticks;

        // Замолчать на полуслове; вернётся сама
        internal static void Hush() => _hush = 1.5f;

        public override void Load()
        {
            if (!Main.dedServ)
                On_Main.UpdateAudio += Conduct;
        }

        public override void PostSetupContent()
        {
            _map = new WandererScore.Map(Mod.GetFileBytes(Path + ".ogg"));
            if (!Main.dedServ)
                Slot = SongTrack.Install(Mod, Path, ogg => new WandererTrack(ogg));
        }

        public override void Unload() => _map = null;

        public override void OnWorldUnload()
        {
            _afterglow = 0;
            _duck = _hush = 0f;
            _cue = Cue.None;
        }

        // До снарядов: кто хочет тишины, попросит о ней в этом же тике
        public override void PreUpdateProjectiles() => _duck = 0f;

        public override void PostUpdateEverything()
        {
            if (_afterglow > 0)
                _afterglow--;
            _hush = MathF.Max(0f, _hush - 1f / 60f);
        }

        private static void Conduct(On_Main.orig_UpdateAudio orig, Main self)
        {
            if (!SongTrack.Conduct(orig, self, Slot, MathHelper.Lerp(1f, Quiet, MathF.Max(_duck, MathF.Min(1f, _hush)))))
                _cue = Cue.None;
        }

        private sealed class WandererTrack : SongTrack
        {
            private readonly WandererScore _score;

            internal WandererTrack(byte[] ogg) : this(new WandererScore(ogg))
            {
            }

            private WandererTrack(WandererScore score) : base(score) => _score = score;

            internal override bool Timed => base.Timed || _score.Now >= Cue.Ascent;

            internal long ToPhrase(long ahead, int bars) => !IsPlaying || _score.Now != _cue ? -1 : PhraseAfter(ahead, bars);

            protected override void Follow()
            {
                if (_cue != _score.Now)
                    _score.Play(_cue, Since, Queued);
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
