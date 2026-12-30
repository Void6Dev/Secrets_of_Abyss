using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Common.Graphics.Particles;
using SoADev.Common.Utils;
using SoADev.Content.Tiles.Shrines;

namespace SoADev.Common.Systems.Verses
{
    // Чем раковины Чёрного леса выдают себя у этого клиента. Ближайшая спящая поёт свою строку: громкость
    // и сторона — от расстояния, как у любого звука. Кто играет без звука, видит то же: на каждую ноту
    // рядом с героем вспыхивает огонёк и уходит в сторону раковины, а от неё самой расходится кольцо.
    //
    // Отсюда же тикают испытания, которые ведёт клиент, и сцены: срублен корень, раковина проснулась, куплет спет
    public class VerseSong : ModSystem
    {
        private const float HearRangePx = 110f * 16f;
        private const float MoteFromPx = 26f * 16f;     // ближе раковину видно и так
        private const float MoteOffset = 74f;
        private const int LinePause = 170;
        private const float SleepVolume = 0.7f;
        private const float AwakeVolume = 0.9f;
        public const int WaveTicks = 70;

        private const int AltarPause = 100;             // замолчал дольше — куплет сначала
        private const int AltarBubbles = 90;
        private const float NoteLight = 0.3f, BurstLight = 0.55f, BurstGlow = 0.55f;    // лес тёмный: песня его не освещает

        public static readonly Color SongColor = new(120, 235, 225);
        public static readonly Color AlarmColor = new(255, 120, 90);

        private static int _singer = -1;
        private static bool _awakening;                 // поёт только что разбуженная, а не ближайшая
        private static int _note;
        private static int _timer;
        private static int _waveShell = -1;
        private static int _waveAge = WaveTicks;

        private const float ReplyPx = 34f * 16f;        // раковина чащи отзывается на срубленный корень, где бы ни лежала
        private const int ReplyDelay = 34, RootBubbles = 14;

        private static int _altarNote;
        private static int _altarSilence;

        private static int _replyNote = -1, _replyTimer;

        // Доля куплета, сыгранная сейчас у алтаря
        public static float AltarProgress => _altarNote / (float)VerseMelody.Whole.Length;

        // Кольцо от последней ноты: 0 — только что, 1 — разошлось
        public static float WaveProgress(int shell) => shell == _waveShell ? Math.Min(1f, _waveAge / (float)WaveTicks) : 1f;

        public override void ClearWorld()
        {
            _singer = _waveShell = -1;
            _awakening = false;
            _note = _timer = 0;
            _waveAge = WaveTicks;
            _altarNote = _altarSilence = 0;
            _replyNote = -1;
            SilenceTrial.Reset();
            EchoTrial.Reset();
            ChaseTrial.Reset();
        }

        public override void PostUpdateEverything()
        {
            if (Main.dedServ || !VerseSystem.Placed)
                return;

            Player player = Main.LocalPlayer;
            _waveAge++;
            if (_altarNote > 0 && ++_altarSilence > AltarPause)
                _altarNote = 0;

            Sing(player);
            Reply(player);
            SilenceTrial.Update(player);
            EchoTrial.Update(player);
            ChaseTrial.Update(player);
        }

        #region Песня спящих

        private static void Sing(Player player)
        {
            if (!_awakening)
            {
                int nearest = NearestSinger(player.Center);
                if (nearest != _singer)
                {
                    _singer = nearest;
                    _note = 0;
                    _timer = 0;
                }
            }
            if (_singer < 0 || _singer >= VerseSystem.Shells.Count || --_timer > 0)
                return;

            VerseShell shell = VerseSystem.Shells[_singer];
            ReadOnlySpan<VerseMelody.Note> line = VerseMelody.Line(shell.Trial);
            if (_note >= line.Length)
            {
                _note = 0;
                _timer = LinePause;
                _awakening = false;
                return;
            }

            VerseMelody.Note note = line[_note++];
            _timer = note.Ticks;
            Voice(shell.Center, note.Semitone, _awakening ? AwakeVolume : SleepVolume);
            _waveShell = _singer;
            _waveAge = 0;

            float distance = player.Distance(shell.Center);
            if (distance > MoteFromPx)
                PointAt(player, shell.Center, 1f - distance / HearRangePx);
        }

        private static int NearestSinger(Vector2 from)
        {
            int nearest = -1;
            float best = HearRangePx;
            for (int i = 0; i < VerseSystem.Shells.Count; i++)
            {
                VerseTrial trial = VerseSystem.Shells[i].Trial;
                float distance = Vector2.Distance(from, VerseSystem.Shells[i].Center);
                if (distance >= best || VerseSystem.IsAwake(i))
                    continue;
                // Захлопнулась, показывает напев или уплыла нотой — строку не поёт
                if (trial == VerseTrial.Silence && SilenceTrial.Closed || trial == VerseTrial.Echo && EchoTrial.Running
                    || trial == VerseTrial.Chase && ChaseTrial.Running)
                    continue;
                best = distance;
                nearest = i;
            }
            return nearest;
        }

        // Голос раковины: та же флейта октавой ниже
        internal static void Voice(Vector2 at, int semitone, float volume)
            => FluteVoice.Play(FluteVoice.Reply, semitone - FluteVoice.Octave, volume, at);

        private static void PointAt(Player player, Vector2 target, float strength)
        {
            Vector2 toward = player.DirectionTo(target);
            Vector2 at = player.Center + toward * MoteOffset + Main.rand.NextVector2Circular(10f, 10f);
            Color color = SongColor * MathHelper.Lerp(0.45f, 1f, strength);
            SoAParticles.SpawnGlow(at, toward * 3.2f, color, 16f, 4f, 46);
            SoAParticles.SpawnGlint(at, color, 8f, 16);
        }

        #endregion

        #region Алтарь

        // Стоит ли игрок у алтаря, который ждёт куплета
        public static bool AltarListens(Player player)
            => VerseSystem.AllAwake && !VerseSystem.Sung && player.WithinRange(VerseSystem.AltarCenter, VerseSystem.AltarRangePx);

        // Флейта у алтаря, когда проснулись все: ноты ведёт куплет, а не курсор. null — играть как обычно
        public static int? NextAltarNote(Player player)
        {
            if (!AltarListens(player))
                return null;

            ReadOnlySpan<VerseMelody.Note> verse = VerseMelody.Whole;
            int semitone = verse[Math.Min(_altarNote, verse.Length - 1)].Semitone;
            _altarSilence = 0;
            _altarNote++;

            Vector2 at = VerseSystem.AltarCenter + new Vector2(MathHelper.Lerp(-34f, 34f, AltarProgress), -30f);
            SoAParticles.SpawnGlow(at, new Vector2(0f, -1.2f), SongColor, 26f, 8f, 30);
            SoAParticles.AddLight(at, SongColor, NoteLight, 20);
            if (_altarNote >= verse.Length)
            {
                _altarNote = 0;
                VerseSystem.RequestSing();
            }
            return semitone;
        }

        #endregion

        #region Сцены

        // Корень срублен: раковина, которую он держал, берёт ещё одну ноту своей строки. Голос её слышно с той
        // стороны, где она лежит, и туда же уходит огонёк
        internal static void RootCutScene(int root)
        {
            if (Main.dedServ || root < 0 || root >= VerseSystem.Roots.Count)
                return;

            Vector2 center = VerseSystem.RootCenter(root);
            SoundEngine.PlaySound(SoundID.NPCHit18 with { Pitch = -0.6f, Volume = 0.7f }, center);
            for (int i = 0; i < RootBubbles; i++)
                SoAParticles.SpawnBubble(center + Main.rand.NextVector2Circular(18f, 12f), Main.rand.NextVector2Circular(2f, 1.6f), Main.rand.NextFloat(3f, 6f), RootThreads.VeinColor, 90);
            ScreenShake.Punch(center, Vector2.UnitY, 2.5f, 6f, 20, 900f, "SoARootCut");

            int cut = 0;
            for (int i = 0; i < VerseSystem.Roots.Count; i++)
                cut += VerseSystem.IsRootCut(i) ? 1 : 0;
            _replyNote = Math.Clamp(cut, 1, VerseMelody.Line(VerseTrial.Knots).Length) - 1;
            _replyTimer = ReplyDelay;
        }

        private static void Reply(Player player)
        {
            int shell = VerseSystem.IndexOf(VerseTrial.Knots);
            if (_replyNote < 0 || shell < 0 || --_replyTimer > 0)
                return;
            Vector2 center = VerseSystem.Shells[shell].Center;
            Vector2 from = player.Center + player.DirectionTo(center) * Math.Min(ReplyPx, player.Distance(center));
            Voice(from, VerseMelody.Line(VerseTrial.Knots)[_replyNote].Semitone, AwakeVolume);
            PointAt(player, center, 1f);
            _replyNote = -1;
        }

        // Раковина проснулась: сама пропевает свою строку целиком
        internal static void AwakenScene(int shell)
        {
            if (Main.dedServ || shell < 0 || shell >= VerseSystem.Shells.Count)
                return;

            _singer = shell;
            _awakening = true;
            _note = 0;
            _timer = 20;

            Vector2 center = VerseSystem.Shells[shell].Center;
            SoundEngine.PlaySound(SoundID.Item29 with { Pitch = -0.5f, Volume = 0.7f }, center);
            Burst(center, 26);
            ScreenShake.Punch(center, Vector2.UnitY, 3f, 6f, 24, 1200f, "SoAVerseAwaken");
        }

        // Куплет спет: алтарь отвечает, и отзывается то, что под ним
        internal static void SungScene()
        {
            if (Main.dedServ)
                return;
            Vector2 center = VerseSystem.AltarCenter;
            SoundEngine.PlaySound(SoundID.Item29 with { Pitch = -0.8f, Volume = 0.9f }, center);
            SoundEngine.PlaySound(SoundID.Roar with { Pitch = -0.9f, Volume = 0.6f }, center);
            Burst(center, AltarBubbles);
            ScreenShake.Punch(center, Vector2.UnitY, 9f, 5f, 70, 3200f, "SoAVerseSung");
            AltarScare.Start();
        }

        private static void Burst(Vector2 center, int bubbles)
        {
            SoAParticles.SpawnGlow(center, Vector2.Zero, SongColor * BurstGlow, 40f, 180f, 34);
            SoAParticles.AddLight(center, SongColor, BurstLight, 60);
            for (int i = 0; i < bubbles; i++)
            {
                Vector2 velocity = Main.rand.NextVector2Circular(3.4f, 2.6f) - new Vector2(0f, 1.2f);
                SoAParticles.SpawnBubble(center + Main.rand.NextVector2Circular(VerseShell_tile.Width * 8f, 16f), velocity,
                    Main.rand.NextFloat(3f, 8f), SongColor, 140);
            }
        }

        #endregion
    }
}
