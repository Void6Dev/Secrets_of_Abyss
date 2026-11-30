using System.Collections.Generic;
using Microsoft.Xna.Framework;
using ReLogic.Graphics;
using Terraria;
using Terraria.DataStructures;
using Terraria.GameContent;
using Terraria.GameContent.Events;
using Terraria.GameInput;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.UI;

namespace SoA.Common.Players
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
        private static readonly HashSet<int> BossParts = new()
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

        // Для подсказки на экране смерти: можно ли пропустить прямо сейчас
        public bool CanSkip { get; private set; }

        public override void Kill(double damage, int hitDirection, bool pvp, PlayerDeathReason damageSource)
        {
            _deadTicks = 0;
            _pvpDeath = pvp;
            CanSkip = false;
        }

        // Зовётся до того, как ваниль уменьшит таймер: обнулённый таймер возрождает в этом же тике
        public override void UpdateDead()
        {
            if (Player.whoAmI != Main.myPlayer)
                return;
            _deadTicks++;
            CanSkip = _deadTicks >= MinDeadTicks && Player.difficulty != PlayerDifficultyID.Hardcore
                && Player.respawnTimer > 0 && !_pvpDeath && !ThreatNear(Player.Center);
            if (CanSkip && PlayerInput.Triggers.JustPressed.Jump
                && !Main.drawingPlayerChat && !Main.editSign && !Main.editChest && !Main.blockInput && !Main.ingameOptionsWindow)
            {
                Player.respawnTimer = 0;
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

    // Подсказка под таймером «Respawn in N»: та же раскладка, что у Main.DrawInterface_35_YouDied
    public class RespawnSkipUI : ModSystem
    {
        public override void ModifyInterfaceLayers(List<GameInterfaceLayer> layers)
        {
            int at = layers.FindIndex(l => l.Name == "Vanilla: Death Text");
            var layer = new LegacyGameInterfaceLayer("SoA: Respawn Skip", Draw, InterfaceScaleType.UI);
            if (at >= 0)
                layers.Insert(at + 1, layer);
            else
                layers.Add(layer);
        }

        private static bool Draw()
        {
            Player player = Main.LocalPlayer;
            if (!player.dead || !player.GetModPlayer<RespawnSkipPlayer>().CanSkip)
                return true;

            float y = -60f + (player.lostCoins > 0 ? 50f + 24f : 50f) + 20f + 42f;
            string text = $"Press {JumpKey()} to respawn";
            DynamicSpriteFont font = FontAssets.MouseText.Value;
            Vector2 at = new(Main.screenWidth / 2f - font.MeasureString(text).X / 2f, Main.screenHeight / 2f + y);
            Color color = player.GetDeathAlpha(Color.Transparent);
            Terraria.Utils.DrawBorderString(Main.spriteBatch, text, at, color);
            return true;
        }

        private static string JumpKey()
        {
            if (PlayerInput.UsingGamepad)
                return "Jump";
            var keys = PlayerInput.CurrentProfile.InputModes[InputMode.Keyboard].KeyStatus[TriggerNames.Jump];
            return keys.Count > 0 ? keys[0] : "Jump";
        }
    }
}
