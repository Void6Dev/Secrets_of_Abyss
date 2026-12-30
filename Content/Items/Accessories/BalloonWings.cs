using System.Collections.Generic;
using System.IO;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.Localization;
using Terraria.ModLoader;
using Terraria.ModLoader.IO;
using SoADev.Content.Items.Materials.MonsterDrops;

namespace SoADev.Content.Items.Accessories
{
    // «Крылья на шариках» — Связка шариков + любые крылья + Душа слияния (верстак Тинкера).
    // Запоминает, какие крылья ушли в крафт, и летает ровно как они: Item.wingSlot подменяется
    // слотом взятых крыльев, поэтому полёт, вид на спине и запрет вторых крыльев даёт сама ванилла.
    // Хуки модовых крыльев (скорости, планирование, их UpdateAccessory) пробрасываются в их ModItem.
    // Поверх — всё от Связки шариков: облако/метель/песчаная буря и усиленный прыжок
    public class BalloonWings : ModItem
    {
        public int WingType; // ItemID взятых крыльев, 0 — не привязаны
        // Кэш образца для проброса хуков модовых крыльев. Образец не меняется, а заменяется целиком,
        // поэтому копии предмета могут делить один и тот же
        [CloneByReference] private Item _wings;

        public override void SetDefaults()
        {
            Item.width = 30;
            Item.height = 30;
            Item.accessory = true;
            Item.rare = ItemRarityID.LightPurple;
            Item.value = Item.sellPrice(gold: 10);
            Item.balloonSlot = ArmorIDs.Balloon.BundleofBalloons;
            ApplyWings();
        }

        private Item Wings
        {
            get
            {
                if (WingType <= 0)
                    return null;
                if (_wings == null || _wings.type != WingType)
                {
                    _wings = new Item();
                    _wings.SetDefaults(WingType);
                }
                return _wings;
            }
        }

        // Переносит слот крыльев и редкость на наш предмет (после SetDefaults, загрузки, сети)
        private void ApplyWings()
        {
            Item wings = Wings;
            if (wings == null || wings.wingSlot <= 0)
            {
                WingType = 0;
                Item.wingSlot = -1;
                return;
            }
            Item.wingSlot = wings.wingSlot;
            Item.rare = System.Math.Max(ItemRarityID.LightPurple, wings.rare);
        }

        public void Bind(int wingType)
        {
            WingType = wingType;
            _wings = null;
            ApplyWings();
        }

        public override void OnCreated(ItemCreationContext context)
        {
            if (context is not RecipeItemCreationContext recipe)
                return;
            foreach (Item consumed in recipe.ConsumedItems)
            {
                if (consumed.wingSlot > 0 && consumed.type != Type)
                {
                    Bind(consumed.type);
                    return;
                }
            }
        }

        public override void UpdateAccessory(Player player, bool hideVisual)
        {
            // Связка шариков (ванилла, Player.ApplyEquipFunctional для 1164)
            player.GetJumpState(ExtraJump.CloudInABottle).Enable();
            player.GetJumpState(ExtraJump.SandstormInABottle).Enable();
            player.GetJumpState(ExtraJump.BlizzardInABottle).Enable();
            player.jumpBoost = true;

            // У модовых крыльев свои эффекты могут жить в UpdateAccessory (например, время полёта)
            Wings?.ModItem?.UpdateAccessory(player, hideVisual);
        }

        public override void VerticalWingSpeeds(Player player, ref float ascentWhenFalling, ref float ascentWhenRising,
            ref float maxCanAscendMultiplier, ref float maxAscentMultiplier, ref float constantAscend)
        {
            Wings?.ModItem?.VerticalWingSpeeds(player, ref ascentWhenFalling, ref ascentWhenRising,
                ref maxCanAscendMultiplier, ref maxAscentMultiplier, ref constantAscend);
        }

        public override void HorizontalWingSpeeds(Player player, ref float speed, ref float acceleration)
        {
            Wings?.ModItem?.HorizontalWingSpeeds(player, ref speed, ref acceleration);
        }

        // true — парит сама ванилла: гравитация / 3 и потолок скорости падения. С false она не трогает
        // скорость вовсе, и игрок висит, пока держит прыжок, — поэтому для ванильных крыльев true
        public override bool WingGlidingSpeeds(Player player, ref float gravityMultiplier, ref float maxSpeedMultiplier)
        {
            return Wings?.ModItem?.WingGlidingSpeeds(player, ref gravityMultiplier, ref maxSpeedMultiplier) ?? true;
        }

        public override void ModifyTooltips(List<TooltipLine> tooltips)
        {
            string text = WingType > 0
                ? Language.GetTextValue("Mods.SoADev.Misc.BalloonWings.Bound", Lang.GetItemNameValue(WingType))
                : Language.GetTextValue("Mods.SoADev.Misc.BalloonWings.Unbound");
            tooltips.Add(new TooltipLine(Mod, "BoundWings", text));
        }

        public override void SaveData(TagCompound tag)
        {
            if (WingType <= 0)
                return;
            // Модовые крылья храним по имени: ItemID модов меняется между загрузками
            Item wings = Wings;
            if (wings.ModItem != null)
                tag["wingsMod"] = wings.ModItem.FullName;
            else
                tag["wings"] = WingType;
        }

        public override void LoadData(TagCompound tag)
        {
            int type = 0;
            if (tag.TryGet("wingsMod", out string fullName))
            {
                if (ModContent.TryFind(fullName, out ModItem modItem))
                    type = modItem.Type;
            }
            else if (tag.TryGet("wings", out int vanilla))
                type = vanilla;
            Bind(type);
        }

        public override void NetSend(BinaryWriter writer) => writer.Write(WingType);

        public override void NetReceive(BinaryReader reader) => Bind(reader.ReadInt32());

        public override void AddRecipes()
        {
            CreateRecipe()
                .AddIngredient(ItemID.BundleofBalloons)
                .AddRecipeGroup(SoARecipeGroups.AnyWings)
                .AddIngredient<SoulOfFusion>()
                .AddTile(TileID.TinkerersWorkbench)
                .DisableDecraft() // распад в мерцании выдал бы первые крылья группы, а не взятые
                .Register();
        }
    }
}
