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

        private const float ShowFollow = 0.18f;         // как быстро вода догоняет шкалу
        private const float GainFlashDecay = 0.86f;
        private const float HideBelow = 0.01f;
        private const float OpenTicks = 7f;             // клешни разъезжаются от середины и так же сходятся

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

        // Сглаженная шкала по игрокам: вода не прыгает, а наливается
        private static readonly float[] _shown = new float[Main.maxPlayers + 1];
        private static readonly float[] _gainFlash = new float[Main.maxPlayers + 1];
        private static readonly float[] _gainFrom = new float[Main.maxPlayers + 1];
        private static readonly float[] _open = new float[Main.maxPlayers + 1];
        private static readonly uint[] _lastTick = new uint[Main.maxPlayers + 1];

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
            // В меню счётчик тиков стоит: недозакрытая шкала повисла бы на куклах в списке персонажей
            return !Main.gameMenu && !player.dead && (Wanted(player) || _open[player.whoAmI] > 0f);
        }

        private static bool Wanted(Player player)
            => player.HeldItem.type == ModContent.ItemType<RoyalRegalia>()
                && (player.GetModPlayer<RoyalRegaliaPlayer>().SlamDamage > 0 || _shown[player.whoAmI] > HideBelow);

        public static Vector2 Anchor(Player player)
            => new(player.Center.X, player.Bottom.Y + BarOffsetY + player.gfxOffY);

        protected override void Draw(ref PlayerDrawSet drawInfo)
        {
            if (drawInfo.shadow != 0f)
                return;

            Player player = drawInfo.drawPlayer;
            var spearPlayer = player.GetModPlayer<RoyalRegaliaPlayer>();
            bool ready = spearPlayer.SlamReady;
            float shown = Follow(player.whoAmI, spearPlayer.SlamProgress, Wanted(player));
            float open = SoAEasing.QuadOut(_open[player.whoAmI]);
            if (open <= 0f)
                return;

            Texture2D frameTex = FrameTexture;
            EnsureMask(frameTex);

            float art = Cell * DrawScale;               // пикселей мира на арт-пиксель
            Vector2 topLeft = Anchor(player) - frameTex.Size() * (DrawScale * 0.5f) - Main.screenPosition;
            topLeft = new Vector2(MathF.Floor(topLeft.X), MathF.Floor(topLeft.Y));

            PaintWater(player.whoAmI, shown, ready);
            if (open >= 1f)
            {
                DrawPart(ref drawInfo, frameTex, topLeft, 0, frameTex.Width / Cell, 0f);
            }
            else
            {
                int artW = frameTex.Width / Cell;
                int half = artW / 2;
                int part = Math.Max(1, (int)MathF.Round(half * open));
                DrawPart(ref drawInfo, frameTex, topLeft, 0, part, (half - part) * art);
                DrawPart(ref drawInfo, frameTex, topLeft, artW - part, part, (part - half) * art);
            }

            if (open >= 1f)
                DrawPearl(ref drawInfo, topLeft + _pearl * art, shown, ready);
        }

        // Полоса рамки вместе с водой в ней: from и width — в арт-пикселях рамки, shift — сдвиг в мире
        private static void DrawPart(ref PlayerDrawSet drawInfo, Texture2D frameTex, Vector2 topLeft, int from, int width, float shift)
        {
            float art = Cell * DrawScale;
            topLeft.X += shift;
            drawInfo.DrawDataCache.Add(new DrawData(frameTex, topLeft + new Vector2(from * art, 0f),
                new Rectangle(from * Cell, 0, width * Cell, frameTex.Height), Color.White, 0f, Vector2.Zero, DrawScale, SpriteEffects.None));

            Rectangle water = Rectangle.Intersect(_channel, new Rectangle(from, _channel.Y, width, _channel.Height));
            if (water.Width <= 0)
                return;
            drawInfo.DrawDataCache.Add(new DrawData(_water, topLeft + new Vector2(water.X, water.Y) * art,
                new Rectangle(water.X - _channel.X, 0, water.Width, water.Height), Color.White, 0f, Vector2.Zero, art, SpriteEffects.None));
        }

        // Раз в тик подтягиваем показанную шкалу к настоящей и ловим прибавку
        private static float Follow(int who, float progress, bool wanted)
        {
            if (_lastTick[who] != Main.GameUpdateCount)
            {
                // Долго не рисовали (смерть, выход из мира) — раскрываемся заново
                if (Main.GameUpdateCount - _lastTick[who] > OpenTicks)
                    _open[who] = 0f;
                _open[who] = MathHelper.Clamp(_open[who] + (wanted ? 1f : -1f) / OpenTicks, 0f, 1f);
                _lastTick[who] = Main.GameUpdateCount;
                float before = _shown[who];
                if (progress > before + 0.004f && _gainFlash[who] < 0.3f)
                    _gainFrom[who] = before;
                if (progress > before + 0.004f)
                    _gainFlash[who] = 1f;
                _shown[who] = MathHelper.Lerp(before, progress, ShowFollow);
                if (Math.Abs(_shown[who] - progress) < 0.002f)
                    _shown[who] = progress;
                _gainFlash[who] *= GainFlashDecay;
            }
            return _shown[who];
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
        private static void PaintWater(int who, float shown, bool ready)
        {
            int w = _channel.Width;
            int h = _channel.Height;
            float t = Main.GlobalTimeWrappedHourly;
            float fill = shown * w;
            float flash = _gainFlash[who];
            float flashFrom = _gainFrom[who] * w;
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
            drawInfo.DrawDataCache.Add(new DrawData(soft, at, null, SoAVfx.Additive(TideSpearFx.Crest) * (glow * 0.6f), 0f,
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
            drawInfo.DrawDataCache.Add(new DrawData(px, c - new Vector2(6f, 2f), one, white, 0f, Vector2.Zero, new Vector2(10f, 2f), SpriteEffects.None));
            drawInfo.DrawDataCache.Add(new DrawData(px, c - new Vector2(2f, 6f), one, white, 0f, Vector2.Zero, new Vector2(2f, 10f), SpriteEffects.None));
        }
    }

    // Шкала оживает и вокруг себя: капли с полной трубки, всплеск в момент, когда шкала
    // набилась. Только у самого игрока — шкала есть только у него
    public class RoyalRegaliaBarFx : ModPlayer
    {
        private bool _wasReady;

        public override void PostUpdate()
        {
            if (Main.dedServ || Player.whoAmI != Main.myPlayer)
                return;

            bool holding = Player.HeldItem.type == ModContent.ItemType<RoyalRegalia>() && !Player.dead;
            bool ready = Player.GetModPlayer<RoyalRegaliaPlayer>().SlamReady;
            Vector2 bar = RoyalRegaliaBarLayer.Anchor(Player) - new Vector2(0f, Player.gfxOffY);

            if (ready && !_wasReady && holding)
            {
                TideSpearFx.RingBurst(bar, 16, 4.5f, 10f);
                SoAParticles.SpawnGlint(bar - new Vector2(1f, 12f), TideSpearFx.Foam, 26f, 16);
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
