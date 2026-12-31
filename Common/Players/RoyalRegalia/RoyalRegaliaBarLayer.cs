using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.Audio;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Common.Graphics.Particles;
using SoADev.Common.Utils;
using SoADev.Content.Items.Weapons;
using SoADev.Content.Projectiles;

namespace SoADev.Common.Players
{
    // Шкала приливного удара под ногами игрока: копится с урона копья, на полной шкале
    // следующий бросок ПКМ становится приливным рывком.
    //
    // РАМКА — Assets/Textures/UI/RoyalTideBar.png: две клешни Короля-краба держат стеклянную
    // трубку, над ней жемчужина. Пиксель-арт блоками 2×2, рисуется в масштабе 1 (DrawScale).
    // Пробовали 0.5 (арт-пиксель = пиксель мира) — слишком мелко.
    // Жёлоб трубки — пиксели цвета ChannelA/ChannelB: код сам находит их в рамке и льёт
    // воду только туда, так что кончики клешней, закусившие трубку, остаются поверх воды.
    // Жемчужину код находит так же — по её самому светлому цвету (PearlColor).
    //
    // ВОДА считается здесь же, на арт-сетке рамки (по пикселю на арт-пиксель жёлоба), и каждый кадр
    // заливается в маленькую текстуру: слой игрока рисуется через DrawData, шейдер сюда
    // не подать. Палитра — палитра прилива (TideSpearFx), как у всей воды копья:
    //   • фронт воды пенится и качается; по толще бегут светлые струи, со дна всплывают пузыри;
    //   • прибавка урона вспыхивает на только что налитом куске;
    //   • полная шкала переливается бегущей пеной, жемчужина светится и бликует.
    public class RoyalRegaliaBarLayer : PlayerDrawLayer
    {
        private const int BarOffsetY = 20;
        private const int Cell = 2;                     // пикселей текстуры на арт-пиксель
        private const float DrawScale = 1f;             // арт-пиксель = 2×2 пикселя мира

        // Цвета жёлоба в рамке: по ним ищем, куда лить воду
        private static readonly Color ChannelA = new(14, 24, 40);
        private static readonly Color ChannelB = new(8, 13, 24);

        private static readonly Color PearlColor = new(225, 247, 255);
        private static Vector2 _pearl;                  // центр жемчужины в арт-пикселях рамки

        // Ступени воды, от глубины к пене
        private static readonly Color[] Water =
        {
            TideSpearFx.Abyss, TideSpearFx.Deep, TideSpearFx.Mid, TideSpearFx.Lite, TideSpearFx.Crest, TideSpearFx.Foam,
        };

        private static Asset<Texture2D> _frame;
        private static Texture2D _water;
        private static Color[] _waterPixels;
        private static bool[] _mask;
        private static Rectangle _channel;              // в арт-пикселях рамки

        private static Texture2D FrameTexture =>
            (_frame ??= ModContent.Request<Texture2D>("SoADev/Assets/Textures/UI/RoyalTideBar",
                AssetRequestMode.ImmediateLoad)).Value;

        public override void Unload()
        {
            Texture2D water = _water;
            _water = null;
            _mask = null;
            _frame = null;
            if (water != null)
                Main.QueueMainThreadAction(() => water.Dispose());
        }

        public override Position GetDefaultPosition() => new AfterParent(PlayerDrawLayers.HeldItem);

        public override bool GetDefaultVisibility(PlayerDrawSet drawInfo)
        {
            Player player = drawInfo.drawPlayer;
            return !Main.gameMenu && !player.dead && player.GetModPlayer<RoyalRegaliaBarFx>().Open > 0f;
        }

        // Под ногами. При перевёрнутой гравитации экран отражён и ноги у верхнего края героя
        public static Vector2 Anchor(Player player)
            => new(player.Center.X, (player.gravDir == -1f ? player.Top.Y - BarOffsetY : player.Bottom.Y + BarOffsetY) + player.gfxOffY);

        protected override void Draw(ref PlayerDrawSet drawInfo)
        {
            if (drawInfo.shadow != 0f)
                return;

            Player player = drawInfo.drawPlayer;
            var bar = player.GetModPlayer<RoyalRegaliaBarFx>();
            bool ready = player.GetModPlayer<RoyalRegaliaPlayer>().SlamReady;
            float open = SoAEasing.QuadOut(bar.Open);
            bool flipped = player.gravDir == -1f;

            Texture2D frameTex = FrameTexture;
            EnsureMask(frameTex);

            float art = Cell * DrawScale;               // пикселей мира на арт-пиксель
            Vector2 topLeft = Anchor(player) - frameTex.Size() * (DrawScale * 0.5f) - Main.screenPosition;
            topLeft = new Vector2(MathF.Floor(topLeft.X), MathF.Floor(topLeft.Y));

            PaintWater(bar, ready);
            if (open >= 1f)
            {
                DrawPart(ref drawInfo, frameTex, topLeft, 0, frameTex.Width / Cell, 0f, flipped);
            }
            else
            {
                int artW = frameTex.Width / Cell;
                int half = artW / 2;
                int part = Math.Max(1, (int)MathF.Round(half * open));
                DrawPart(ref drawInfo, frameTex, topLeft, 0, part, (half - part) * art, flipped);
                DrawPart(ref drawInfo, frameTex, topLeft, artW - part, part, (part - half) * art, flipped);
            }

            if (open >= 1f)
            {
                var pearl = new Vector2(_pearl.X * art, flipped ? frameTex.Height * DrawScale - _pearl.Y * art : _pearl.Y * art);
                DrawPearl(ref drawInfo, topLeft + pearl, bar.Shown, ready);
            }
        }

        // Полоса рамки вместе с водой в ней: from и width — в арт-пикселях рамки, shift — сдвиг в мире
        private static void DrawPart(ref PlayerDrawSet drawInfo, Texture2D frameTex, Vector2 topLeft, int from, int width, float shift, bool flipped)
        {
            float art = Cell * DrawScale;
            SpriteEffects effects = flipped ? SpriteEffects.FlipVertically : SpriteEffects.None;
            topLeft.X += shift;
            Add(ref drawInfo, new DrawData(frameTex, topLeft + new Vector2(from * art, 0f),
                new Rectangle(from * Cell, 0, width * Cell, frameTex.Height), Color.White, 0f, Vector2.Zero, DrawScale, effects));

            Rectangle water = Rectangle.Intersect(_channel, new Rectangle(from, _channel.Y, width, _channel.Height));
            if (water.Width <= 0)
                return;
            float top = flipped ? frameTex.Height * DrawScale - water.Bottom * art : water.Y * art;
            Add(ref drawInfo, new DrawData(_water, topLeft + new Vector2(water.X * art, top),
                new Rectangle(water.X - _channel.X, 0, water.Width, water.Height), Color.White, 0f, Vector2.Zero, art, effects));
        }

        // Герой наклоняется и кувыркается, а шкала стоит под ним ровно
        private static void Add(ref PlayerDrawSet drawInfo, DrawData part)
        {
            part.ignorePlayerRotation = true;
            drawInfo.DrawDataCache.Add(part);
        }

        // Маска жёлоба — один раз по рамке
        private static void EnsureMask(Texture2D frame)
        {
            if (_mask != null && _water != null && !_water.IsDisposed)
                return;

            var pixels = new Color[frame.Width * frame.Height];
            frame.GetData(pixels);
            int artW = frame.Width / Cell;
            int artH = frame.Height / Cell;
            int minX = artW, minY = artH, maxX = -1, maxY = -1;
            Vector2 pearlSum = Vector2.Zero;
            int pearlCount = 0;
            for (int y = 0; y < artH; y++)
            {
                for (int x = 0; x < artW; x++)
                {
                    Color c = pixels[y * Cell * frame.Width + x * Cell];
                    if (c == PearlColor)
                    {
                        pearlSum += new Vector2(x + 0.5f, y + 0.5f);
                        pearlCount++;
                    }
                    if (c != ChannelA && c != ChannelB)
                        continue;
                    minX = Math.Min(minX, x);
                    minY = Math.Min(minY, y);
                    maxX = Math.Max(maxX, x);
                    maxY = Math.Max(maxY, y);
                }
            }
            if (maxX < 0)
            {
                minX = minY = 0;
                maxX = artW - 1;
                maxY = artH - 1;
            }

            _channel = new Rectangle(minX, minY, maxX - minX + 1, maxY - minY + 1);
            _pearl = pearlCount > 0 ? pearlSum / pearlCount : new Vector2(artW * 0.5f, 2f);
            _mask = new bool[_channel.Width * _channel.Height];
            for (int y = 0; y < _channel.Height; y++)
            {
                for (int x = 0; x < _channel.Width; x++)
                {
                    Color c = pixels[(_channel.Y + y) * Cell * frame.Width + (_channel.X + x) * Cell];
                    _mask[y * _channel.Width + x] = c == ChannelA || c == ChannelB;
                }
            }

            _water?.Dispose();
            _water = new Texture2D(Main.graphics.GraphicsDevice, _channel.Width, _channel.Height);
            _waterPixels = new Color[_channel.Width * _channel.Height];
        }

        // Вода в жёлобе на арт-сетке: ступени палитры, а не градиент
        private static void PaintWater(RoyalRegaliaBarFx bar, bool ready)
        {
            int w = _channel.Width;
            int h = _channel.Height;
            float t = Main.GlobalTimeWrappedHourly;
            float fill = bar.Shown * w;
            float flash = bar.GainFlash;
            float flashFrom = bar.GainFrom * w;
            float shimmer = (t * 26f) % (w + 16f) - 8f;
            bool pulse = ready && MathF.Sin(t * 6f) > 0.55f;

            for (int y = 0; y < h; y++)
            {
                // Фронт воды качается: верх убегает вперёд, низ отстаёт
                float front = ready ? w + 2f : fill + MathF.Sin(t * 7f + y * 1.1f) * 0.7f - (y - h * 0.5f) * 0.15f;
                for (int x = 0; x < w; x++)
                {
                    int i = y * w + x;
                    if (!_mask[i] || x >= front)
                    {
                        _waterPixels[i] = Color.Transparent;
                        continue;
                    }

                    // Сверху светлая гладь, ко дну темнее
                    int level = y == 0 ? 3 : y < h - 2 ? 2 : 1;

                    // Струи по толще
                    if (MathF.Sin(x * 0.55f - t * 5f + y * 0.9f) > 0.82f)
                        level++;

                    // Блики по глади
                    if (y == 0 && MathF.Sin(x * 1.3f - t * 9f) > 0.9f)
                        level = 5;

                    // Пузыри со дна
                    for (int k = 0; k < 3; k++)
                    {
                        float bx = MathF.Floor(((k * 0.37f + 0.13f) % 1f) * Math.Max(fill - 2f, 1f));
                        float rise = (t * (0.9f + 0.3f * k) + k * 0.41f) % 1f;
                        if (x == (int)bx && y == h - 1 - (int)(rise * h))
                            level = 4;
                    }

                    // Пенный фронт
                    if (!ready)
                    {
                        float toFront = front - x;
                        if (toFront < 1.2f)
                            level = 5;
                        else if (toFront < 2.4f)
                            level = Math.Max(level, 4);
                    }

                    // Только что налитый кусок вспыхивает
                    if (flash > 0.08f && x >= flashFrom - 1f)
                        level += flash > 0.5f ? 2 : 1;

                    // Полная шкала: бегущая пена и пульс
                    if (ready)
                    {
                        float d = Math.Abs(x - shimmer - y * 0.6f);
                        if (d < 1.2f)
                            level = 5;
                        else if (d < 3f)
                            level++;
                        if (pulse)
                            level++;
                    }

                    _waterPixels[i] = Water[Math.Clamp(level, 0, Water.Length - 1)];
                }
            }
            _water.SetData(_waterPixels);
        }

        // Жемчужина копит свет вместе со шкалой, на полной — сияет и бликует
        private static void DrawPearl(ref PlayerDrawSet drawInfo, Vector2 at, float shown, bool ready)
        {
            float t = Main.GlobalTimeWrappedHourly;
            float glow = ready ? 0.75f + 0.25f * MathF.Sin(t * 6f) : shown * 0.35f;
            if (glow <= 0.02f)
                return;

            Texture2D soft = SoAVfx.SoftGlow;
            float size = ready ? 34f : 18f;
            Add(ref drawInfo, new DrawData(soft, at, null, SoAVfx.Additive(TideSpearFx.Crest) * (glow * 0.6f), 0f,
                soft.Size() * 0.5f, size / soft.Width, SpriteEffects.None));

            if (!ready)
                return;

            // Звёздочка-блик: крест из арт-пикселей, мигает
            if ((int)(t * 3f) % 3 == 0)
                return;
            Texture2D px = Terraria.GameContent.TextureAssets.MagicPixel.Value;
            Rectangle one = new(0, 0, 1, 1);
            Vector2 c = new(MathF.Floor(at.X / Cell) * Cell, MathF.Floor(at.Y / Cell) * Cell);
            Color white = SoAVfx.Additive(Color.White) * 0.9f;
            Add(ref drawInfo, new DrawData(px, c - new Vector2(6f, 2f), one, white, 0f, Vector2.Zero, new Vector2(10f, 2f), SpriteEffects.None));
            Add(ref drawInfo, new DrawData(px, c - new Vector2(2f, 6f), one, white, 0f, Vector2.Zero, new Vector2(2f, 10f), SpriteEffects.None));
        }
    }

    // Сама шкала: вода не прыгает, а наливается, клешни разъезжаются и сходятся. Живёт у игрока, а не в общем
    // массиве по номерам: манекены рисуются теми же слоями и все носят номер 0 — рядом с ними шкала
    // складывалась и мерцала. Вокруг себя она тоже оживает: капли с полной трубки, всплеск в момент, когда
    // набилась. Это только у самого игрока — копится она только у него
    public class RoyalRegaliaBarFx : ModPlayer
    {
        private const float ShowFollow = 0.18f;         // как быстро вода догоняет шкалу
        private const float GainFlashDecay = 0.86f;
        private const float HideBelow = 0.01f;
        private const float OpenTicks = 7f;             // клешни разъезжаются от середины и так же сходятся

        private bool _wasReady;

        public float Shown { get; private set; }        // 0..1 — сколько воды показано
        public float Open { get; private set; }         // 0..1 — насколько раскрыта рамка
        public float GainFlash { get; private set; }    // вспышка на прибавке и откуда она началась
        public float GainFrom { get; private set; }

        public override void UpdateDead() => Open = 0f;

        public override void PostUpdate()
        {
            if (Main.dedServ)
                return;

            var spear = Player.GetModPlayer<RoyalRegaliaPlayer>();
            bool holding = Player.HeldItem.type == ModContent.ItemType<RoyalRegalia>() && !Player.dead;
            Follow(spear.SlamProgress, holding && (spear.SlamDamage > 0 || Shown > HideBelow));
            if (Player.whoAmI == Main.myPlayer)
                Sparkle(holding, spear.SlamReady);
        }

        // Подтягиваем показанную шкалу к настоящей и ловим прибавку
        private void Follow(float progress, bool wanted)
        {
            Open = MathHelper.Clamp(Open + (wanted ? 1f : -1f) / OpenTicks, 0f, 1f);
            if (progress > Shown + 0.004f)
            {
                if (GainFlash < 0.3f)
                    GainFrom = Shown;
                GainFlash = 1f;
            }
            Shown = MathHelper.Lerp(Shown, progress, ShowFollow);
            if (Math.Abs(Shown - progress) < 0.002f)
                Shown = progress;
            GainFlash *= GainFlashDecay;
        }

        private void Sparkle(bool holding, bool ready)
        {
            Vector2 bar = RoyalRegaliaBarLayer.Anchor(Player) - new Vector2(0f, Player.gfxOffY);

            if (ready && !_wasReady && holding)
            {
                TideSpearFx.RingBurst(bar, 16, 4.5f, 10f);
                SoAParticles.SpawnGlint(bar - new Vector2(1f, 12f * Player.gravDir), TideSpearFx.Foam, 26f, 16);
                SoAParticles.SpawnGlow(bar, Vector2.Zero, TideSpearFx.Crest * 0.6f, 30f, 110f, 14);
                SoundEngine.PlaySound(SoundID.Item29 with { Volume = 0.6f, Pitch = 0.3f }, Player.Center);
                SoundEngine.PlaySound(SoundID.Splash with { Volume = 0.35f, Pitch = 0.4f }, Player.Center);
            }
            _wasReady = ready;

            if (ready && holding && Main.rand.NextBool(9))
            {
                Vector2 at = bar + new Vector2(Main.rand.NextFloat(-30f, 30f), Main.rand.NextFloat(-4f, 6f));
                SoAParticles.SpawnDroplet(at, new Vector2(Main.rand.NextFloatDirection() * 0.4f, Main.rand.NextFloat(0.2f, 1f)),
                    TideSpearFx.SprayColor(), 2f, Main.rand.Next(24, 36));
            }
        }
    }
}
