using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.GameContent;
using Terraria.ID;
using SoADev.Common.Graphics;
using SoADev.Common.Utils;
using SoADev.Content.NPCs.Enemies;

namespace SoADev.Content.Projectiles.Harpooner
{
    // Гарпунная верёвка: верлет от руки (дула) до кольца на хвосте гарпуна. Ею тянут и гарпун
    // Утонувшего гарпунщика, и Гарпун-хук игрока. Только клиент.
    //   • slack — сколько верёвки вытравлено в долях от расстояния рука — хвост, weight — её тяжесть;
    //   • натянутая (taut) — струна: тянется к прямой, звенит от Twang, с неё каплет;
    //   • рисунок витков привязан к хвосту: верёвка видимо бежит, когда её вытравливают и сматывают;
    //   • под водой темнее — намокла.
    public sealed class HarpoonRope
    {
        public const int Points = 26;
        private const int PulseSpacing = 34;      // клеток между сгустками и длина сгустка
        private const int PulseLength = 9;
        private const float TautPull = 0.3f;      // жёсткость натянутой струны: доля пути к прямой за тик

        private static readonly Color RopeColor = new(172, 146, 104);
        private static readonly Color RopeShade = new(112, 92, 62);
        private static readonly Color RopeDark = new(84, 66, 44);
        private static readonly List<Point> Cells = new();

        private readonly VerletRope _rope = new(Points, 1f);
        private readonly Color _color, _shade, _dark;

        public HarpoonRope() : this(RopeColor, RopeShade, RopeDark) { }

        // Другая верёвка с тем же поведением: леска удочки «На живца»
        public HarpoonRope(Color color, Color shade, Color dark)
        {
            _color = color;
            _shade = shade;
            _dark = dark;
        }

        public bool Initialized => _rope.Initialized;

        public void Update(Vector2 hand, Vector2 tail, float slack, float weight, bool taut)
        {
            if (!_rope.Initialized)
                _rope.Reset(hand, tail);
            float distance = Vector2.Distance(hand, tail);
            _rope.SegmentLength = Math.Max(0.5f, distance * slack / (Points - 1));
            _rope.CollideWithTiles = !taut;
            _rope.Step(new Vector2(0f, weight), new Vector2(0f, weight * 0.3f), taut ? 0.95f : 0.97f, 0.88f, taut ? 14 : 8,
                hand, tail);
            if (taut)
                _rope.PullTowardLine(TautPull);
        }

        // Верёвка резко натянулась: волна поперёк и вода, стряхнутая с витков
        public void Twang(float strength)
        {
            Vector2 along = (_rope.Points[^1] - _rope.Points[0]).SafeNormalize(Vector2.UnitX);
            Vector2 across = along.RotatedBy(MathHelper.PiOver2) * (Main.rand.NextBool() ? 1f : -1f);
            for (int i = 1; i < _rope.Count - 1; i++)
            {
                float t = i / (float)(_rope.Count - 1);
                _rope.Push(i, across * (float)Math.Sin(t * MathHelper.Pi * 2f) * strength * (1f - t * 0.5f));
            }
            for (int i = 2; i < _rope.Count - 1; i += 3)
            {
                if (_rope.IsWet(i))
                    continue;
                Dust water = Dust.NewDustPerfect(_rope.Points[i], DustID.Water,
                    across * Main.rand.NextFloat(-2f, 2f) + new Vector2(0f, -Main.rand.NextFloat(0.5f, 1.5f)));
                water.scale = Main.rand.NextFloat(0.7f, 1f);
            }
        }

        public void Drip()
        {
            int i = Main.rand.Next(1, _rope.Count - 1);
            if (_rope.IsWet(i))
                return;
            Dust drop = Dust.NewDustPerfect(_rope.Points[i], DustID.Water, new Vector2(0f, Main.rand.NextFloat(0.2f, 0.8f)));
            drop.scale = Main.rand.NextFloat(0.6f, 0.9f);
        }

        // По сетке 2 px. Витки считаются от хвоста гарпуна.
        // pulse — светлые сгустки, бегущие по верёвке от хвоста к руке (phase — на сколько ушли, в клетках)
        public void Draw(Color? pulse = null, float phase = 0f)
        {
            if (!_rope.Initialized)
                return;
            Span<Vector2> fromTail = stackalloc Vector2[_rope.Count];
            for (int i = 0; i < _rope.Count; i++)
                fromTail[i] = _rope.Points[_rope.Count - 1 - i];
            DrownedHarpooner.RasterizePath(fromTail, Cells);

            Texture2D px = TextureAssets.MagicPixel.Value;
            Rectangle one = new(0, 0, 1, 1);
            for (int i = 0; i < Cells.Count; i++)
            {
                Point cell = Cells[i];
                Vector2 world = new(cell.X + 1f, cell.Y + 1f);
                Color c = i / 2 % 2 == 0 ? _color : _shade;
                if (SoACombat.IsUnderLiquidSurface(world))
                    c = i / 2 % 2 == 0 ? _shade : _dark;
                c = c.MultiplyRGB(Lighting.GetColor(cell.X / 16, cell.Y / 16));
                if (pulse is Color glow)
                {
                    float at = ((i - phase) % PulseSpacing + PulseSpacing) % PulseSpacing;
                    if (at < PulseLength)
                        c = Color.Lerp(c, glow, 0.35f + 0.65f * at / PulseLength);
                }
                Main.EntitySpriteDraw(px, new Vector2(cell.X, cell.Y) - Main.screenPosition, one, c, 0f,
                    Vector2.Zero, 2f, SpriteEffects.None, 0);
            }
        }
    }
}
