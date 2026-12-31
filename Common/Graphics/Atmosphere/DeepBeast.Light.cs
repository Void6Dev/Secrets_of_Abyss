using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.ID;
using SoADev.Common.Players;

namespace SoADev.Common.Graphics.Atmosphere
{
    // Свет из глаз чудовища. Он же — смертельная зона: что нарисовано, тем и видит, ни пикселем больше.
    // Веер лучей идёт по клеткам мира и кончается на блоке и у зеркала воды. Корабль — не исключение: в пробоины
    // борта свет проходит, держит его только обшивка. Когда зверь за кораблём (_behind), свет идёт сзади и виден
    // там, где в корабле нет задней стены: дыра в стене выдаёт, целая стена прячет. Каждый тик
    // по этим же лучам проверяется игрок, они же — края нарисованного конуса (DeepBeastLight.fx)
    public sealed partial class DeepBeast
    {
        private const int Rays = 64;
        // На ходу светит широко и близко; замерев, всматривается — луч уже и бьёт дальше
        private const float SwimLength = 600f, PeerLength = 900f;       // px мира
        private const float SwimHalf = 0.44f, PeerHalf = 0.29f;         // половина угла, рад (~25° и ~17°)
        private const float FocusEase = 0.045f;
        private const float RayStep = 6f;
        private const float LightDepth = 880f;      // дальше вглубь он ещё не достаёт до игрока
        private const float BehindDepth = 1150f;    // а сквозь дыры корабля — достаёт
        private const float BehindGain = 3.2f;      // луч за водой и стенами: ярче, чтобы дыры горели
        private const float HoleLight = 1.3f;
        private const float KillLight = 0.75f;      // свет разгорелся настолько — видит

        private const float GazeTurn = 0.019f, PeerGazeTurn = 0.027f;   // рад за тик: поперёк луча можно уйти
        private const float GazeReach = 1.15f;      // насколько скашивает глаза от курса, рад
        private const float HearPx = 1050f;
        private const int ExposureTicks = 54;       // столько в свету — и увидело; шумного — вдвое быстрее
        private const int ForgiveTicks = 32;

        internal static readonly Vector3 SeekColor = new(0.86f, 1.00f, 0.60f);
        internal static readonly Vector3 FoundColor = new(1.00f, 0.16f, 0.10f);

        private static readonly float[] _reach = new float[Rays];       // докуда дошёл луч
        private static readonly float[] _shownReach = new float[Rays];  // то же, сглаженное для рисунка
        private static float _light;                // 0..1: горит ли
        private static float _gaze;                 // куда смотрит, рад
        private static float _exposure;             // 0..1: сколько игрок пробыл в свету
        private static Vector2 _eye;
        private static bool _behind;                // светит из-за корабля, а не сбоку
        private static float _focus;                // 0 — светит на ходу, 1 — всматривается

        private static float LightLength => MathHelper.Lerp(SwimLength, PeerLength, _focus);
        private static float LightHalf => MathHelper.Lerp(MathHelper.Lerp(SwimHalf, PeerHalf, _focus), SquintHalf, _squint);

        private static void ResetLight()
        {
            _light = 0f;
            _gaze = 0f;
            _exposure = 0f;
            _alarm = 0f;
            _focus = 0f;
            _behind = false;
            Array.Clear(_reach);
            Array.Clear(_shownReach);
        }

        private static float HeadingAngle
        {
            get
            {
                Vector2 flat = Apparent(_head + _heading * 40f) - Apparent(_head);
                return flat.LengthSquared() > 0.01f ? flat.ToRotation() : _dir > 0f ? 0f : MathHelper.Pi;
            }
        }

        private static void UpdateLight(Player player)
        {
            bool staring = _stage == Stage.Search && Stares || _stage is Stage.Notice or Stage.Lunge;
            _focus = MathHelper.Lerp(_focus, staring ? 1f : 0f, FocusEase);
            TurnGaze(player);
            _eye = EyeWorld();

            bool on = _stage is Stage.Search or Stage.Notice or Stage.Lunge && !player.dead;
            Point cell = _eye.ToTileCoordinates();
            bool overShip = InRefuge(cell.X, cell.Y);
            // Заплыл за корабль или вышел из-за него: свет сперва гаснет, потом загорается по другую сторону
            if (_stage is not (Stage.Notice or Stage.Lunge))
            {
                bool behind = !BelowPort && _head.Z >= ShipDepth && (overShip || _head.Z >= LightDepth);
                if (behind != _behind)
                {
                    if (_light <= 0f)
                        _behind = behind;
                    else
                        on = false;
                }
            }
            if (_head.Z >= (_behind ? BehindDepth : LightDepth))
                on = false;
            // Глаза за скалой — и свет за скалой
            if (_behind ? RockAt(cell.X, cell.Y) : SightVision.BlocksSight(cell.X, cell.Y) || overShip && !_reaching)
                on = false;
            if (Dimmed)
                on = false;
            _light = on ? Math.Min(_light + LightKindle, 1f) : Math.Max(_light - 0.08f, 0f);
            _ember = _stage == Stage.Sleep ? MathHelper.Lerp(_ember, SightVision.BlocksSight(cell.X, cell.Y) ? 0f : SleepGlint, 0.08f)
                : Dimmed ? Math.Min(_ember + EmberGain, 1f) : Math.Max(_ember - EmberFade, 0f);

            for (int i = 0; i < Rays; i++)
            {
                _reach[i] = _light > 0f ? Cast(RayAngle(i)) : 0f;
                _shownReach[i] = MathHelper.Lerp(_shownReach[i], _reach[i], _reach[i] < _shownReach[i] ? 0.6f : 0.35f);
            }

            bool seen = on && _light > KillLight && _calm == 0 && Lights(player);
            _exposure = _stage is Stage.Notice or Stage.Lunge ? 1f
                : seen ? Math.Min(_exposure + (1f + _noise) / ExposureTicks, 1f) : Math.Max(_exposure - 1f / ForgiveTicks, 0f);
            RememberGlimpse(player, seen);

            // Вода и блоки в луче чуть светлеют: видно, обо что он упёрся
            if (_light > 0.05f)
            {
                Vector3 color = Vector3.Lerp(SeekColor, FoundColor, _alarm) * (0.55f * _light);
                for (int i = 5; i < Rays; i += _behind ? 6 : 13)
                {
                    Vector2 direction = RayAngle(i).ToRotationVector2();
                    for (float at = 24f; at <= _reach[i] + 12f; at += _behind ? 24f : 56f)
                    {
                        Vector2 p = _eye + direction * at;
                        if (_behind && !HoleAt(p))
                            continue;
                        Vector3 c = color * ((_behind ? HoleLight / 0.55f : 1f) * (1f - 0.6f * at / LightLength));
                        Lighting.AddLight(p, c.X, c.Y, c.Z);
                    }
                }
            }
        }

        private static float RayAngle(int i) => _gaze + MathHelper.Lerp(-LightHalf, LightHalf, i / (Rays - 1f));

        private static float Cast(float angle)
        {
            Vector2 direction = angle.ToRotationVector2();
            float length = LightLength;
            for (float at = RayStep; at < length; at += RayStep)
            {
                Vector2 p = _eye + direction * at;
                int x = (int)(p.X / 16f), y = (int)(p.Y / 16f);
                if (p.Y < _surfaceY || (_behind ? RockAt(x, y) : SightVision.BlocksSight(x, y)))
                    return at;
            }
            return length;
        }

        // На ходу водит светом вверх-вниз, замерев — переводит рывками с места на место; на шум поворачивает к игроку, но не быстрее, чем может
        private static void TurnGaze(Player player)
        {
            float course = HeadingAngle;
            float sweep = 0.50f * MathF.Sin(_age * 0.034f) + 0.14f * MathF.Sin(_age * 0.093f);
            float want = course + sweep * _dir;
            float turn = GazeTurn;
            if (_stage == Stage.Search && _spotsLeft > 0)
            {
                bool peering = _peer > 0;
                float toSuspect = ((peering ? _lookAt : _suspect) - _eye).ToRotation();
                want += MathHelper.WrapAngle(toSuspect - want) * (peering ? 1f : 0.4f);
                if (peering)
                    turn = PeerGazeTurn;
            }

            bool minded = _stage == Stage.Search && MindGaze(player, course, ref want, ref turn);

            Vector2 to = player.Center - _eye;
            float distance = to.Length();
            if (_stage is Stage.Notice or Stage.Lunge)
            {
                want = to.ToRotation();
                turn = 0.2f;
            }
            else if (!minded && _stage == Stage.Search && _calm == 0 && distance < HearPx && !Sheltered(player))
            {
                float pull = MathHelper.Clamp(0.06f * Math.Min(_pass, LastPass) + 0.8f * _noise + 0.25f * _exposure, 0f, 1f);
                want += MathHelper.WrapAngle(to.ToRotation() - want) * pull;
            }

            float limit = _stage is Stage.Notice or Stage.Lunge ? MathHelper.Pi : GazeReach;
            want = course + MathHelper.Clamp(MathHelper.WrapAngle(want - course), -limit, limit);
            float delta = MathHelper.WrapAngle(want - _gaze);
            // Только что всплыло из-за края — глаза сразу по курсу
            _gaze = _light <= 0f && _ember <= 0f && _stage != Stage.Notice ? want : MathHelper.WrapAngle(_gaze + MathHelper.Clamp(delta, -turn, turn));
        }

        private const int BodyPoints = 5;

        private static Vector2 BodyPoint(Player player, int i)
        {
            Rectangle box = player.Hitbox;
            return i == 4 ? player.Center
                : new Vector2((i & 1) == 0 ? box.Left + 4 : box.Right - 4, i < 2 ? box.Top + 6 : box.Bottom - 6);
        }

        // Из-за корабля свет держит только скала: сам корабль — ближе
        private static bool RockAt(int x, int y) => SightVision.BlocksSight(x, y) && !InRefuge(x, y);

        // Клетка, сквозь которую видно толщу за кораблём: ни блока, ни глухой стены
        private static bool HoleAt(Vector2 at)
        {
            int x = (int)(at.X / 16f), y = (int)(at.Y / 16f);
            if (!WorldGen.InWorld(x, y) || SightVision.BlocksSight(x, y))
                return false;
            int wall = Main.tile[x, y].WallType;
            return wall == WallID.None || Main.wallLight[wall];
        }

        private static bool OpenTo(Vector2 at) => _behind ? HoleAt(at) : SeesThrough(_eye, at);

        // Укрыт кораблём: он внутри, и между ним и глазом — обшивка или стена. У пробоины корабль не прячет
        private static bool Sheltered(Player player)
        {
            if (player.GetModPlayer<RagCloakPlayer>().Hidden)
                return true;
            if (!InRefuge(player.Center))
                return false;
            int open = 0;
            for (int i = 0; i < BodyPoints; i++)
                if (OpenTo(BodyPoint(player, i)))
                    open++;
            return open < 2;
        }

        // Хотя бы две точки тела в свету: край рукава не выдаёт
        private static bool Lights(Player player)
        {
            if (player.GetModPlayer<RagCloakPlayer>().Hidden)      // лоза и лоза
                return false;
            int lit = 0;
            for (int i = 0; i < BodyPoints; i++)
            {
                Vector2 p = BodyPoint(player, i), d = p - _eye;
                if (_behind && !HoleAt(p))
                    continue;
                float off = MathHelper.WrapAngle(d.ToRotation() - _gaze) / LightHalf;
                if (Math.Abs(off) > 1f)
                    continue;
                float ray = (off * 0.5f + 0.5f) * (Rays - 1);
                int k = Math.Min((int)ray, Rays - 2);
                if (d.Length() < Math.Min(_reach[k], _reach[k + 1]) + 2f)
                    lit++;
            }
            return lit >= 2;
        }

        #region Рисунок

        private struct LightVertex : IVertexType
        {
            public Vector2 Position;    // px экрана
            public Vector2 Offset;      // px мира от глаза

            public static readonly VertexDeclaration Declaration = new(
                new VertexElement(0, VertexElementFormat.Vector2, VertexElementUsage.Position, 0),
                new VertexElement(8, VertexElementFormat.Vector2, VertexElementUsage.TextureCoordinate, 0));

            readonly VertexDeclaration IVertexType.VertexDeclaration => Declaration;
        }

        private static LightVertex[] _lightVertices = new LightVertex[(Rays - 1) * 3];

        // Поверх мира и воды, под интерфейсом. Батч здесь закрыт
        private static void DrawLight(GraphicsDevice device)
        {
            if (_light <= 0.01f)
                return;

            // Не ровная лампа: подрагивает, а разгораясь — мигает
            float flicker = 0.92f + 0.08f * MathF.Sin(_age * 0.9f) * MathF.Sin(_age * 0.23f);
            if (_light < 1f && _mood != Mood.Relax)
                flicker *= 0.55f + 0.45f * MathF.Sin(_age * 1.7f);

            DrawCone(device, _eye, _gaze, LightHalf, LightLength, _shownReach, Vector3.Lerp(SeekColor, FoundColor, _alarm),
                _light * flicker * (1f + 0.5f * _alarm) * (_behind ? BehindGain : 1f));
        }

        // Конус света из точки eye: reach — докуда дошёл каждый луч, от края до края. Тем же светит «Дурной глаз»
        // (EvilEyeHoldout). Батч закрыт
        internal static void DrawCone(GraphicsDevice device, Vector2 eyeWorld, float gaze, float half, float length,
            float[] reach, Vector3 color, float gain)
        {
            if (_lightEffect?.IsLoaded != true)
                return;
            int rays = reach.Length;
            if (_lightVertices.Length < (rays - 1) * 3)
                _lightVertices = new LightVertex[(rays - 1) * 3];
            Vector2 eye = eyeWorld - Main.screenPosition;
            Vector2 Edge(int i) => (gaze + MathHelper.Lerp(-half, half, i / (rays - 1f))).ToRotationVector2() * reach[i];
            int n = 0;
            for (int i = 0; i < rays - 1; i++)
            {
                Vector2 a = Edge(i), b = Edge(i + 1);
                _lightVertices[n++] = new LightVertex { Position = eye, Offset = Vector2.Zero };
                _lightVertices[n++] = new LightVertex { Position = eye + a, Offset = a };
                _lightVertices[n++] = new LightVertex { Position = eye + b, Offset = b };
            }

            Viewport view = device.Viewport;
            Effect effect = _lightEffect.Value;
            EffectParameterCollection parameters = effect.Parameters;
            parameters["uMatrix"]?.SetValue(Main.Transform * Matrix.CreateOrthographicOffCenter(0, view.Width, view.Height, 0, -1, 1));
            parameters["uGaze"]?.SetValue(gaze.ToRotationVector2());
            parameters["uHalf"]?.SetValue(half);
            parameters["uLength"]?.SetValue(length);
            parameters["uEyeGrid"]?.SetValue(new Vector2(eyeWorld.X % 2f, eyeWorld.Y % 2f));
            parameters["uEyeNoise"]?.SetValue(new Vector2(eyeWorld.X % 4096f, eyeWorld.Y % 4096f));
            parameters["uTime"]?.SetValue(Main.GlobalTimeWrappedHourly);
            parameters["uColor"]?.SetValue(color);
            parameters["uGain"]?.SetValue(gain);
            BindNoise(device);
            device.BlendState = BlendState.AlphaBlend;
            device.DepthStencilState = DepthStencilState.None;
            device.RasterizerState = RasterizerState.CullNone;
            effect.CurrentTechnique.Passes[0].Apply();
            device.DrawUserPrimitives(PrimitiveType.TriangleList, _lightVertices, 0, n / 3, LightVertex.Declaration);
        }

        // Глаз в глубине: мутный ореол и короткий луч вперёд. Рисуется в толще, под стенами и блоками
        private static void DrawFarEye(SpriteBatch sb)
        {
            float far = MathHelper.Clamp((_head.Z - LightDepth * 0.6f) / 200f, 0f, 1f) * (1f - _light) * (1f - _ember);
            if (_blind)
                return;
            float vis = VisAt(_head) * far;
            if (vis < 0.02f)
                return;
            Texture2D glow = SoAVfx.SoftGlow;
            Vector2 at = _eye - Main.screenPosition;
            Color color = new Color(SeekColor) { A = 0 };
            float scale = ScaleAt(_head), pulse = 0.85f + 0.15f * MathF.Sin(_age * 0.07f);
            sb.Draw(glow, at, null, color * (0.5f * vis * pulse), 0f, glow.Size() / 2f, 230f * scale / glow.Width, SpriteEffects.None, 0f);
            sb.Draw(glow, at, null, color * (1.1f * vis * pulse), 0f, glow.Size() / 2f, 70f * scale / glow.Width, SpriteEffects.None, 0f);
            Vector2 ahead = at + _gaze.ToRotationVector2() * (190f * scale);
            sb.Draw(glow, ahead, null, color * (0.30f * vis * pulse), _gaze, glow.Size() / 2f,
                new Vector2(520f, 110f) * scale / glow.Width, SpriteEffects.None, 0f);
        }

        private static void DrawEmber(SpriteBatch sb)
        {
            if (_ember <= 0.01f)
                return;
            Texture2D glow = SoAVfx.SoftGlow;
            Vector2 at = _eye - Main.screenPosition;
            float breath = 1f - EmberBreath + EmberBreath * MathF.Sin(_age * EmberBreathRate);
            float scale = ScaleAt(_head) / glow.Width;
            Color color = new Color(EmberColor) { A = 0 };
            sb.Draw(glow, at, null, color * (EmberHaloGain * _ember * breath), 0f, glow.Size() / 2f, EmberHaloPx * scale, SpriteEffects.None, 0f);
            sb.Draw(glow, at, null, color * (EmberCoreGain * _ember * breath), 0f, glow.Size() / 2f, EmberCorePx * scale, SpriteEffects.None, 0f);
        }

        // Сам глаз: ослепительная точка с ореолом. Батч открыт
        private static void DrawEyeFlare(SpriteBatch sb)
        {
            DrawEmber(sb);
            if (_light <= 0.01f)
                return;
            Texture2D glow = SoAVfx.SoftGlow;
            Vector2 at = _eye - Main.screenPosition;
            Color color = new Color(Vector3.Lerp(SeekColor, FoundColor, _alarm)) { A = 0 };
            float beat = 1f + 0.08f * MathF.Sin(_age * 0.37f);
            float scale = ScaleAt(_head);
            sb.Draw(glow, at, null, color * (0.55f * _light), 0f, glow.Size() / 2f, 190f * scale * beat / glow.Width, SpriteEffects.None, 0f);
            sb.Draw(glow, at, null, color * (0.9f * _light), 0f, glow.Size() / 2f, 64f * scale * beat / glow.Width, SpriteEffects.None, 0f);
            sb.Draw(glow, at, null, new Color(255, 255, 255, 0) * _light, 0f, glow.Size() / 2f, 26f * scale / glow.Width, SpriteEffects.None, 0f);
        }

        #endregion
    }
}
