using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.ModLoader;
using SoADev.Common.Graphics;

namespace SoADev.Content.NPCs.Bosses
{
    // Рисует зверей неба (Assets/Effects/SkyBeast.fx) из частей атласа SkyBeasts.png: Put складывает части от дальней к
    // ближней, Draw рисует сразу всех — сначала кромку каждой, потом тела, поэтому швов между частями нет.
    // Клетки и оси — тексели атласа, печатает его ~/.cache/soa-art/ascent/beasts/beasts4.py
    internal class SkyBeast : ModSystem
    {
        internal enum Part { Whale, Crab, Claw, Finger, Arm, Head, Jaw, Body, Tail, Fore }

        // x, y, ширина, высота, ось x, ось y — тексели
        private static readonly int[][] Cells =
        {
            new[] { 2, 2, 336, 206, 168, 98 }, new[] { 342, 2, 336, 186, 168, 93 }, new[] { 2, 212, 166, 136, 28, 70 },
            new[] { 172, 212, 120, 86, 28, 44 }, new[] { 296, 212, 116, 76, 30, 38 }, new[] { 416, 212, 186, 136, 58, 74 },
            new[] { 2, 352, 146, 86, 34, 38 }, new[] { 152, 352, 92, 120, 46, 60 },
            new[] { 440, 352, 146, 126, 110, 63 }, new[] { 604, 212, 116, 76, 30, 38 },
        };

        // Heat: 0 — спит, голубой; 1 — бьёт, янтарный. Gather — собран, Flash — вспышка. CutY — ниже этой строки мира не рисовать
        internal struct Look
        {
            public float Heat, Gather, Fade, Flash, CutY;
            public Look(float heat, float gather, float flash = 0f, float fade = 1f, float cutY = float.MaxValue)
                => (Heat, Gather, Flash, Fade, CutY) = (heat, gather, flash, fade, cutY);
        }

        private struct Piece
        {
            public Part Part;
            public Vector2 At, Scale;
            public float Turn, Flip, Bend, Seed;
            public float Half, Along;       // ломтик: взять из клетки полосу ±Half вокруг места Along
            public float Calm;              // доля жара, которой у этой части нет
        }

        private static Asset<Effect> _effect;
        private static Asset<Texture2D> _atlas, _noise;
        private static readonly List<Piece> _pieces = new();

        internal static bool Ready => _effect is { IsLoaded: true } && _atlas is { IsLoaded: true } && _noise is { IsLoaded: true };

        public override void Load()
        {
            if (Main.dedServ)
                return;
            _effect = Mod.Assets.Request<Effect>("Assets/Effects/SkyBeast");
            _atlas = ModContent.Request<Texture2D>("SoADev/Content/NPCs/Bosses/VoidWanderer/SkyBeasts");
            _noise = ModContent.Request<Texture2D>("SoADev/Assets/Textures/Vfx/SwampNoise");
        }

        public override void Unload()
        {
            _effect = null;
            _atlas = _noise = null;
            _pieces.Clear();
        }

        // at — где ось части, мир; turn — куда смотрит её +X; flip = -1 — отражена поперёк; scale — px мира на тексель
        internal static void Put(Part part, Vector2 at, float turn, float flip, Vector2 scale, float bend = 0f, float seed = 0f)
            => _pieces.Add(new Piece { Part = part, At = at, Turn = turn, Flip = flip, Scale = scale, Bend = bend, Seed = seed });

        // Тело змея — лента без концов: узор в клетке повторяется, а рисуется он ломтиками вдоль изгиба
        internal const float BodyPeriod = 49.2f;

        internal static void PutSlice(Vector2 at, float turn, float flip, Vector2 scale, float half, float along, float seed, float heat = 1f)
            => _pieces.Add(new Piece { Part = Part.Body, At = at, Turn = turn, Flip = flip, Scale = scale, Half = half, Along = along, Seed = seed, Calm = 1f - heat });

        internal static void PutEnd(Part part, Vector2 at, float turn, float flip, Vector2 scale, float along, float seed, float heat = 1f)
            => _pieces.Add(new Piece { Part = part, At = at, Turn = turn, Flip = flip, Scale = scale, Along = along, Seed = seed, Calm = 1f - heat });

        // Батч закрыт и закрытым остаётся
        internal static void Draw(SpriteBatch sb, in Look look)
        {
            if (Ready && look.Gather > 0f && look.Fade > 0f && _pieces.Count > 0)
            {
                sb.Begin(SpriteSortMode.Immediate, BlendState.AlphaBlend, SamplerState.LinearClamp, DepthStencilState.None, Main.Rasterizer, null, Main.Transform);
                GraphicsDevice device = Main.graphics.GraphicsDevice;
                device.Textures[1] = _noise.Value;
                device.SamplerStates[1] = SamplerState.LinearWrap;
                EffectParameterCollection p = _effect.Value.Parameters;
                p["uTime"]?.SetValue(Main.GlobalTimeWrappedHourly);
                p["uAtlasSize"]?.SetValue(_atlas.Value.Size());
                foreach (string pass in Passes)
                {
                    foreach (Piece piece in _pieces)
                    {
                        float heat = 1f - piece.Calm;
                        p["uLook"]?.SetValue(new Vector4(look.Heat * heat, look.Gather, look.Fade, look.Flash * heat));
                        Quad(sb, p, _effect.Value.CurrentTechnique.Passes[pass], piece, look.CutY);
                    }
                }
                sb.End();
            }
            _pieces.Clear();
        }

        private static readonly string[] Passes = { "RimPass", "BodyPass" };
        private static int _warm;

        // То же, что AscensionSky.WarmUp: проходы собираются в заставке, по одному за кадр и невидимо. Батч закрыт
        internal static void WarmUp(SpriteBatch sb)
        {
            if (!Ready || _warm >= Passes.Length)
                return;
            sb.Begin(SpriteSortMode.Immediate, BlendState.AlphaBlend, SamplerState.LinearClamp, DepthStencilState.None, Main.Rasterizer, null, Main.Transform);
            GraphicsDevice device = Main.graphics.GraphicsDevice;
            device.Textures[1] = _noise.Value;
            device.SamplerStates[1] = SamplerState.LinearWrap;
            EffectParameterCollection p = _effect.Value.Parameters;
            p["uAtlasSize"]?.SetValue(_atlas.Value.Size());
            p["uLook"]?.SetValue(Vector4.Zero);
            var piece = new Piece { Part = Part.Tail, At = Main.screenPosition, Flip = 1f, Scale = new Vector2(0.05f) };
            Quad(sb, p, _effect.Value.CurrentTechnique.Passes[Passes[_warm++]], piece, float.MaxValue);
            sb.End();
        }

        private static void Quad(SpriteBatch sb, EffectParameterCollection p, EffectPass pass, in Piece piece, float cutY)
        {
            int[] whole = Cells[(int)piece.Part];
            Vector4 cell = new(whole[0], whole[1], whole[2], whole[3]);
            Vector2 pivot = new(whole[4], whole[5]);
            if (piece.Half > 0f)
            {
                float place = piece.Along - MathF.Round(piece.Along / BodyPeriod) * BodyPeriod;
                cell.X += pivot.X + place - piece.Half;
                cell.Z = piece.Half * 2f;
                pivot.X = piece.Half;
            }
            var (sin, cos) = MathF.SinCos(piece.Turn);
            Vector2 low = new(float.MaxValue), high = new(float.MinValue);
            for (int i = 0; i < 4; i++)
            {
                var corner = new Vector2((i % 2 == 0 ? -pivot.X : cell.Z - pivot.X) * piece.Scale.X, (i < 2 ? -pivot.Y : cell.W - pivot.Y) * piece.Scale.Y * piece.Flip);
                corner = new Vector2(corner.X * cos - corner.Y * sin, corner.X * sin + corner.Y * cos);
                low = Vector2.Min(low, corner);
                high = Vector2.Max(high, corner);
            }
            float spare = MathF.Abs(piece.Bend) * 3f * piece.Scale.Y + 2f;
            Vector2 from = VoidWanderer.Snap(piece.At + low - new Vector2(spare)), size = VoidWanderer.Snap(high - low + new Vector2(spare * 2f + 2f));
            Vector2 screen = from - Main.screenPosition;
            if (screen.X > Main.screenWidth || screen.Y > Main.screenHeight || screen.X + size.X < 0f || screen.Y + size.Y < 0f || from.Y > cutY)
                return;
            p["uSize"]?.SetValue(size);
            p["uAt"]?.SetValue(piece.At - from);
            p["uCell"]?.SetValue(cell);
            p["uPivot"]?.SetValue(pivot);
            p["uAlong"]?.SetValue(piece.Along);
            p["uTurn"]?.SetValue(new Vector4(cos, sin, piece.Flip, piece.Bend));
            p["uScale"]?.SetValue(piece.Scale);
            p["uSeed"]?.SetValue(piece.Seed);
            p["uCut"]?.SetValue(MathF.Min(cutY - from.Y, 99999f));
            pass.Apply();
            sb.Draw(_atlas.Value, screen, null, Color.White, 0f, Vector2.Zero, size / _atlas.Value.Size(), SpriteEffects.None, 0f);
        }
    }
}
