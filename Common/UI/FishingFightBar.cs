using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.GameContent;
using Terraria.ModLoader;
using Terraria.UI;
using SoA.Common.Players;
using SoA.Common.Systems.Fishing;

namespace SoA.Common.UI
{
    // Интерфейс вываживания, весь у поплавка (FishingFight.PullAnchor). Над поплавком —
    // сколько лески уже выбрано и насколько раскалена леска, справа — тень рыбы: по ней
    // видно только размер, что на крючке — показывает лишь зелье сонара. Вокруг поплавка по дуге ходит
    // стрелка, куда тянуть, — ровно на том расстоянии от него, где тяга полная. Зеленеет, когда тяга попадает, краснеет, когда тянут мимо. Перед
    // поворотом рядом проступает призрачная стрелка цели, перед рывком стрелка мигает
    // рыжим, в рывке обведена рыжим; перед метаниями ещё и дрожит, в метаниях обведена рыжим. В броске к берегу вместо стрелки «||» — отпусти;
    // тянешь — значок краснеет и мигает тем чаще, чем меньше держится крючок.
    // До подсечки, пока рыба клюёт, над головой горит «!». На замахе перед забросом —
    // шкала силы с зоной удачного заброса (FishingCastPlayer). Всё рисуется в мировых
    // координатах с зумом игры, по сетке 2px
    public class FishingFightBar : ModSystem
    {
        private const int TrackWidth = 64;
        private const int ProgressHeight = 4;
        private const int HeatHeight = 4;
        private const int ChargeHeight = 6;
        private const int MarkerWidth = 2;
        private const int MarkerOverhang = 2;
        private const int Border = 2;
        private const int Gap = 2;
        private const int HeadClearance = 22;
        private const int BobberClearance = 20;
        private const int SilhouetteSize = 20;

        // Арт-пиксель интерфейса и стрелка: сетка 13x13 клеток с обводкой. Маски стрелки
        // растеризуются под угол с шагом в несколько градусов и кэшируются
        private const int ArtPixel = 2;
        private const int ArrowGrid = 13;
        private const float ArrowAngleStep = MathF.PI / 60f;
        private const float BadMatch = 0.2f;

        // «!»: всплывает снизу за PopTicks, потом покачивается
        private const int PopTicks = 6;
        private const int FlashTicks = 4;
        private const int BobTicks = 15;

        private const byte Empty = 0;
        private const byte Outline = 1;
        private const byte Fill = 2;

        private static readonly Color FrameColor = new(20, 24, 40, 220);
        private static readonly Color TrackColor = new(46, 52, 78, 220);
        private static readonly Color ProgressColor = new(90, 190, 220);
        private static readonly Color CoolHeatColor = new(150, 70, 40);
        private static readonly Color HotHeatColor = new(255, 120, 40);
        private static readonly Color WhiteHeatColor = new(255, 230, 170);
        private static readonly Color DangerColor = new(235, 70, 60);
        private static readonly Color WarnColor = new(255, 170, 60);
        private static readonly Color ArrowColor = new(245, 245, 235);
        private static readonly Color ArrowHitColor = new(130, 235, 150);
        private static readonly Color ArrowMissColor = new(240, 110, 90);
        private static readonly Color GhostColor = new(255, 170, 60, 170);
        private static readonly Color SlackColor = new(120, 200, 255);
        private static readonly Color OutlineColor = new(20, 24, 40, 230);
        private static readonly Color BiteColor = new(255, 220, 90);
        private static readonly Color ShadowFill = new(10, 14, 26, 220);
        private static readonly Color ShadowRim = new(70, 90, 130, 160);
        private static readonly Color GoodZoneColor = new(150, 120, 50);
        private static readonly Color PerfectZoneColor = new(255, 220, 90);

        private static readonly Dictionary<int, byte[,]> ArrowMasks = new();

        // Тени рыбы: мелкая, средняя, крупная; удары хвостом в секунду
        private const float ShadowCalmBeats = 4f;
        private const float ShadowDashBeats = 12f;
        private static readonly byte[][][,] FishShadows =
        {
            BuildFishShadows(9, 4),
            BuildFishShadows(12, 5),
            BuildFishShadows(15, 6),
        };
        private static readonly byte[,] BiteMask = MaskFrom(
            ".##.",
            ".##.",
            ".##.",
            ".##.",
            ".##.",
            "....",
            ".##.",
            ".##.");
        private static readonly byte[,] ReleaseMask = MaskFrom(
            "##.##",
            "##.##",
            "##.##",
            "##.##",
            "##.##",
            "##.##",
            "##.##");

        public override void Unload()
        {
            ArrowMasks.Clear();
        }

        public override void ModifyInterfaceLayers(List<GameInterfaceLayer> layers)
        {
            if (Main.gameMenu || (LocalBobber() == null && !Main.LocalPlayer.GetModPlayer<FishingCastPlayer>().Charging))
                return;

            layers.Insert(0, new LegacyGameInterfaceLayer("SoA: Fishing Fight", () =>
            {
                var caster = Main.LocalPlayer.GetModPlayer<FishingCastPlayer>();
                FishingFight bobber = LocalBobber();
                if (caster.Charging)
                    DrawCharge(Main.spriteBatch, caster);
                else if (bobber?.Fighting == true)
                    DrawFight(Main.spriteBatch, bobber);
                else if (bobber?.Biting == true)
                    DrawBite(Main.spriteBatch, bobber);
                return true;
            }, InterfaceScaleType.Game));
        }

        // Поплавок игрока, на котором идёт схватка или клюёт рыба
        private static FishingFight LocalBobber()
        {
            for (int i = 0; i < Main.maxProjectiles; i++)
            {
                Projectile projectile = Main.projectile[i];
                if (projectile.active && projectile.bobber && projectile.owner == Main.myPlayer
                    && projectile.TryGetGlobalProjectile(out FishingFight fight) && (fight.Fighting || fight.Biting))
                    return fight;
            }
            return null;
        }

        private static void DrawFight(SpriteBatch sb, FishingFight fight)
        {
            float time = Main.GlobalTimeWrappedHourly;
            Vector2 center = fight.PullAnchor - Main.screenPosition;
            DrawBars(sb, fight, center, time);

            Vector2 arrowAt = center + FishingFight.ArrowVector(fight.Angle) * FishingFight.PullFullRange;
            bool blink = MathF.Sin(time * 30f) > 0f;

            if (fight.Slack || (fight.Warning && fight.PendingMove == FishMove.Slack && blink))
            {
                DrawRelease(sb, fight, arrowAt, time);
                return;
            }

            // Цель поворота видна заранее и пока стрелка к ней плывёт
            bool turning = fight.Move == FishMove.Turn || (fight.Warning && fight.PendingMove == FishMove.Turn);
            if (turning && (fight.Move == FishMove.Turn || blink))
            {
                Vector2 ghostAt = center + FishingFight.ArrowVector(fight.TargetAngle) * FishingFight.PullFullRange;
                DrawArrow(sb, ghostAt, fight.TargetAngle, GhostColor, OutlineColor * 0.6f);
            }

            Color arrow = ArrowColor;
            if (fight.Pulling && fight.Match >= FishingFight.GoodMatch)
                arrow = ArrowHitColor;
            else if (fight.Pulling && fight.Match < BadMatch)
                arrow = ArrowMissColor;

            // Перед метаниями стрелка дрожит на месте
            bool dashWarning = fight.Warning && fight.PendingMove == FishMove.Dash;
            bool thrashWarning = fight.Warning && fight.PendingMove == FishMove.Thrash;
            if (thrashWarning)
                arrowAt.X += MathF.Sin(time * 50f) > 0f ? ArtPixel : -ArtPixel;
            bool alarm = fight.Dashing || fight.Thrashing || ((dashWarning || thrashWarning) && blink);
            DrawArrow(sb, arrowAt, fight.Angle, arrow, alarm ? WarnColor : OutlineColor);
        }

        // «||»: голубой, пока леску не трогают; тянут — краснеет к вырванному крючку и мигает
        private static void DrawRelease(SpriteBatch sb, FishingFight fight, Vector2 at, float time)
        {
            Color color = SlackColor;
            if (fight.Slack && fight.Pulling)
            {
                float danger = 1f - fight.HookHold;
                color = Color.Lerp(ArrowMissColor, DangerColor, danger);
                if (MathF.Sin(time * (16f + 30f * danger)) > 0f)
                    color = Color.White;
            }

            int width = ReleaseMask.GetLength(0) * ArtPixel;
            int height = ReleaseMask.GetLength(1) * ArtPixel;
            DrawMask(sb, ReleaseMask, Even(at.X - width / 2f), Even(at.Y - height / 2f), color, OutlineColor);
        }

        // Полоски висят над поплавком, ниже дуги стрелки: даже диагональные стрелки
        // проходят над ними
        private static void DrawBars(SpriteBatch sb, FishingFight fight, Vector2 anchor, float time)
        {
            int frameWidth = TrackWidth + Border * 2;
            int frameHeight = ProgressHeight + Gap + HeatHeight + Border * 2;
            int x = Even(anchor.X - frameWidth / 2f);
            int y = Even(anchor.Y - BobberClearance - frameHeight);

            // Рамка рыжеет перед манёвром и в рывке, мигает рыжим перед последним рывком
            // и красным, когда леска на пределе
            bool flash = fight.OverheatFraction > 0f && MathF.Sin(time * (12f + 24f * fight.OverheatFraction)) > 0f;
            Color frame = fight.Warning || fight.Dashing || fight.Thrashing ? Color.Lerp(FrameColor, WarnColor, 0.6f) : FrameColor;
            if (fight.FinalRun && MathF.Sin(time * 20f) > 0f)
                frame = WarnColor;
            if (flash)
                frame = DangerColor;
            SoAHudDraw.Fill(sb, new Rectangle(x, y, frameWidth, frameHeight), frame);

            int trackX = x + Border;
            int progressY = y + Border;
            int progressWidth = Even(TrackWidth * MathHelper.Clamp(fight.Progress, 0f, 1f));
            SoAHudDraw.Fill(sb, new Rectangle(trackX, progressY, TrackWidth, ProgressHeight), TrackColor);
            SoAHudDraw.Fill(sb, new Rectangle(trackX, progressY, progressWidth, ProgressHeight), ProgressColor);

            // Жар: тусклый, пока леска холодная, к пределу — оранжевый и почти белый
            int heatY = progressY + ProgressHeight + Gap;
            float heat = MathHelper.Clamp(fight.Heat, 0f, 1f);
            Color heatColor = heat < 0.7f
                ? Color.Lerp(CoolHeatColor, HotHeatColor, heat / 0.7f)
                : Color.Lerp(HotHeatColor, WhiteHeatColor, (heat - 0.7f) / 0.3f);
            SoAHudDraw.Fill(sb, new Rectangle(trackX, heatY, TrackWidth, HeatHeight), TrackColor);
            SoAHudDraw.Fill(sb, new Rectangle(trackX, heatY, Even(TrackWidth * heat), HeatHeight), heatColor);

            // Метка жара торчит за края полосы, чтобы край заливки читался и у пустой шкалы
            int markerX = trackX + Math.Clamp(Even(TrackWidth * heat) - MarkerWidth / 2, 0, TrackWidth - MarkerWidth);
            SoAHudDraw.Fill(sb, new Rectangle(markerX, heatY - MarkerOverhang, MarkerWidth, HeatHeight + MarkerOverhang * 2),
                flash ? DangerColor : ArrowColor);

            DrawSilhouette(sb, fight, new Vector2(x + frameWidth + Gap, y + frameHeight / 2f), time);
        }

        // Кто на крючке. Без зелья сонара — одна и та же тень рыбы для любого улова: видно
        // только, крупная ли она (по редкости) и куда плывёт, хвост бьёт чаще в рывке.
        // С сонаром — сам предмет в цвете: зелье и в ванилле заранее говорит, что клюнуло
        // left — левый край по середине высоты, справа от полосок
        private static void DrawSilhouette(SpriteBatch sb, FishingFight fight, Vector2 left, float time)
        {
            if (Main.LocalPlayer.sonarPotion)
            {
                DrawCatch(sb, fight, left + new Vector2(SilhouetteSize / 2f, 0f), time);
                return;
            }

            byte[][,] frames = FishShadows[ShadowSize(fight.Tier)];
            byte[,] mask = frames[(int)(time * (fight.Dashing || fight.Thrashing ? ShadowDashBeats : ShadowCalmBeats)) % frames.Length];
            int height = mask.GetLength(1) * ArtPixel;
            int bob = MathF.Sin(time * 3f) > 0f ? 0 : ArtPixel;

            // Тень смотрит головой влево; рыба плывёт в сторону, обратную стрелке
            bool flip = FishingFight.ArrowVector(fight.Angle).X < 0f;
            DrawMask(sb, mask, Even(left.X), Even(left.Y - height / 2f) + bob, ShadowFill, ShadowRim, flip);
        }

        private static void DrawCatch(SpriteBatch sb, FishingFight fight, Vector2 center, float time)
        {
            Main.instance.LoadItem(fight.CatchType);
            Texture2D texture = TextureAssets.Item[fight.CatchType].Value;
            Rectangle frame = Main.itemAnimations[fight.CatchType]?.GetFrame(texture) ?? texture.Frame();
            float scale = MathF.Min(1f, SilhouetteSize / (float)Math.Max(frame.Width, frame.Height));
            float wiggle = fight.Dashing ? 0.35f * MathF.Sin(time * 30f) : 0.08f * MathF.Sin(time * 4f);

            sb.Draw(texture, new Vector2(Even(center.X), Even(center.Y)), frame, Color.White,
                wiggle, frame.Size() / 2f, scale, SpriteEffects.None, 0f);
        }

        private static int ShadowSize(FishTier tier) => tier switch
        {
            FishTier.VeryRare or FishTier.Legendary => 2,
            FishTier.Rare => 1,
            _ => 0,
        };

        // Тень рыбы в арт-пикселях: тело — эллипс на три четверти длины, хвост — веер,
        // который в двух кадрах отклоняется вверх и вниз. Голова слева
        private static byte[][,] BuildFishShadows(int length, int height)
        {
            var frames = new byte[2][,];
            for (int frame = 0; frame < frames.Length; frame++)
            {
                float tailShift = frame == 0 ? -0.5f : 0.5f;
                var mask = new byte[length + 2, height + 2];
                int bodyLength = (int)(length * 0.72f);
                float radiusX = bodyLength / 2f;
                float radiusY = height / 2f;
                float middle = (height - 1) / 2f;
                for (int i = 0; i < length; i++)
                {
                    for (int j = 0; j < height; j++)
                    {
                        bool body = i < bodyLength
                            && MathF.Pow((i + 0.5f - radiusX) / radiusX, 2f) + MathF.Pow((j - middle) / radiusY, 2f) <= 1f;
                        float spread = (i - bodyLength + 1) / (float)(length - bodyLength) * radiusY;
                        bool tail = i >= bodyLength && MathF.Abs(j - middle - tailShift) <= spread;
                        if (body || tail)
                            mask[i + 1, j + 1] = Fill;
                    }
                }
                frames[frame] = WithOutline(mask);
            }
            return frames;
        }

        // Шкала замаха: тёмная полоса, на ней тусклая золотая зона хорошего заброса со светлой
        // серединой идеального и стрелка силы, которая ходит туда-обратно. Стрелка в зоне
        // светится — отпускай
        private static void DrawCharge(SpriteBatch sb, FishingCastPlayer caster)
        {
            Player player = Main.LocalPlayer;
            int frameWidth = TrackWidth + Border * 2;
            int frameHeight = ChargeHeight + Border * 2;
            Vector2 top = player.Top - Main.screenPosition;
            int x = Even(top.X - frameWidth / 2f);
            int y = Even(top.Y + player.gfxOffY - HeadClearance - frameHeight);
            int trackX = x + Border;
            int trackY = y + Border;

            SoAHudDraw.Fill(sb, new Rectangle(x, y, frameWidth, frameHeight), FrameColor);
            SoAHudDraw.Fill(sb, new Rectangle(trackX, trackY, TrackWidth, ChargeHeight), TrackColor);
            FillSpan(sb, trackX, trackY, caster.ZoneCenter - caster.GoodHalf, caster.ZoneCenter + caster.GoodHalf, GoodZoneColor);
            FillSpan(sb, trackX, trackY, caster.ZoneCenter - caster.PerfectHalf, caster.ZoneCenter + caster.PerfectHalf, PerfectZoneColor);

            float miss = MathF.Abs(caster.Power - caster.ZoneCenter);
            Color needle = miss <= caster.PerfectHalf ? PerfectZoneColor
                : miss <= caster.GoodHalf ? ArrowHitColor
                : ArrowColor;
            int needleX = trackX + Math.Clamp(Even(TrackWidth * caster.Power) - MarkerWidth / 2, 0, TrackWidth - MarkerWidth);
            SoAHudDraw.Fill(sb, new Rectangle(needleX, trackY - MarkerOverhang, MarkerWidth, ChargeHeight + MarkerOverhang * 2), needle);
        }

        // Отрезок шкалы от from до to (в долях), не уже одного арт-пикселя
        private static void FillSpan(SpriteBatch sb, int trackX, int trackY, float from, float to, Color color)
        {
            int left = Even(TrackWidth * MathHelper.Clamp(from, 0f, 1f));
            int right = Math.Max(left + ArtPixel, Even(TrackWidth * MathHelper.Clamp(to, 0f, 1f)));
            SoAHudDraw.Fill(sb, new Rectangle(trackX + left, trackY, right - left, ChargeHeight), color);
        }

        private static void DrawBite(SpriteBatch sb, FishingFight fight)
        {
            Player player = Main.LocalPlayer;
            int ticks = fight.BiteTicks;
            int rise = Math.Max(0, PopTicks - ticks) * ArtPixel;
            int bob = ticks >= PopTicks && ticks / BobTicks % 2 == 1 ? -ArtPixel : 0;

            int width = BiteMask.GetLength(0) * ArtPixel;
            int height = BiteMask.GetLength(1) * ArtPixel;
            Vector2 top = player.Top - Main.screenPosition;
            int x = Even(top.X - width / 2f);
            int y = Even(top.Y + player.gfxOffY - HeadClearance - height) + rise + bob;

            DrawMask(sb, BiteMask, x, y, ticks < FlashTicks ? Color.White : BiteColor, OutlineColor);
        }

        private static void DrawArrow(SpriteBatch sb, Vector2 center, float angle, Color fill, Color outline)
        {
            int step = (int)MathF.Round(angle / ArrowAngleStep);
            if (!ArrowMasks.TryGetValue(step, out byte[,] mask))
                ArrowMasks[step] = mask = BuildArrowMask(step * ArrowAngleStep);

            int size = ArrowGrid * ArtPixel;
            DrawMask(sb, mask, Even(center.X - size / 2f), Even(center.Y - size / 2f), fill, outline);
        }

        private static void DrawMask(SpriteBatch sb, byte[,] mask, int x, int y, Color fill, Color outline, bool flip = false)
        {
            int width = mask.GetLength(0);
            for (int i = 0; i < width; i++)
            {
                for (int j = 0; j < mask.GetLength(1); j++)
                {
                    if (mask[i, j] == Empty)
                        continue;
                    int column = flip ? width - 1 - i : i;
                    var cell = new Rectangle(x + column * ArtPixel, y + j * ArtPixel, ArtPixel, ArtPixel);
                    SoAHudDraw.Fill(sb, cell, mask[i, j] == Fill ? fill : outline);
                }
            }
        }

        // Стрелка растеризуется под угол: наконечник — треугольник, древко — полоса
        // в три клетки. Так любой угол получается из одной формы
        private static byte[,] BuildArrowMask(float angle)
        {
            int half = ArrowGrid / 2;
            Vector2 along = FishingFight.ArrowVector(angle);
            var across = new Vector2(-along.Y, along.X);
            var mask = new byte[ArrowGrid, ArrowGrid];
            for (int i = 0; i < ArrowGrid; i++)
            {
                for (int j = 0; j < ArrowGrid; j++)
                {
                    var cell = new Vector2(i - half, j - half);
                    float u = Vector2.Dot(cell, along);
                    float v = MathF.Abs(Vector2.Dot(cell, across));
                    bool head = u >= -0.5f && u <= 4.5f && v <= (4.5f - u) * 0.9f;
                    bool shaft = u >= -5f && u < 0f && v <= 1.3f;
                    if (head || shaft)
                        mask[i, j] = Fill;
                }
            }
            return WithOutline(mask);
        }

        // Глиф из строк: '#' — заливка; вокруг добавляется клетка под обводку
        private static byte[,] MaskFrom(params string[] rows)
        {
            var mask = new byte[rows[0].Length + 2, rows.Length + 2];
            for (int j = 0; j < rows.Length; j++)
            {
                for (int i = 0; i < rows[j].Length; i++)
                    mask[i + 1, j + 1] = rows[j][i] == '#' ? Fill : Empty;
            }
            return WithOutline(mask);
        }

        private static byte[,] WithOutline(byte[,] mask)
        {
            int width = mask.GetLength(0);
            int height = mask.GetLength(1);
            var result = (byte[,])mask.Clone();
            for (int i = 0; i < width; i++)
            {
                for (int j = 0; j < height; j++)
                {
                    if (mask[i, j] == Fill)
                        continue;
                    bool touches = (i > 0 && mask[i - 1, j] == Fill) || (i < width - 1 && mask[i + 1, j] == Fill)
                        || (j > 0 && mask[i, j - 1] == Fill) || (j < height - 1 && mask[i, j + 1] == Fill);
                    if (touches)
                        result[i, j] = Outline;
                }
            }
            return result;
        }

        private static int Even(float value) => (int)MathF.Round(value / 2f) * 2;
    }
}
