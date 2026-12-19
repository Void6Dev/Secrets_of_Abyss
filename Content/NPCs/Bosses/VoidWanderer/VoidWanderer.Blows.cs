using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using SoA.Common.Graphics;

namespace SoA.Content.NPCs.Bosses
{
    // Удары по звёздному кругу, общие для всех атак вознесения: от места удара в обе стороны бегут валы света, вверх летят
    // осколки. Бьёт скиталец, кит, краб, якорь и добро из мешка. Каждая машина складывает удары у себя в тот же
    // тик, дальше всё считается от него; урон — по своему игроку
    public partial class VoidWanderer
    {
        private const int CrestLife = 58, CrestFrom = 3, BlowLife = 112;
        private const float CrestSpeed = 10.5f, CrestHigh = 118f, CrestHalf = 22f;
        private const float ShardPull = 0.34f, ShardHalf = 12f;

        private struct Blow
        {
            public float X;         // от середины круга, px
            public float Born;      // Timer удара
            public bool Crest;
            public int Shards, Id;
        }

        private readonly List<Blow> _blows = new();
        private int _landedStop = -1, _landed;

        internal void Hit(float x, int shards, bool crest)
            => _blows.Add(new Blow { X = x, Born = Timer, Shards = shards, Crest = crest, Id = (int)(Timer * 13f + x) & 0xffff });

        // Один раз за остановку в тик at; пакет сервера может перескочить сам тик, поэтому с запасом
        private bool Due(int n, float since, int id, float at)
        {
            if (_landedStop != n)
            {
                _landedStop = n;
                _landed = 0;
            }
            if (since < at || since > at + 8f || (_landed & 1 << id) != 0)
                return false;
            _landed |= 1 << id;
            return true;
        }

        private static float CrestX(float age) => 40f + age * CrestSpeed;
        private static float CrestPower(float age) => Ramp(age, 0f, 6f) * (1f - Ramp(age, CrestLife - 14, CrestLife));

        // Осколок круга: взлетает от удара и падает обратно. От середины круга, px
        private static Vector2 Shard(in Blow blow, int i, float age)
        {
            int id = blow.Id + i * 7;
            var speed = new Vector2((i - (blow.Shards - 1) / 2f) * 2.5f + (Hash(id) - 0.5f) * 1.4f, -12.5f - 4f * Hash(id + 1));
            return new Vector2(blow.X, -8f) + speed * age + new Vector2(0f, ShardPull * age * age / 2f);
        }

        private void BlowsTick()
        {
            _blows.RemoveAll(b => Timer - b.Born > BlowLife || Timer < b.Born);
            if (_farewell > 0)
                _blows.Clear();
            if (_blows.Count == 0 || !MeAlive || !OnLadder(Main.LocalPlayer))
                return;
            Player me = Main.LocalPlayer;
            Rectangle body = me.Hitbox;
            body.Inflate(-3, -4);
            foreach (Blow blow in _blows)
            {
                float age = Timer - blow.Born, power = CrestPower(age);
                if (blow.Crest && age >= CrestFrom && power > 0.5f && me.Bottom.Y > SceneAt.Y - CrestHigh * power && me.Bottom.Y < SceneAt.Y + 60f)
                {
                    for (int way = -1; way <= 1; way += 2)
                    {
                        float x = blow.X + way * CrestX(age);
                        if (MathF.Abs(x) < DiscHalf && MathF.Abs(me.Center.X - SceneAt.X - x) < CrestHalf + me.width / 2f - 4f)
                            Strike(ArcDamage, SceneAt.X + blow.X);
                    }
                }
                for (int i = 0; i < blow.Shards && age >= CrestFrom; i++)
                {
                    Vector2 at = Shard(blow, i, age);
                    if (at.Y < 10f && body.Intersects(Utils.CenteredRectangle(SceneAt + at, new Vector2(ShardHalf * 2f))))
                        Strike(StarDamage * 2, SceneAt.X + blow.X);
                }
            }
        }

        // Кольцо по стеклу круга от последнего (back = 0) и предпоследнего вала
        private Vector3 BlowRipple(int back)
        {
            for (int i = _blows.Count - 1; i >= 0; i--)
            {
                Blow blow = _blows[i];
                float age = Timer - blow.Born;
                if (!blow.Crest || age > CrestLife || back-- > 0)
                    continue;
                return new Vector3(blow.X, CrestX(age), 1f - Ramp(age, CrestLife * 0.5f, CrestLife));
            }
            return default;
        }

        // Батч — пиксельный
        private void DrawBlows(SpriteBatch sb)
        {
            if (_blows.Count == 0)
                return;
            Shaded(sb, () =>
            {
                foreach (Blow blow in _blows)
                {
                    float age = Timer - blow.Born;
                    for (int way = -1; way <= 1 && blow.Crest && age <= CrestLife; way += 2)
                    {
                        float x = blow.X + way * CrestX(age);
                        if (MathF.Abs(x) < DiscHalf + 10f)
                            AscensionSky.DrawCrest(sb, SceneAt + new Vector2(x, 4f), way, CrestPower(age) * (1f - Ramp(MathF.Abs(x), DiscHalf - 50f, DiscHalf + 10f)), blow.Id * 0.31f % 1f + way * 0.2f);
                    }
                }
            });
            foreach (Blow blow in _blows)
            {
                float age = Timer - blow.Born;
                for (int i = 0; i < blow.Shards; i++)
                {
                    Vector2 at = Shard(blow, i, age);
                    if (at.Y > 120f)
                        continue;
                    float fade = 1f - Ramp(at.Y, 10f, 120f);
                    for (int k = 7; k > 0; k--)
                    {
                        if (age - k < 0f)
                            continue;
                        int size = k < 4 ? 4 : 2;
                        Pixels(sb, Snap(SceneAt + Shard(blow, i, age - k * 0.8f)), size, size, WarmTip * (fade * (1f - k / 8f)));
                    }
                    DrawShard(sb, Snap(SceneAt + at), (int)(age / 4f) + i, fade);
                }
            }
        }

        // Осколок круга: ромб стекла, на лету переворачивается
        private static void DrawShard(SpriteBatch sb, Vector2 at, int turn, float alpha)
        {
            int wide = (turn % 4) switch { 0 => 4, 1 => 3, 2 => 1, _ => 3 };
            for (int y = -6; y <= 6; y++)
            {
                int half = Math.Max(0, (int)MathF.Round(wide * (1f - MathF.Abs(y) / 6.5f)));
                Pixels(sb, at + new Vector2(-half * 2 - 2, y * 2), half * 4 + 6, 2, NightEdge * (0.8f * alpha));
            }
            for (int y = -5; y <= 5; y++)
            {
                int half = Math.Max(0, (int)MathF.Round(wide * (1f - MathF.Abs(y) / 6f)));
                Pixels(sb, at + new Vector2(-half * 2, y * 2), half * 4 + 2, 2, Color.Lerp(WarmTip, WarmRay, 0.5f - y * 0.1f) * alpha);
                Pixels(sb, at + new Vector2(-half * 2, y * 2), half * 2, 2, Color.Lerp(WarmRay, Color.White, 0.5f - y * 0.08f) * alpha);
            }
        }
    }
}
