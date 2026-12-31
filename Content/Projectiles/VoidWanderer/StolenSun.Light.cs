using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using SoADev.Common.Config;
using SoADev.Common.Graphics;
using SoADev.Common.Systems.CloakArena;

namespace SoADev.Content.Projectiles.VoidWandererFight
{
    // Свет украденного солнца и тень от построек. Раз в тик во все стороны пускаем Turns лучей до первого блока; карта
    // расстояний уходит в шейдер (StarDeath.fx, LightPass), и по ней же решается, обожжёт ли игрока: рисунок
    // и урон не расходятся.
    public partial class StolenSun
    {
        private const int Turns = 2048;
        private const float LightReach = 3400f;     // дальше стенок арены луч всё равно не идёт
        private const float Veil = 56f;             // блоки ближе не мешают: солнце за ними, на дальнем плане, и огибает их
        private const float FaceDepth = 6f;         // чуть внутрь блока: его грань освещена

        private static Texture2D _reachMap;
        private static readonly Color[] _reach = new Color[Turns];
        private static readonly Vector4[] _beamData = new Vector4[6];
        private static Vector2 _reachFrom;
        private static uint _reachTick;

        // Какие клетки арены закрывают свет, колонками. Спрашивать у мира тысячи лучей каждый тик дорого, а таблицу
        // обновляем изредка, а сгоревшие клетки вычёркивает Opened
        private const int BlocksTicks = 20;
        private static bool[] _blocks = [];
        private static Rectangle _blocksArea;
        private static uint _blocksTick;

        private static void LookAtBlocks()
        {
            Rectangle area = CloakArenaSystem.Area;
            if (area == _blocksArea && Main.GameUpdateCount - _blocksTick < BlocksTicks)
                return;
            _blocksArea = area;
            _blocksTick = Main.GameUpdateCount;
            if (_blocks.Length != area.Width * area.Height)
                _blocks = new bool[area.Width * area.Height];
            for (int x = 0; x < area.Width; x++)
            {
                for (int y = 0; y < area.Height; y++)
                {
                    Tile tile = Main.tile[area.X + x, area.Y + y];
                    _blocks[x * area.Height + y] = tile.HasUnactuatedTile && Main.tileSolid[tile.TileType] && !Main.tileSolidTop[tile.TileType];
                }
            }
        }

        // Сколько пройдёт луч до первого блока, не дальше limit. Идёт по клеткам, ни одной не пропуская; за ареной света нет.
        // Перед вызовом — LookAtBlocks
        private static float Cast(Vector2 from, Vector2 way, float limit)
        {
            int x = (int)MathF.Floor(from.X / 16f), y = (int)MathF.Floor(from.Y / 16f), sx = way.X < 0f ? -1 : 1, sy = way.Y < 0f ? -1 : 1;
            float stepX = way.X == 0f ? float.MaxValue : 16f / MathF.Abs(way.X), stepY = way.Y == 0f ? float.MaxValue : 16f / MathF.Abs(way.Y);
            float nextX = way.X == 0f ? float.MaxValue : (sx > 0 ? (x + 1) * 16f - from.X : from.X - x * 16f) / MathF.Abs(way.X);
            float nextY = way.Y == 0f ? float.MaxValue : (sy > 0 ? (y + 1) * 16f - from.Y : from.Y - y * 16f) / MathF.Abs(way.Y);
            x -= _blocksArea.X;
            y -= _blocksArea.Y;
            bool[] blocks = _blocks;
            int width = _blocksArea.Width, height = _blocksArea.Height;
            while (true)
            {
                float far;
                if (nextX < nextY)
                {
                    far = nextX;
                    nextX += stepX;
                    x += sx;
                }
                else
                {
                    far = nextY;
                    nextY += stepY;
                    y += sy;
                }
                if (far >= limit)
                    return limit;
                if ((uint)x >= (uint)width || (uint)y >= (uint)height || far >= Veil && blocks[x * height + y])
                    return far;
            }
        }

        // Видит ли солнце игрока: на свету две точки из трёх — голова, пояс, ноги
        private bool Sees(Player player)
        {
            LookAtBlocks();
            int seen = 0;
            for (int i = 0; i < 3; i++)
            {
                Vector2 way = new Vector2(player.Center.X, player.position.Y + player.height * (0.2f + 0.3f * i)) - Projectile.Center;
                float far = way.Length();
                if (far < Veil || Cast(Projectile.Center, way / far, far) >= far)
                    seen++;
            }
            return seen >= 2;
        }

        private static void TraceAll(Vector2 from)
        {
            if (_reachMap is { IsDisposed: false } && _reachFrom == from && !_reachStale && Main.GameUpdateCount - _reachTick < BlocksTicks)
                return;
            _reachStale = false;
            _reachTick = Main.GameUpdateCount;
            _reachFrom = from;
            LookAtBlocks();
            for (int i = 0; i < Turns; i++)
            {
                int far = (int)((Cast(from, ((i + 0.5f) / Turns * MathHelper.TwoPi).ToRotationVector2(), LightReach) + FaceDepth) * 8f);
                _reach[i] = new Color(far >> 8, far & 255, 0, 255);
            }
            GraphicsDevice device = Main.graphics.GraphicsDevice;
            device.Textures[1] = null;
            if (_reachMap == null || _reachMap.IsDisposed)
                _reachMap = new Texture2D(device, Turns, 1);
            _reachMap.SetData(_reach);
        }

        // Перед миром — только свет: сама звезда далеко, за постройками (DrawBody)
        public override bool PreDraw(ref Color lightColor)
        {
            if (!StarShader.Ready || !_placed)
                return false;
            SpriteBatch sb = Main.spriteBatch;
            float t = Age, nova = Nova;
            DrawTorn(sb, Projectile.Center, Alight);
            if (nova > 0f)
                DrawLight(sb, nova * (1f + 2.2f * SoAClientConfig.FlashScale * nova), 1f, new Color(255, 240, 214));
            else if (t >= HoleAt)
                // в дыре света почти нет, но тень ещё видно; перед ударом гаснет и он
                DrawLight(sb, 0.95f * (1f - Ramp(t, NovaAt - 12, NovaAt - 3)), 0f, new Color(150, 92, 190));
            else if (t >= BurstAt)
                // гигант не жжёт, только заливает всё красным
                DrawLight(sb, (1.5f + 0.5f * MathF.Exp(-(t - BurstAt) % BeatTicks / 7f)) * (1f - 0.5f * Ramp(t, FallAt, HoleAt)), 0f, new Color(255, 84, 40));
            else if (BeamsShown)
                DrawLight(sb, 1f, 0f, new Color(255, 190, 96), beams: true);
            else if (Power > 0.02f)
                DrawLight(sb, Power * (1f + 0.06f * MathF.Sin(t * 0.13f)), 0f, new Color(255, 172, 74));
            DrawInfall(sb);
            DrawEdge(sb);
            return false;
        }

        private void DrawLight(SpriteBatch sb, float gain, float white, Color tint, bool beams = false)
        {
            gain *= Alight;
            TraceAll(Projectile.Center);
            for (int i = 0; i < _beamData.Length; i++)
            {
                if (!beams || i >= Beams)
                {
                    _beamData[i] = new Vector4(0f, 0.0001f, 0f, 0f);
                    continue;
                }
                // нить зреет, сужается — и раскрывается лучом
                float ripe = Ramp(Age, BeamsAt, BeamsFire), power = BeamPower;
                float wide = MathHelper.Lerp(BeamHalf * (0.20f - 0.10f * ripe), BeamHalf, power);
                _beamData[i] = new Vector4(MathHelper.WrapAngle(BeamAngle(i)), wide, MathHelper.Lerp(0.9f * ripe * (1f - Ramp(Age, BeamsEnd, BeamsEnd + 8)), 1f, power), 0f);
            }
            sb.End();
            EffectPass pass = StarShader.Begin(sb, "LightPass", SoAVfx.GlowBlend, Projectile.Center, Age / 60f, 1f);
            GraphicsDevice device = Main.graphics.GraphicsDevice;
            device.Textures[1] = _reachMap;
            device.SamplerStates[1] = SamplerState.PointWrap;
            EffectParameterCollection p = StarShader.Parameters;
            bool hole = Age >= HoleAt && white <= 0f;
            p["uRadius"]?.SetValue(beams ? MathF.Max(MoonRadius, 1f) : hole ? MathF.Max(HoleNow * 1.3f * HoleSize, 1f) : MathF.Max(Radius, 1f));
            p["uInner"]?.SetValue(hole ? 0f : white > 0f ? 1f : 0.22f);
            p["uGain"]?.SetValue(gain);
            p["uWhite"]?.SetValue(white);
            p["uTint"]?.SetValue(tint.ToVector3());
            p["uOnlyBeams"]?.SetValue(beams ? 1f : 0f);
            p["uBeam"]?.SetValue(_beamData);
            StarShader.Draw(sb, pass, StarShader.View);
            StarShader.End(sb);
        }
    }
}
