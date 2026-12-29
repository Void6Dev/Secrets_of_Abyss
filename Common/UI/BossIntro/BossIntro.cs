using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using ReLogic.Graphics;
using SoADev.Common.Config;
using SoADev.Common.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.GameContent;
using Terraria.Localization;
using Terraria.ModLoader;
using Terraria.UI;
using Terraria.UI.Chat;

namespace SoADev.Common.UI
{
    // Заставка босса — общая для всех, отличия задаёт BossIntroStyle. Два такта:
    //
    //   ЗАМАХ (Prepare — вызывать каждый тик, пока босс набирает рёв). Экран становится кадром:
    //         прямые чёрные полосы, интерфейс уходит, в верхней полосе — знак и подзаголовок.
    //   УДАР  (Slam — один раз, на рёве). Рёв сбивает кадр набок: полосы на миг вспыхивают цветом
    //         босса, вдоль кромки остаётся цветной клин, в окне бегут штрихи, внизу справа кисть
    //         ведёт мазок, и по нему штампуется имя. Постояло, блик — имя и полосы уносит по наклону.
    //
    // Всё косметика клиента. Кадр не поворачивается: наклон — ступенька по столбцам, как в спрайте,
    // поэтому пиксели остаются ровными. Меры — в арт-пикселях от центра экрана.
    public class BossIntro : ModSystem
    {
        // ---------- КАДР ----------
        private const float BarShare = 0.13f;          // толщина полосы посередине, доля высоты
        private const float Slope = 0.08f;             // наклон после удара: вправо — вверх
        private static readonly float[] SlopeKnock = { 1.7f, 1.7f, 0.62f, 0.62f, 1.22f, 1.22f, 0.9f, 0.9f, 1.04f };
        private const float SideMargin = 0.065f;       // отступ текста от края, доля ширины
        private const float NameWidthLimit = 0.82f;
        private const int ReferenceHeight = 540;       // экран 1080 — арт-пиксель 2

        // ---------- ЗАМАХ ----------
        private const int PrepareTicks = 22;
        private const int EpithetDelay = 10;
        private const int EpithetLetterTicks = 1;
        private const int RuleTicks = 26;              // линия за подзаголовком
        private const int RuleLength = 150;

        // ---------- УДАР ----------
        private const int HotTicks = 4;                // полосы в цвете босса
        private const int FlashTicks = 7;
        private const int BrushDelay = 3;
        private const int BrushTicks = 13;
        private const int StampDelay = 7;
        private const int StampStep = 2;               // шаг между буквами
        private const int StampSpan = 28;              // длинное имя штампуется чаще, но не дольше
        private const int StampDrop = 9;               // с какой высоты падает буква
        private const int ShineDelay = 14;             // блик — после последней буквы
        private const int ShineTicks = 24;
        private const int HoldTicks = 128;             // от удара до ухода
        private const int HoldTicksBrief = 58;
        private const int LeaveTicks = 20;

        private const int NameGap = 3;
        private const int EpithetGap = 2;
        private const int NameSink = 30;               // базовая линия имени под кромкой полосы: верх букв торчит в кадр
        private const int DriftTicks = 8;              // имя и подзаголовок медленно расходятся: пиксель за столько тиков
        private const int EpithetRise = 25;            // середина подзаголовка над кромкой

        private const string EpithetFont = "SoADev/Assets/Textures/UI/BossIntro/Epithet";

        // Пока кадр закрывает экран, интерфейс игры не рисуется: он и так под полосами
        private static readonly HashSet<string> HiddenLayers = new()
        {
            "Vanilla: Entity Health Bars", "Vanilla: Invasion Progress Bars", "Vanilla: Map / Minimap",
            "Vanilla: Resource Bars", "Vanilla: Inventory", "Vanilla: Info Accessories Bar",
            "Vanilla: Hotbar", "Vanilla: Builder Accessories Bar",
        };

        private static BossIntroStyle _style;
        private static bool _brief;          // короткая: без подзаголовка
        private static bool _requested;
        private static bool _locks;
        private static float _prepare;       // 0..1 — полосы вышли
        private static int _prepareTicks;
        private static int _slam = -1;       // тики с удара; -1 — удара не было
        private static float _glide;
        private static int _clock;

        private static Asset<Effect> _effect;
        private static readonly List<BossIntroFont.Placed> Letters = new();

        private static int Hold => _brief ? HoldTicksBrief : HoldTicks;
        private static bool Slammed => _slam >= 0;
        private static bool Shown => _style != null && (_prepare > 0f || Slammed);
        private static bool CoversHud => Shown && _prepare > 0.55f && Leave < 0.45f;
        private static float Leave => Slammed ? MathHelper.Clamp((_slam - Hold) / (float)LeaveTicks, 0f, 1f) : 0f;

        // Имя на экране и ещё не уходит: босс может держать на себе камеру
        public static bool Holding => Slammed && _slam < Hold;

        // От первого тика замаха до чистого экрана: игрок замер (BossIntroHold)
        public static bool LocksPlayer => _locks;

        // Сколько тиков от удара до чистого экрана: столько босс не нападает и неуязвим
        public static int LengthTicks(bool brief) => (brief ? HoldTicksBrief : HoldTicks) + LeaveTicks;

        // Каждый тик замаха. Перестали звать, а удара не было — полосы уезжают
        public static void Prepare(BossIntroStyle style, bool brief = false)
        {
            if (Main.dedServ || Slammed)
                return;
            _style = style;
            _brief = brief;
            _requested = true;
        }

        public static void Slam(BossIntroStyle style, bool brief = false)
        {
            if (Main.dedServ)
                return;
            _style = style;
            _brief = brief;
            _slam = 0;
            _prepare = 1f;
            if (style.HitSound is { } hit)
                SoundEngine.PlaySound(hit);
        }

        public override void OnWorldUnload() => Stop();

        public override void Unload()
        {
            Stop();
            _effect = null;
            BossIntroFont.Clear();
        }

        private static void Stop()
        {
            _style = null;
            _slam = -1;
            _prepare = 0f;
            _prepareTicks = 0;
            _requested = false;
            _locks = false;
        }

        public override void PostUpdateEverything()
        {
            if (_style == null)
                return;
            _clock++;
            _prepare = MathHelper.Clamp(_prepare + (_requested || Slammed ? 1f : -1f) / PrepareTicks, 0f, 1f);
            _prepareTicks = _prepare > 0f ? _prepareTicks + 1 : 0;
            _locks = _requested || Slammed;
            _requested = false;

            if (!Slammed)
            {
                if (_prepare <= 0f)
                    Stop();
                return;
            }

            _slam++;
            // Штрихи срываются с места на ударе, потом плывут, на уходе снова рвут
            _glide += 5f + 34f * MathF.Exp(-_slam / 7f) + 60f * Leave;
            if (_slam == ShineStart() && _style.ShineSound is { } shine)
                SoundEngine.PlaySound(shine);
            if (_slam > Hold + LeaveTicks)
                Stop();
        }

        public override void ModifyInterfaceLayers(List<GameInterfaceLayer> layers)
        {
            if (!Shown)
                return;

            // Открыт инвентарь или разговор — кадр уходит под них, играть он не мешает
            bool busy = Main.playerInventory || Main.LocalPlayer.talkNPC >= 0 || Main.LocalPlayer.sign >= 0;
            string above = busy ? "Vanilla: Map / Minimap" : "Vanilla: Mouse Text";
            if (!busy && CoversHud)
            {
                foreach (GameInterfaceLayer layer in layers)
                    if (HiddenLayers.Contains(layer.Name))
                        layer.Active = false;
            }

            int index = layers.FindIndex(layer => layer.Name == above);
            layers.Insert(index >= 0 ? index : layers.Count, new LegacyGameInterfaceLayer(
                "SoADev: Boss Intro", () => { Draw(Main.spriteBatch); return true; }, InterfaceScaleType.None));
        }

        #region Рисование

        // Экран в арт-пикселях и наклон на этот тик — всё, что нужно, чтобы поставить точку в кадр
        private readonly record struct Shot(int Pixel, int HalfWidth, int HalfHeight, float Slope, int Edge)
        {
            // На сколько столбец поднят наклоном. Та же формула в шейдере — буквы и кромка идут вместе
            public int Lift(int x) => (int)MathF.Floor(Slope * x + 0.5f);

            public Vector2 ToScreen(int x, int s) =>
                new((x + HalfWidth) * Pixel, (s - Lift(x) + HalfHeight) * Pixel);
        }

        private static void Draw(SpriteBatch sb)
        {
            _effect ??= ModContent.Request<Effect>("SoADev/Assets/Effects/BossIntro", AssetRequestMode.ImmediateLoad);
            Effect effect = _effect.Value;

            string name = Language.GetTextValue(_style.NameKey);
            BossIntroFont font = BossIntroFont.Get(_style.Font);
            bool pixelName = font.Has(name);
            int nameWidth = pixelName ? font.Layout(name, NameGap, Letters) : 0;

            // Длинное имя на маленьком экране не помещается — тогда мельче весь кадр
            int pixel = Math.Max(2, (int)MathF.Round(Main.screenHeight / (float)ReferenceHeight));
            while (pixel > 1 && nameWidth * pixel > Main.screenWidth * NameWidthLimit)
                pixel--;
            if (!pixelName)
                nameWidth = (int)(VanillaNameSize(name).X / pixel);
            int halfWidth = (Main.screenWidth / pixel + 1) / 2;
            int halfHeight = (Main.screenHeight / pixel + 1) / 2;
            float slope = !Slammed ? 0f : Slope * (_slam < SlopeKnock.Length ? SlopeKnock[_slam] : 1f);

            // Полосы: выезжают на замахе, вздрагивают на ударе и каждой букве, уходят дальше края —
            // у наклонённого кадра тонкий конец полосы начинается за экраном
            float full = halfHeight * 2f * BarShare;
            float eased = 1f - MathF.Pow(1f - _prepare, 3f);
            float leave = Leave * Leave;
            float bar = MathHelper.Lerp(full * eased, -(Slope * halfWidth + 44f), leave);
            if (Slammed && _slam < 6)
                bar += 12f - _slam * 2f;
            Shot shot = new(pixel, halfWidth, halfHeight, slope, halfHeight - (int)bar);

            int nameX = halfWidth - (int)(halfWidth * 2 * SideMargin) - nameWidth;
            int slide = (int)(leave * halfWidth * 1.6f) + (Slammed ? _slam / DriftTicks : 0);

            effect.Parameters["uTime"].SetValue((float)_clock);
            effect.Parameters["uScreen"].SetValue(new Vector2(Main.screenWidth, Main.screenHeight));
            effect.Parameters["uPixel"].SetValue((float)pixel);
            effect.Parameters["uHalf"].SetValue(new Vector2(halfWidth, halfHeight));
            effect.Parameters["uBar"].SetValue((float)(halfHeight - shot.Edge));
            effect.Parameters["uSlope"].SetValue(slope);
            effect.Parameters["uTorn"].SetValue(Slammed ? 1f : 0f);
            effect.Parameters["uWedge"].SetValue(Slammed ? MathHelper.Clamp(_slam / 6f, 0f, 1f) : 0f);
            effect.Parameters["uHot"].SetValue(Slammed && _slam < HotTicks ? SoAClientConfig.FlashScale : 0f);
            effect.Parameters["uStreaks"].SetValue(Slammed ? 1f - leave : 0f);
            effect.Parameters["uGlide"].SetValue(_glide);
            effect.Parameters["uFlash"].SetValue(!Slammed ? 0f
                : SoAClientConfig.FlashScale * 0.55f * MathHelper.Clamp(1f - _slam / (float)FlashTicks, 0f, 1f));
            float stroke = Slammed ? MathHelper.Clamp((_slam - BrushDelay) / (float)BrushTicks, 0f, 1f) : 0f;
            int brushX = nameX + slide - 30;
            effect.Parameters["uBrush"].SetValue(new Vector4(brushX, halfWidth - brushX + 80, shot.Edge + NameSink - font.CapHeight / 2 + 2, font.CapHeight * 0.5f + 13f));
            effect.Parameters["uBrushRun"].SetValue(new Vector2(1f - (1f - stroke) * (1f - stroke), 0f));
            effect.Parameters["uInk"].SetValue(_style.Ink.ToVector3());
            effect.Parameters["uAccent"].SetValue(_style.Accent.ToVector3());
            effect.Parameters["uAccentDark"].SetValue(_style.AccentDark.ToVector3());
            effect.Parameters["uGold"].SetValue(_style.Line.ToVector3());
            effect.Parameters["uShine"].SetValue(_style.Shine.ToVector3());
            effect.Parameters["uLight"].SetValue(_style.Light.ToVector3());
            effect.Parameters["uMid"].SetValue(_style.Mid.ToVector3());
            effect.Parameters["uDark"].SetValue(_style.Dark.ToVector3());

            sb.End();
            effect.CurrentTechnique = effect.Techniques["Frame"];
            sb.Begin(SpriteSortMode.Immediate, BlendState.AlphaBlend, SamplerState.PointClamp, DepthStencilState.None,
                RasterizerState.CullNone, effect, Matrix.Identity);
            SoAVfx.BindNoise();
            sb.Draw(SoAVfx.Quad, new Rectangle(0, 0, Main.screenWidth, Main.screenHeight), Color.White);
            sb.End();
            Main.graphics.GraphicsDevice.Textures[1] = null;

            effect.CurrentTechnique = effect.Techniques["Letters"];
            sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp, DepthStencilState.None,
                RasterizerState.CullNone, effect, Matrix.Identity);
            if (Slammed && pixelName)
                DrawName(sb, shot, font, nameX + slide, nameWidth);
            string epithet = _brief || _style.EpithetKey == null ? string.Empty : Language.GetTextValue(_style.EpithetKey);
            BossIntroFont small = BossIntroFont.Get(EpithetFont);
            int epithetX = -halfWidth + (int)(halfWidth * 2 * SideMargin) - slide;
            int ruleX = epithetX;
            if (small.Has(epithet))
                ruleX = DrawEpithet(sb, shot, small, epithet, epithetX);
            sb.End();

            // Как GameInterfaceLayer открывает батч для InterfaceScaleType.None
            sb.Begin(SpriteSortMode.Deferred, null, null, null, null, null, Matrix.Identity);
            if (epithet.Length > 0)
                DrawRule(sb, shot, ruleX);
            if (Slammed && !pixelName)
                DrawVanillaName(sb, shot, name, nameX + slide, nameWidth);
        }

        private static int StampTick(int letter, int count)
        {
            float step = Math.Min(StampStep, StampSpan / (float)Math.Max(count, 1));
            return StampDelay + (int)(letter * step);
        }

        private static int ShineStart()
        {
            int count = Language.GetTextValue(_style.NameKey).Length;
            return StampTick(count - 1, count) + ShineDelay;
        }

        // Буквы падают по одной белыми, ударяются о мазок и остывают до своих красок
        private static void DrawName(SpriteBatch sb, in Shot shot, BossIntroFont font, int x, int width)
        {
            int baseline = shot.Edge + NameSink;
            float shine = (_slam - ShineStart()) / (float)ShineTicks;
            int shineX = x - 40 + (int)((width + 80) * shine);
            for (int i = 0; i < Letters.Count; i++)
            {
                BossIntroFont.Placed letter = Letters[i];
                int age = _slam - StampTick(i, Letters.Count);
                if (age < 0)
                    continue;
                int drop = age switch { 0 => -StampDrop, 1 => -StampDrop / 3, 2 => 2, 3 => 1, _ => 0 };
                float heat = MathHelper.Clamp(1.25f - age / 8f, 0f, 1f);
                DrawRuns(sb, shot, font.Texture, letter.Source, x + letter.X, baseline - font.Baseline + drop, column =>
                    Math.Max(heat, shine is > 0f and < 1f ? 1f - Math.Abs(column - shineX) / 22f : 0f));
            }
        }

        // Знак и подзаголовок в верхней полосе. Возвращает, где кончился текст
        private static int DrawEpithet(SpriteBatch sb, in Shot shot, BossIntroFont font, string text, int x)
        {
            int middle = -shot.Edge - EpithetRise;
            int age = _prepareTicks - EpithetDelay;
            if (age <= 0)
                return x;
            if (_style.Emblem != null)
            {
                Texture2D emblem = ModContent.Request<Texture2D>(_style.Emblem, AssetRequestMode.ImmediateLoad).Value;
                float heat = MathHelper.Clamp(1f - age / 10f, 0f, 1f);
                DrawRuns(sb, shot, emblem, emblem.Bounds, x, middle - emblem.Height / 2, _ => heat);
                x += emblem.Width + 9;
            }

            int width = font.Layout(text, EpithetGap, Letters);
            int top = middle + font.CapHeight / 2 - font.Baseline;
            for (int i = 0; i < Letters.Count; i++)
            {
                int letterAge = age - 4 - i * EpithetLetterTicks;
                if (letterAge < 0)
                    break;
                float heat = MathHelper.Clamp(1f - letterAge / 8f, 0f, 1f);
                DrawRuns(sb, shot, font.Texture, Letters[i].Source, x + Letters[i].X, top, _ => heat);
            }
            return x + width + 10;
        }

        // Линия с ромбом за подзаголовком: тянется к середине кадра
        private static void DrawRule(SpriteBatch sb, in Shot shot, int x)
        {
            float grow = MathHelper.Clamp((_prepareTicks - EpithetDelay - 14) / (float)RuleTicks, 0f, 1f);
            int length = (int)(RuleLength * (1f - (1f - grow) * (1f - grow)));
            if (length <= 0)
                return;
            int middle = -shot.Edge - EpithetRise;
            for (int start = x; start < x + length; start++)
            {
                int end = start;
                while (end + 1 < x + length && shot.Lift(end + 1) == shot.Lift(start))
                    end++;
                Fill(sb, shot, start, middle, end - start + 1, 1, _style.Line);
                start = end;
            }
            for (int row = -3; row <= 3; row++)
            {
                int half = 3 - Math.Abs(row);
                Vector2 at = shot.ToScreen(x + length + 6, middle + row) - new Vector2(half * shot.Pixel, 0f);
                sb.Draw(TextureAssets.MagicPixel.Value, new Rectangle((int)at.X, (int)at.Y, (half * 2 + 1) * shot.Pixel, shot.Pixel),
                    new Rectangle(0, 0, 1, 1), row < 0 ? _style.Shine : _style.Line);
            }
        }

        private static void Fill(SpriteBatch sb, in Shot shot, int x, int s, int width, int height, Color color)
        {
            Vector2 at = shot.ToScreen(x, s);
            sb.Draw(TextureAssets.MagicPixel.Value,
                new Rectangle((int)at.X, (int)at.Y, width * shot.Pixel, height * shot.Pixel), new Rectangle(0, 0, 1, 1), color);
        }

        // Рисует кусок атласа с наклоном: столбцы на одной ступеньке идут одним спрайтом
        private static void DrawRuns(SpriteBatch sb, in Shot shot, Texture2D texture, Rectangle source, int x, int s,
            Func<int, float> heatAt)
        {
            for (int start = 0; start < source.Width;)
            {
                int end = start + 1;
                while (end < source.Width && end - start < 8 && shot.Lift(x + end) == shot.Lift(x + start))
                    end++;
                float heat = MathHelper.Clamp(heatAt(x + start), 0f, 1f);
                sb.Draw(texture, shot.ToScreen(x + start, s),
                    new Rectangle(source.X + start, source.Y, end - start, source.Height),
                    new Color(heat, 0f, 0f, 1f), 0f, Vector2.Zero, shot.Pixel, SpriteEffects.None, 0f);
                start = end;
            }
        }

        // Имени нет в атласе (перевод на язык без кириллицы и латиницы) — буквы игры, без наклона
        private static float VanillaScale => Main.screenHeight / 1080f * 1.35f;

        private static Vector2 VanillaNameSize(string name) => FontAssets.DeathText.Value.MeasureString(name) * VanillaScale;

        private static void DrawVanillaName(SpriteBatch sb, in Shot shot, string name, int x, int width)
        {
            float shown = MathHelper.Clamp((_slam - StampDelay) / 6f, 0f, 1f);
            Vector2 at = shot.ToScreen(x + width / 2, shot.Edge + NameSink - 16);
            DynamicSpriteFont font = FontAssets.DeathText.Value;
            ChatManager.DrawColorCodedStringWithShadow(sb, font, name, at, Color.Lerp(Color.White, _style.Light, shown) * shown, 0f,
                font.MeasureString(name) / 2f, new Vector2(VanillaScale));
        }

        #endregion
    }
}
