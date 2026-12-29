using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Common.Systems.PocketRoom;
using SoADev.Common.Weapons;
using Bag = SoADev.Content.Items.Tools.PocketVoid;

namespace SoADev.Content.Projectiles
{
    // Карманная пустота в руках. Сцена, пока кнопка зажата:
    //   1) мешок поднимается и раскрывает горло (кадры 0→3);
    //   2) из горла раскручивается воронка — конус космоса со спиральными рукавами (FunnelPass);
    //   3) пустота волной заливает место комнаты — от воронки наружу (раскрытие)
    //      или от краёв к воронке (сворачивание), клетки растут квадратами из центра.
    //      Пустота — тот же космос, что на стенах комнаты (CoverPass, рисует PocketSpace
    //      над блоками и жителями, но под игроком — он стоит в пустоте с мешком в руках);
    //   4) всё закрыто — подмена (Bag.Swap: одиночка сразу, клиент ждёт сервер), по пустоте
    //      бежит кольцо-перелив (от воронки или к ней), с рамки сыплются искры;
    //   5) пустота сходит той же волной, за ней проступает комната (или прежнее место);
    //      воронка гаснет, мешок затягивается.
    // Отпустил кнопку до подмены — волна откатывается назад, ничего не меняется.
    // ai[0]: бит 0 — режим (Bag.Mode), биты 1–2 — исход (Flag); ai[1], ai[2] — угол области в тайлах.
    public class PocketVoidHoldout : ModProjectile
    {
        public override string Texture => "SoADev/Content/Projectiles/PocketVoid/PocketVoidHoldout";

        private const int Frames = 4;
        private const int FrameWidth = 26;
        private const int FrameHeight = 34;
        private const float NeckY = 11f;            // шнур на шейке — точка хвата
        private const float MouthY = -6f;           // горло над шнуром

        private const int FrameStep = 6;            // кадр раскрытия мешка
        private const int FunnelStart = 8;
        private const int FunnelGrow = 30;
        private const int CoverStart = 26;
        private const int CoverTicks = 36;
        private const int SwapTick = CoverStart + CoverTicks;
        private const int RevealTicks = 44;
        private const int FadeTicks = 18;           // воронка гаснет, мешок затягивается
        private const int AnswerTimeout = 240;
        private const int CancelTicks = 18;
        private const int PulseTicks = 26;          // кольцо по пустоте в миг подмены

        private const float FrontWidth = 0.32f;     // ширина фронта волны в долях пути
        private const float FunnelHeight = 62f;
        private const float FunnelRadius = 30f;

        private enum Flag { Running, Confirmed, Cancelled }

        private Bag.Mode Mode => (Bag.Mode)((int)Projectile.ai[0] & 1);
        private Flag Outcome => (Flag)((int)Projectile.ai[0] >> 1 & 3);
        private Rectangle Area => new((int)Projectile.ai[1], (int)Projectile.ai[2], PocketRoomSystem.Width, PocketRoomSystem.Height);

        private int _t;
        private int _swapAt = -1;
        private int _cancelAt = -1;
        private float _coverAtCancel;
        private bool _asked;
        private float[] _keys;                      // очередь клеток в волне (0 — первая)
        private Vector2 _mouth;                     // горло мешка в мире
        private float _lean;

        public override void SetDefaults()
        {
            Projectile.width = Projectile.height = 16;
            Projectile.friendly = false;
            Projectile.hostile = false;
            Projectile.tileCollide = false;
            Projectile.ignoreWater = true;
            Projectile.penetrate = -1;
            Projectile.timeLeft = 2;
        }

        public override bool? CanDamage() => false;

        private void SetOutcome(Flag flag)
        {
            Projectile.ai[0] = (int)Mode | (int)flag << 1;
            Projectile.netUpdate = true;
        }

        // Ответ на подмену пришёл (или одиночная игра сделала её сразу)
        public static void Resolve(Player player, bool ok)
        {
            foreach (Projectile proj in Main.ActiveProjectiles)
            {
                if (proj.owner != player.whoAmI || proj.ModProjectile is not PocketVoidHoldout holdout)
                    continue;
                if (ok)
                    holdout._swapAt = Math.Max(holdout._t, SwapTick);
                else
                    holdout.BeginCancel();
                holdout.SetOutcome(ok ? Flag.Confirmed : Flag.Cancelled);
            }
        }

        private void BeginCancel()
        {
            if (_cancelAt >= 0 || _swapAt >= 0)
                return;
            _coverAtCancel = CoverProgress(_t);
            _cancelAt = _t;
            SoundEngine.PlaySound(SoundID.MenuClose with { Pitch = -0.3f }, _mouth);
        }

        public override void AI()
        {
            Player owner = Main.player[Projectile.owner];
            if (!owner.active || owner.dead)
            {
                Projectile.Kill();
                return;
            }

            _t++;
            Projectile.timeLeft = 2;
            Hold(owner);
            _keys ??= BuildKeys();

            // Исход от владельца доходит до остальных через ai[0]
            if (Projectile.owner != Main.myPlayer)
            {
                if (Outcome == Flag.Confirmed && _swapAt < 0)
                    _swapAt = Math.Max(_t, SwapTick);
                else if (Outcome == Flag.Cancelled)
                    BeginCancel();
            }
            else if (_swapAt < 0 && _cancelAt < 0)
            {
                bool holding = owner.channel && owner.HeldItem.ModItem is Bag && !owner.noItems && !owner.CCed;
                if (!holding && !_asked)
                {
                    BeginCancel();
                    SetOutcome(Flag.Cancelled);
                }
                else if (_t >= SwapTick && !_asked && owner.HeldItem.ModItem is Bag bag)
                {
                    _asked = true;
                    bag.Swap(owner, Mode, Area);
                }
                else if (_asked && _t > SwapTick + AnswerTimeout)
                {
                    BeginCancel();
                    SetOutcome(Flag.Cancelled);
                }
            }

            Sounds();
            Effects();

            if (_cancelAt >= 0 && _t - _cancelAt > CancelTicks + FadeTicks
                || _swapAt >= 0 && _t - _swapAt > RevealTicks + FadeTicks)
                Projectile.Kill();
        }

        // --- Руки и мешок ---

        private void Hold(Player owner)
        {
            HeldProjectiles.Hold(Projectile, owner, owner.direction);
            int dir = owner.direction;

            // Мешок поднят перед лицом: шейка в ладони вытянутой руки, тело висит ниже, горло смотрит
            // вверх — воронка встаёт над головой, а не из-за спины. Рука тянется к шейке
            float rise = Ease(Math.Min(1f, _t / 14f));
            Vector2 neck = owner.MountedCenter + new Vector2(dir * MathHelper.Lerp(12f, 18f, rise), MathHelper.Lerp(2f, -14f, rise))
                + new Vector2(0f, owner.gfxOffY);
            float facing = WeaponPose.Facing(neck - owner.MountedCenter + new Vector2(0f, 6f), dir);
            WeaponPose.Apply(owner, ArmPose.Both(WeaponPose.ArmToward(facing), WeaponPose.ArmToward(facing) + 0.3f, 1f, 0.75f));

            float power = FunnelPower();
            _lean = dir * (0.1f + MathF.Sin(_t * 0.31f) * 0.05f * power);
            Projectile.Center = neck;
            _mouth = Projectile.Center + new Vector2(0f, MouthY).RotatedBy(_lean);
            Projectile.rotation = _lean;
            Projectile.spriteDirection = owner.direction;
        }

        private int BagFrame()
        {
            int opening = Math.Min(Frames - 1, _t / FrameStep);
            int end = _cancelAt >= 0 ? _cancelAt + CancelTicks : _swapAt >= 0 ? _swapAt + RevealTicks : int.MaxValue;
            if (_t <= end)
                return opening;
            return Math.Max(0, Frames - 1 - (_t - end) / (FadeTicks / Frames + 1));
        }

        // --- Ход сцены ---

        private float FunnelPower()
        {
            float grow = Ease(MathHelper.Clamp((_t - FunnelStart) / (float)FunnelGrow, 0f, 1f));
            if (_cancelAt >= 0)
                return grow * (1f - MathHelper.Clamp((_t - _cancelAt) / (float)(CancelTicks + FadeTicks / 2), 0f, 1f));
            if (_swapAt >= 0)
                return grow * (1f - MathHelper.Clamp((_t - _swapAt - RevealTicks * 0.6f) / (FadeTicks + RevealTicks * 0.4f), 0f, 1f));
            return grow;
        }

        private float CoverProgress(int t)
            => MathHelper.Clamp((t - CoverStart) / (float)CoverTicks, 0f, 1f);

        // Сколько клетка закрыта пустотой: 0 — видна, 1 — закрыта
        private float CellCover(float key)
        {
            if (_swapAt >= 0)
            {
                float reveal = MathHelper.Clamp((_t - _swapAt) / (float)RevealTicks, 0f, 1f);
                return 1f - Front(reveal, key);
            }
            float cover = CoverProgress(_t);
            if (_cancelAt >= 0)
                cover = _coverAtCancel * (1f - MathHelper.Clamp((_t - _cancelAt) / (float)CancelTicks, 0f, 1f));
            return Front(cover, key);
        }

        private static float Front(float progress, float key)
            => MathHelper.Clamp((progress * (1f + FrontWidth) - key) / FrontWidth, 0f, 1f);

        // Очередь клеток: по расстоянию от воронки (раскрытие — наружу, сворачивание — внутрь),
        // со спиральной добавкой по углу, чтобы волна шла закрученной, а не кругом
        private float[] BuildKeys()
        {
            Rectangle area = Area;
            Vector2 seed = Seed(area);
            var keys = new float[area.Width * area.Height];
            float max = 1f;
            for (int x = 0; x < area.Width; x++)
            {
                for (int y = 0; y < area.Height; y++)
                {
                    Vector2 d = new Vector2((area.X + x) * 16 + 8, (area.Y + y) * 16 + 8) - seed;
                    float spiral = (MathF.Atan2(d.Y, d.X) / MathHelper.TwoPi + 0.5f) * 48f;
                    keys[x * area.Height + y] = d.Length() + spiral;
                    max = Math.Max(max, keys[x * area.Height + y]);
                }
            }
            for (int i = 0; i < keys.Length; i++)
            {
                keys[i] /= max;
                if (Mode == Bag.Mode.Close)
                    keys[i] = 1f - keys[i];
            }
            return keys;
        }

        // Воронка рядом с комнатой — волна идёт от неё; издалека — от середины комнаты
        private Vector2 Seed(Rectangle area)
        {
            Vector2 top = _mouth + new Vector2(0f, -FunnelHeight);
            Rectangle world = new(area.X * 16, area.Y * 16, area.Width * 16, area.Height * 16);
            Rectangle near = world;
            near.Inflate(6 * 16, 6 * 16);
            if (!near.Contains(top.ToPoint()))
                return world.Center.ToVector2();
            return Vector2.Clamp(top, world.TopLeft() + new Vector2(24f), world.BottomRight() - new Vector2(24f));
        }

        private void Sounds()
        {
            if (_t == 1)
                SoundEngine.PlaySound(SoundID.Grab with { Pitch = 0.15f, Volume = 0.9f }, _mouth);
            if (_t == FunnelStart)
                SoundEngine.PlaySound(SoundID.DD2_EtherianPortalOpen with { Volume = 0.55f, Pitch = Mode == Bag.Mode.Close ? -0.25f : 0.1f }, _mouth);
            if (_swapAt >= 0 && _t == _swapAt)
                SoundEngine.PlaySound(SoundID.Item6 with { Pitch = Mode == Bag.Mode.Close ? -0.35f : -0.1f, Volume = 0.8f }, Area.Center.ToWorldCoordinates());
            if (_swapAt >= 0 && _t == _swapAt + RevealTicks)
                SoundEngine.PlaySound(SoundID.Item29 with { Pitch = 0.35f, Volume = 0.45f }, _mouth);
            if (_swapAt >= 0 && _t == _swapAt + RevealTicks + FadeTicks / 2)
                SoundEngine.PlaySound(SoundID.Grab with { Pitch = -0.2f, Volume = 0.8f }, _mouth);
        }

        private void Effects()
        {
            float power = FunnelPower();
            int flow = Mode == Bag.Mode.Close ? -1 : 1;
            if (power > 0.05f)
            {
                Lighting.AddLight(_mouth + new Vector2(0f, -FunnelHeight * power * 0.6f), 0.45f * power, 0.25f * power, 0.75f * power);
                if (Main.rand.NextFloat() < power * 0.6f)
                {
                    // искры «мерцания» по раструбу: из мешка вверх (раскрытие) или вниз в мешок
                    float h = Main.rand.NextFloat(0.3f, 1f);
                    float r = Radius(h, power);
                    float a = Main.rand.NextFloat(MathHelper.TwoPi);
                    Vector2 at = _mouth + new Vector2(MathF.Cos(a) * r, -h * FunnelHeight * power + MathF.Sin(a) * r * 0.28f);
                    Dust dust = Dust.NewDustPerfect(at, Main.rand.NextBool(3) ? DustID.ShimmerSpark : DustID.PurpleCrystalShard,
                        new Vector2(-MathF.Sin(a) * flow, 0f) * 1.8f + new Vector2(0f, -1.3f * flow), 0, IrisColor(Main.rand.NextFloat()), 0.9f);
                    dust.noGravity = true;
                }
            }

            if (_keys == null)
                return;
            Rectangle area = Area;
            bool revealing = _swapAt >= 0;
            for (int x = 0; x < area.Width; x++)
            {
                for (int y = 0; y < area.Height; y++)
                {
                    float c = CellCover(_keys[x * area.Height + y]);
                    if (c <= 0.05f || c >= 0.95f)
                        continue;
                    Vector2 cell = new((area.X + x) * 16 + 8, (area.Y + y) * 16 + 8);
                    // свет фронта волны: клетки в переходе подсвечивают то, что вокруг
                    Lighting.AddLight(cell, 0.22f, 0.12f, 0.4f);
                    // за сходящей пустотой остаются искры
                    if (revealing && Main.rand.NextBool(40))
                    {
                        Dust dust = Dust.NewDustPerfect(cell + Main.rand.NextVector2Square(-7f, 7f), DustID.ShimmerSpark,
                            Main.rand.NextVector2Circular(0.6f, 0.6f), 0, IrisColor(Main.rand.NextFloat()), 0.8f);
                        dust.noGravity = true;
                    }
                }
            }

            // миг подмены: искры сыплются с рамки новой комнаты (или с краёв места)
            if (_swapAt >= 0 && _t == _swapAt + 1)
            {
                for (int i = 0; i < 60; i++)
                {
                    Vector2 at = EdgePoint(area, Main.rand.NextFloat());
                    Vector2 out_ = Vector2.Normalize(at - area.Center.ToWorldCoordinates()) * Main.rand.NextFloat(0.5f, 2.2f);
                    Dust dust = Dust.NewDustPerfect(at, Main.rand.NextBool(2) ? DustID.ShimmerSpark : DustID.PurpleCrystalShard,
                        Mode == Bag.Mode.Close ? -out_ : out_, 0, IrisColor(Main.rand.NextFloat()), 1.1f);
                    dust.noGravity = true;
                }
            }
        }

        // Точка на периметре области, t — доля пути вокруг
        private static Vector2 EdgePoint(Rectangle area, float t)
        {
            float w = area.Width * 16f, h = area.Height * 16f;
            float d = t * 2f * (w + h);
            Vector2 tl = area.TopLeft() * 16f;
            if (d < w) return tl + new Vector2(d, 0f);
            d -= w;
            if (d < h) return tl + new Vector2(w, d);
            d -= h;
            if (d < w) return tl + new Vector2(w - d, h);
            return tl + new Vector2(0f, h - (d - w));
        }

        // Цвета перелива — те же, что Iris в шейдере
        private static readonly Color[] Iris = { new(118, 61, 242), new(64, 178, 255), new(242, 107, 219), new(77, 87, 255) };

        private static Color IrisColor(float t)
        {
            float s = (t - MathF.Floor(t)) * 4f;
            int i = (int)s % 4;
            return Color.Lerp(Iris[i], Iris[(i + 1) % 4], s - MathF.Floor(s));
        }

        // --- Пустота для PocketSpace (рисуется в PostDrawTiles) ---

        public bool HasCover => _keys != null && (_swapAt >= 0 ? _t - _swapAt < RevealTicks
            : _cancelAt >= 0 ? _t - _cancelAt < CancelTicks : CoverProgress(_t) > 0f);

        public Rectangle CoverArea => Area;

        public float CoverOf(int x, int y) => _keys == null ? 0f : CellCover(_keys[x * Area.Height + y]);

        // Кольцо по закрытой пустоте в миг подмены: от воронки наружу или снаружи к воронке
        public Vector4 Pulse
        {
            get
            {
                if (_swapAt < 0 || _t - _swapAt > PulseTicks)
                    return Vector4.Zero;
                float p = (_t - _swapAt) / (float)PulseTicks;
                Rectangle area = Area;
                Vector2 seed = Seed(area);
                float reach = 0f;
                foreach (Vector2 corner in new[] { area.TopLeft(), area.TopRight(), area.BottomLeft(), area.BottomRight() })
                    reach = Math.Max(reach, Vector2.Distance(corner * 16f, seed));
                float radius = (Mode == Bag.Mode.Close ? 1f - p : p) * reach;
                return new Vector4(seed, radius, MathF.Sin(p * MathHelper.Pi) * 1.3f);
            }
        }

        // --- Рисунок ---

        public override bool PreDraw(ref Color lightColor)
        {
            SpriteBatch sb = Main.spriteBatch;
            float power = FunnelPower();
            if (power > 0.02f)
            {
                // воронка — шейдером, за мешком; батч прохода игрока возвращаем как был
                PocketSpace.DrawFunnel(sb, Snap(_mouth), FunnelHeight, FunnelRadius, power, Mode == Bag.Mode.Close ? -1 : 1);
                SoAVfx.EndPixelBatch(sb, insidePlayer: true);
            }
            DrawBag(sb, lightColor);
            DrawSparks(sb, power);
            return false;
        }

        // Искры, текущие по спирали воронки: из мешка вверх (раскрытие) или вниз в мешок (сворачивание)
        private void DrawSparks(SpriteBatch sb, float power)
        {
            if (power <= 0.02f)
                return;
            Texture2D pixel = TextureAssets.MagicPixel.Value;
            float height = FunnelHeight * power;
            float spin = Main.GlobalTimeWrappedHourly * (Mode == Bag.Mode.Close ? -7f : 7f);
            Vector2 baseAt = Snap(_mouth - Main.screenPosition);
            for (int i = 0; i < 18; i++)
            {
                float phase = (Main.GlobalTimeWrappedHourly * 0.9f + i / 18f) % 1f;
                float k = Mode == Bag.Mode.Close ? 1f - phase : phase;
                float r = Radius(k, power) * 0.95f;
                float a = k * 9f + i * 2.4f + spin * 0.4f;
                float s = MathF.Sin(a);
                if (s < -0.2f)
                    continue;                       // за конусом — не видно
                Vector2 at = baseAt + new Vector2(MathF.Cos(a) * r, -k * height + s * r * 0.28f);
                float fade = MathF.Sin(phase * MathHelper.Pi) * power;
                Color c = i % 3 == 0 ? IrisColor(i * 0.17f + Main.GlobalTimeWrappedHourly * 0.3f) : Color.White;
                sb.Draw(pixel, new Rectangle((int)Snap1(at.X), (int)Snap1(at.Y), 2, 2), c * fade);
                // хвост против хода
                float a2 = a - (Mode == Bag.Mode.Close ? -0.25f : 0.25f);
                Vector2 tail = baseAt + new Vector2(MathF.Cos(a2) * r, -(k - 0.04f * (Mode == Bag.Mode.Close ? -1f : 1f)) * height + MathF.Sin(a2) * r * 0.28f);
                sb.Draw(pixel, new Rectangle((int)Snap1(tail.X), (int)Snap1(tail.Y), 2, 2), c * fade * 0.4f);
            }
        }

        private static float Radius(float k, float power) => (3f + k * k * FunnelRadius) * (0.4f + 0.6f * power);

        private void DrawBag(SpriteBatch sb, Color light)
        {
            Texture2D tex = TextureAssets.Projectile[Type].Value;
            var frame = new Rectangle(0, BagFrame() * FrameHeight, FrameWidth, FrameHeight);
            Vector2 origin = new(FrameWidth / 2f, NeckY);        // шнур на шейке — в ладони
            SpriteEffects fx = Projectile.spriteDirection < 0 ? SpriteEffects.FlipHorizontally : SpriteEffects.None;
            sb.Draw(tex, Snap(Projectile.Center - Main.screenPosition), frame, light, Projectile.rotation, origin, 1f, fx, 0f);
        }
        private static Vector2 Snap(Vector2 v) => new(Snap1(v.X), Snap1(v.Y));
        private static float Snap1(float v) => MathF.Floor(v / 2f) * 2f;
        private static float Ease(float t) => t * t * (3f - 2f * t);
    }
}
