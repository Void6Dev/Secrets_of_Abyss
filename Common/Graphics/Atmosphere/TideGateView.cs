using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.Audio;
using Terraria.GameContent;
using Terraria.Graphics.Shaders;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics.Particles;
using SoADev.Common.Systems;
using SoADev.Common.Utils;
using SoADev.Content.Biomes;
using SoADev.Content.Items.Consumables.Keys;

namespace SoADev.Common.Graphics.Atmosphere
{
    // Врата Прилива (печать I): отрисовка и сцена открытия. Размеры, время и тайлы — в TideGate.
    //
    // Плита — резной водоворот из пяти волн, по одной на печать: на каждой сидит медальон с руной, первая
    // погасла давно. В оке — скважина по силуэту Ключа Врат. Сцена: ключ садится в скважину и проворачивается
    // на одну руну, та гаснет; по резьбе стекает свет, каменный водоворот раскручивается и срывает скобы;
    // всё замирает в темноте; плита лопается по стыку, створы уходят в косяки, вода винтом уходит вниз.
    //
    // Спрайты TideGate_*.png (генератор — tide_gate/export.py), водоворот — шейдер TideGate.fx: в нём он
    // крутится по сетке арт-пикселей. Всё рисуется сразу после сплошных тайлов, под существами.
    // Только клиент: по сети приходит лишь старт и номер игрока с ключом
    public class TideGateView : ModSystem
    {
        private const string TexturePath = "SoADev/Content/Tiles/Shrines/TideGate_";
        private const int ArtPx = 2;
        private const int LockCell = 72, LockAngles = 8;
        private const int RuneCell = 28;
        private const int CellPx = 8;                  // кусок спрайта с одним светом
        private const int HiddenPx = 32;               // створа, ушедшая за косяк глубже, уже не видна
        private const int EndTick = TideGate.Slam + 170;
        private const float LightRangePx = 1800f;
        private const float ShakeFalloffPx = 2400f;
        private const int Strands = 5;                 // струй воды, как волн на плите
        private const float Tau = MathHelper.TwoPi;

        private static readonly Color Violet = new(175, 115, 255);
        private static readonly Color Cyan = TideSealCinematic.CrackColor;
        private static readonly Color ChipColor = new(86, 98, 134);
        private static readonly Color DustColor = new(86, 100, 136);

        // Доля поворота замка на одну руну, которой соответствует каждый столбец листа
        private static readonly float[] LockTurns = { 0f, -0.045f, -0.09f, 0.10f, 0.36f, 0.64f, 0.90f, 1f };
        // Центры медальонов от середины плиты, арт-px, и створа, на которой каждый сидит
        private static readonly Point[] RuneCorner = { new(33, 3), new(62, 24), new(51, 58), new(15, 58), new(4, 24) };
        private static readonly int[] RuneSide = { -1, 1, 1, -1, -1 };

        // Скобы: левый верхний угол от угла врат (px), строка косяка и тик, когда её срывает
        private static readonly (int X, int Y, int Side, int Tick)[] Clamps =
        {
            (42, 26, -1, 222), (244, 26, 1, 240), (42, 114, -1, 256), (244, 114, 1, 270),
        };
        private static readonly (Vector2 At, Vector2 Speed, float Angle)[] _falling = new (Vector2, Vector2, float)[4];

        private static Asset<Texture2D> _slab, _lock, _glow, _jambs, _clamp;
        private static bool _playing;
        private static int _age;
        private static int _player;
        private static float _rot, _flow;

        public static bool IsPlaying => _playing && _age < TideGate.Slam;

        public override void Load()
        {
            if (!Main.dedServ)
                On_Main.DoDraw_Tiles_Solid += DrawAfterTiles;
        }

        public override void OnWorldUnload() => _playing = false;

        public static void Start(int player)
        {
            _playing = true;
            _age = 0;
            _player = player;
            _rot = _flow = 0f;
        }

        #region Сцена

        public override void PostUpdateEverything()
        {
            if (Main.dedServ || !TideSealSystem.TryGetSite(TideGate.Step, out TideSealSite site))
                return;

            if (_playing)
            {
                _age++;
                UpdateScene(site);
                if (_age >= EndTick)
                    _playing = false;
            }
            Shine(site);
        }

        private static float Ramp(int from, float length) => MathHelper.Clamp((_age - from) / length, 0f, 1f);

        private static void UpdateScene(in TideSealSite site)
        {
            Vector2 center = TideGate.SlabCenter(site);
            float shift = TideGate.ShiftAt(_age);
            Play(center);

            if (_age == TideGate.Seat)
            {
                Shake(center, 5f, 12);
                Spray(center, 26, Cyan, 4f);
            }
            if (_age == TideGate.Snap + 3)
            {
                Shake(center, 5f, 12);
                Spray(center, 18, Violet, 5f);
            }
            if (_age > TideGate.Flow && _age < TideGate.Stop)
                _flow += 0.10f + 0.25f * Ramp(TideGate.Flow, 150f);

            if (_age >= TideGate.Spin && _age < TideGate.Stop)
            {
                float spin = Ramp(TideGate.Spin, TideGate.Stop - TideGate.Spin);
                _rot += 0.002f + 0.15f * MathF.Pow(spin, 2.2f);
                TideAmbience.SetPull(center, 0.05f + 0.3f * spin, 1100f);
                if (_age % 6 == 0)
                    Shake(center, 1f + 4f * spin, 10);
                if (_age % 2 == 0)
                    SwirlAbove(center, spin);
            }
            UpdateClamps(site);

            if (_age > TideGate.Crack && _age < TideGate.Jerk && _age % 2 == 0)
            {
                float y = Main.rand.NextFloat(-38f, 38f);
                SoAParticles.SpawnStreak(center + new Vector2(TideGate.SeamX(y), y) * ArtPx,
                    new Vector2(Main.rand.NextFloat(-1.6f, 1.6f), Main.rand.NextFloat(-3.2f, -1.2f)), Cyan, 2f, 0f, 22);
            }
            if (_age == TideGate.Jerk)
            {
                Shake(center, 14f, 26);
                for (float y = -38f; y < 39f; y += 3f)
                    for (int side = -1; side <= 1; side += 2)
                        SoAParticles.SpawnStreak(center + new Vector2(TideGate.SeamX(y), y) * ArtPx,
                            new Vector2(side * Main.rand.NextFloat(2.4f, 7.6f), Main.rand.NextFloat(-1.4f, 1.4f)), Cyan, 2f, 0f, 20);
                Chips(center - new Vector2(40f, 80f), new Vector2(80f, 156f), 34, 3.6f);
            }
            if (_age > TideGate.Slide && _age < TideGate.Slam && _age % 4 == 0)
            {
                Shake(center, 3f, 8);
                for (int side = -1; side <= 1; side += 2)
                    Chips(center + new Vector2(side * 80f - 6f, -76f), new Vector2(12f, 144f), 2, 0.6f);
            }
            if (_age == TideGate.Slam)
            {
                Shake(center, 16f, 34);
                for (int side = -1; side <= 1; side += 2)
                {
                    Chips(center + new Vector2(side * 84f - 6f, -76f), new Vector2(12f, 148f), 16, 3f);
                    for (int y = -72; y < 80; y += 18)
                        SoAParticles.SpawnCloud(center + new Vector2(side * 78f, y), new Vector2(-side * Main.rand.NextFloat(0.7f, 1.7f), -0.2f),
                            DustColor, 2, 0.7f, 46);
                }
            }
            if (_age > TideGate.Jerk)
                DrainDown(site, center, shift);
        }

        // Море проваливается в проём
        private static void DrainDown(in TideSealSite site, Vector2 center, float shift)
        {
            float fade = 1f - Ramp(TideGate.Slam + 40, 110f);
            TideAmbience.SetPull(site.PassageBottom, 0.4f * fade, 1100f);
            float half = Math.Min(shift - 3f, 38f) * ArtPx;
            if (half <= 0f)
                return;

            int count = (int)(Main.rand.NextFloat() + 3.2f * fade);
            for (int i = 0; i < count; i++)
            {
                float side = Main.rand.NextFloat(-0.95f, 0.95f);
                var from = new Vector2(center.X + side * half * 1.3f, center.Y - 80f + Main.rand.NextFloat(-60f, 80f));
                if (SoACombat.IsInWater(from))
                    SoAParticles.SpawnStreak(from, new Vector2(-side * half * 0.012f, Main.rand.NextFloat(4.4f, 11f) * (0.4f + 0.6f * fade)),
                        Cyan * (Main.rand.NextFloat(0.22f, 0.7f) * (0.4f + 0.6f * fade)), 2f, 0f, 26, 4f);
            }
            if (_age % 3 == 0)
                SoAParticles.SpawnBubble(new Vector2(center.X + Main.rand.NextFloat(-0.9f, 0.9f) * half, center.Y + Main.rand.NextFloat(-80f, 40f)),
                    new Vector2(0f, Main.rand.NextFloat(2.4f, 6f)), Main.rand.NextFloat(3f, 7f), Cyan, 70);
        }

        // Воду над плитой закручивает вслед за каменным водоворотом
        private static void SwirlAbove(Vector2 center, float spin)
        {
            int count = (int)(1f + 3f * spin);
            for (int i = 0; i < count; i++)
            {
                Vector2 dir = (-Main.rand.NextFloat(MathHelper.Pi)).ToRotationVector2();
                Vector2 from = center + dir * Main.rand.NextFloat(120f, 220f);
                if (!SoACombat.IsInWater(from))
                    continue;
                var velocity = new Vector2(-dir.X * 0.6f - dir.Y * 0.8f, -dir.Y * 0.6f + dir.X * 0.8f) * (1.6f + 5.2f * spin);
                SoAParticles.SpawnStreak(from, velocity, Cyan * 0.5f, 2f, 0f, 34, 4f);
            }
        }

        private static void UpdateClamps(in TideSealSite site)
        {
            Vector2 corner = new Vector2(site.X, site.Y) * 16f;
            for (int n = 0; n < Clamps.Length; n++)
            {
                (int x, int y, int side, int tick) = Clamps[n];
                if (_age == tick)
                {
                    Vector2 at = corner + new Vector2(x + 17f, y + 8f);
                    _falling[n] = (at, new Vector2(side * -1f, -3f), 0f);
                    Shake(at, 6f, 14);
                    Spray(at - new Vector2(side * 12f, 0f), 14, Cyan, 4.5f);
                    Chips(at - new Vector2(12f, 6f), new Vector2(24f, 14f), 7, 2f);
                    SoundEngine.PlaySound(SoundID.NPCHit4 with { Pitch = -0.5f + 0.08f * n, Volume = 0.9f }, at);
                }
                else if (_age > tick)
                {
                    ref var f = ref _falling[n];
                    f.At += f.Speed;
                    f.Speed.Y += 0.12f;
                    f.Angle += 0.11f * side;
                }
            }
        }

        private static void Play(Vector2 center)
        {
            switch (_age)
            {
                case TideGate.KeyOut:
                    SoundEngine.PlaySound(SoundID.Item8 with { Pitch = -0.4f, Volume = 0.6f }, center);
                    break;
                case TideGate.Seat:
                    SoundEngine.PlaySound(SoundID.Unlock with { Pitch = -0.6f, Volume = 1.3f }, center);
                    SoundEngine.PlaySound(SoundID.Item37 with { Pitch = -0.8f, Volume = 0.7f }, center);
                    break;
                case TideGate.Snap + 3:
                    SoundEngine.PlaySound(SoundID.Unlock with { Pitch = -0.95f, Volume = 1.4f }, center);
                    SoundEngine.PlaySound(SoundID.Tink with { Pitch = -0.9f, Volume = 1.2f }, center);
                    break;
                case TideGate.Flow:
                    SoundEngine.PlaySound(SoundID.DD2_EtherianPortalOpen with { Pitch = -0.5f, Volume = 1.1f }, center);
                    break;
                case TideGate.Spin + 10:
                    SoundEngine.PlaySound(SoundID.Roar with { Pitch = -1f, Volume = 0.6f }, center);
                    break;
                case TideGate.Crack:
                    SoundEngine.PlaySound(SoundID.Item27 with { Pitch = -0.7f, Volume = 1.1f }, center);
                    break;
                case TideGate.Jerk:
                    SoundEngine.PlaySound(SoundID.Shatter with { Pitch = -0.6f, Volume = 1.1f }, center);
                    SoundEngine.PlaySound(SoundID.Item14 with { Pitch = -0.6f, Volume = 1.2f }, center);
                    break;
                case TideGate.Slam:
                    SoundEngine.PlaySound(SoundID.Item62 with { Pitch = -0.7f, Volume = 1.3f }, center);
                    SoundEngine.PlaySound(SoundID.Splash with { Pitch = -0.7f, Volume = 1.2f }, center);
                    break;
            }
            // Камень скребёт по камню, пока водоворот крутится и пока створы едут
            bool grinding = _age > TideGate.Spin && _age < TideGate.Stop || _age > TideGate.Slide && _age < TideGate.Slam;
            if (grinding && _age % 11 == 0)
                SoundEngine.PlaySound(SoundID.WormDig with { Pitch = -0.8f, Volume = 0.8f, MaxInstances = 4 }, center);
        }

        private static void Shake(Vector2 at, float strength, int ticks)
            => ScreenShake.Punch(at, Main.rand.NextVector2Unit(), strength, 12f, ticks, ShakeFalloffPx, "SoATideGate");

        private static void Spray(Vector2 at, int count, Color color, float speed)
        {
            for (int i = 0; i < count; i++)
                SoAParticles.SpawnStreak(at, Main.rand.NextVector2Unit() * speed * Main.rand.NextFloat(0.4f, 1.4f), color, 2f, 0f, Main.rand.Next(12, 28));
        }

        private static void Chips(Vector2 corner, Vector2 size, int count, float up)
        {
            for (int i = 0; i < count; i++)
                SoAParticles.SpawnDebris(corner + new Vector2(Main.rand.NextFloat(size.X), Main.rand.NextFloat(size.Y)),
                    new Vector2(Main.rand.NextFloat(-1.6f, 1.6f), -Main.rand.NextFloat(up)), ChipColor, Main.rand.NextFloat(2f, 6f), 80);
        }

        #endregion

        #region Состояние

        private static float RuneLight(int rune)
        {
            if (rune == 0)
                return 0f;
            float breath = 0.82f + 0.18f * MathF.Sin(Main.GlobalTimeWrappedHourly * 3f + rune * 1.3f);
            if (!_playing)
                return breath;
            if (_age >= TideGate.Stop)
                return _age < TideGate.Crack ? 0f : 0.35f * breath;
            float own = rune == TideGate.Step ? 1f - Ramp(TideGate.Snap + 3, 14f) : 1f;
            return own * breath * (_age > TideGate.Snap + 3 ? 1f + 0.9f * CarveLight() : 1f);
        }

        // Свет, стекающий по резьбе
        private static float CarveLight()
            => _playing && _age < TideGate.Stop ? Ramp(TideGate.Flow, 75f) : 0f;

        private static bool KeySeated => _playing && _age >= TideGate.Seat && _age < TideGate.Stop + 4;

        // Скважина: у готовых врат тлеет, рядом с ключом разгорается
        private static float HoleLight(in TideSealSite site)
        {
            if (_playing)
                return _age < TideGate.Seat ? 0.06f + 0.35f * SoAEasing.SmoothStep(Ramp(TideGate.KeyOut, TideGate.Seat - TideGate.KeyOut)) : 0f;
            if (!TideSealSystem.IsReady(TideGate.Step))
                return 0f;
            float pulse = 0.5f + 0.5f * MathF.Sin(Main.GlobalTimeWrappedHourly * 3f);
            Player player = Main.LocalPlayer;
            if (!TideSealSystem.HasKeyFor(TideGate.Step, player))
                return 0.05f + 0.06f * pulse;
            float near = 1f - Terraria.Utils.GetLerpValue(160f, 560f, player.Distance(TideGate.SlabCenter(site)), true);
            return 0.08f + 0.08f * pulse + 0.30f * near * (0.6f + 0.4f * pulse);
        }

        // Где ключ, пока он летит. false — в скважине или в сумке
        private static bool TryGetKey(in TideSealSite site, out Vector2 at, out float angle)
        {
            at = default;
            angle = 0f;
            if (!_playing || _player < 0 || _player >= Main.maxPlayers)
                return false;
            Vector2 hand = Main.player[_player].Center;
            Vector2 hole = TideGate.SlabCenter(site);
            if (_age >= TideGate.KeyOut && _age < TideGate.Seat)
            {
                float t = MathF.Pow(SoAEasing.SmoothStep(Ramp(TideGate.KeyOut, TideGate.Seat - TideGate.KeyOut)), 1.3f);
                at = Vector2.Lerp(hand, hole, t) - new Vector2(0f, 32f * MathF.Sin(MathHelper.Pi * t));
                angle = (t - 1f) * Tau;
                return true;
            }
            if (_age >= TideGate.Stop + 4 && _age < TideGate.Stop + 64)
            {
                float t = SoAEasing.SmoothStep(Ramp(TideGate.Stop + 4, 60f));
                at = Vector2.Lerp(hole, hand, t) - new Vector2(0f, 44f * MathF.Sin(MathHelper.Pi * t));
                angle = t * Tau;
                return true;
            }
            return false;
        }

        private static void Shine(in TideSealSite site)
        {
            Vector2 center = TideGate.SlabCenter(site);
            if (Vector2.DistanceSquared(center, Main.screenPosition + Main.ScreenSize.ToVector2() / 2f) > LightRangePx * LightRangePx)
                return;

            if (!TideSealSystem.IsOpened(TideGate.Step) && TideGate.ShiftAt(_playing ? _age : 0) < 8f)
            {
                Vector2 corner = TideGate.SlabCorner(site);
                for (int rune = 1; rune < RuneCorner.Length; rune++)
                    Lighting.AddLight(corner + (RuneCorner[rune].ToVector2() + new Vector2(7f)) * ArtPx, Violet.ToVector3() * (0.55f * RuneLight(rune)));
                Lighting.AddLight(center, Cyan.ToVector3() * (0.7f * HoleLight(site)));
            }
            if (!_playing)
                return;

            float lit = CarveLight();
            float light = 0.95f * lit;
            if (_age >= TideGate.Seat)
                light += 1.2f * (1f - Ramp(TideGate.Seat, 14f));
            if (_age >= TideGate.Crack && _age < TideGate.Jerk)
                light += 0.6f * SoAEasing.SmoothStep(Ramp(TideGate.Crack, 13f));
            float fall = 0f;
            if (_age >= TideGate.Jerk)
            {
                fall = Ramp(TideGate.Jerk, 170f);
                light += 1.5f * MathF.Exp(-(_age - TideGate.Jerk) / 16f) + 1.0f * (1f - fall);
            }
            if (light > 0.01f)
                Lighting.AddLight(center + new Vector2(0f, 160f * fall), Cyan.ToVector3() * light);
            if (TryGetKey(site, out Vector2 key, out _))
                Lighting.AddLight(key, GateKey.LightRgb * 1.6f);
        }

        #endregion

        #region Отрисовка

        private static void DrawAfterTiles(On_Main.orig_DoDraw_Tiles_Solid orig, Main self)
        {
            orig(self);
            if (Main.gameMenu || !TideSealSystem.TryGetSite(TideGate.Step, out TideSealSite site))
                return;
            var area = new Rectangle(site.X * 16 - 64, site.Y * 16 - 96, site.Width * 16 + 128, site.Height * 16 + 320);
            if (area.Intersects(new Rectangle((int)Main.screenPosition.X, (int)Main.screenPosition.Y, Main.screenWidth, Main.screenHeight)))
                Draw(Main.spriteBatch, site);
        }

        private static void Draw(SpriteBatch sb, in TideSealSite site)
        {
            _slab ??= Load("Slab");
            _lock ??= Load("Lock");
            _glow ??= Load("Glow");
            _jambs ??= Load("Jambs");
            _clamp ??= Load("Clamp");

            float shift = TideSealSystem.IsOpened(TideGate.Step) ? TideGate.OpenShift : _playing ? TideGate.ShiftAt(_age) : 0f;
            // Едущие створы дрожат на арт-пиксель
            int jitter = _playing && _age > TideGate.Slide && _age < TideGate.Slam ? _age / 2 % 2 : 0;
            int offset = (int)MathF.Round(shift) - jitter;

            if (shift < TideGate.OpenShift)
            {
                if (offset <= 0)
                    DrawSlab(sb, site, 0, 0);
                else
                {
                    DrawSlab(sb, site, -1, offset);
                    DrawSlab(sb, site, 1, offset);
                }
                Begin(sb);
                DrawSlabGlow(sb, site, offset);
                sb.End();
            }

            Begin(sb);
            DrawJambs(sb, site);
            if (_playing)
            {
                DrawCrack(sb, site);
                DrawTwister(sb, site, shift);
                DrawFalling(sb);
                DrawKey(sb, site);
            }
            sb.End();
        }

        private static Asset<Texture2D> Load(string name) => ModContent.Request<Texture2D>(TexturePath + name, AssetRequestMode.ImmediateLoad);

        private static void Begin(SpriteBatch sb, Effect effect = null)
            => sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp, DepthStencilState.None,
                Main.Rasterizer, effect, SoAVfx.WorldTransform);

        private static Vector2 ToScreen(Vector2 world) => (world - Main.screenPosition).Floor();

        private static Color LightAt(Vector2 world) => new(Lighting.GetSubLight(world));

        // Створа кусками: у каждого свой свет. Весь набор — один вызов отрисовки, эффект отдан батчу
        private static void DrawSlab(SpriteBatch sb, in TideSealSite site, int side, int offset)
        {
            Effect effect = GameShaders.Misc["SoADev:TideGate"].Shader;
            float turn = LockTurn();
            int column = 0;
            for (int k = 1; k < LockAngles; k++)
                if (Math.Abs(LockTurns[k] - turn) < Math.Abs(LockTurns[column] - turn))
                    column = k;

            effect.Parameters["uRot"]?.SetValue(_playing ? _rot : 0f);
            effect.Parameters["uLit"]?.SetValue(CarveLight());
            effect.Parameters["uFlow"]?.SetValue(_playing ? _flow : 0f);
            effect.Parameters["uSide"]?.SetValue((float)side);
            effect.Parameters["uThick"]?.SetValue(offset >= 2 ? 1f : 0f);
            effect.Parameters["uLockFrame"]?.SetValue(new Vector2(column, KeySeated ? 1f : 0f));

            Begin(sb, effect);
            Main.graphics.GraphicsDevice.Textures[1] = _lock.Value;
            Main.graphics.GraphicsDevice.SamplerStates[1] = SamplerState.PointClamp;

            Vector2 corner = TideGate.SlabCorner(site) + new Vector2(side * offset * ArtPx, 0f);
            Vector2 screen = ToScreen(corner);
            int size = TideGate.ArtSize * ArtPx;
            int from = -HiddenPx - side * offset * ArtPx;          // видимая полоса в координатах створы
            int to = size + HiddenPx - side * offset * ArtPx;
            for (int x = 0; x < size; x += CellPx)
            {
                if (x + CellPx <= from || x >= to)
                    continue;
                for (int y = 0; y < size; y += CellPx)
                    sb.Draw(_slab.Value, screen + new Vector2(x, y), new Rectangle(x, y, CellPx, CellPx),
                        LightAt(corner + new Vector2(x + CellPx / 2, y + CellPx / 2)));
            }
            sb.End();
        }

        // Ключ сперва упирается назад, потом замок срывается на одну руну
        private static float LockTurn()
        {
            if (!_playing)
                return 0f;
            float back = SoAEasing.SmoothStep(Ramp(TideGate.Turn, 9f));
            return -0.09f * back + 1.09f * Ramp(TideGate.Snap, 4f);
        }

        // Руны, скважина и ореолы: цвет с A = 0 складывается с кадром
        private static void DrawSlabGlow(SpriteBatch sb, in TideSealSite site, int offset)
        {
            Vector2 corner = ToScreen(TideGate.SlabCorner(site));
            Vector2 center = corner + new Vector2(TideGate.SlabTiles * 8f);
            for (int rune = 1; rune < RuneCorner.Length; rune++)
            {
                float light = RuneLight(rune);
                if (light <= 0.01f || offset > 20)
                    continue;
                Vector2 at = corner + (RuneCorner[rune].ToVector2() + new Vector2(RuneSide[rune] * offset, 0f)) * ArtPx;
                sb.Draw(_glow.Value, at, new Rectangle(rune * RuneCell, 0, RuneCell, RuneCell), Glow(Color.White, Math.Min(light, 1f)));
                Halo(sb, at + new Vector2(RuneCell / 2f), Violet, 0.30f * light, 56f);
            }

            Vector2 lockAt = center - new Vector2(LockCell / 2f);
            float hole = HoleLight(site);
            if (hole > 0f)
            {
                sb.Draw(_glow.Value, lockAt, new Rectangle(5 * RuneCell, 0, LockCell, LockCell), Glow(Color.White, 2.2f * hole));
            }

            float lit = CarveLight();
            if (KeySeated)
            {
                float flash = 0.75f * (1f - Ramp(TideGate.Seat, 12f));
                sb.Draw(_glow.Value, lockAt, new Rectangle(5 * RuneCell + LockCell, 0, LockCell, LockCell), Glow(Color.White, flash + 0.10f * lit + 0.05f));
                Halo(sb, center, Cyan, 0.7f * flash + 0.15f * lit, 190f);
            }
            if (lit > 0f)
                Halo(sb, center, Color.Lerp(Violet, Cyan, lit), 0.30f * lit, 330f);
        }

        private static Color Glow(Color color, float strength) => SoAVfx.Additive(color * MathHelper.Clamp(strength, 0f, 1f));

        private static void Halo(SpriteBatch sb, Vector2 screen, Color color, float strength, float sizePx)
        {
            Texture2D glow = SoAVfx.SoftGlow;
            sb.Draw(glow, screen, null, Glow(color, strength), 0f, glow.Size() / 2f, sizePx / glow.Width, SpriteEffects.None, 0f);
        }

        // Косяки. Полосы со сорванными скобами берутся из нижней половины листа, где скоб нет
        private static void DrawJambs(SpriteBatch sb, in TideSealSite site)
        {
            Vector2 corner = new Vector2(site.X, site.Y) * 16f;
            Vector2 screen = ToScreen(corner);
            int width = _jambs.Width(), height = _jambs.Height() / 2;
            bool open = TideSealSystem.IsOpened(TideGate.Step);
            for (int x = 0; x < width; x += CellPx)
            {
                int side = x < TideGate.JambTiles * 16 ? -1 : x >= width - TideGate.JambTiles * 16 ? 1 : 0;
                if (side == 0)
                    continue;
                for (int y = 0; y < height; y += CellPx)
                {
                    int clamp = (y < height / 2 ? 0 : 2) + (side < 0 ? 0 : 1);
                    bool torn = open || _playing && _age >= Clamps[clamp].Tick;
                    sb.Draw(_jambs.Value, screen + new Vector2(x, y), new Rectangle(x, y + (torn ? height : 0), CellPx, CellPx),
                        LightAt(corner + new Vector2(x + CellPx / 2, y + CellPx / 2)));
                }
            }
        }

        // Луч бежит по стыку сверху вниз
        private static void DrawCrack(SpriteBatch sb, in TideSealSite site)
        {
            if (_age < TideGate.Crack || _age >= TideGate.Jerk + 4)
                return;
            Vector2 center = ToScreen(TideGate.SlabCenter(site));
            int rows = (int)(TideGate.ArtSize * SoAEasing.SmoothStep(Ramp(TideGate.Crack, 13f)));
            for (int row = 0; row < rows; row++)
            {
                float y = row - 39.5f;
                float x = MathF.Round(TideGate.SeamX(y) - 0.5f);
                Vector2 at = center + new Vector2(x, y - 0.5f) * ArtPx;
                Dot(sb, at, Color.White);
                Dot(sb, at - new Vector2(ArtPx, 0f), Glow(Cyan, 0.55f));
                Dot(sb, at + new Vector2(ArtPx, 0f), Glow(Cyan, 0.55f));
                if (row % 8 == 4)
                    Halo(sb, at, Cyan, 0.35f, 60f);
            }
        }

        // Каменный водоворот стал настоящим: струи винтом уходят в проём, передние ярче задних
        private static void DrawTwister(SpriteBatch sb, in TideSealSite site, float shift)
        {
            float strength = Ramp(TideGate.Jerk, 14f) * (1f - Ramp(TideGate.Slam + 30, 120f));
            if (strength <= 0f)
                return;
            const int above = 22, below = 44;
            Vector2 top = ToScreen(TideGate.SlabCorner(site)) + new Vector2(TideGate.SlabTiles * 8f, 0f);
            int time = _age - TideGate.Jerk;
            float half = Math.Min(shift, 37f);
            for (int row = -above; row < TideGate.ArtSize + below; row++)
            {
                float edge = Math.Clamp((row + above) / 22f, 0f, 1f) * Math.Clamp((TideGate.ArtSize + below - row) / 40f, 0f, 1f);
                float width = half * (1f - 0.32f * Math.Max(row, 0) / 124f) * (1f + 0.55f * Math.Max(-row, 0) / 22f);
                for (int k = 0; k < Strands; k++)
                {
                    float phase = row * 0.062f - time * 0.105f * (1f + 0.5f * strength) + k * Tau / Strands;
                    float front = Math.Max(MathF.Cos(phase), 0f);
                    float run = MathF.Round((0.5f + 0.5f * MathF.Sin(row * 0.21f - time * 0.42f + k * 2.3f)) * 3f) / 3f;
                    float light = strength * edge * (0.16f + 0.84f * front) * (0.25f + 0.75f * run);
                    if (light < 0.02f)
                        continue;
                    Vector2 at = top + new Vector2(MathF.Round(width * MathF.Sin(phase)), row) * ArtPx;
                    Dot(sb, at, Glow(Cyan, light));
                    Dot(sb, at + new Vector2(ArtPx, 0f), Glow(Cyan, light * 0.75f));
                    Dot(sb, at - new Vector2(ArtPx, 0f), Glow(Cyan, light * 0.3f));
                }
            }
        }

        private static void Dot(SpriteBatch sb, Vector2 screen, Color color)
            => sb.Draw(TextureAssets.MagicPixel.Value, screen, new Rectangle(0, 0, 1, 1), color, 0f, Vector2.Zero, ArtPx, SpriteEffects.None, 0f);

        private static void DrawFalling(SpriteBatch sb)
        {
            Texture2D texture = _clamp.Value;
            for (int n = 0; n < Clamps.Length; n++)
                if (_age >= Clamps[n].Tick && _age < Clamps[n].Tick + 140)
                    sb.Draw(texture, _falling[n].At - Main.screenPosition, null, LightAt(_falling[n].At), _falling[n].Angle,
                        texture.Size() / 2f, 1f, SpriteEffects.None, 0f);
        }

        private static void DrawKey(SpriteBatch sb, in TideSealSite site)
        {
            if (!TryGetKey(site, out Vector2 at, out float angle))
                return;
            int type = ModContent.ItemType<GateKey>();
            Main.instance.LoadItem(type);
            Texture2D texture = TextureAssets.Item[type].Value;
            Halo(sb, at - Main.screenPosition, GateKey.GlowColor, 0.5f, 90f);
            sb.Draw(texture, at - Main.screenPosition, null, GateKey.Lit(LightAt(at)), angle, texture.Size() / 2f, 1f, SpriteEffects.None, 0f);
        }

        #endregion
    }
}
