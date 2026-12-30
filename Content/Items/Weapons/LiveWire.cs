using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.Localization;
using Terraria.ModLoader;
using Terraria.ModLoader.IO;
using SoADev.Content.Buffs;
using SoADev.Content.Projectiles;

namespace SoADev.Content.Items.Weapons
{
    // Живой провод: угорь, пойманный на удочку, работает как кнут. Доступен с начала:
    // клюёт в Затопленном порту (зона I) и Чёрном лесу, реже — в обычном океане и в лесных прудах,
    // изредка попадается в ящике прилива (TideCrate).
    // Метка кнута: прислужники бьют сильнее, а их удар по меченому иногда даёт разряд
    // в соседнего врага (LiveWireTagNPC).
    // Секрет (в подсказке не объясняется): угря можно откормить — каждый KillsPerStep-й враг,
    // добитый самим кнутом, удлиняет его на 1%, до MaxSteps%. В подсказке только голое число
    // съеденных. Счёт живёт на предмете (сохраняется), длина уходит в снаряд через ai[1].
    // Лист кнута нарисован скриптом
    public class LiveWire : ModItem
    {
        private const int WhipDamage = 22;
        private const float WhipKnockback = 1.5f;
        private const float WhipShootSpeed = 4f;
        private const int SwingTicks = 30;

        public const int KillsPerStep = 25;
        public const int MaxSteps = 35;
        private const float GrowthPerStep = 0.01f;

        private static readonly Color FedColor = new(110, 170, 220);

        private int _kills;

        private int Steps => Math.Min(_kills / KillsPerStep, MaxSteps);
        public float Growth => Steps * GrowthPerStep;

        public override LocalizedText Tooltip => base.Tooltip.WithFormatArgs(LiveWireTag.TagDamage);

        public override void SetDefaults()
        {
            Item.DefaultToWhip(ModContent.ProjectileType<LiveWireProjectile>(), WhipDamage, WhipKnockback, WhipShootSpeed, SwingTicks);
            Item.width = 30;
            Item.height = 30;
            Item.rare = ItemRarityID.Green;
            Item.value = Item.sellPrice(gold: 1, silver: 20);
        }

        public override bool MeleePrefix() => true;

        public override bool Shoot(Player player, EntitySource_ItemUse_WithAmmo source, Vector2 position, Vector2 velocity, int type, int damage, float knockback)
        {
            Projectile.NewProjectile(source, position, velocity, type, damage, knockback, player.whoAmI, 0f, Growth);
            return false;
        }

        // Зовёт снаряд кнута у владельца, когда его удар добил врага
        public void Feed(Player player, NPC victim)
        {
            if (!CountsAsFood(victim) || Steps >= MaxSteps)
                return;
            _kills++;
            if (_kills % KillsPerStep == 0)
                ShowGrowth(player, Steps >= MaxSteps);
        }

        private static bool CountsAsFood(NPC npc)
            => !npc.friendly && !npc.SpawnedFromStatue && !NPCID.Sets.CountsAsCritter[npc.type] && npc.lifeMax > 5;

        // Угорь подрос: молнии, вспышка и треск вокруг игрока (LiveWireSurge, видят все).
        // На последнем шаге — сильнее
        private void ShowGrowth(Player player, bool maxed)
            => Projectile.NewProjectile(player.GetSource_ItemUse(Item), player.Center, Vector2.Zero,
                ModContent.ProjectileType<LiveWireSurge>(), 0, 0f, player.whoAmI, maxed ? 1f : 0f);

        // Голое число съеденных — без подписи, пусть игрок гадает
        public override void ModifyTooltips(List<TooltipLine> tooltips)
        {
            if (_kills > 0)
                tooltips.Add(new TooltipLine(Mod, "Fed", _kills.ToString()) { OverrideColor = FedColor });
        }

        public override void SaveData(TagCompound tag)
        {
            if (_kills > 0)
                tag["kills"] = _kills;
        }

        public override void LoadData(TagCompound tag)
            => _kills = Math.Clamp(tag.GetInt("kills"), 0, KillsPerStep * MaxSteps);

        public override void NetSend(BinaryWriter writer) => writer.Write(_kills);

        public override void NetReceive(BinaryReader reader) => _kills = reader.ReadInt32();
    }
}
