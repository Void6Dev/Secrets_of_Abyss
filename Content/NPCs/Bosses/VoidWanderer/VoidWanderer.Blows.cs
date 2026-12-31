using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using SoADev.Common.Graphics;

namespace SoADev.Content.NPCs.Bosses
{
    // Удары по звёздному кругу, общие для всех атак вознесения: от места удара в обе стороны бегут валы света, вверх летят
    // осколки. Бьёт скиталец, кит, краб, якорь и добро из мешка. Каждая машина складывает удары у себя в тот же
    // тик, дальше всё считается от него; урон — по своему игроку
    public partial class VoidWanderer
    {
        private const int CrestLife = 66, CrestFrom = 3, BlowLife = 112;
        private const int BurstLife = 40;
        private const float CrestSlow = 2f, CrestFast = 9f, CrestSpurt = 24f;       // px/тик у самого удара и потом; тики разгона
        private const float CrestHigh = 62f, CrestLow = 50f, CrestHalf = 22f;       // рост вала; Low — от клешни: перепрыгнуть с места
        private const float ShardPull = 0.34f, ShardHalf = 12f;

        private struct Blow
        {
            public float X;         // от середины круга, px
            public float Born;      // Timer удара
            public bool Crest, Splash;
            public int Shards, Id;
            public float Reach;     // размах взрыва, px
            public float High;      // рост валов, px
        }

        private readonly List<Blow> _blows = new();
        private int _landedStop = -1, _landed;

        // splash — вслед за жаром встаёт звёздная волна, холодная: она для красоты
        internal void Hit(float x, int shards, bool crest, float reach = 120f, bool splash = false, float high = CrestHigh)
            => _blows.Add(new Blow { X = x, Born = Timer, Shards = shards, Crest = crest, Reach = reach, High = high, Splash = splash, Id = (int)(Timer * 13f + x) & 0xffff });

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

        // Валы расходятся сначала медленно: кто только что ушёл из-под удара, успевает подняться над ними
        private static float CrestX(float age)
        {
            float spurt = MathF.Min(age, CrestSpurt);
            return 40f + CrestSlow * spurt + (CrestFast - CrestSlow) * spurt * spurt / (2f * CrestSpurt) + CrestFast * (age - spurt);
        }
        private static float CrestPower(float age) => Ramp(age, 0f, 6f) * (1f - Ramp(age, CrestLife - 14, CrestLife));

        // Осколок круга: взлетает от удара и падает обратно. От середины круга, px
        private static Vector2 Shard(in Blow blow, int i, float age) => Shard(blow, i, age, out _);

        private static Vector2 Shard(in Blow blow, int i, float age, out Vector2 speed)
        {
            int id = blow.Id + i * 7;
            var from = new Vector2((i - (blow.Shards - 1) / 2f) * 2.5f + (Hash(id) - 0.5f) * 1.4f, -12.5f - 4f * Hash(id + 1));
            speed = from + new Vector2(0f, ShardPull * age);
            return new Vector2(blow.X, -8f) + from * age + new Vector2(0f, ShardPull * age * age / 2f);
        }

        private void BlowsTick()
        {
            // Пакет сервера отвёл счёт чуть назад: удар не пропадает, а начинается с этого тика
            for (int i = 0; i < _blows.Count; i++)
            {
                Blow blow = _blows[i];
                if (Timer < blow.Born && blow.Born - Timer < 20f)
                    _blows[i] = blow with { Born = Timer };
            }
            _blows.RemoveAll(b => Timer - b.Born > BlowLife || Timer < b.Born);
            // Рвётся к вратам: удары уже не ранят, но догорают сами
            if (_slip > 0 || _blows.Count == 0 || !MeAlive || !OnLadder(Main.LocalPlayer))
                return;
            Player me = Main.LocalPlayer;
            Rectangle body = me.Hitbox;
            body.Inflate(-3, -4);
            foreach (Blow blow in _blows)
            {
                float age = Timer - blow.Born, power = CrestPower(age);
                if (blow.Crest && age >= CrestFrom && power > 0.5f && me.Bottom.Y > SceneAt.Y - blow.High * power && me.Bottom.Y < SceneAt.Y + 60f)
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

        private void BlowLight()
        {
            foreach (Blow blow in _blows)
            {
                float age = Timer - blow.Born, glow = 1f - Ramp(age, 0f, 26f);
                if (glow > 0f)
                    Lighting.AddLight(SceneAt + new Vector2(blow.X, -50f), new Vector3(1.5f, 0.85f, 0.42f) * (glow * blow.Reach / 170f));
                for (int way = -1; way <= 1 && blow.Crest; way += 2)
                    Lighting.AddLight(SceneAt + new Vector2(blow.X + way * CrestX(age), -40f), new Vector3(1f, 0.55f, 0.26f) * CrestPower(age));
            }
        }

        // Батч — пиксельный. Трещины в стекле: под всеми, кто на круге
        private void DrawScars(SpriteBatch sb)
        {
            if (_blows.Count == 0)
                return;
            float left = Melt(10f, 60f);        // ушёл: трещины гаснут раньше круга
            AscentBlaze.Fire(sb, () =>
            {
                foreach (Blow blow in _blows)
                {
                    if (blow.Reach >= 110f)
                        AscentBlaze.Scar(sb, SceneAt + new Vector2(blow.X, 0f), SceneAt, 1f - (1f - (Running - blow.Born) / BlowLife) * left, blow.Reach * 1.1f, blow.Id * 0.31f % 1f);
                }
            });
        }

        // Батч — пиксельный
        private void DrawBlows(SpriteBatch sb)
        {
            if (_blows.Count == 0)
                return;
            float left = Melt(30f, 70f);        // ушёл: осколкам падать уже не на что
            AscentBlaze.Fire(sb, () =>
            {
                foreach (Blow blow in _blows)
                {
                    float age = Running - blow.Born, seed = blow.Id * 0.31f % 1f;
                    Vector2 at = SceneAt + new Vector2(blow.X, 0f);
                    if (blow.Splash)
                        AscentBlaze.Burst(sb, at, (age - 3f) / (BurstLife + 12f), blow.Reach * 1.35f, seed + 0.4f, cool: 1f);
                    AscentBlaze.Burst(sb, at, age / BurstLife, blow.Reach, seed);
                    for (int way = -1; way <= 1 && blow.Crest && age <= CrestLife; way += 2)
                    {
                        float x = blow.X + way * CrestX(age);
                        if (MathF.Abs(x) < DiscHalf + 10f)
                            AscentBlaze.Wave(sb, SceneAt + new Vector2(x + way * 24f, 6f), way, CrestPower(age) * (1f - Ramp(MathF.Abs(x), DiscHalf - 50f, DiscHalf + 10f)), blow.High * 1.12f, seed + way * 0.2f);
                    }
                    for (int i = 0; i < blow.Shards && age >= 1f; i++)
                    {
                        Vector2 star = Shard(blow, i, age, out Vector2 speed);
                        float fast = speed.Length();
                        if (star.Y < 120f && fast > 0.1f)
                            AscentBlaze.Tail(sb, SceneAt + star, speed / fast, MathF.Min(34f + fast * 5f, age * fast + 8f), 11f, ShardFade(star) * left, i * 0.17f + seed);
                    }
                }
            });
            foreach (Blow blow in _blows)
            {
                float age = Running - blow.Born;
                for (int i = 0; i < blow.Shards; i++)
                {
                    Vector2 star = Shard(blow, i, age);
                    if (star.Y < 120f)
                        DrawStar(sb, Snap(SceneAt + star), 4, true, 0.5f + 0.5f * MathF.Sin(age * 0.5f + i * 2f), 0.15f, ShardFade(star) * left);
                }
            }
        }

        private static float ShardFade(Vector2 star) => 1f - Ramp(star.Y, 10f, 120f);
    }
}
