namespace SoADev.Common.Graphics.Animation
{
    // Поза раскадровки: кадр листа, выдержка в тиках и строка листа смаза под ней (-1 — без смаза)
    public readonly record struct Beat(int Frame, int Ticks, int Smear = -1);

    // Раскадровка атаки: поз мало, выдержки неровные. Счётчика у неё нет — позу выбирает таймер самой атаки,
    // поэтому показ не расходится с боем и по сети ничего не шлёт
    public sealed class PoseClip
    {
        private readonly Beat[] _beats;

        public int Ticks { get; }

        public PoseClip(params Beat[] beats)
        {
            _beats = beats;
            foreach (Beat beat in beats)
                Ticks += beat.Ticks;
        }

        // Поза на такте elapsed. Одноразовая раскадровка замирает на последней позе
        public Beat At(int elapsed, bool loop = false)
        {
            if (elapsed < 0)
                elapsed = 0;
            if (loop)
                elapsed %= Ticks;
            foreach (Beat beat in _beats)
            {
                if (elapsed < beat.Ticks)
                    return beat;
                elapsed -= beat.Ticks;
            }
            return _beats[^1] with { Smear = -1 };
        }

        // Поза за left тиков до конца: короткий замах показывает только хвост раскадровки, и удар всё равно приходит вовремя
        public Beat Before(int left) => At(Ticks - left);
    }
}
