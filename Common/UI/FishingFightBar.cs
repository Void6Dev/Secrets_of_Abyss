using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.ModLoader;
using Terraria.UI;
using SoADev.Common.Players;
using SoADev.Common.Systems.Fishing;

namespace SoADev.Common.UI
{
    // Интерфейс рыбалки: прибор схватки (FishingDevice), «!» над головой, пока рыба клюёт, и
    // шкала силы с зоной удачного заброса на замахе (FishingCastPlayer). Всё рисуется в мировых
    // координатах с зумом игры, по сетке 2px
    public class FishingFightBar : ModSystem
    {
        // Шкала замаха: рама из FishingHud.png и её жёлоб
        private const int TrackWidth = 80;
        private const int ChargeHeight = 6;
        private const int TrackX = 6;
        private const int TrackY = 6;
        private const int HeadClearance = 22;
        private const int ArtPixel = PixelMask.ArtPixel;
        private static readonly Rectangle ChargeFrame = new(0, 28, 92, 18);
        private static readonly Rectangle Needle = new(232, 28, 10, 22);
        private static readonly Rectangle BiteMark = new(168, 48, 12, 24);
        private static readonly Rectangle BiteSquashed = new(184, 48, 16, 18);

        // «!»: всплывает снизу за PopTicks, потом покачивается
        private const int PopTicks = 6;
        private const int FlashTicks = 4;
        private const int BobTicks = 15;

        private static readonly Color GoodZoneColor = new(150, 104, 40);
        private static readonly Color GoodZoneLight = new(196, 146, 62);
        private static readonly Color PerfectZoneColor = new(255, 208, 71);
        private static readonly Color PerfectZoneLight = new(255, 246, 196);
        private static readonly Color GoodNeedle = new(150, 246, 170);

        private readonly FishingDevice _device = new();

        // Прибор живёт по игровым тикам и доигрывает итог, когда поплавка уже нет
        public override void PostUpdateDusts()
        {
            if (!Main.dedServ)
                _device.Update(LocalBobber(fightingOnly: true));
        }

        public override void ModifyInterfaceLayers(List<GameInterfaceLayer> layers)
        {
            if (Main.gameMenu || (!_device.Visible && LocalBobber() == null && !Main.LocalPlayer.GetModPlayer<FishingCastPlayer>().Charging))
                return;

            layers.Insert(0, new LegacyGameInterfaceLayer("SoADev: Fishing Fight", () =>
            {
                var caster = Main.LocalPlayer.GetModPlayer<FishingCastPlayer>();
                FishingFight bobber = LocalBobber();
                _device.Draw(Main.spriteBatch);
                if (caster.Charging)
                    DrawCharge(Main.spriteBatch, caster);
                else if (bobber?.Biting == true)
                    DrawBite(Main.spriteBatch, bobber);
                return true;
            }, InterfaceScaleType.Game));
        }

        // Поплавок игрока, на котором идёт схватка или клюёт рыба
        private static FishingFight LocalBobber(bool fightingOnly = false)
        {
            for (int i = 0; i < Main.maxProjectiles; i++)
            {
                Projectile projectile = Main.projectile[i];
                if (projectile.active && projectile.bobber && projectile.owner == Main.myPlayer
                    && projectile.TryGetGlobalProjectile(out FishingFight fight) && (fight.Fighting || (fight.Biting && !fightingOnly)))
                    return fight;
            }
            return null;
        }

        // Шкала замаха: тусклая золотая зона хорошего заброса со светлой серединой идеального и
        // бегунок силы, который ходит туда-обратно. Бегунок в зоне светится — отпускай
        private static void DrawCharge(SpriteBatch sb, FishingCastPlayer caster)
        {
            Player player = Main.LocalPlayer;
            Vector2 top = player.Top - Main.screenPosition;
            int x = Even(top.X - ChargeFrame.Width / 2f);
            int y = Even(top.Y + player.gfxOffY - HeadClearance - ChargeFrame.Height);
            int trackX = x + TrackX;
            int trackY = y + TrackY;

            sb.Draw(FishingArt.Hud, new Vector2(x, y), ChargeFrame, Color.White);
            FillSpan(sb, trackX, trackY, caster.ZoneCenter - caster.GoodHalf, caster.ZoneCenter + caster.GoodHalf, GoodZoneColor, GoodZoneLight);
            FillSpan(sb, trackX, trackY, caster.ZoneCenter - caster.PerfectHalf, caster.ZoneCenter + caster.PerfectHalf, PerfectZoneColor, PerfectZoneLight);

            float miss = MathF.Abs(caster.Power - caster.ZoneCenter);
            Color needle = miss <= caster.GoodHalf && miss > caster.PerfectHalf ? GoodNeedle : Color.White;
            int needleX = trackX + Math.Clamp(Even(TrackWidth * caster.Power), 0, TrackWidth) - Needle.Width / 2;
            int lift = miss <= caster.PerfectHalf ? ArtPixel : 0;
            sb.Draw(FishingArt.Hud, new Vector2(Even(needleX), y - ArtPixel - lift), Needle, needle);
        }

        // Отрезок шкалы от from до to (в долях), не уже одного арт-пикселя; верхний ряд светлее
        private static void FillSpan(SpriteBatch sb, int trackX, int trackY, float from, float to, Color color, Color light)
        {
            int left = Even(TrackWidth * MathHelper.Clamp(from, 0f, 1f));
            int right = Math.Max(left + ArtPixel, Even(TrackWidth * MathHelper.Clamp(to, 0f, 1f)));
            SoAHudDraw.Fill(sb, new Rectangle(trackX + left, trackY, right - left, ChargeHeight), color);
            SoAHudDraw.Fill(sb, new Rectangle(trackX + left, trackY, right - left, ArtPixel), light);
        }

        private static void DrawBite(SpriteBatch sb, FishingFight fight)
        {
            Player player = Main.LocalPlayer;
            int ticks = fight.BiteTicks;
            int rise = Math.Max(0, PopTicks - ticks) * ArtPixel;
            int bob = ticks >= PopTicks && ticks / BobTicks % 2 == 1 ? -ArtPixel : 0;
            Rectangle mark = ticks < FlashTicks ? BiteSquashed : BiteMark;

            Vector2 top = player.Top - Main.screenPosition;
            int bottom = Even(top.Y + player.gfxOffY - HeadClearance) + rise + bob;
            sb.Draw(FishingArt.Hud, new Vector2(Even(top.X - mark.Width / 2f), bottom - mark.Height), mark, Color.White);
        }

        private static int Even(float value) => PixelMask.Even(value);
    }
}
