using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.GameContent;
using Terraria.ID;
using SoADev.Common.Graphics;
using SoADev.Common.Graphics.Particles;
using SoADev.Common.Graphics.Screen;
using SoADev.Common.Systems.CloakArena;
using SoADev.Content.NPCs.Bosses;

namespace SoADev.Content.Projectiles.VoidWandererFight
{
    // Что звезда делает с постройками. В полдень всё, до чего достаёт свет, загорается (CloakArenaBurn): за одной стеной
    // не отсидеться, она исчезает прямо перед игроком. Лучи затмения прожигают остатки насквозь, а дыра срывает
    // уцелевшее и уносит в себя. К взрыву прятаться не за чем: спасает только расстояние (NovaReach).
    public partial class StolenSun
    {
        private const int BurnTurns = 1440;         // лучей в проходе: и у дальней стенки между ними меньше клетки
        private const float BurnFrom = 0.6f;        // солнце ещё не в силе — не жжёт и постройки
        private const int BeamRays = 18;            // лучей поперёк одного луча затмения
        private const float BeamBurn = 2.5f;        // во сколько раз он жарче полудня
        private const int TearEnd = 44;             // за столько тиков до взрыва всё уже сорвано
        private const float TearReach = NovaReach + 60f;
        private const int MaxTorn = 420;

        private struct Torn
        {
            public Vector2 At, Way;
            public ushort Type;
            public short FrameX, FrameY;
            public float Turn, Spin;
        }

        private static readonly List<Torn> _torn = new(MaxTorn);
        private static bool _reachStale;

        // Клетка опустела: свет идёт сквозь неё уже в этот тик
        internal static void Opened(int cell)
        {
            if (cell < _blocks.Length)
                _blocks[cell] = false;
            _reachStale = true;
        }

        private void Burn(float t)
        {
            if (t < RiseTicks * 0.5f || t >= NovaAt || (int)t % CloakArenaBurn.SweepTicks != 0 || !CloakArenaBurn.BeginSweep())
                return;
            LookAtBlocks();
            if (Power >= BurnFrom)
            {
                for (int i = 0; i < BurnTurns; i++)
                    Singe((i + 0.5f) / BurnTurns * MathHelper.TwoPi, Power);
            }
            else if (BeamPower >= 0.95f)
            {
                for (int i = 0; i < Beams; i++)
                {
                    for (int k = 0; k < BeamRays; k++)
                        Singe(BeamAngle(i) + BeamHalf * MathHelper.Lerp(-1f, 1f, (k + 0.5f) / BeamRays), BeamBurn);
                }
            }
            CloakArenaBurn.EndSweep();
            if (t >= FallAt + 4)
                CloakArenaBurn.Tear(Projectile.Center, TearReach * Ramp(t, FallAt, NovaAt - TearEnd));
        }

        // Луч опаляет всё на пути и гаснет в первом сплошном блоке
        private void Singe(float angle, float power)
        {
            Vector2 way = angle.ToRotationVector2(), from = Projectile.Center;
            int x = (int)MathF.Floor(from.X / 16f), y = (int)MathF.Floor(from.Y / 16f), sx = way.X < 0f ? -1 : 1, sy = way.Y < 0f ? -1 : 1;
            float stepX = way.X == 0f ? float.MaxValue : 16f / MathF.Abs(way.X), stepY = way.Y == 0f ? float.MaxValue : 16f / MathF.Abs(way.Y);
            float nextX = way.X == 0f ? float.MaxValue : (sx > 0 ? (x + 1) * 16f - from.X : from.X - x * 16f) / MathF.Abs(way.X);
            float nextY = way.Y == 0f ? float.MaxValue : (sy > 0 ? (y + 1) * 16f - from.Y : from.Y - y * 16f) / MathF.Abs(way.Y);
            x -= _blocksArea.X;
            y -= _blocksArea.Y;
            float far = 0f;
            while (far < LightReach && (uint)x < (uint)_blocksArea.Width && (uint)y < (uint)_blocksArea.Height)
            {
                CloakArenaBurn.Singe(x, y, power);
                if (far >= Veil && _blocks[x * _blocksArea.Height + y])
                    return;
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
            }
        }

        // --- Вид ---

        // Что остаётся от клетки: от сгоревшей — зола и искры, сорванная летит в дыру
        internal static void Shed(int x, int y, bool torn)
        {
            var at = new Vector2(x * 16 + 8, y * 16 + 8);
            Tile tile = Main.tile[x, y];
            if (torn)
            {
                if (_torn.Count >= MaxTorn)
                    return;
                Main.instance.LoadTiles(tile.TileType);
                _torn.Add(new Torn
                {
                    At = at, Way = Main.rand.NextVector2Circular(1.5f, 1.5f), Type = tile.TileType, FrameX = tile.TileFrameX, FrameY = tile.TileFrameY,
                    Spin = Main.rand.NextFloat(-0.16f, 0.16f),
                });
                return;
            }
            for (int i = 0; i < 2; i++)
                SoAParticles.SpawnEmber(at + Main.rand.NextVector2Circular(8f, 8f), new Vector2(Main.rand.NextFloat(-1.4f, 1.4f), Main.rand.NextFloat(-3.2f, -0.8f)), new Color(255, 118, 44), Main.rand.NextBool(3) ? 4f : 2f, Main.rand.Next(24, 50));
            Dust.NewDustPerfect(at, DustID.Torch, Main.rand.NextVector2Circular(1.6f, 1.6f) - Vector2.UnitY, 0, default, Main.rand.NextFloat(1.2f, 1.9f)).noGravity = true;
            Dust.NewDustPerfect(at, DustID.Ash, new Vector2(Main.rand.NextFloat(-0.8f, 0.8f), Main.rand.NextFloat(-0.6f, 0.4f)), 60, default, Main.rand.NextFloat(0.9f, 1.3f));
        }

        // Сорванное закручивается вокруг дыры и пропадает за горизонтом
        private void FlyTorn()
        {
            Vector2 hole = Projectile.Center;
            for (int i = _torn.Count - 1; i >= 0; i--)
            {
                Torn piece = _torn[i];
                Vector2 way = hole - piece.At;
                float far = way.Length();
                if (far < HoleRadius * 0.9f || Age >= NovaAt)
                {
                    _torn[i] = _torn[^1];
                    _torn.RemoveAt(_torn.Count - 1);
                    continue;
                }
                way /= far;
                float speed = MathHelper.Lerp(20f, 8f, MathHelper.Clamp(far / 700f, 0f, 1f));
                piece.Way = Vector2.Lerp(piece.Way, (way + new Vector2(-way.Y, way.X) * 0.45f) * speed, 0.06f);
                piece.At += piece.Way;
                piece.Turn += piece.Spin;
                _torn[i] = piece;
            }
        }

        private static void DrawTorn(SpriteBatch sb, Vector2 hole, float alpha)
        {
            foreach (Torn piece in _torn)
            {
                Vector2 at = piece.At - Main.screenPosition;
                if (at.X < -20f || at.Y < -20f || at.X > Main.screenWidth + 20f || at.Y > Main.screenHeight + 20f)
                    continue;
                float near = 1f - MathHelper.Clamp((Vector2.Distance(piece.At, hole) - 60f) / 260f, 0f, 1f);
                Color color = Color.Lerp(new Color(150, 122, 138), new Color(255, 150, 84), near);
                sb.Draw(TextureAssets.Tile[piece.Type].Value, at, new Rectangle(piece.FrameX, piece.FrameY, 16, 16), color * alpha, piece.Turn, new Vector2(8f), 1f - 0.6f * near, SpriteEffects.None, 0f);
            }
        }

        // Граница взрыва: видна загодя, пока звезда ещё раздувается. Стрелки зовут наружу
        private void DrawEdge(SpriteBatch sb)
        {
            float t = Age, shown = Alight * Ramp(t, BurstAt + 8, BurstAt + 34) * (1f - Ramp(t, NovaAt - 2, NovaAt + 6));
            if (shown <= 0f)
                return;
            float left = NovaAt - t, haste = Ramp(t, HoleAt, NovaAt);
            float beat = left > 60f ? 0.8f + 0.2f * MathF.Sin(t * 0.12f) : (int)(left / 6f) % 2 == 0 ? 1f : 0.55f;
            Color color = Color.Lerp(new Color(255, 104, 52), new Color(255, 226, 170), haste) * (shown * beat);
            Vector2 middle = VoidWanderer.Snap(Projectile.Center);
            SoAVfx.BeginPixelDeferred(sb);
            float part = MathHelper.TwoPi / EdgeParts;
            for (int i = 0; i < EdgeParts; i++)
            {
                float angle = part * i + t * 0.0016f;
                VoidWanderer.DrawArc(sb, middle, NovaReach, angle, part * 0.56f, color, 2);
                float run = (t * 0.02f + i * 0.5f) % 1f;
                Vector2 way = (angle + part * 0.78f).ToRotationVector2(), side = new(-way.Y, way.X), tip = middle + way * (NovaReach - 10f + 34f * run);
                for (int k = 0; k <= 8; k++)
                {
                    foreach (int s in (ReadOnlySpan<int>)[-1, 1])
                        VoidWanderer.Pixels(sb, VoidWanderer.Snap(tip - way * (k * 2f) + side * (s * k * 2f)), 4, 4, color * MathF.Sin(run * MathHelper.Pi));
                }
            }
            SoAVfx.EndPixelBatch(sb);
        }

        private const int EdgeParts = 40;

        // --- Дыра тянет ---

        private const float PullReach = 900f;       // отсюда тянет слабее всего
        private const float NoReturn = 250f;        // ближе одним бегом уже не уйти: только рывок
        private const float LiftSpeed = 5f;
        private const int SpatTicks = 34, SoftLanding = 90;

        private int _spat;

        // Сносит, как ветер, долей от скорости самого игрока: в любых сапогах уйти можно, стоять на месте — нельзя.
        // Вблизи отрывает от пола. Крюки срывает: держаться не за что.
        // Зовёт VoidWanderer.HoldPlayer, у каждого клиента — свой игрок
        internal void Drag(Player me)
        {
            // Опора сгорает под ногами: падать не больно
            me.GetModPlayer<CloakArenaPlayer>().LandSoftly(SoftLanding);
            float grip = Grip;
            if (grip <= 0f)
                return;
            me.RemoveAllGrapplingHooks();
            if (_spat > 0)
            {
                _spat--;
                return;
            }
            Vector2 way = Projectile.Center - me.Center;
            float far = way.Length();
            if (far < 1f)
                return;
            way /= far;
            float near = 1f - Ramp(far, HoleRadius, PullReach);
            float run = MathHelper.Clamp(MathF.Max(me.maxRunSpeed, me.accRunSpeed), 3f, 9f);
            float share = MathHelper.Lerp(0.36f, 0.74f, near) + 0.6f * (1f - Ramp(far, HoleRadius, NoReturn));
            me.position += Collision.TileCollision(me.position, new Vector2(way.X * run * share * grip, 0f), me.width, me.height, true, true, (int)me.gravDir);
            if (me.velocity.Y * way.Y < LiftSpeed)
                me.velocity.Y += way.Y * me.gravity * MathHelper.Lerp(0.6f, 1.5f, near) * grip;

            BreathVignette.Request(0.55f * near * grip);
            if (me.velocity.Y == 0f && Main.rand.NextBool(2))
                Dust.NewDustPerfect(me.Bottom + new Vector2(Main.rand.NextFloat(-10f, 10f), -2f), DustID.Smoke, new Vector2(way.X * 4f, -0.6f), 120, default, 1.1f).noGravity = true;
            // Клавиш игрок мог и не менять, а место меняется
            if (Main.netMode == NetmodeID.MultiplayerClient && (int)Age % 6 == 0)
                NetMessage.SendData(MessageID.PlayerControls, -1, -1, null, me.whoAmI);
        }

        // Затянуло за горизонт: ранит и выплёвывает
        private void Swallow(Player me)
        {
            if (Age < HoleAt || Age >= NovaAt - 10 || _spat > 0 || Vector2.Distance(me.Center, Projectile.Center) > HoleRadius)
                return;
            Vector2 away = (me.Center - Projectile.Center).SafeNormalize(-Vector2.UnitY);
            if (!me.immune)
                Strike(me, HoleDamage, 0f, 0);
            if (me.dead)
                return;
            _spat = SpatTicks;
            me.velocity = away * 15f;
            SoundEngine.PlaySound(SoundID.Item2 with { Pitch = -0.6f, Volume = 0.8f }, me.Center);
        }
    }
}
