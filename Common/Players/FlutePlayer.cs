using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.ModLoader;
using SoADev.Common.Systems;
using SoADev.Common.Systems.Verses;
using SoADev.Common.Utils;
using SoADev.Content.NPCs.Town;
using SoADev.Content.Projectiles;

namespace SoADev.Common.Players
{
    // Игра на Тростниковой флейте и дуэт со смотрительницей. Высоту ноты, как у ванильной арфы, задаёт
    // расстояние до курсора, но только по ступеням ля минора: в нём и её колыбельная, и музыка берега,
    // поэтому мимо не попасть.
    //
    // Рядом с ней после нескольких нот она достаёт свою флейту и ведёт второй голос — терцией ниже,
    // через ноту. Игрок замолчал — она отвечает строкой колыбельной, каждый раз следующей; заиграл
    // снова — уступает.
    //
    // У алтаря Чёрного леса ноты ведёт куплет, собранный у раковин (VerseSong.NextAltarNote).
    // Подозрительно выглядящая флейта курсора не слушает и играет свою песню (SuspiciousSong).
    //
    // Дуэт ведёт клиент того, кто играет. Каждая нота, и своя, и её, — снаряд FluteNote, поэтому
    // остальные слышат и видят то же самое
    public class FlutePlayer : ModPlayer
    {
        // Полутоны от ля первой октавы: от ми первой до до третьей
        public static readonly int[] Scale = { -5, -4, -2, 0, 2, 3, 5, 7, 8, 10, 12, 14, 15 };

        private const float HearRange = 20f * 16f;
        private const int JoinAfter = 3;          // с какой ноты она вступает
        private const int ReplyDelay = 9;         // её голос отстаёт на половину ноты
        private const int ThirdBelow = 2;         // ступеней вниз
        private const int LineAfterNotes = 5;     // короче — отвечать не на что
        private const int LinePause = 50;         // тишина, после которой она отвечает строкой
        private const int ForgetTicks = 180;
        private const int SongGrace = 20;         // перерыв, после которого песня начинается сначала

        private int _played;
        private int _silence;
        private int _replyIn;
        private int _replyNote;
        private int _line;
        private int _lineNote = -1;
        private int _lineTimer;
        private int _songNote;
        private uint _songUntil;

        private static int DegreeAtCursor(Player player)
        {
            float far = player.Distance(Main.MouseWorld) / (Main.screenHeight / 2f);
            return (int)MathF.Round(MathHelper.Clamp(far, 0f, 1f) * (Scale.Length - 1));
        }

        // Одна нота игрока; зовёт флейта, только у владельца. noteType — чем она поёт (FluteNote или наследник)
        public void Play(IEntitySource source, int noteType)
        {
            int degree = DegreeAtCursor(Player);
            Sing(source, noteType, VerseSong.NextAltarNote(Player) ?? Scale[degree], Scale[Math.Max(0, degree - ThirdBelow)], ReplyDelay);
        }

        // Какая нота песни следующая. Бросил играть — сначала
        public int SongNote => Main.GameUpdateCount > _songUntil ? 0 : _songNote;

        // Очередная нота песни. Смотрительница тянет под неё основной тон, и в тот же миг: под бит опоздание слышно
        public void PlaySong(IEntitySource source, int noteType)
        {
            int index = SongNote;
            SuspiciousSong.Note note = SuspiciousSong.Notes[index];
            _songNote = (index + 1) % SuspiciousSong.Notes.Length;
            _songUntil = Main.GameUpdateCount + (uint)(note.Ticks + SongGrace);
            Sing(source, noteType, note.Semitone, note.Root, replyDelay: 1, songNote: index + 1);
        }

        private void Sing(IEntitySource source, int noteType, int semitone, int reply, int replyDelay, int songNote = 0)
        {
            Projectile.NewProjectile(source, Player.MountedCenter + new Vector2(10f * Player.direction, -16f), Vector2.Zero,
                noteType, 0, 0f, Player.whoAmI, semitone, 0f, songNote);

            _silence = 0;
            _lineNote = -1;
            _played++;
            if (_played >= JoinAfter && (_played - JoinAfter) % 2 == 0)
            {
                _replyIn = replyDelay;
                _replyNote = reply;
            }
        }

        private LighthouseKeeper Listener()
        {
            int index = NPC.FindFirstNPC(ModContent.NPCType<LighthouseKeeper>());
            return index >= 0 && Main.npc[index].ModNPC is LighthouseKeeper keeper && keeper.CanPlayFlute
                && Player.Distance(Main.npc[index].Center) < HearRange ? keeper : null;
        }

        public override void PostUpdate()
        {
            if (Player.whoAmI != Main.myPlayer || _played == 0 && _lineNote < 0)
                return;

            LighthouseKeeper keeper = Player.dead ? null : Listener();
            if (keeper == null)
            {
                Forget();
                return;
            }

            _silence++;
            if (_replyIn > 0 && --_replyIn == 0)
                KeeperNote(keeper, _replyNote);

            if (_lineNote >= 0)
                PlayLine(keeper);
            else if (_silence == LinePause && _played >= LineAfterNotes)
            {
                _lineNote = 0;
                _lineTimer = 0;
            }
            else if (_silence >= ForgetTicks)
                Forget();
        }

        private void PlayLine(LighthouseKeeper keeper)
        {
            if (--_lineTimer > 0)
                return;

            var line = KeeperLullabySystem.Line(_line);
            if (_lineNote >= line.Length)
            {
                _line = (_line + 1) % KeeperLullabySystem.LineCount;
                Forget();
                return;
            }

            (int? semi, int ticks) = line[_lineNote++];
            _lineTimer = ticks;
            if (semi.HasValue)
                KeeperNote(keeper, semi.Value);
        }

        private void KeeperNote(LighthouseKeeper keeper, int semitone) =>
            Projectile.NewProjectile(Player.GetSource_Misc("KeeperFlute"), keeper.FluteNoteStart, Vector2.Zero,
                ModContent.ProjectileType<FluteNote>(), 0, 0f, Player.whoAmI, semitone, keeper.NPC.whoAmI + 1);

        private void Forget()
        {
            _played = _silence = _replyIn = 0;
            _lineNote = -1;
        }
    }
}
