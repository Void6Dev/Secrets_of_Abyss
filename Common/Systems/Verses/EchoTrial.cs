using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using SoADev.Common.Graphics.Particles;
using SoADev.Content.Tiles.Nature;

namespace SoADev.Common.Systems.Verses
{
    // Раковина в гнезде под сводом загадывает напев на четырёх кораллах-колокольцах, игрок повторяет его
    // ПКМ по ним. Три круга, каждый на ноту длиннее. Ошибся — тот же напев покажут снова: дело в памяти,
    // а не в везении. Начинается, стоит подплыть; уплыл — всё сначала. Идёт у своего игрока
    public static class EchoTrial
    {
        private const float StartRangePx = 11f * 16f;
        private const float LeaveRangePx = 40f * 16f;
        private const int FirstLength = 3;
        private const int Rounds = 3;
        private const int DemoNoteTicks = 34;
        private const int BeforeDemoTicks = 55;
        private const int IdleTicks = 15 * 60;          // долго молчит — напомнить напев
        private const int GlowTicks = 26;
        private const float DemoVolume = 0.85f, RingVolume = 0.8f;

        // Ступени кораллов слева направо: ля, до, ми, соль — любой порядок звучит в ладу с куплетом
        private static readonly int[] Tones = [0, 3, 7, 10];

        private enum Phase { Waiting, Demo, Answer }

        private static readonly List<int> _tune = new();
        private static readonly int[] _glow = new int[Tones.Length];
        private static Phase _phase;
        private static int _round;
        private static int _step;
        private static int _timer;

        public static bool Running => _phase != Phase.Waiting;

        // Пройдено кругов, 0..1
        public static float Progress => _round / (float)Rounds;

        public static float Glow(int chime) => chime >= 0 && chime < _glow.Length ? _glow[chime] / (float)GlowTicks : 0f;

        internal static void Reset()
        {
            _phase = Phase.Waiting;
            _round = _step = _timer = 0;
            _tune.Clear();
            Array.Clear(_glow);
        }

        internal static void Update(Player player)
        {
            for (int i = 0; i < _glow.Length; i++)
                _glow[i] = Math.Max(0, _glow[i] - 1);

            int index = VerseSystem.IndexOf(VerseTrial.Echo);
            if (index < 0 || VerseSystem.IsAwake(index) || VerseSystem.Chimes.Count < Tones.Length)
            {
                _phase = Phase.Waiting;
                return;
            }

            float distance = player.dead ? float.MaxValue : player.Distance(VerseSystem.Shells[index].Center);
            switch (_phase)
            {
                case Phase.Waiting when distance < StartRangePx:
                    Begin();
                    break;
                case Phase.Waiting:
                    break;
                case var _ when distance > LeaveRangePx:
                    Reset();
                    break;
                case Phase.Demo:
                    if (--_timer > 0)
                        break;
                    if (_step >= FirstLength + _round)
                    {
                        _phase = Phase.Answer;
                        _step = 0;
                        _timer = IdleTicks;
                        break;
                    }
                    Sound(_tune[_step++], DemoVolume);
                    _timer = DemoNoteTicks;
                    break;
                case Phase.Answer:
                    if (--_timer <= 0)
                        ShowTune();
                    break;
            }
        }

        private static void Begin()
        {
            _tune.Clear();
            for (int i = 0; i < FirstLength + Rounds - 1; i++)
                _tune.Add(Main.rand.Next(Tones.Length));
            _round = 0;
            ShowTune();
        }

        private static void ShowTune()
        {
            _phase = Phase.Demo;
            _step = 0;
            _timer = BeforeDemoTicks;
        }

        // ПКМ по коралу. Пока раковина показывает напев и после испытания он просто звенит
        internal static void Ring(int chime)
        {
            if (chime < 0 || chime >= Tones.Length || chime >= VerseSystem.Chimes.Count)
                return;
            Sound(chime, RingVolume);
            if (_phase != Phase.Answer)
                return;

            _timer = IdleTicks;
            if (_tune[_step] != chime)
            {
                SoundEngine.PlaySound(SoundID.Item50 with { Pitch = -0.4f, Volume = 0.6f }, ChimeCenter(chime));
                ShowTune();
                return;
            }
            if (++_step < FirstLength + _round)
                return;
            if (++_round < Rounds)
            {
                ShowTune();
                return;
            }
            Reset();
            VerseSystem.RequestAwaken(VerseSystem.IndexOf(VerseTrial.Echo));
        }

        private static Vector2 ChimeCenter(int chime)
            => VerseSystem.CenterOf(VerseSystem.Chimes[chime], ChimeCoral_tile.Width, ChimeCoral_tile.Height);

        private static void Sound(int chime, float volume)
        {
            Vector2 at = ChimeCenter(chime);
            _glow[chime] = GlowTicks;
            VerseSong.Voice(at, Tones[chime] + Utils.FluteVoice.Octave, volume);
            Color color = ChimeCoral_tile.Colors[chime];
            SoAParticles.SpawnGlow(at, Vector2.Zero, color, 26f, 70f, GlowTicks);
            for (int i = 0; i < 5; i++)
                SoAParticles.SpawnBubble(at + Main.rand.NextVector2Circular(10f, 14f), Main.rand.NextVector2Circular(0.8f, 0.8f), Main.rand.NextFloat(2.5f, 5f), color, 80);
        }
    }
}
