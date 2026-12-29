using System;
using System.Globalization;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.GameContent;
using Terraria.ModLoader;
using SoADev.Common.Config;
using SoADev.Content.Projectiles;
using SoADev.Dev;

namespace SoADev.Content.NPCs.Bosses.KingCrab
{
    // ОТЛАДКА ПОЛИРОВКИ (/soacrab, Dev/Commands/CrabDebugCommand.cs; только одиночная игра и dev-сборка):
    // вызвать атаку, выставить здоровье и темп, заморозить короля в клипе — галерея поз.
    // Оверлей хитбоксов (SoADevConfig.ShowBossHitboxes) рисует то, что на самом деле ранит:
    // тушу, зону короны, хитбоксы клешней и снарядов. Без него правило «что видишь — то и ранит»
    // не проверить.
    public partial class King_crab
    {
        private float _debugTempo;   // > 0 — темп атак вместо темпа по здоровью
        private string _debugPose;   // не null — король стоит и повторяет этот клип

        private static readonly Color DebugBodyColor = new(255, 80, 80);
        private static readonly Color DebugCrownColor = new(255, 215, 90);
        private static readonly Color DebugClawColor = new(255, 140, 40);
        private static readonly Color DebugProjColor = new(90, 220, 255);

        internal static string DebugAttackNames => string.Join(", ", Phase1Attacks.Concat(Phase2Attacks).Concat(CrownHandAttacks));

        private bool DebugBusy => State is CrabState.Intro or CrabState.Phase2Transition or CrabState.Dying
            or CrabState.CourtDuel or CrabState.OceanRage
            || PassingThroughTiles;

        // /soacrab arena: годится ли место под ногами и какую сушу подобрала бы система
        internal static string DebugArena(Player player)
        {
            if (!CrabArena.FloorUnder(player, out Point floor))
                return "No floor underfoot.";
            ArenaReport local = CrabArena.Evaluate(floor.X, floor.Y);
            string galleon = CrabArena.InGalleon(floor) ? " (inside the galleon)" : "";
            if (local.Suitable)
                return $"Arena OK here{galleon}: left {local.Left}, right {local.Right} tiles.";
            string land = CrabArena.FindLand(floor, out ArenaReport site)
                ? $"Nearest land: tile {site.FloorX},{site.FloorY}, left {site.Left}, right {site.Right}."
                : "No land found nearby.";
            return $"Unsuitable{galleon}: {local.Flaws}. {land}";
        }

        internal string DebugForceAttack(string name)
        {
            // Атаки за корону — только в финале и пока корона на игроке
            if (Enum.TryParse(name, true, out CrabState hand) && Array.IndexOf(CrownHandAttacks, hand) >= 0)
            {
                if (!InCrownWar || _warOwner < 0 || DebugBusy)
                    return "Wear the crown first (/soacrabcrown).";
                StartAttack(hand);
                return $"Attack: {hand}.";
            }
            if (!Enum.TryParse(name, true, out CrabState attack)
                || (Array.IndexOf(Phase1Attacks, attack) < 0 && Array.IndexOf(Phase2Attacks, attack) < 0))
                return "Unknown attack. Attacks: " + DebugAttackNames;
            if (DebugBusy)
                return "The King is busy (scene, underground, rage or dying). Try again in a moment.";
            _debugPose = null;
            StartAttack(attack);
            return $"Attack: {attack}.";
        }

        internal string DebugSetHealth(string arg)
        {
            if (!float.TryParse(arg, NumberStyles.Float, CultureInfo.InvariantCulture, out float share))
                return "Usage: /soacrab hp <0-1>, e.g. 0.3";
            share = MathHelper.Clamp(share, 0.01f, 1f);
            NPC.life = Math.Max(1, (int)(NPC.lifeMax * share));
            return $"HP: {NPC.life}/{NPC.lifeMax}.";
        }

        internal string DebugSetTempo(string arg)
        {
            if (arg.Equals("off", StringComparison.OrdinalIgnoreCase))
            {
                _debugTempo = 0f;
                return "Tempo follows health again.";
            }
            if (!float.TryParse(arg, NumberStyles.Float, CultureInfo.InvariantCulture, out float tempo))
                return "Usage: /soacrab tempo <0.3-2|off>";
            _debugTempo = MathHelper.Clamp(tempo, 0.3f, 2f);
            return $"Tempo: {_debugTempo:0.##} (from the next attack).";
        }

        internal string DebugPose(string clip)
        {
            if (clip.Equals("off", StringComparison.OrdinalIgnoreCase))
            {
                _debugPose = null;
                return "Pose off: the King fights again.";
            }
            _anim ??= BuildAnimPlayer();
            if (!_anim.HasClip(clip))
                return "Unknown clip. Clip names are in King_crab.Clips.cs (idle, claw_slam, sweep_dash, roar...).";
            if (DebugBusy)
                return "The King is busy (scene, underground, rage or dying). Try again in a moment.";
            if (_debugPose == null)
                EnterState(CrabState.Scuttle, PauseBetweenAttacks());
            _debugPose = clip;
            _labSeek = 0f; // с первого кадра — и на паузе лаборатории тоже
            _labHold = 0;
            return $"Pose: {clip}. '/soacrab pose off' to resume.";
        }

        partial void DevTempo(ref float tempo)
        {
            if (_debugTempo > 0f)
                tempo = _debugTempo;
        }

        // Последним слоем PreDraw: то, что ранит, — контуром
        private void DrawDebugHitboxes(SpriteBatch sb)
        {
            if (SoADevConfig.Instance?.ShowBossHitboxes != true && !RigLab.ShowHitboxes)
                return;

            bool bodyHurts = NPC.damage > 0 && !BodyHarmless;
            DrawDebugRect(sb, NPC.Hitbox, bodyHurts ? DebugBodyColor : DebugBodyColor * 0.35f); // тускло — туша не ранит
            if (CrownExposed)
                DrawDebugRect(sb, CrownZone(), DebugCrownColor);
            if (ClawStrikeHitbox(out Rectangle claw))
                DrawDebugRect(sb, claw, DebugClawColor);

            foreach (Projectile p in Main.ActiveProjectiles)
            {
                if (!p.hostile || p.ModProjectile is not (KingCrabShockwave or KingCrabWave or KingCrabBubble
                        or KingCrabSandClaw or KingCrabTidalWall))
                    continue;
                DrawDebugRect(sb, p.Hitbox, DebugProjColor);
            }
        }

        private static void DrawDebugRect(SpriteBatch sb, Rectangle r, Color c)
        {
            Texture2D px = TextureAssets.MagicPixel.Value;
            Rectangle src = new(0, 0, 1, 1);
            Vector2 at = r.TopLeft() - Main.screenPosition;
            const int t = 2;
            sb.Draw(px, new Rectangle((int)at.X, (int)at.Y, r.Width, t), src, c);
            sb.Draw(px, new Rectangle((int)at.X, (int)at.Y + r.Height - t, r.Width, t), src, c);
            sb.Draw(px, new Rectangle((int)at.X, (int)at.Y, t, r.Height), src, c);
            sb.Draw(px, new Rectangle((int)at.X + r.Width - t, (int)at.Y, t, r.Height), src, c);
        }
    }
}
