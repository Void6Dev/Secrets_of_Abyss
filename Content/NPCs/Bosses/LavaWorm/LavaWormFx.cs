using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Common.Graphics.Atmosphere;

namespace SoADev.Content.NPCs.Bosses
{
    // Огонь и лава Шлакоеда (Assets/Effects/LavaWorm.fx). Две части:
    //   • формы — рисуются сразу, внутри Open/Close (пламя по телу, жар в пасти, хвост, бугор, кусок спрайта);
    //   • вспышки — живут сами: всплеск, взрыв, волна по лаве. Слоёв два: за червём и перед ним, оба — за блоками,
    //     поэтому берег и земля обрезают их сами, а лава закрывает всё, что ниже поверхности.
    // Чистая косметика на клиенте. Все места — мир, px
    internal class LavaWormFx : ModSystem
    {
        internal const int Nodes = 14;              // точек тела в шейдере

        private enum Kind : byte { Crown, Burst, Ripple }

        private struct Shot
        {
            public Kind Kind;
            public Vector2 At, Speed, Size;
            public float Seed, Extra, Lean;
            public bool Front, Ground;
            public int Age, Life;
        }

        private const int MaxShots = 64;
        private static readonly Shot[] _shots = new Shot[MaxShots];
        private static int _count;

        private static Asset<Effect> _effect;
        private static Asset<Texture2D> _noise;
        private static readonly Vector4[] _spine = new Vector4[Nodes];

        public override void Load()
        {
            if (Main.dedServ)
                return;
            _effect = Mod.Assets.Request<Effect>("Assets/Effects/LavaWorm", AssetRequestMode.ImmediateLoad);
            _noise = Mod.Assets.Request<Texture2D>("Assets/Textures/Vfx/SwampNoise", AssetRequestMode.ImmediateLoad);
            On_Main.DrawNPCs += DrawAroundWorm;
        }

        public override void Unload()
        {
            _effect = null;
            _noise = null;
            _warmed = 0;
            Forget();
        }

        public override void OnWorldUnload() => Forget();

        private static void Forget()
        {
            _count = 0;
            LavaWorm.ForgetCorpses();
        }

        // ---------- ВСПЫШКИ ----------

        private static void Add(Shot shot)
        {
            if (Main.dedServ || _count >= MaxShots)
                return;
            shot.Seed = Main.rand.NextFloat(20f);
            _shots[_count++] = shot;
        }

        // Лава расступается: дальняя половина всплеска за червём, ближняя — перед ним, по поверхности бегут две волны.
        // half — полуширина, high — высота
        internal static void Crown(Vector2 surface, float half, float high, int life = 52, bool waves = true)
        {
            Add(new Shot { Kind = Kind.Crown, At = surface, Size = new Vector2(half, high), Life = life });
            Add(new Shot { Kind = Kind.Crown, At = surface, Size = new Vector2(half * 0.9f, high * 0.58f), Life = life - 6, Front = true });
            if (!waves)
                return;
            for (int way = -1; way <= 1; way += 2)
                Add(new Shot
                {
                    Kind = Kind.Ripple, At = surface + new Vector2(way * half * 0.7f, 0f), Speed = new Vector2(way * 3.4f, 0f),
                    Size = new Vector2(half * 0.85f, 6f + high * 0.045f), Life = 66, Front = true,
                });
        }

        // Взрыв. ground — о землю: вниз не бьёт. tall 0..1 — насколько вытянут вверх
        internal static void Burst(Vector2 at, float reach, int life = 24, bool ground = false, float tall = 0f, bool front = true)
            => Add(new Shot { Kind = Kind.Burst, At = at, Size = new Vector2(reach), Extra = tall, Ground = ground, Life = life, Front = front });

        public override void PostUpdateDusts()
        {
            for (int i = _count - 1; i >= 0; i--)
            {
                ref Shot shot = ref _shots[i];
                shot.At += shot.Speed;
                // Волна добежала до берега
                bool ashore = shot.Kind == Kind.Ripple && shot.Age % 4 == 0 && !LavaPools.LavaAt(shot.At + new Vector2(MathF.Sign(shot.Speed.X) * shot.Size.X * 0.6f, 12f));
                if (++shot.Age >= shot.Life || ashore)
                    shot = _shots[--_count];
            }
            LavaWorm.UpdateCorpses();
        }

        private static void DrawAroundWorm(On_Main.orig_DrawNPCs orig, Main self, bool behindTiles)
        {
            if (behindTiles)
                DrawBehindWorm(Main.spriteBatch);
            orig(self, behindTiles);
            if (behindTiles)
                DrawShots(Main.spriteBatch, front: true);
        }

        private static void DrawBehindWorm(SpriteBatch sb)
        {
            DrawShots(sb, front: false);
            LavaWorm.DrawCorpses(sb);
        }

        private static void DrawShots(SpriteBatch sb, bool front)
        {
            bool open = false;
            for (int i = 0; i < _count; i++)
            {
                ref readonly Shot shot = ref _shots[i];
                if (shot.Front != front)
                    continue;
                if (!open && !(open = Open(sb)))
                    return;
                float age = shot.Age / (float)shot.Life;
                Vector2 size = shot.Size;
                switch (shot.Kind)
                {
                    case Kind.Crown:
                        Set("uA", age, size.X, size.Y, 0f);
                        Set("uB", shot.Front ? 1f : 0f, 0f, 0f, 0f);
                        Quad(sb, "CrownPass", shot.At - new Vector2(size.X * 1.8f, size.Y * 1.2f), new Vector2(size.X * 3.6f, size.Y * 1.2f + 4f), shot.At, shot.Seed);
                        break;
                    case Kind.Burst:
                        Set("uA", age, size.X, shot.Ground ? 1f : 0f, shot.Extra);
                        Quad(sb, "BurstPass", shot.At - new Vector2(size.X * 1.6f, size.X * 2f), new Vector2(size.X * 3.2f, size.X * (shot.Ground ? 2.05f : 3.4f)), shot.At, shot.Seed);
                        break;
                    default:
                        Swell(sb, shot.At, MathF.Sin(MathHelper.Pi * MathF.Min(age * 1.15f + 0.12f, 1f)), size.X, size.Y, 0f, shot.Seed);
                        break;
                }
            }
            if (open)
                Close(sb);
        }

        // ---------- ФОРМЫ ----------

        // Озеро со своим задником: огонь в его цветах. В других озёрах Преисподней — обычный
        internal static float Lake => LavaLairBackdrop.LakeShown;

        // Батч сущностей закрывается и открывается снова: рисовать только между Open и Close
        internal static bool Open(SpriteBatch sb)
        {
            if (_effect is not { IsLoaded: true } || _noise is not { IsLoaded: true })
                return false;
            SoAVfx.BeginPixelImmediate(sb);
            GraphicsDevice device = Main.graphics.GraphicsDevice;
            device.Textures[1] = _noise.Value;
            device.SamplerStates[1] = SamplerState.LinearWrap;
            device.SamplerStates[2] = SamplerState.PointClamp;
            _effect.Value.Parameters["uTime"].SetValue(Main.GlobalTimeWrappedHourly);
            _effect.Value.Parameters["uLake"].SetValue(Lake);
            return true;
        }

        internal static void Close(SpriteBatch sb) => SoAVfx.EndPixelBatch(sb);

        // Видеокарта собирает проход при первом рисунке, это рывок. Пока червь под лавой, рисуем по одному проходу за кадр
        // в точку за краем экрана
        private static int _warmed;

        internal static void WarmUp(SpriteBatch sb)
        {
            if (_effect is not { IsLoaded: true })
                return;
            EffectPassCollection passes = _effect.Value.CurrentTechnique.Passes;
            if (_warmed >= passes.Count)
                return;
            passes[_warmed++].Apply();
            sb.Draw(SoAVfx.Quad, new Vector2(-64f), null, Color.White, 0f, Vector2.Zero, 1f, SpriteEffects.None, 0f);
        }

        private static void Set(string name, float x, float y, float z, float w) => _effect.Value.Parameters[name].SetValue(new Vector4(x, y, z, w));

        private static Vector2 Snap(Vector2 at) => new(MathF.Floor(at.X / 2f) * 2f, MathF.Floor(at.Y / 2f) * 2f);

        private static void Quad(SpriteBatch sb, string pass, Vector2 corner, Vector2 size, Vector2 at, float seed)
        {
            corner = Snap(corner);
            size = Snap(size) + new Vector2(2f);
            Vector2 screen = corner - Main.screenPosition;
            if (screen.X > Main.screenWidth || screen.Y > Main.screenHeight || screen.X + size.X < 0f || screen.Y + size.Y < 0f)
                return;
            EffectParameterCollection set = _effect.Value.Parameters;
            set["uSizePx"].SetValue(size);
            set["uAt"].SetValue(Snap(at) - corner);
            set["uSeed"].SetValue(seed);
            _effect.Value.CurrentTechnique.Passes[pass].Apply();
            Texture2D quad = SoAVfx.Quad;
            sb.Draw(quad, screen.Floor(), null, Color.White, 0f, Vector2.Zero, size / quad.Size(), SpriteEffects.None, 0f);
        }

        // Бугор на лаве. power 0..1, boil 0..1 — рвутся языки
        internal static void Swell(SpriteBatch sb, Vector2 surface, float power, float half, float high, float boil, float seed)
        {
            if (power <= 0.02f)
                return;
            Set("uA", power, half, high, boil);
            Quad(sb, "SwellPass", surface - new Vector2(half + 2f, high * 2f + 50f * boil + 4f), new Vector2(half * 2f + 4f, high * 2f + 50f * boil + 8f), surface, seed);
        }

        // Пена там, где тело входит в лаву. half — полуширина тела
        internal static void Foam(SpriteBatch sb, Vector2 surface, float power, float half, float seed)
        {
            if (power <= 0.05f)
                return;
            const float spread = 46f, high = 13f;
            Set("uA", power, half, spread, high);
            float wide = half + spread + 4f;
            Quad(sb, "FoamPass", surface - new Vector2(wide, high * 2.4f), new Vector2(wide * 2f, high * 2.4f + 4f), surface, seed);
        }

        // Сгусток, который копится перед плевком. power 0..1 — насколько вырос
        internal static void Maw(SpriteBatch sb, Vector2 at, float power, float radius, float seed)
        {
            if (power <= 0.05f)
                return;
            Set("uA", power, radius, 0f, 0f);
            Quad(sb, "MawPass", at - new Vector2(radius * 1.5f, radius * 2.2f), new Vector2(radius * 3f, radius * 3.7f), at, seed);
        }

        // Огненный хвост: head — голова, way — куда летит (единичный), wide — полуширина
        internal static void Tail(SpriteBatch sb, Vector2 head, Vector2 way, float length, float wide, float heat, float seed)
        {
            if (heat <= 0.02f || length < 6f)
                return;
            Vector2 end = head - way * length;
            var spare = new Vector2(wide * 1.6f);
            Vector2 low = Vector2.Min(head, end) - spare, high = Vector2.Max(head, end) + spare;
            Set("uA", way.X, way.Y, length, wide);
            Set("uB", heat, 0f, 0f, 0f);
            Quad(sb, "TailPass", low, high - low, head, seed);
        }

        // Языки вдоль тела. at — точки от головы к хвосту, radius — полуширина тела, high — высота языков, tail — во сколько раз
        // они ниже у хвоста. side: 1 — горит левая сторона по ходу к хвосту (у смотрящего влево это спина), -1 — правая,
        // 0 — обе. wind — куда сносит верхушки, (0, -1) — вверх. Ниже surface не горит. torch — цветами Инферно
        internal static void Flames(SpriteBatch sb, ReadOnlySpan<Vector2> at, ReadOnlySpan<float> radius, float heat, float high, float tail,
            Vector2 wind, float side, float surface, float seed, bool torch = false)
        {
            if (heat <= 0.03f || high < 4f || at.Length < 2)
                return;
            Span<float> path = stackalloc float[at.Length];
            Vector2 low = at[0], top = at[0];
            float widest = radius[0];
            path[0] = 0f;
            for (int i = 1; i < at.Length; i++)
            {
                path[i] = path[i - 1] + Vector2.Distance(at[i - 1], at[i]);
                low = Vector2.Min(low, at[i]);
                top = Vector2.Max(top, at[i]);
                widest = MathF.Max(widest, radius[i]);
            }
            float length = path[^1];
            if (length < 2f)
                return;
            var spare = new Vector2(widest + high * 1.9f, widest + high * 2.4f);
            Vector2 corner = Snap(low - spare);
            Vector2 size = new(top.X - low.X + spare.X * 2f, MathF.Min(top.Y + spare.Y, surface) - corner.Y);
            if (size.Y < 4f)
                return;
            for (int i = 0, k = 0; i < Nodes; i++)
            {
                float place = i / (Nodes - 1f), want = place * length;
                while (k < at.Length - 2 && path[k + 1] < want)
                    k++;
                float part = MathHelper.Clamp((want - path[k]) / MathF.Max(path[k + 1] - path[k], 0.01f), 0f, 1f);
                Vector2 point = Vector2.Lerp(at[k], at[k + 1], part) - corner;
                _spine[i] = new Vector4(point, MathHelper.Lerp(radius[k], radius[k + 1], part), MathHelper.Lerp(1f, tail, place));
            }
            _effect.Value.Parameters["uSpine"].SetValue(_spine);
            Set("uA", high, side, surface - corner.Y, torch ? 1f : 0f);
            Set("uB", wind.X, wind.Y, length / (Nodes - 1f), heat);
            Quad(sb, "FlamePass", corner, size, corner, seed);
        }

        // ---------- КУСОК СПРАЙТА ----------

        // heat — светлее (до 1) или темнее (до -1), чем нарисовано; cool — остыл в шлак, flash — белеет, 0..1;
        // lavaY — поверхность лавы: чем ближе к ней, тем теплее камень
        internal readonly record struct Look(float Heat, float Cool, float Flash, float LavaY);

        // Кусок червя одним проходом: камень и лава. glow == null — лавы в нём нет
        internal static void Piece(SpriteBatch sb, Texture2D sheet, Texture2D glow, Rectangle frame, Vector2 origin, Vector2 world, float turn,
            bool flip, Color light, in Look look, Vector2 shift)
        {
            EffectParameterCollection set = _effect.Value.Parameters;
            Main.graphics.GraphicsDevice.Textures[2] = glow ?? sheet;
            set["uSheet"].SetValue(sheet.Size());
            set["uFrame"].SetValue(new Vector4(frame.X, frame.Y, frame.Width, frame.Height));
            set["uLava"].SetValue(glow == null ? 0f : 1f);
            Set("uA", look.Heat, look.Cool, look.Flash, MathHelper.Clamp((look.LavaY - world.Y) / 220f, 0f, 1f));
            _effect.Value.CurrentTechnique.Passes["BodyPass"].Apply();
            sb.Draw(sheet, world + shift, frame, light, turn, origin, 1f, flip ? SpriteEffects.FlipHorizontally : SpriteEffects.None, 0f);
        }
    }
}
