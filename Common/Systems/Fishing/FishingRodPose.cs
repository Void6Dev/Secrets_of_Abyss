using System;
using System.Reflection;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.DataStructures;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Players;
using SoADev.Common.Weapons;

namespace SoADev.Common.Systems.Fishing
{
    // Удочка в руках. Наклон и изгиб считает FishingRodMotion; здесь они ложатся на позу:
    // передняя рука идёт через WeaponPose и поднимается вместе с удочкой, рукоять лежит
    // в кисти по показанной позе руки, удочка повёрнута на наклон, а согнутую текстуру
    // подставляет FishingRodBendLayer. Раскалённая леска заставляет удочку дрожать.
    // Бросок — свой, а не ванильный взмах через голову: в нём удочка остаётся в той же
    // хватке, что и в покое, и только наклоняется (UseStyle). Поэтому ни на замахе, ни
    // после броска удочка не прыгает.
    // Ванильная леска выходит из неповёрнутого кончика — пока удочка в руках, леску рисуем
    // сами: из повёрнутого и согнутого кончика, натянутую по нагрузке и светящуюся по жару.
    // Точку кончика считаем так же, как DrawProj_FishingLine. Дальность броска домножается
    // на силу замаха (FishingCastPlayer)
    public class FishingRodPose : GlobalItem
    {
        private const float MaxTremble = 0.04f;
        private const float TrembleHeat = 0.6f;

        // Передняя рука: угол в покое (как у ванильного кадра держания) и насколько она
        // поднимается вслед за наклоном удочки
        private const float RestArm = -1.4f;
        private const float ArmFollow = 0.7f;

        // Провис лески в долях её длины, когда удочку не тянут
        private const float MaxSag = 0.1f;

        // Ванилла рисует леску кусками по 12 пикселей; кусок длиннее текстуры не нарисовать
        private const float SegmentLength = 10f;

        // Волна от рывка бежит по леске, на полной тяге леска гудит
        private const float PulseWidth = 0.12f;
        private const float PulseAmplitude = 9f;
        private const float HumLoad = 0.7f;
        private const float HumAmplitude = 1.6f;

        private const float HaloWidth = 3f;
        private const float HaloStrength = 0.55f;
        private const float WhiteHotFrom = 0.85f;

        // Хватка ванильной удочки (ItemCheck_ApplyHoldStyle_Inner): вперёд на долю ширины
        // спрайта, вниз от макушки — на случай броска, когда держания ещё не было
        private const float HoldForwardOfWidth = 0.18f;
        private const float HoldBelowTop = 28f;

        private static readonly Color HotColor = new(255, 110, 40, 210);
        private static readonly Color WhiteHotColor = new(255, 225, 160, 230);
        private static readonly Color HaloColor = new(255, 90, 30, 0);
        private static readonly Color PulseColor = new(255, 220, 90, 230);
        private static readonly Color DefaultLineColor = new(200, 200, 200, 100);

        private static readonly Func<int, Color, Color> ApplyStringColor = typeof(Main)
            .GetMethod("TryApplyingPlayerStringColor", BindingFlags.Static | BindingFlags.NonPublic)
            ?.CreateDelegate<Func<int, Color, Color>>();

        public override bool AppliesToEntity(Item entity, bool lateInstantiation)
            => lateInstantiation && FishingRodStats.IsRod(entity);

        public override void Load()
        {
            On_Main.DrawProj_FishingLine += DrawStrainedLine;
        }

        // Своему броску нужны его фазы (FishingRodMotion.CastTicks): ванильные 8 тиков —
        // это щелчок, а не бросок
        public override void SetDefaults(Item item)
        {
            item.useAnimation = Math.Max(item.useAnimation, FishingRodMotion.CastTicks);
            item.useTime = Math.Max(item.useTime, FishingRodMotion.CastTicks);
        }

        // Дальность заброса — по силе замаха (FishingCastPlayer)
        public override void ModifyShootStats(Item item, Player player, ref Vector2 position, ref Vector2 velocity,
            ref int type, ref int damage, ref float knockback)
        {
            velocity *= player.GetModPlayer<FishingCastPlayer>().TakeThrowScale();
        }

        // Вызывается после ModItem.HoldStyle, так что itemLocation уже окончательный.
        // Ванилла зовёт хук и тогда, когда удочка в руке не видна (поплавка нет) — там позы нет
        public override void HoldStyle(Item item, Player player, Rectangle heldItemFrame)
        {
            if (item.holdStyle != 1)
                return;

            var motion = player.GetModPlayer<FishingRodMotion>();
            motion.HoldOffset = player.itemLocation - player.position;
            Pose(player, motion);
        }

        // Бросок: та же хватка, что и в покое, вместо ванильного взмаха
        public override void UseStyle(Item item, Player player, Rectangle heldItemFrame)
        {
            var motion = player.GetModPlayer<FishingRodMotion>();
            if (!motion.Casting)
                return;

            if (motion.HoldOffset is Vector2 offset)
                player.itemLocation = player.position + offset;
            else
            {
                player.itemLocation = VanillaGrip(player, heldItemFrame.Width);
                item.ModItem?.HoldStyle(player, heldItemFrame);
            }
            Pose(player, motion);
        }

        // Куда ванилла ставит удочку шириной spriteWidth в держании
        public static Vector2 VanillaGrip(Player player, int spriteWidth) => new(
            player.position.X + player.width * 0.5f + spriteWidth * HoldForwardOfWidth * player.direction,
            player.position.Y + HoldBelowTop);

        private static void Pose(Player player, FishingRodMotion motion)
        {
            ArmPose shown = WeaponPose.Apply(player, ArmPose.FrontOnly(RestArm - ArmFollow * motion.Tilt));
            Vector2 shift = Hand(player, shown.Front) - Hand(player, RestArm);
            player.itemLocation += shift;
            motion.GripShift = shift;

            float heat = player.GetModPlayer<FishingFightPlayer>().LineHeat;
            float tremble = MaxTremble * Terraria.Utils.GetLerpValue(TrembleHeat, 1f, heat, clamped: true) * Main.rand.NextFloat(-1f, 1f);
            player.itemRotation = (-motion.Tilt + tremble) * player.direction * player.gravDir;
        }

        private static Vector2 Hand(Player player, float rightFacingArm)
            => player.GetFrontHandPosition(Player.CompositeArmStretchAmount.Full, WeaponPose.World(player, rightFacingArm));

        private static void DrawStrainedLine(On_Main.orig_DrawProj_FishingLine orig, Projectile proj,
            ref float polePosX, ref float polePosY, Vector2 mountedCenter)
        {
            Player player = Main.player[proj.owner];
            var fisher = player.GetModPlayer<FishingFightPlayer>();
            if (!proj.TryGetGlobalProjectile(out FishingFight fight) || !player.GetModPlayer<FishingRodMotion>().Active)
            {
                orig(proj, ref polePosX, ref polePosY, mountedCenter);
                return;
            }

            Vector2 pole = PolePosition(proj, player, mountedCenter, out Color lineColor);
            polePosX = pole.X;
            polePosY = pole.Y;

            Vector2 texHalf = TextureAssets.FishingLine.Size() / 2f;
            Vector2 start = TurnWithRod(player, pole);
            Vector2 end = new Vector2(proj.Center.X, proj.position.Y + proj.height * 0.1f) + texHalf;
            fight.LineTip = start;

            float heat = fight.Fighting ? fisher.LineHeat : 0f;
            float load = fight.Fighting ? fisher.RodBend / FishingFightPlayer.MaxBend : 0f;
            FishingScene scene = FishingScenes.Of(fight);
            float pulse = fight.Fighting && scene != null ? scene.LinePulse : -1f;
            DrawLine(start, end, lineColor, heat, load, DrawNow, pulse, scene?.GoldenPulse == true);
        }

        private static readonly Action<DrawData> DrawNow = data => Main.EntitySpriteDraw(data);

        // Видимый кончик удочки в руке, с учётом её поворота. probe нужен только хукам лески
        // модовых удочек: они смотрят в нём владельца
        public static Vector2 RodTip(Projectile probe, Player player, Vector2 mountedCenter, out Color lineColor)
            => TurnWithRod(player, PolePosition(probe, player, mountedCenter, out lineColor));

        // Ванилла рисует каждый кусок лески со сдвигом на полтекстуры — видимая леска
        // начинается там же, где у неё. Удочка в руке сдвинута вместе с кистью, согнута
        // и повёрнута на itemRotation вокруг хвата
        private static Vector2 TurnWithRod(Player player, Vector2 pole)
        {
            var motion = player.GetModPlayer<FishingRodMotion>();
            Vector2 texHalf = TextureAssets.FishingLine.Size() / 2f;
            Vector2 pivot = player.itemLocation + new Vector2(0f, player.gfxOffY);
            Vector2 tip = pole + texHalf + motion.GripShift + new Vector2(0f, TipDrop(player, motion));
            return pivot + (tip - pivot).RotatedBy(player.itemRotation);
        }

        private static float TipDrop(Player player, FishingRodMotion motion)
        {
            int type = player.HeldItem.type;
            if (player.gravDir != 1f || !FishingRodStats.IsRod(player.HeldItem) || !TextureAssets.Item[type].IsLoaded)
                return 0f;
            return RodBendTextures.TipDrop(TextureAssets.Item[type].Value, motion.Bend);
        }

        // Повтор DrawProj_FishingLine до точки, где ванилла начинает рисовать
        private static Vector2 PolePosition(Projectile proj, Player player, Vector2 mountedCenter, out Color lineColor)
        {
            float x = mountedCenter.X;
            float y = mountedCenter.Y + player.gfxOffY;
            if (player.mount.Active && player.mount.Type == MountID.Wolf)
            {
                x -= player.direction * 14;
                y += 10f;
            }

            int type = player.HeldItem.type;
            lineColor = VanillaLineColor(type);
            ItemLoader.ModifyFishingLine(proj, ref x, ref y, ref lineColor);
            if (ApplyStringColor != null)
                lineColor = ApplyStringColor(player.stringColor, lineColor);

            if (VanillaTip(type, out int forward, out int up))
            {
                x += forward * player.direction;
                if (player.direction < 0)
                    x -= 13f;
                y -= up * player.gravDir;
            }
            if (player.gravDir == -1f)
                y -= 12f;

            return player.RotatedRelativePoint(new Vector2(x, y) + new Vector2(8f)) - new Vector2(8f);
        }

        private static Color VanillaLineColor(int type) => type switch
        {
            ItemID.GoldenFishingRod => new Color(100, 180, 230, 100),
            ItemID.MechanicsRod => new Color(250, 90, 70, 100),
            ItemID.FisherofSouls => new Color(203, 190, 210, 100),
            ItemID.Fleshcatcher => new Color(183, 77, 112, 100),
            ItemID.HotlineFishingHook => new Color(255, 226, 116, 100),
            ItemID.BloodFishingRod => new Color(200, 100, 100, 100),
            ItemID.ScarabFishingRod => new Color(100, 100, 200, 100),
            _ => DefaultLineColor,
        };

        // Точка лески у ванильных удочек: вперёд от центра и вверх
        private static bool VanillaTip(int type, out int forward, out int up)
        {
            (forward, up) = type switch
            {
                ItemID.WoodFishingPole => (43, 36),
                ItemID.ReinforcedFishingPole => (43, 34),
                ItemID.FiberglassFishingPole => (46, 34),
                ItemID.FisherofSouls => (43, 34),
                ItemID.GoldenFishingRod => (43, 30),
                ItemID.MechanicsRod => (43, 30),
                ItemID.SittingDucksFishingRod => (43, 30),
                ItemID.Fleshcatcher => (47, 36),
                ItemID.HotlineFishingHook => (47, 32),
                ItemID.BloodFishingRod => (44, 32),
                ItemID.ScarabFishingRod => (44, 32),
                _ => (0, 0),
            };
            return forward != 0;
        }

        // Леска — квадратичная кривая от кончика к поплавку: провисает, пока нагрузка мала,
        // и вытягивается в струну на полной тяге. С жаром наливается оранжевым, у предела —
        // почти белым, и вокруг неё светится ореол. pulse — где по длине бежит волна от рывка
        // (меньше нуля — волны нет), точный рывок несёт золотой отсвет. Куски отдаются в emit: при отрисовке
        // снаряда — сразу в батч, в слое игрока — в его кэш
        public static void DrawLine(Vector2 start, Vector2 end, Color baseColor, float heat, float load, Action<DrawData> emit,
            float pulse = -1f, bool goldenPulse = false)
        {
            Texture2D texture = TextureAssets.FishingLine.Value;
            float distance = Vector2.Distance(start, end);
            Vector2 control = (start + end) / 2f + new Vector2(0f, distance * MaxSag * (1f - MathHelper.Clamp(load, 0f, 1f)));
            int segments = Math.Max(1, (int)MathF.Ceiling(distance / SegmentLength));

            float glow = Terraria.Utils.GetLerpValue(FishingFight.GlowHeat, 1f, heat, clamped: true);
            Color hot = Color.Lerp(HotColor, WhiteHotColor, Terraria.Utils.GetLerpValue(WhiteHotFrom, 1f, heat, clamped: true));
            float flicker = 0.85f + 0.15f * MathF.Sin(Main.GlobalTimeWrappedHourly * 40f);
            var origin = new Vector2(texture.Width / 2f, 0f);

            Vector2 across = distance > 1f ? new Vector2(start.Y - end.Y, end.X - start.X) / distance : Vector2.UnitY;
            float hum = HumAmplitude * Terraria.Utils.GetLerpValue(HumLoad, 1f, load, clamped: true);
            Vector2 previous = start;
            for (int i = 1; i <= segments; i++)
            {
                float t = i / (float)segments;
                Vector2 point = Vector2.Lerp(Vector2.Lerp(start, control, t), Vector2.Lerp(control, end, t), t);
                float near = pulse < 0f ? 0f : MathF.Exp(-MathF.Pow((t - pulse) / PulseWidth, 2f));
                float still = 4f * t * (1f - t);
                point += across * still * (near * PulseAmplitude * (1f - pulse * 0.5f)
                    + hum * MathF.Sin(Main.GlobalTimeWrappedHourly * 70f + t * 9f));
                Vector2 delta = point - previous;
                float rotation = delta.ToRotation() - MathHelper.PiOver2;
                var frame = new Rectangle(0, 0, texture.Width, Math.Min(texture.Height, (int)MathF.Ceiling(delta.Length())));
                Vector2 at = previous - Main.screenPosition;

                Color lit = Lighting.GetColor((int)(previous.X / 16f), (int)(previous.Y / 16f), baseColor);
                if (goldenPulse)
                    lit = Color.Lerp(lit, PulseColor, near);
                emit(new DrawData(texture, at, frame, Color.Lerp(lit, hot, glow), rotation, origin, 1f, SpriteEffects.None));
                if (glow > 0f)
                {
                    emit(new DrawData(texture, at, frame, HaloColor * (glow * flicker * HaloStrength), rotation, origin,
                        new Vector2(HaloWidth, 1f), SpriteEffects.None));
                }
                previous = point;
            }
        }
    }
}
