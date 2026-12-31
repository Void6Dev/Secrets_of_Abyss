using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Common.Graphics.Particles;
using SoADev.Common.Utils;

namespace SoADev.Content.NPCs.Bosses
{
    // Смерть: сам червь уже исчез, добыча упала — это только картинка на клиенте. Тело накаляется добела,
    // от лавы к голове одно за другим рвутся кольца, остывают в чёрный шлак и падают обратно; последней — голова
    public partial class LavaWorm
    {
        private static readonly List<Corpse> _corpses = [];

        internal static void ForgetCorpses() => _corpses.Clear();

        internal static void UpdateCorpses()
        {
            for (int i = _corpses.Count - 1; i >= 0; i--)
                if (!_corpses[i].Update())
                    _corpses.RemoveAt(i);
        }

        internal static void DrawCorpses(SpriteBatch sb)
        {
            if (_corpses.Count == 0 || !LavaWormFx.Open(sb))
                return;
            foreach (Corpse corpse in _corpses)
                corpse.Draw(sb);
            LavaWormFx.Close(sb);
        }

        private sealed class Corpse
        {
            private const int SwellTicks = 26;          // накаляется
            private const int PopsWithin = 30;          // за столько рвутся все кольца
            private const int HeadAfter = 7;
            private const int CoolTicks = 44;
            private const int ReheatTicks = 10;         // убит остывшим: жар возвращается
            private const int FallTicks = 130;
            private const float Gravity = 0.27f;

            private readonly LavaWorm _worm;            // его усики
            private readonly float _burn, _chill;
            private readonly int[] _row;
            private readonly Vector2 _lava;
            private readonly int _side, _rings;
            private readonly bool _tapered;
            private readonly Vector2[] _at, _speed;
            private readonly float[] _turn, _spin;
            private readonly int[] _popAt;
            private readonly Vector2 _head;
            private readonly Pose _pose;
            private readonly float _seed;
            private readonly int _headPop;
            private int _age;

            internal Corpse(LavaWorm worm)
            {
                _worm = worm;
                _burn = MathHelper.Clamp(worm._burn, 0.2f, 1f);
                _chill = worm._cool;
                _lava = worm._base;
                _side = worm._side;
                _seed = worm._seed;
                _pose = worm._pose;
                _head = worm.ToWorld(_pose.Head);
                _tapered = worm.State == EState.Leap;
                _rings = worm._rings;
                _at = new Vector2[_rings];
                _speed = new Vector2[_rings];
                _turn = new float[_rings];
                _spin = new float[_rings];
                _popAt = new int[_rings];
                _row = new int[_rings];

                int outside = 0;
                for (int i = 0; i < _rings; i++)
                {
                    _at[i] = worm.ToWorld(worm._ringAt[i]);
                    _turn[i] = worm._ringTurn[i];
                    _row[i] = worm.RowOf(i) switch
                    {
                        RowBare => RowBare,
                        RowTaperedBare => RowTaperedBare,
                        RowTapered => RowTaperedCracked,
                        _ => RowCracked,
                    };
                    if (worm.Exposed(i))
                        outside++;
                }
                float step = MathF.Min(3f, PopsWithin / (float)Math.Max(outside, 1));
                int order = 0;
                for (int i = _rings - 1; i >= 0; i--)
                    _popAt[i] = SwellTicks + (worm.Exposed(i) ? (int)(order++ * step) : 0);
                _headPop = SwellTicks + (int)(outside * step) + HeadAfter;
            }

            private bool Popped(int ring) => _age >= _popAt[ring];

            internal bool Update()
            {
                _age++;
                float swell = MathHelper.Clamp(_age / (float)SwellTicks, 0f, 1f);
                if (_age == 1)
                    Play(LavaWormSounds.Roar with { Pitch = -0.25f }, _head);
                if (_age == SwellTicks && !_tapered)
                    LavaWormFx.Crown(_lava, 104f, 118f);
                for (int i = 0; i < _rings; i++)
                {
                    if (_age == _popAt[i])
                        Pop(i);
                    if (Popped(i))
                        Fall(i);
                    else if (_at[i].Y < _lava.Y - 4f)
                    {
                        Lighting.AddLight(_at[i], LavaLight.ToVector3() * MathF.Min(0.7f + 0.7f * swell, 1f));
                        if (Main.rand.NextFloat() < 0.16f * swell)
                            SoAParticles.SpawnMolten(_at[i], Main.rand.NextVector2Circular(3.6f, 3.6f), 2f * Main.rand.Next(1, 3), 50);
                    }
                }
                if (_age < _headPop)
                    Lighting.AddLight(_head, LavaLight.ToVector3() * MathF.Min(0.8f + swell, 1f));
                else if (_age == _headPop)
                    PopHead();
                return _age < _headPop + FallTicks;
            }

            private void Pop(int i)
            {
                if (_at[i].Y > _lava.Y - 4f)
                {
                    _at[i].Y = _lava.Y + 400f;      // под лавой: сгинуло молча
                    return;
                }
                _speed[i] = new Vector2(Main.rand.NextFloatDirection() * 3.4f, Main.rand.NextFloat(-5.4f, -2f));
                _spin[i] = Main.rand.NextFloatDirection() * 0.13f;
                LavaWormFx.Burst(_at[i], Main.rand.NextFloat(62f, 84f), 22, front: i % 2 == 0);
                ShedStone(_at[i], 1);
                for (int k = 0; k < 7; k++)
                    SoAParticles.SpawnMolten(_at[i], Main.rand.NextVector2Circular(5f, 5f) - Vector2.UnitY * 2f, 2f * Main.rand.Next(1, 3), Main.rand.Next(40, 76));
                if (i % 3 == 0)
                {
                    SoAParticles.AddLight(_at[i], LavaLight, 1.7f, 12);
                    Play(LavaWormSounds.Crack with { Pitch = 0.2f - i * 0.03f }, _at[i]);
                }
            }

            private void Fall(int i)
            {
                if (_at[i].Y > _lava.Y + 60f)
                    return;
                float was = _at[i].Y;
                _speed[i].Y += Gravity;
                _speed[i].X *= 0.99f;
                _at[i] += _speed[i];
                _turn[i] += _spin[i];
                if (was < _lava.Y && _at[i].Y >= _lava.Y && LavaPools.LavaAt(new Vector2(_at[i].X, _lava.Y + 20f)))
                {
                    LavaWormFx.Crown(new Vector2(_at[i].X, _lava.Y), Main.rand.NextFloat(24f, 34f), Main.rand.NextFloat(42f, 66f), 34, waves: false);
                    _at[i].Y = _lava.Y + 400f;
                }
            }

            private void PopHead()
            {
                LavaWormFx.Burst(_head, 178f, 34, tall: 0.35f);
                LavaWormFx.Burst(_head, 96f, 22, front: false);
                ShedStone(_head, 5);
                ThrowHooks(_head, _side);
                for (int k = 0; k < 34; k++)
                    SoAParticles.SpawnMolten(_head, Main.rand.NextVector2Circular(8f, 8f) - Vector2.UnitY * 3f, 2f * Main.rand.Next(1, 3), Main.rand.Next(50, 96));
                for (int k = 0; k < 24; k++)
                    SoAParticles.SpawnEmber(_head, Main.rand.NextVector2Circular(7f, 7f), EmberColor, Main.rand.NextBool(3) ? 4f : 2f, 80);
                SoAParticles.AddLight(_head, LavaLight, 3f, 30);
                RoarShockwaveFx.Trigger(_head, 34f, 0.7f);
                ScreenShake.Punch(_head, Vector2.UnitY, 11f, 7f, 28, 1200f);
                Play(LavaWormSounds.Breach with { Pitch = -0.2f, Volume = 0.8f }, _head);
            }

            internal void Draw(SpriteBatch sb)
            {
                Vector2 shift = -Main.screenPosition;
                float swell = SoAEasing.SmoothStep(MathHelper.Clamp(_age / (float)SwellTicks, 0f, 1f));
                float chill = _chill * MathHelper.Clamp(1f - _age / (float)ReheatTicks, 0f, 1f);
                bool headOn = _age < _headPop;
                Vector2 shiver = headOn ? new Vector2(MathF.Sin(_age * 2.1f), MathF.Cos(_age * 1.7f)) * 2f * swell : Vector2.Zero;

                Span<Vector2> at = stackalloc Vector2[MaxRings + 1];
                Span<float> wide = stackalloc float[MaxRings + 1];
                int count = 0;
                if (headOn)
                {
                    at[count] = _head;
                    wide[count++] = HeadWide;
                    for (int i = 0; i < _rings && !Popped(i) && (_tapered || _at[i].Y < _lava.Y + 40f); i++)
                    {
                        at[count] = _at[i];
                        wide[count++] = BodyWide;
                    }
                    if (count == 1)
                    {
                        at[count] = _head + new Vector2(0f, 12f);
                        wide[count++] = HeadWide;
                    }
                    LavaWormFx.Flames(sb, at[..count], wide[..count], MathHelper.Lerp(_burn, 1.1f, swell), ManeHigh * (0.7f + 0.5f * swell), ManeTail, -Vector2.UnitY, _side, _lava.Y, _seed);
                }

                for (int i = _rings - 1; i >= 0; i--)
                {
                    if (_at[i].Y > _lava.Y + 60f && !(_tapered || !Popped(i)))
                        continue;
                    float since = _age - _popAt[i];
                    float near = MathHelper.Clamp(1f + since / 8f, 0f, 1f);     // вот-вот рванёт
                    var look = new LavaWormFx.Look(since < 0f ? swell : 0f, since < 0f ? chill : MathHelper.Clamp(since / CoolTicks, 0f, 1f), since < 0f ? 0.05f * swell + 0.20f * near : 0f, _lava.Y);
                    if (_tapered && i == LeapRings - 1)
                        DrawTail(sb, _at[i] + (Popped(i) ? Vector2.Zero : shiver), _turn[i], _side, look, shift);
                    DrawPart(sb, _ringSheet.Value, _ringGlow.Value, new Rectangle(i * RingWidth, _row[i] * RingHeight, RingWidth, RingHeight),
                        new Vector2(RingWidth, RingHeight) / 2f, _at[i] + (Popped(i) ? Vector2.Zero : shiver), _turn[i], _side, look, shift);
                }
                if (!headOn)
                    return;
                float ready = MathHelper.Clamp(1f - (_headPop - _age) / 14f, 0f, 1f);
                var hot = new LavaWormFx.Look(swell, chill, 0.06f * swell + 0.3f * ready, _lava.Y);
                float tilt = MathHelper.ToRadians(_pose.Angle) - DrawnAngle + MathF.Sin(_age * 1.3f) * 0.05f * swell;
                float open = MathHelper.Lerp(_pose.Open, 0.55f + 0.2f * MathF.Sin(_age * 0.9f), swell);
                for (int k = 0; k < Feelers; k++)
                    _worm.DrawFeeler(sb, k, hot, shift + shiver);
                DrawHeadParts(sb, _head + shiver * 1.5f, tilt, open, _side, FrameHot, hot, shift, near: false);
                DrawHeadParts(sb, _head + shiver * 1.5f, tilt, open, _side, FrameHot, hot, shift, near: true);
            }
        }

        private static void ThrowHooks(Vector2 at, int side)
        {
            string mirrored = side > 0 ? "" : "L";
            Mod mod = ModContent.GetInstance<LavaWorm>().Mod;
            foreach (string hook in (string[])["HookUp", "HookLow"])
                Gore.NewGorePerfect(Terraria.Entity.GetSource_NaturalSpawn(), at, new Vector2(Main.rand.NextFloat(-4f, 4f), Main.rand.NextFloat(-8f, -5f)), mod.Find<ModGore>("LavaWorm" + hook + mirrored).Type);
        }

        private static void ShedStone(Vector2 at, int count)
        {
            Mod mod = ModContent.GetInstance<LavaWorm>().Mod;
            for (int i = 0; i < count; i++)
                Gore.NewGorePerfect(Terraria.Entity.GetSource_NaturalSpawn(), at + Main.rand.NextVector2Circular(22f, 8f),
                    new Vector2(Main.rand.NextFloat(-4f, 4f), Main.rand.NextFloat(-4.5f, -1f)),
                    mod.Find<ModGore>("LavaWormStone" + Main.rand.Next(1, StonePieces + 1)).Type);
        }
    }
}
