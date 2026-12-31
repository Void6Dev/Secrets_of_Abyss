using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics.Particles;
using SoADev.Common.Systems;
using SoADev.Common.Utils;
using SoADev.Content.Items.Consumables.Keys;
using SoADev.Content.Tiles.Shrines;

namespace SoADev.Common.Graphics.Atmosphere
{
    // Врата Эфира открываются: картинка, свет и звук сцены. Время и ход створ — AetherGateOpening, тайлы
    // снимает ShimmerVaultSystem. Запертые врата рисует сам тайл (AetherGate_tile), в сцене — этот класс
    // его же кусками: створа за створой, сразу после сплошных тайлов, под существами.
    // Только клиент: по сети приходит лишь старт и номер игрока с ключом
    public class AetherGateView : ModSystem
    {
        private const int EndTick = AetherGateOpening.Slam + 80;    // свет в проёме догорает уже без врат
        private const int DissolveTicks = 14;
        private const int KeyFadeTicks = 7;             // ключ входит в скважину
        private const float KeyArcPx = 26f;
        private const float KeyOwnLight = 0.6f;         // светится сам: в норе перед вратами темно
        private const float KeyDown = MathHelper.Pi * 0.75f;        // спрайт ключа лежит бородкой вправо вверх, в скважину — вниз
        private const float VisibleRangePx = 1800f;
        private const float ShakeFalloffPx = 1400f;

        private static readonly Color Rose = new(255, 176, 228);
        private static readonly Color Aqua = new(150, 222, 255);
        private static readonly Color StoneChip = new(74, 66, 116);
        private static readonly Vector3 LightRgb = new(0.62f, 0.46f, 0.74f);

        private static bool _playing;
        private static int _age;
        private static int _player;

        public static bool IsPlaying => _playing;

        public override void Load()
        {
            if (!Main.dedServ)
                On_Main.DoDraw_Tiles_Solid += DrawAfterTiles;
        }

        public override void ClearWorld() => _playing = false;

        internal static void Start(int player)
        {
            if (Main.dedServ)
                return;
            _playing = true;
            _age = 0;
            _player = player;
        }

        #region Сцена

        // Середина врат: здесь жемчужина со скважиной
        private static Vector2 Pearl => new Vector2(ShimmerVaultSystem.Gate.X + ShimmerVaultSystem.Gate.Width / 2f,
            ShimmerVaultSystem.Gate.Y + ShimmerVaultSystem.Gate.Height / 2f) * 16f;

        private static float Ramp(int from, float length) => MathHelper.Clamp((_age - from) / length, 0f, 1f);

        public override void PostUpdateEverything()
        {
            if (!_playing)
                return;
            if (++_age >= EndTick)
            {
                _playing = false;
                return;
            }

            Vector2 pearl = Pearl;
            Play(pearl);
            if (Vector2.DistanceSquared(pearl, Main.screenPosition + Main.ScreenSize.ToVector2() / 2f) > VisibleRangePx * VisibleRangePx)
                return;
            Shine(pearl);
            Spark(pearl);
        }

        private static void Play(Vector2 at)
        {
            switch (_age)
            {
                case 1:
                    SoundEngine.PlaySound(SoundID.Item8 with { Pitch = 0.1f, Volume = 0.5f }, at);
                    break;
                case AetherGateOpening.Seat:
                    SoundEngine.PlaySound(SoundID.Unlock with { Pitch = -0.2f }, at);
                    break;
                case AetherGateOpening.Turn + 4:
                    SoundEngine.PlaySound(SoundID.Unlock with { Pitch = -0.7f, Volume = 1.1f }, at);
                    break;
                case AetherGateOpening.Charge:
                    SoundEngine.PlaySound(SoundID.Item29 with { Pitch = -0.4f, Volume = 0.7f }, at);
                    break;
                case AetherGateOpening.Burst:
                    SoundEngine.PlaySound(SoundID.Shatter with { Pitch = -0.2f, Volume = 0.8f }, at);
                    SoundEngine.PlaySound(SoundID.ShimmerWeak1 with { Volume = 0.9f }, at);
                    break;
                case AetherGateOpening.Part:
                    SoundEngine.PlaySound(SoundID.Tink with { Pitch = -0.9f, Volume = 1.2f }, at);
                    break;
                case AetherGateOpening.Slam:
                    SoundEngine.PlaySound(SoundID.Item62 with { Pitch = -0.5f, Volume = 0.6f }, at);
                    break;
            }
            // Камень скребёт по камню, пока створы едут
            if (_age > AetherGateOpening.Slide && _age < AetherGateOpening.Slam && _age % 11 == 0)
                SoundEngine.PlaySound(SoundID.WormDig with { Pitch = -0.6f, Volume = 0.6f, MaxInstances = 4 }, at);
        }

        private static void Shine(Vector2 pearl)
        {
            float light = 0.5f + 1.1f * ChargeLight();
            if (_age >= AetherGateOpening.Burst)
                light += 1.2f * MathF.Exp(-(_age - AetherGateOpening.Burst) / 14f);
            light *= 1f - Ramp(AetherGateOpening.Slam - 10, EndTick - AetherGateOpening.Slam);
            Lighting.AddLight(pearl, LightRgb * light);
            if (TryGetKey(out Vector2 key, out _, out _))
                Lighting.AddLight(key, LightRgb * 0.8f);
        }

        private static void Spark(Vector2 pearl)
        {
            Rectangle gate = ShimmerVaultSystem.Gate;
            var corner = new Vector2(gate.X, gate.Y) * 16f;
            var size = new Vector2(gate.Width, gate.Height) * 16f;

            if (_age == AetherGateOpening.Seat)
                Spray(pearl, 10, 2.6f);
            if (_age == AetherGateOpening.Turn + 4)
                Shake(pearl, 2.5f, 10);

            // Свет набирается: искры стягиваются к жемчужине
            if (_age > AetherGateOpening.Turn && _age < AetherGateOpening.Burst - 10 && _age % 3 == 0)
            {
                Vector2 way = Main.rand.NextVector2Unit();
                SoAParticles.SpawnStreak(pearl + way * Main.rand.NextFloat(54f, 84f), way * -Main.rand.NextFloat(2.4f, 3.6f),
                    Pick() * 0.7f, 2f, 0f, 22);
            }

            if (_age == AetherGateOpening.Burst)
            {
                Shake(pearl, 5f, 16);
                Spray(pearl, 26, 5f);
                SoAParticles.SpawnGlow(pearl, Vector2.Zero, SoAVfx.Additive(Rose), 40f, 150f, 22);
                for (int i = 0; i < 18; i++)
                    Glitter(pearl + Main.rand.NextVector2Circular(12f, 12f), Main.rand.NextVector2Circular(3.2f, 3.2f));
            }

            if (_age == AetherGateOpening.Part)
            {
                Shake(pearl, 4f, 12);
                for (int side = -1; side <= 1; side += 2)
                    for (int i = 0; i < 6; i++)
                        SoAParticles.SpawnStreak(pearl + new Vector2(side * Main.rand.NextFloat(8f, size.X / 2f), 0f),
                            new Vector2(side * Main.rand.NextFloat(1.6f, 5f), Main.rand.NextFloat(-0.8f, 0.8f)), Pick(), 2f, 0f, 20);
            }

            if (_age > AetherGateOpening.Slide && _age < AetherGateOpening.Slam)
            {
                // Крошка сыплется у свода и у порога, где створа входит в камень
                if (_age % 5 == 0)
                    Chips(corner, size, 1, 0.6f);
                if (_age % 2 == 0)
                    Glitter(pearl + new Vector2(Main.rand.NextFloat(-size.X / 2f, size.X / 2f), Main.rand.NextFloat(-1f, 1f) * Gap()),
                        new Vector2(Main.rand.NextFloat(-0.5f, 0.5f), Main.rand.NextFloat(-0.8f, 0.2f)));
            }

            if (_age == AetherGateOpening.Slam)
            {
                Shake(pearl, 6f, 18);
                Chips(corner, size, 7, 1.8f);
                for (int i = 0; i < 4; i++)
                {
                    float x = corner.X + Main.rand.NextFloat(size.X);
                    SoAParticles.SpawnCloud(new Vector2(x, corner.Y + (i % 2 == 0 ? 6f : size.Y - 6f)),
                        new Vector2(Main.rand.NextFloat(-0.8f, 0.8f), i % 2 == 0 ? 0.3f : -0.3f), StoneChip, 2, 0.5f, 40);
                }
            }
        }

        // Полупроём в px: досюда от середины створ уже нет
        private static float Gap() => AetherGateOpening.ShiftAt(_age) * 2f;

        private static Color Pick() => Color.Lerp(Rose, Aqua, Main.rand.NextFloat());

        private static void Spray(Vector2 at, int count, float speed)
        {
            for (int i = 0; i < count; i++)
                SoAParticles.SpawnStreak(at, Main.rand.NextVector2Unit() * speed * Main.rand.NextFloat(0.35f, 1.3f), Pick(), 2f, 0f, Main.rand.Next(14, 30));
        }

        private static void Glitter(Vector2 at, Vector2 velocity)
        {
            Dust dust = Dust.NewDustPerfect(at, DustID.ShimmerSpark, velocity);
            dust.noGravity = true;
        }

        private static void Chips(Vector2 corner, Vector2 size, int count, float speed)
        {
            for (int i = 0; i < count; i++)
            {
                SoAParticles.SpawnDebris(corner + new Vector2(Main.rand.NextFloat(size.X), 3f),
                    new Vector2(Main.rand.NextFloatDirection() * speed, Main.rand.NextFloat(speed)), StoneChip, Main.rand.NextFloat(2f, 4f), 60);
                SoAParticles.SpawnDebris(corner + new Vector2(Main.rand.NextFloat(size.X), size.Y - 3f),
                    new Vector2(Main.rand.NextFloatDirection() * speed, -Main.rand.NextFloat(speed)), StoneChip, Main.rand.NextFloat(2f, 4f), 60);
            }
        }

        private static void Shake(Vector2 at, float strength, int ticks)
            => ScreenShake.Punch(at, Main.rand.NextVector2Unit(), strength, 12f, ticks, ShakeFalloffPx, "SoAAetherGate");

        #endregion

        #region Отрисовка

        // Свет, что расходится от жемчужины по вратам
        private static float ChargeLight()
            => SoAEasing.SmoothStep(Ramp(AetherGateOpening.Charge, AetherGateOpening.Burst - AetherGateOpening.Charge - 8));

        private static AetherGate_tile.Look LookNow()
        {
            float turn = Ramp(AetherGateOpening.Turn, 5f) * -0.16f
                + Ramp(AetherGateOpening.Turn + 4, 6f) * (MathHelper.PiOver2 + 0.16f);      // подалась назад и сорвалась на четверть
            float cutFade = 1f - Ramp(AetherGateOpening.Slide + 10, 30f);
            return new AetherGate_tile.Look
            {
                Awake = 1f,
                Turn = turn,
                Charge = ChargeLight(),
                Dissolve = Ramp(AetherGateOpening.Burst, DissolveTicks),
                Cut = new Vector2(SoAEasing.SmoothStep(Ramp(AetherGateOpening.Burst + 2, AetherGateOpening.Part - AetherGateOpening.Burst - 2)),
                    _age > AetherGateOpening.Burst + 2 ? cutFade : 0f),
            };
        }

        // Где ключ, пока он летит и входит в скважину
        private static bool TryGetKey(out Vector2 at, out float angle, out float presence)
        {
            at = default;
            angle = presence = 0f;
            if (_age >= AetherGateOpening.Seat || _player < 0 || _player >= Main.maxPlayers)
                return false;
            float t = SoAEasing.SmoothStep(_age / (float)AetherGateOpening.Seat);
            at = Vector2.Lerp(Main.player[_player].Center, Pearl, t) - new Vector2(0f, KeyArcPx * MathF.Sin(MathHelper.Pi * t));
            // Летит бородкой вперёд и у самой скважины опускает её вниз
            float side = Pearl.X < Main.player[_player].Center.X ? 1f : -1f;
            angle = KeyDown + side * MathHelper.PiOver2 * (1f - SoAEasing.CubicIn(t));
            presence = 1f - Ramp(AetherGateOpening.Seat - KeyFadeTicks, KeyFadeTicks);
            return true;
        }

        private static void DrawAfterTiles(On_Main.orig_DoDraw_Tiles_Solid orig, Main self)
        {
            orig(self);
            if (Main.gameMenu || !_playing)
                return;
            Rectangle gate = ShimmerVaultSystem.Gate;
            var area = new Rectangle(gate.X * 16 - 160, gate.Y * 16 - 64, gate.Width * 16 + 320, gate.Height * 16 + 128);
            if (area.Intersects(new Rectangle((int)Main.screenPosition.X, (int)Main.screenPosition.Y, Main.screenWidth, Main.screenHeight)))
                Draw(Main.spriteBatch, gate);
        }

        private static void Draw(SpriteBatch sb, Rectangle gate)
        {
            AetherGate_tile.Look look = LookNow();
            sb.Begin(SpriteSortMode.Immediate, BlendState.AlphaBlend, SamplerState.PointClamp, DepthStencilState.None,
                Main.Rasterizer, null, SoAVfx.WorldTransform);

            float halo = 1f - SoAEasing.SmoothStep(Ramp(AetherGateOpening.Slide, 60f));
            if (halo > 0f)
                AetherGate_tile.DrawHalo(sb, gate, 0, gate.Height, look, halo);

            int shift = (int)MathF.Round(AetherGateOpening.ShiftAt(_age)) * 2;
            if (shift == 0)
            {
                for (int row = 0; row < gate.Height; row++)
                    AetherGate_tile.DrawSlice(sb, gate, row, 0, look);
            }
            else if (_age < AetherGateOpening.Slam)
            {
                // Стык ломаный: средний ряд есть у обеих створ, лишнее срезает шейдер
                int middle = gate.Height / 2;
                look.Half = -1;
                for (int row = 0; row <= middle; row++)
                    AetherGate_tile.DrawSlice(sb, gate, row, -shift, look);
                look.Half = 1;
                for (int row = middle; row < gate.Height; row++)
                    AetherGate_tile.DrawSlice(sb, gate, row, shift, look);
            }
            DrawKey(sb);
            sb.End();

            // Плоское свечение — без шейдера врат, иначе он остался бы на этих спрайтах
            sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp, DepthStencilState.None,
                Main.Rasterizer, null, SoAVfx.WorldTransform);
            DrawGlow(sb);
            sb.End();
        }

        private static void DrawKey(SpriteBatch sb)
        {
            if (!TryGetKey(out Vector2 at, out float angle, out float presence))
                return;
            int type = ModContent.ItemType<AetherKey>();
            Main.instance.LoadItem(type);
            Texture2D texture = TextureAssets.Item[type].Value;
            AetherKey.ApplyShader();
            Color light = Color.Lerp(GateKey.Lit(new Color(Lighting.GetSubLight(at))), Color.White, KeyOwnLight);
            sb.Draw(texture, at - Main.screenPosition, null, light * presence, angle, texture.Size() / 2f,
                MathHelper.Lerp(0.6f, 1f, presence), SpriteEffects.None, 0f);
        }

        private static void DrawGlow(SpriteBatch sb)
        {
            if (TryGetKey(out Vector2 key, out _, out float presence))
                Glow(key, 90f, AetherKey.GlowColor, 0.45f * presence);

            float seat = _age >= AetherGateOpening.Seat ? 1f - Ramp(AetherGateOpening.Seat, 16f) : 0f;
            float burst = _age >= AetherGateOpening.Burst ? MathF.Exp(-(_age - AetherGateOpening.Burst) / 9f) : 0f;
            Glow(Pearl, 90f, Rose, 0.7f * seat);
            Glow(Pearl, 150f, Rose, 0.45f * ChargeLight() * (1f - Ramp(AetherGateOpening.Burst, 50f)));
            Glow(Pearl, 230f, Color.White, 0.9f * burst);

            void Glow(Vector2 at, float sizePx, Color color, float strength)
            {
                if (strength > 0.01f)
                    SoAVfx.DrawTintedGlow(sb, at, new Vector2(sizePx), SoAVfx.Additive(color * MathHelper.Clamp(strength, 0f, 1f)));
            }
        }

        #endregion
    }
}
