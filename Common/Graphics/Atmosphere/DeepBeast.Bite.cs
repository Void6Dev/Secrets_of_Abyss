using System.Reflection;
using Terraria;
using Terraria.DataStructures;
using Terraria.Localization;
using Terraria.ModLoader;

namespace SoADev.Common.Graphics.Atmosphere
{
    // Урон укуса. Спасают только здоровье, броня и снижение урона (и режим бога). Уклонения, неуязвимость
    // и «не умер, а остался с одной жизнью» — свои («Тёплый осколок») и из чужих модов — на него не действуют:
    // пока идёт укус, игра их не спрашивает
    public sealed partial class DeepBeast
    {
        private static bool _biting;

        private delegate bool OrigImmuneTo(Player player, PlayerDeathReason damageSource, int cooldownCounter, bool dodgeable);
        private delegate bool HookImmuneTo(OrigImmuneTo orig, Player player, PlayerDeathReason damageSource, int cooldownCounter, bool dodgeable);
        private delegate bool OrigPreKill(Player player, double damage, int hitDirection, bool pvp, ref bool playSound,
            ref bool genGore, ref PlayerDeathReason damageSource);
        private delegate bool HookPreKill(OrigPreKill orig, Player player, double damage, int hitDirection, bool pvp, ref bool playSound,
            ref bool genGore, ref PlayerDeathReason damageSource);

        private void LoadBite()
        {
            const BindingFlags Any = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
            MethodInfo immune = typeof(PlayerLoader).GetMethod("ImmuneTo", Any), preKill = typeof(PlayerLoader).GetMethod("PreKill", Any);
            if (immune == null || preKill == null)
            {
                Mod.Logger.Warn("PlayerLoader.ImmuneTo/PreKill не найдены: от укуса чудовища спасут эффекты возрождения");
                return;
            }
            MonoModHooks.Add(immune, (HookImmuneTo)BiteImmuneTo);
            MonoModHooks.Add(preKill, (HookPreKill)BitePreKill);
        }

        private static bool BiteImmuneTo(OrigImmuneTo orig, Player player, PlayerDeathReason damageSource, int cooldownCounter, bool dodgeable)
            => !_biting && orig(player, damageSource, cooldownCounter, dodgeable);

        private static bool BitePreKill(OrigPreKill orig, Player player, double damage, int hitDirection, bool pvp, ref bool playSound,
            ref bool genGore, ref PlayerDeathReason damageSource)
            => _biting || orig(player, damage, hitDirection, pvp, ref playSound, ref genGore, ref damageSource);

        private static void BiteHurt(Player player)
        {
            PlayerDeathReason reason = PlayerDeathReason.ByCustomReason(NetworkText.FromKey("Mods.SoADev.Misc.DeepBeastDeath", player.name));
            player.immune = false;
            player.immuneTime = 0;
            _biting = true;
            try
            {
                double dealt = player.Hurt(reason, BiteDamage, (int)_dir, dodgeable: false, knockback: 0f);
                if (dealt > 0.0 || player.dead || player.creativeGodMode)
                    return;
                // Чужой мод отменил сам удар: бьём ещё раз мимо его поправок, с той же бронёй
                var modifiers = new Player.HurtModifiers { DamageSource = reason, CooldownCounter = -1, HitDirection = (int)_dir };
                modifiers.FinalDamage *= 1f - player.endurance;
                player.Hurt(modifiers.ToHurtInfo(BiteDamage, player.statDefense, player.DefenseEffectiveness.Value, 0f, true));
            }
            finally
            {
                _biting = false;
            }
        }
    }
}
