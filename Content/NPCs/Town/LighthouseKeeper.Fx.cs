using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.GameContent;
using Terraria.ID;
using SoADev.Common.Systems;

namespace SoADev.Content.NPCs.Town
{
    // Эффекты Смотрительницы. Всё на клиенте, по сети ничего не ходит.
    //   - Часы на шляпе (Docs/Story.md, «Часы на шляпе»): стоят, пока глаз закрыт. В кровавую луну
    //     идут — циферблат загорается и раз в секунду вспыхивает, как секундная стрелка.
    //   - Колыбельная: под ней ванильное магическое сияние (Extra_51 — так светится земля под
    //     Волшебником и Дриадой, когда они колдуют) цветом круга, и от подола поднимаются искры.
    //   - Лампа: когда она тянется зажечь, в руке огонёк, и на щелчке искра летит к фитилю
    //     (HandFlame / SparkToLamp, вызывает LighthouseKeeper.Lamp.cs). Само разгорание луча — у лампы.
    //
    // Где циферблат в каждом кадре, ищется по листу при первой отрисовке: голубой пиксель
    // на шляпе (у глаз тот же цвет, поэтому только верхние ряды). Перерисуют шляпу — найдётся сам.
    public partial class LighthouseKeeper
    {
        private const int FrameWidth = 40;
        private const int FrameTopAboveFeet = 52;     // ваниль ставит кадр жителя на 4 px ниже ступней: 56 - 4
        private const int ClockSearchRows = 18;
        private static readonly Color ClockFaceColor = new(132, 248, 255);
        private static readonly Point ClockFallback = new(20, 12);
        private static readonly Color ClockGlowColor = new(150, 245, 255);

        private const int ClockTickTicks = 60;        // раз в секунду
        private const int ClockFlashTicks = 16;
        private const float ClockIdleGlow = 0.35f;

        // Рука, протянутая к лампе: середина кисти в кадрах 16 и 17 листа (лист смотрит влево)
        private static readonly Vector2 HandLow = new(10f, 40f);
        private static readonly Vector2 HandHigh = new(10f, 36f);

        private static readonly Color AuraColor = new(185, 150, 255, 127);   // как круг колыбельной, полупрозрачно-аддитивно
        private const int AuraFrames = 4;
        private const int AuraFrameTicks = 12;

        private static Point[] _clockPixels;

        // Часы идут, когда глаз шевелится. Пока это ванильная кровавая луна; усиленной ещё нет
        public static bool ClockRunning => Main.bloodMoon && !Main.dayTime;

        public override void PostDraw(SpriteBatch spriteBatch, Vector2 screenPos, Color drawColor)
        {
            if (NPC.IsABestiaryIconDummy)
                return;

            DrawLullabyAura(spriteBatch, screenPos);
            if (PlaysFlute)
                DrawFlute(spriteBatch, screenPos, drawColor);
            if (ClockRunning)
                DrawClock(spriteBatch, screenPos);
            if (_errand == Errand.Tend && _tendLit && _tendTimer < TendTicks / 2 && !TalkedTo(out _))
                DrawHandFlame(spriteBatch, screenPos);
        }

        // Клиентские частицы и свет; вызывается из PreAI каждый тик
        private void UpdateFx()
        {
            if (Main.dedServ)
                return;

            float song = KeeperLullabySystem.Strength;
            if (song > 0f && Main.rand.NextFloat() < 0.22f * song)
            {
                Vector2 at = NPC.Bottom + new Vector2(Main.rand.NextFloat(-12f, 12f), -2f);
                Dust d = Dust.NewDustPerfect(at, DustID.GemAmethyst, new Vector2(Main.rand.NextFloat(-0.2f, 0.2f), Main.rand.NextFloat(-1.1f, -0.6f)), 110, default, 0.85f);
                d.noGravity = true;
                d.fadeIn = 0.9f;
            }

            if (ClockRunning)
            {
                float flash = ClockFlash();
                Lighting.AddLight(ClockWorld(), new Vector3(0.1f, 0.3f, 0.35f) * (0.4f + flash));
            }
        }

        #region Часы на шляпе

        // 0..1: вспышка на каждом ударе секунды
        private static float ClockFlash()
        {
            int t = (int)(Main.GameUpdateCount % ClockTickTicks);
            if (t >= ClockFlashTicks)
                return 0f;
            float k = 1f - t / (float)ClockFlashTicks;
            return k * k;
        }

        private Vector2 FrameTopLeft => new(NPC.Center.X - FrameWidth / 2f, NPC.Bottom.Y - FrameTopAboveFeet + NPC.gfxOffY);

        // Точка листа (лист смотрит влево) — в мир с учётом поворота
        private Vector2 SheetToWorld(Vector2 sheet)
        {
            float x = NPC.spriteDirection == 1 ? FrameWidth - sheet.X : sheet.X;
            return FrameTopLeft + new Vector2(x, sheet.Y);
        }

        // Середина циферблата в мире
        private Vector2 ClockWorld()
        {
            Point p = ClockPixel(NPC.frame.Height > 0 ? NPC.frame.Y / NPC.frame.Height : 0);
            return SheetToWorld(new Vector2(p.X + 1f, p.Y + 1f));
        }

        private Point ClockPixel(int frame)
        {
            if (_clockPixels == null)
                ScanClock();
            return frame >= 0 && frame < _clockPixels.Length ? _clockPixels[frame] : ClockFallback;
        }

        private void ScanClock()
        {
            int frames = Main.npcFrameCount[Type];
            _clockPixels = new Point[frames];
            Texture2D tex = TextureAssets.Npc[Type].Value;
            int frameHeight = tex.Height / frames;
            var data = new Color[tex.Width * tex.Height];
            tex.GetData(data);

            for (int f = 0; f < frames; f++)
            {
                Point found = new(-1, -1);
                for (int y = 0; y < ClockSearchRows && found.X < 0; y++)
                {
                    for (int x = 0; x < Math.Min(tex.Width, FrameWidth); x++)
                    {
                        if (data[(f * frameHeight + y) * tex.Width + x] == ClockFaceColor)
                        {
                            found = new Point(x, y);
                            break;
                        }
                    }
                }
                _clockPixels[f] = found.X >= 0 ? found : ClockFallback;
            }
        }

        private void DrawClock(SpriteBatch sb, Vector2 screenPos)
        {
            float flash = ClockFlash();
            Vector2 at = ClockWorld() - screenPos;
            Texture2D px = TextureAssets.MagicPixel.Value;

            // Циферблат светится, пока часы идут; на ударе — ярче
            sb.Draw(px, at - Vector2.One, new Rectangle(0, 0, 2, 2), Glow(ClockGlowColor, ClockIdleGlow + 0.65f * flash));

            if (flash <= 0.02f)
                return;
            Texture2D soft = Common.Graphics.SoAVfx.SoftGlow;
            sb.Draw(soft, at, null, Glow(ClockGlowColor, 0.35f * flash), 0f, soft.Size() / 2f, 14f / soft.Width, SpriteEffects.None, 0f);

            // Крошечная ванильная звезда-искра на ударе
            Texture2D star = TextureAssets.Extra[ExtrasID.SharpTears].Value;
            Vector2 origin = star.Size() / 2f;
            Color color = Glow(ClockGlowColor, 0.8f * flash);
            float size = 0.18f + 0.12f * flash;
            sb.Draw(star, at, null, color, MathHelper.PiOver2, origin, new Vector2(0.5f, size), SpriteEffects.None, 0f);
            sb.Draw(star, at, null, color, 0f, origin, new Vector2(0.5f, size), SpriteEffects.None, 0f);
        }

        #endregion

        #region Колыбельная

        private void DrawLullabyAura(SpriteBatch sb, Vector2 screenPos)
        {
            float song = KeeperLullabySystem.Strength;
            if (song <= 0f)
                return;

            // Как ванильное сияние колдующего жителя (Main.DrawNPCExtras, AttackType 2)
            Texture2D tex = TextureAssets.Extra[ExtrasID.MagicAura].Value;
            Rectangle frame = tex.Frame(1, AuraFrames, 0, (int)(Main.GameUpdateCount / AuraFrameTicks % AuraFrames));
            Vector2 feet = NPC.Bottom + new Vector2(0f, NPC.gfxOffY + 4f) - screenPos;
            Vector2 origin = frame.Size() * new Vector2(0.5f, 1f);
            sb.Draw(tex, feet.Floor(), frame, AuraColor * song, 0f, origin, NPC.scale,
                NPC.spriteDirection == 1 ? SpriteEffects.None : SpriteEffects.FlipHorizontally, 0f);
        }

        #endregion

        #region Лампа

        private Vector2 HandWorld(bool raised) => SheetToWorld(raised ? HandHigh : HandLow);

        // Огонёк в протянутой руке, пока она тянется к фитилю
        private void HandFlame(bool raised)
        {
            Vector2 hand = HandWorld(raised);
            Lighting.AddLight(hand, new Vector3(0.55f, 0.36f, 0.12f));
            if (Main.rand.NextBool(2))
            {
                Dust d = Dust.NewDustPerfect(hand + Main.rand.NextVector2Circular(2f, 2f), DustID.Torch,
                    new Vector2(Main.rand.NextFloat(-0.2f, 0.2f), Main.rand.NextFloat(-1f, -0.4f)), 0, default, 1f);
                d.noGravity = true;
            }
        }

        // Ванильные цвета огня факела (DustID.Torch): низ, середина, кончик
        private static readonly Color FlameLow = new(253, 221, 3);
        private static readonly Color FlameMid = new(254, 121, 2);
        private static readonly Color FlameTip = new(253, 62, 3);

        // Пламя в пальцах — три арт-пикселя столбиком, кончик пляшет; под ним тёплый ореол
        private void DrawHandFlame(SpriteBatch sb, Vector2 screenPos)
        {
            Vector2 hand = HandWorld(TendHandRaised) - screenPos;
            Texture2D soft = Common.Graphics.SoAVfx.SoftGlow;
            float flicker = 0.85f + 0.15f * MathF.Sin(Main.GlobalTimeWrappedHourly * 23f);
            sb.Draw(soft, hand + new Vector2(0f, -3f), null, Glow(FlameMid, 0.45f * flicker), 0f, soft.Size() / 2f, 22f / soft.Width, SpriteEffects.None, 0f);

            // На сетке кадра: пиксели ложатся ровно на арт-пиксели её спрайта
            Vector2 cell = FrameTopLeft - screenPos;
            Vector2 at = cell + new Vector2(MathF.Floor((hand.X - cell.X) / 2f) * 2f, MathF.Floor((hand.Y - cell.Y) / 2f) * 2f);
            Texture2D px = TextureAssets.MagicPixel.Value;
            var dot = new Rectangle(0, 0, 2, 2);
            int tip = (int)(Main.GameUpdateCount / 4 % 3);   // кончик то выше, то ниже, то вбок
            sb.Draw(px, at + new Vector2(0f, -2f), dot, FlameLow);
            sb.Draw(px, at + new Vector2(0f, -4f), dot, FlameMid);
            if (tip != 2)
                sb.Draw(px, at + new Vector2(0f, tip == 0 ? -6f : -8f), dot, FlameTip);
            else
                sb.Draw(px, at + new Vector2(NPC.spriteDirection * -2f, -6f), dot, FlameTip);
        }

        // Щелчок: искра перелетает с руки на фитиль
        private void SparkToLamp(bool raised, Vector2 lamp)
        {
            Vector2 hand = HandWorld(raised);
            int steps = Math.Max(4, (int)(Vector2.Distance(hand, lamp) / 6f));
            for (int i = 0; i <= steps; i++)
            {
                Vector2 at = Vector2.Lerp(hand, lamp, i / (float)steps);
                Dust d = Dust.NewDustPerfect(at, DustID.Torch, Main.rand.NextVector2Circular(0.4f, 0.4f), 0, default, 1.2f - 0.4f * i / steps);
                d.noGravity = true;
            }
        }

        #endregion

        private static Color Glow(Color color, float alpha)
        {
            Color c = color * Math.Min(1f, alpha);
            c.A = 0;
            return c;
        }
    }
}
