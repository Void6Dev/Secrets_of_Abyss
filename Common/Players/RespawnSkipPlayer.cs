using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Graphics;
using Terraria;
using Terraria.DataStructures;
using Terraria.GameContent;
using Terraria.GameContent.Events;
using Terraria.GameContent.UI.Chat;
using Terraria.GameInput;
using Terraria.ID;
using Terraria.Localization;
using Terraria.ModLoader;
using Terraria.UI;

namespace SoADev.Common.Players
{
    // Бэкпорт из Terraria 1.4.5.7: таймер возрождения можно пропустить прыжком, если вокруг нет
    // большой угрозы. Правила — как в ванили (terraria.wiki.gg/wiki/Death, «Respawn»):
    //   • прыжок — не раньше 1,5 с после смерти;
    //   • смерть не от PvP;
    //   • не идут Морозная луна, Тыквенная луна, Армия Старца;
    //   • ни одного босса ближе 250 тайлов (любой NPC с boss, включая модовых, и части боссов);
    //   • в прямоугольнике 160x115 тайлов вокруг игрока нет столбов, марсианского зонда, Пожирателя
    //     миров и врагов вторжений (гоблины, Морозный легион, пираты, марсиане, Армия Старца).
    // Угроза проверяется в момент нажатия: босс ушёл или убит — пропустить уже можно.
    // В хардкоре возрождения нет — нечего пропускать. Возрождение и так решает клиент
    // (Player.UpdateDead), поэтому достаточно обнулить таймер у себя: по сети ничего слать не нужно
    public class RespawnSkipPlayer : ModPlayer
    {
        public const int MinDeadTicks = 90;           // 1,5 с
        private const float BossRange = 250f * 16f;
        private static readonly Vector2 ThreatBox = new(160f * 16f, 115f * 16f);

        // Части боссов и мини-боссы без флага boss, которые ваниль тоже считает угрозой
        internal static readonly HashSet<int> BossParts = new()
        {
            NPCID.EaterofWorldsHead, NPCID.EaterofWorldsBody, NPCID.EaterofWorldsTail,
            NPCID.SkeletronHand, NPCID.WallofFleshEye, NPCID.TheDestroyerBody, NPCID.TheDestroyerTail,
            NPCID.PrimeCannon, NPCID.PrimeSaw, NPCID.PrimeVice, NPCID.PrimeLaser,
            NPCID.GolemHead, NPCID.GolemHeadFree, NPCID.GolemFistLeft, NPCID.GolemFistRight,
            NPCID.MartianSaucerCore, NPCID.MoonLordCore, NPCID.MoonLordHead, NPCID.MoonLordHand,
        };

        private static readonly HashSet<int> NearbyThreats = new()
        {
            NPCID.LunarTowerSolar, NPCID.LunarTowerVortex, NPCID.LunarTowerNebula, NPCID.LunarTowerStardust,
            NPCID.MartianProbe, NPCID.EaterofWorldsHead, NPCID.EaterofWorldsBody, NPCID.EaterofWorldsTail,
        };

        private int _deadTicks;
        private bool _pvpDeath;
        private int _lastTimer;

        // Для подсказки на экране смерти: можно ли пропустить прямо сейчас
        public bool CanSkip { get; private set; }

        // Таймер не убывает — возрождение держит другой мод (Eternity Mode Фаргоса, пока жив босс).
        // Его запрет не обходим, и экран смерти оставляем ванильный: своё объяснение он дописывает туда
        public bool HeldByOther { get; private set; }

        public override void Kill(double damage, int hitDirection, bool pvp, PlayerDeathReason damageSource)
        {
            _deadTicks = 0;
            _pvpDeath = pvp;
            CanSkip = false;
            HeldByOther = false;
            _lastTimer = int.MaxValue;
        }

        // Зовётся до того, как ваниль уменьшит таймер: обнулённый таймер возрождает в этом же тике
        public override void UpdateDead()
        {
            if (Player.whoAmI != Main.myPlayer)
                return;
            _deadTicks++;
            HeldByOther = Player.respawnTimer > 0 && Player.respawnTimer >= _lastTimer;
            _lastTimer = Player.respawnTimer;
            if (!Config.SoAClientConfig.Instance.RespawnSkip)
            {
                CanSkip = false;
                return;
            }
            CanSkip = _deadTicks >= MinDeadTicks && Player.difficulty != PlayerDifficultyID.Hardcore
                && Player.respawnTimer > 0 && !_pvpDeath && !HeldByOther && !ThreatNear(Player.Center);
            if (CanSkip && PlayerInput.Triggers.JustPressed.Jump
                && !Main.drawingPlayerChat && !Main.editSign && !Main.editChest && !Main.blockInput && !Main.ingameOptionsWindow)
            {
                Player.respawnTimer = 0;
                Player.releaseJump = false;   // как SkipRespawnTime в 1.4.6: зажатый прыжок не подкидывает после возрождения
                CanSkip = false;
            }
        }

        public override void OnRespawn() => CanSkip = false;

        private static bool ThreatNear(Vector2 center)
        {
            if (Main.snowMoon || Main.pumpkinMoon || DD2Event.Ongoing)
                return true;

            Rectangle box = Terraria.Utils.CenteredRectangle(center, ThreatBox);
            foreach (NPC npc in Main.ActiveNPCs)
            {
                int type = npc.type;
                if ((npc.boss || NPCID.Sets.ShouldBeCountedAsBoss[type] || BossParts.Contains(type))
                    && npc.WithinRange(center, BossRange))
                    return true;
                if (!box.Contains(npc.Center.ToPoint()))
                    continue;
                if (NearbyThreats.Contains(type) || NPCID.Sets.BelongsToInvasionGoblinArmy[type]
                    || NPCID.Sets.BelongsToInvasionFrostLegion[type] || NPCID.Sets.BelongsToInvasionPirate[type]
                    || NPCID.Sets.BelongsToInvasionMartianMadness[type] || NPCID.Sets.BelongsToInvasionOldOnesArmy[type])
                    return true;
            }
            return false;
        }
    }

    // Экран смерти — порт Main.DrawInterface_35_YouDied из 1.4.6.1 (декомпиляция Terraria.exe) без
    // наблюдения за союзниками, которого в 1.4.4 нет. Ванильный слой выключаем и рисуем весь экран сами:
    // надпись «[Прыжок] — пропустить» встаёт между «Вы погибли» и таймером и раздвигает их.
    // Анимация ванильная, по кадрам отрисовки: за 60 кадров надпись проявляется, а таймер под ней
    // уезжает вниз на 20 px (с перелётом до ~24); за первые 30 кадров надпись сжимается с 1,25x до 1x.
    // Заодно таймер центрируется по своему шрифту: в 1.4.4 он мерился MouseText и стоял чуть криво
    public class RespawnSkipUI : ModSystem
    {
        private const float TimerScale = 0.7f;
        // Иконки кнопок геймпада в надписи: 1.4.6 рисует их в 1,75 раза крупнее и на 6 px ниже
        // (GlyphTagHandler.GlyphsScale/GlyphsOffset). Глиф tML этих полей не знает — рисуем сами
        private const float GlyphScale = 1.75f;
        private const float GlyphSize = 26f;
        private static readonly Regex GlyphTag = new(@"\[g:(\d+)\]", RegexOptions.Compiled);

        private static int _framesWithSkip;

        public override void ModifyInterfaceLayers(List<GameInterfaceLayer> layers)
        {
            if (!Config.SoAClientConfig.Instance.RespawnSkip || !Main.gameMenu && Main.LocalPlayer.GetModPlayer<RespawnSkipPlayer>().HeldByOther)
                return;
            int at = layers.FindIndex(l => l.Name == "Vanilla: Death Text");
            if (at < 0)
                return;
            layers[at].Active = false;
            layers.Insert(at + 1, new LegacyGameInterfaceLayer("SoADev: Death Text", Draw, InterfaceScaleType.UI));
        }

        private static bool Draw()
        {
            Player player = Main.LocalPlayer;
            if (!player.dead)
                return true;

            SpriteBatch sb = Main.spriteBatch;
            DynamicSpriteFont deathFont = FontAssets.DeathText.Value;
            Color alpha = player.GetDeathAlpha(Color.Transparent);
            float y = -60f;

            string slain = Lang.inter[38].Value;
            sb.DrawString(deathFont, slain, new Vector2(Main.screenWidth / 2 - deathFont.MeasureString(slain).X / 2f,
                Main.screenHeight / 2 + y), alpha, 0f, default, 1f, SpriteEffects.None, 0f);
            if (player.lostCoins > 0)
            {
                y += 50f;
                DynamicSpriteFont mouseFont = FontAssets.MouseText.Value;
                string coins = Language.GetTextValue("Game.DroppedCoins", player.lostCoinString);
                sb.DrawString(mouseFont, coins, new Vector2(Main.screenWidth / 2 - mouseFont.MeasureString(coins).X / 2f,
                    Main.screenHeight / 2 + y), alpha, 0f, default, 1f, SpriteEffects.None, 0f);
                y -= 26f;
            }

            if (player.GetModPlayer<RespawnSkipPlayer>().CanSkip)
            {
                _framesWithSkip++;
                float shown = Terraria.Utils.Remap(_framesWithSkip, 0f, 60f, 0f, 1f);
                float pop = Terraria.Utils.Remap(_framesWithSkip, 0f, 30f, 0.5f, 0f);
                pop *= pop;
                y += Terraria.Utils.Remap(shown, 0f, 1f, 70f, 20f) * shown;
                DrawSkipHint(sb, deathFont, SkipText(), y, alpha * shown, (1f + pop) * TimerScale);
            }
            else
                _framesWithSkip = 0;

            if (player.respawnTimer > 1)
            {
                y += 70f;
                string timer = Language.GetTextValue("Game.RespawnInSuffix", ((float)(int)(1f + player.respawnTimer / 60f)).ToString());
                sb.DrawString(deathFont, timer, new Vector2(Main.screenWidth / 2 - deathFont.MeasureString(timer).X * TimerScale / 2f,
                    Main.screenHeight / 2 + y), alpha, 0f, default, TimerScale, SpriteEffects.None, 0f);
            }
            return true;
        }

        // ChatManager.GetStringSize + DrawColorCodedString из 1.4.6 для одной строки: размер меряется
        // при масштабе 1, по ширине центрируется с текущим масштабом, по высоте — с постоянным 0,7
        private static void DrawSkipHint(SpriteBatch sb, DynamicSpriteFont font, string text, float y, Color color, float scale)
        {
            var parts = new List<(string Text, int Glyph)>();
            int from = 0;
            foreach (Match m in GlyphTag.Matches(text))
            {
                if (m.Index > from)
                    parts.Add((text[from..m.Index], -1));
                parts.Add((null, int.Parse(m.Groups[1].Value)));
                from = m.Index + m.Length;
            }
            if (from < text.Length)
                parts.Add((text[from..], -1));

            Vector2 size = Vector2.Zero;
            foreach (var (part, glyph) in parts)
            {
                Vector2 s = glyph >= 0 ? new Vector2(GlyphSize * GlyphScale) : font.MeasureString(part);
                size.X += s.X;
                size.Y = MathF.Max(size.Y, s.Y);
            }

            Vector2 pos = new(Main.screenWidth / 2 - size.X * 0.5f * scale, Main.screenHeight / 2 + y + size.Y * 0.5f * TimerScale);
            Texture2D glyphs = TextureAssets.TextGlyph[0].Value;
            foreach (var (part, glyph) in parts)
            {
                if (glyph >= 0)
                {
                    // Иконка 25 («LR») мигает между стрелками влево/вправо, как в GlyphSnippet
                    int frame = glyph == 25 ? (Main.GlobalTimeWrappedHourly % 0.6f < 0.3f ? 17 : 18) : glyph;
                    float glyphScale = scale * GlyphScale;
                    sb.Draw(glyphs, pos + new Vector2(0f, 6f * scale), glyphs.Frame(25, 1, frame, 0), color, 0f,
                        Vector2.Zero, glyphScale, SpriteEffects.None, 0f);
                    pos.X += GlyphSize * glyphScale;
                }
                else
                {
                    sb.DrawString(font, part, pos, color, 0f, Vector2.Zero, new Vector2(scale), SpriteEffects.None, 0f);
                    pos.X += font.MeasureString(part).X * scale;
                }
            }
        }

        // Game.RespawnSkip 1.4.6 с подстановкой {InputTrigger_Jump}: на геймпаде — иконки кнопок,
        // на клавиатуре — имена клавиш через «/» (Mouse1/Mouse2 — словами, как в PlayerInput.LocalizeKey)
        private static string SkipText()
        {
            string keys;
            if (PlayerInput.UsingGamepad)
                keys = string.Join("/", PlayerInput.CurrentProfile.InputModes[InputMode.XBoxGamepad].KeyStatus[TriggerNames.Jump]
                    .Select(k => GlyphTagHandler.GenerateTag(k)));
            else
                keys = string.Join("/", PlayerInput.CurrentProfile.InputModes[InputMode.Keyboard].KeyStatus[TriggerNames.Jump]
                    .Select(LocalizeKey));
            return Language.GetTextValue("Mods.SoADev.Misc.RespawnSkip", keys);
        }

        private static string LocalizeKey(string key) => key switch
        {
            "Mouse1" when Language.Exists("Controls.LeftClick") => Language.GetTextValue("Controls.LeftClick"),
            "Mouse2" when Language.Exists("Controls.RightClick") => Language.GetTextValue("Controls.RightClick"),
            _ => key,
        };
    }
}
