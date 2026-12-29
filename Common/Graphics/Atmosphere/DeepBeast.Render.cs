using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.GameContent;
using Terraria.ModLoader;
using Terraria.UI;

namespace SoADev.Common.Graphics.Atmosphere
{
    // Рисунок чудовища. Тело каждый кадр строится заново: осевая линия идёт по следу головы,
    // по ней бежит волна, к ней крепятся гребень, три пары ласт, огни вдоль бока и обломки
    // гарпунов в спине. Всё — в трёх измерениях и только потом на экран, поэтому на повороте
    // ласты раскрываются, а хвост оказывается далеко позади. Голова — спрайт из четырёх слоёв на
    // одном холсте (DeepBeastHead*.png, исходник Docs/art_sources/DeepBeastHead.aseprite): череп,
    // челюсть на шарнире, нутро пасти и свечение.
    // Всё рисуется в цели вполразмера (On_Main.CheckMonoliths, камера уже обновлена). В толщу их
    // кладёт OceanBackdrop — только там, где за кадром вода (Draw). При броске то, что вышло
    // к игроку, рисуется ещё раз поверх мира и воды (DrawFront), там же — свет из глаз
    public sealed partial class DeepBeast
    {
        private const int Pixel = 2;                    // арт-пиксель
        private const int TargetPadding = 4;

        private const int Rings = 120;                  // сечений тела
        private const float WaveSpeed = 0.040f;         // волна тела на ходу поиска: ~2.6 с
        private const float WaveLength = 1080f;
        private const float WaveTail = 88f;             // размах у хвоста, px; у головы — ноль
        private const float FrontNear = 70f, FrontFar = 230f;   // ближе — поверх мира, дальше — в толще

        private const float KindTube = 0f, KindBall = 1f, KindWeb = 2f, KindLight = 3f;

        // Голова: точки холста спрайта, арт-пиксели. Смотрит вправо
        private static readonly Vector2 NeckPivot = new(44f, 48f);      // здесь крепится к телу
        private static readonly Vector2 JawHinge = new(60f, 55f);
        private static readonly Vector2 EyeSpot = new(81.5f, 35.5f);
        private const float HeadLength = 208f;          // от шеи до кончика морды, px
        private const float JawOpen = 0.92f;            // на столько распахивается, рад
        private const float TongueFollow = 0.72f;       // доля поворота челюсти: в открытой пасти язык приподнят над ней
        private const float TongueSway = 0.06f;         // шевелится, рад

        // Огни
        private const float LightSpacing = 44f;
        private const float WaterLight = 0.09f;
        private const int PulseTicks = 330;             // волна света проходит от головы к хвосту
        private static readonly Vector3 GlowColor = new(0.42f, 0.90f, 1.00f);
        private const float GlowDay = 1.2f, GlowDark = 3.2f;

        private struct MeshVertex : IVertexType
        {
            public Vector2 Position;
            public Vector4 A;
            public Vector4 B;
            public float Front;

            public static readonly VertexDeclaration Declaration = new(
                new VertexElement(0, VertexElementFormat.Vector2, VertexElementUsage.Position, 0),
                new VertexElement(8, VertexElementFormat.Vector4, VertexElementUsage.TextureCoordinate, 0),
                new VertexElement(24, VertexElementFormat.Vector4, VertexElementUsage.TextureCoordinate, 1),
                new VertexElement(40, VertexElementFormat.Single, VertexElementUsage.TextureCoordinate, 2));

            readonly VertexDeclaration IVertexType.VertexDeclaration => Declaration;
        }

        private static readonly BlendState MaxBlend = new()
        {
            ColorSourceBlend = Blend.One,
            ColorDestinationBlend = Blend.One,
            ColorBlendFunction = BlendFunction.Max,
            AlphaSourceBlend = Blend.One,
            AlphaDestinationBlend = Blend.One,
            AlphaBlendFunction = BlendFunction.Max,
        };

        private static Asset<Effect> _meshEffect, _effect, _lightEffect;
        private static Asset<Texture2D> _skull, _jawbone, _mouth, _tongue, _headGlow;
        private static RenderTarget2D _target, _frontTarget, _headTarget;
        private static Vector2 _origin;                 // точка мира в пикселе (0, 0) целей
        private static bool _drawn;                     // цели этого кадра готовы
        private static bool _frontDrawn;
        private static bool _framed;                    // в этом кадре цели уже обновлены
        private static bool _broken;

        private static MeshVertex[] _vertices = new MeshVertex[4096];
        private static int _vertexCount;
        private static short[] _indices = new short[8192];
        private static int _indexCount;

        private static readonly Vector3[] _ring = new Vector3[Rings + 1];       // осевая линия
        private static readonly Vector3[] _forward = new Vector3[Rings + 1];    // к голове
        private static readonly Vector3[] _up = new Vector3[Rings + 1];         // к спине
        private static readonly Vector3[] _side = new Vector3[Rings + 1];

        // Водные клетки кадра, за которыми нарисована толща (px мира): тело видно только в них
        private static readonly List<(Rectangle Area, Color Murk)> _windows = new();

        public override void Load()
        {
            LoadBite();
            if (Main.dedServ)
                return;
            _effect = Mod.Assets.Request<Effect>("Assets/Effects/DeepBeast");
            _meshEffect = Mod.Assets.Request<Effect>("Assets/Effects/DeepBeastMesh");
            _lightEffect = Mod.Assets.Request<Effect>("Assets/Effects/DeepBeastLight");
            _skull = Mod.Assets.Request<Texture2D>("Assets/Textures/Ambience/DeepBeastHead");
            _jawbone = Mod.Assets.Request<Texture2D>("Assets/Textures/Ambience/DeepBeastHead_Jaw");
            _mouth = Mod.Assets.Request<Texture2D>("Assets/Textures/Ambience/DeepBeastHead_Mouth");
            _tongue = Mod.Assets.Request<Texture2D>("Assets/Textures/Ambience/DeepBeastHead_Tongue");
            _headGlow = Mod.Assets.Request<Texture2D>("Assets/Textures/Ambience/DeepBeastHead_Glow");
            On_Main.CheckMonoliths += RenderBeforeFrame;
            On_Main.DoDraw_WallsAndBlacks += DrawOverWalls;
            On_Main.DrawInfernoRings += DrawOverWorld;
            On_Main.DrawInfernoRings += DrawPhantomJaws;
        }

        public override void Unload()
        {
            RenderTarget2D[] targets = { _target, _frontTarget, _headTarget, _phantomBody, _phantomHead, _phantomJaws };
            _target = _frontTarget = _headTarget = _phantomBody = _phantomHead = _phantomJaws = null;
            _effect = _meshEffect = _lightEffect = null;
            _skull = _jawbone = _mouth = _tongue = _headGlow = null;
            Main.QueueMainThreadAction(() =>
            {
                foreach (RenderTarget2D target in targets)
                    target?.Dispose();
            });
        }

        private static bool Loaded => _effect.IsLoaded && _meshEffect.IsLoaded && _lightEffect.IsLoaded
            && _skull.IsLoaded && _jawbone.IsLoaded && _mouth.IsLoaded && _tongue.IsLoaded && _headGlow.IsLoaded;

        #region Цели

        // Лес рисует змея в логове внутри своего кадра (DrawInForest), и чей хук отработает раньше, не важно:
        // кто первый попросит, тот и рисует
        private static void RenderBeforeFrame(On_Main.orig_CheckMonoliths orig)
        {
            _framed = false;
            orig();
            RenderFrame();
        }

        internal static void RenderFrame()
        {
            if (_framed)
                return;
            _framed = true;
            _inForest = false;
            _drawn = false;
            _frontDrawn = false;
            _phantomsDrawn = false;
            if (_broken || Main.gameMenu || !Loaded)
                return;
            bool hunts = _active && !Hidden;
            if (!hunts && !AnyPhantoms())
                return;

            GraphicsDevice device = Main.graphics.GraphicsDevice;
            RenderTargetBinding[] previous = device.GetRenderTargets();
            BlendState blend = device.BlendState;
            DepthStencilState depth = device.DepthStencilState;
            RasterizerState rasterizer = device.RasterizerState;
            try
            {
                int width = Main.screenWidth / Pixel + TargetPadding * 2 + 2;
                int height = Main.screenHeight / Pixel + TargetPadding * 2 + 2;

                // Цели стоят на сетке арт-пикселей мира: при движении камеры рисунок не мерцает
                Vector2 corner = Main.screenPosition - new Vector2(TargetPadding * Pixel);
                _origin = new Vector2(MathF.Floor(corner.X / Pixel) * Pixel, MathF.Floor(corner.Y / Pixel) * Pixel);

                RenderPhantoms(device, width, height);
                if (hunts)
                    BuildMesh();
                if (hunts && _indexCount > 0)
                {
                    RenderMesh(device, ref _target, width, height, front: false);
                    if (_emerge > 0f && _nearest < FrontFar)
                    {
                        RenderMesh(device, ref _frontTarget, width, height, front: true);
                        _frontDrawn = true;
                    }
                    RenderHead(device, ref _headTarget, width, height);
                    _drawn = true;
                }
            }
            catch (Exception exception)
            {
                // Сломалось — чудовища просто нет, в лог один раз
                _broken = true;
                _active = false;
                ModContent.GetInstance<DeepBeast>().Mod.Logger.Warn("Deep beast render failed: " + exception);
            }
            finally
            {
                device.BlendState = blend;
                device.DepthStencilState = depth;
                device.RasterizerState = rasterizer;
                if (previous.Length > 0)
                    device.SetRenderTargets(previous);
                else
                    device.SetRenderTarget(null);
            }
        }

        private static void SetTarget(GraphicsDevice device, ref RenderTarget2D target, int width, int height, bool clear = true)
        {
            if (target == null || target.IsDisposed || target.Width != width || target.Height != height)
            {
                target?.Dispose();
                target = new RenderTarget2D(device, width, height, false, SurfaceFormat.Color, DepthFormat.None, 0,
                    RenderTargetUsage.PreserveContents);
            }
            device.SetRenderTarget(target);
            if (clear)
                device.Clear(Color.Transparent);
        }

        private static void RenderMesh(GraphicsDevice device, ref RenderTarget2D target, int width, int height, bool front, bool clear = true)
        {
            SetTarget(device, ref target, width, height, clear);
            device.BlendState = MaxBlend;
            device.DepthStencilState = DepthStencilState.None;
            device.RasterizerState = RasterizerState.CullNone;
            Effect effect = _meshEffect.Value;
            effect.Parameters["uMatrix"]?.SetValue(Matrix.CreateOrthographicOffCenter(0, width, height, 0, -1, 1));
            effect.Parameters["uFront"]?.SetValue(front ? 1f : 0f);
            BindNoise(device);
            effect.CurrentTechnique.Passes[0].Apply();
            device.DrawUserIndexedPrimitives(PrimitiveType.TriangleList, _vertices, 0, _vertexCount,
                _indices, 0, _indexCount / 3, MeshVertex.Declaration);
        }

        // jawsOnly — без нутра пасти и с прозрачностью show: накрывает добычу, которая видна между челюстями
        private static void RenderHead(GraphicsDevice device, ref RenderTarget2D target, int width, int height,
            bool clear = true, bool jawsOnly = false, float show = 1f)
        {
            SetTarget(device, ref target, width, height, clear);
            HeadPose pose = PoseHead();
            Vector2 joint = (pose.Joint - _origin) / Pixel;
            Vector2 scale = pose.Scale;
            SpriteEffects flip = pose.Flip < 0f ? SpriteEffects.FlipVertically : SpriteEffects.None;

            // Цвет толщи на голове: у поверхности синий свет сверху, в глубине почти чернота, но контур угадывается
            Vector3 murk = OceanBackdrop.MurkColor(pose.Joint.Y);
            float near = FrontWeight(_head);
            Vector3 light = Vector3.Max(murk * 1.5f + new Vector3(murk.Z * 0.35f), HeadFloor);
            Vector3 glare = Vector3.Lerp(HeadLit, HeadLit * new Vector3(1.35f, 0.62f, 0.62f), _alarm);
            light = Vector3.Max(light, glare * _light);
            if (_lair)
                light *= LairHeadGain;
            light = Vector3.Lerp(light, Vector3.One, 0.45f * near);
            var tint = new Color(Vector3.Min(light, Vector3.One));

            float open = pose.Flip * _jaw * JawOpen;
            Vector2 hinge = joint + Turned(JawHinge - NeckPivot, pose);

            SpriteBatch sb = Main.spriteBatch;
            sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp, DepthStencilState.None, RasterizerState.CullNone);
            void Part(Texture2D texture, Vector2 at, Vector2 pivot, float turn, Vector2 size, Color color)
            {
                var origin = new Vector2(pivot.X, pose.Flip < 0f ? texture.Height / 2f - pivot.Y : pivot.Y);
                // В файле арт-пиксель — 2x2, как у всех спрайтов мода
                sb.Draw(texture, at, null, color * show, pose.Angle + turn, origin * 2f, size / 2f, flip, 0f);
            }
            if (!jawsOnly)
            {
                Part(_mouth.Value, hinge, JawHinge, open * 0.5f, scale * new Vector2(1f, MathHelper.Clamp(_jaw * 1.15f, 0f, 1f)), tint);
                float sway = pose.Flip * _jaw * TongueSway * MathF.Sin(_age * 0.13f);
                Part(_tongue.Value, hinge, JawHinge, open * TongueFollow + sway, scale, tint);
            }
            Part(_jawbone.Value, hinge, JawHinge, open, scale, tint);
            Part(_skull.Value, joint, NeckPivot, 0f, scale, tint);
            float glow = (0.75f + 0.25f * MathF.Sin(_age * 0.05f)) * (_blind ? BlindGlow : 1f) * MathHelper.Lerp(1f, EmberHeadGlow, _ember)
                * MathHelper.Lerp(1f, ShutEyeGlow, _shut);
            Part(_headGlow.Value, joint, NeckPivot, 0f, scale, Color.Lerp(new Color(new Vector3(0.9f, 1f, 0.7f) * glow), new Color(255, 70, 50), _alarm));
            sb.End();
        }

        // Голова с закрытой пастью одной картинкой: иконка моба (TideBeast)
        internal static void DrawIcon(SpriteBatch sb, Vector2 center, float scale)
        {
            foreach (Asset<Texture2D> layer in new[] { _mouth, _tongue, _jawbone, _skull, _headGlow })
                sb.Draw(layer.Value, center, null, Color.White, 0f, layer.Size() / 2f, scale, SpriteEffects.None, 0f);
        }

        private static void BindNoise(GraphicsDevice device)
        {
            device.Textures[1] = SoAVfx.Noise;
            device.SamplerStates[1] = SamplerState.LinearWrap;
        }

        // Нужны ли OceanBackdrop окна в толщу в этом кадре
        internal static bool WantsWindows => _drawn && !_lair;

        internal static void AddWindow(Rectangle worldArea, Color murk)
        {
            _windows.Add((worldArea, murk));
        }

        // Зовёт OceanBackdrop вне Begin/End, сразу после толщи
        internal static void Draw(SpriteBatch sb, RasterizerState rasterizer)
        {
            if (!WantsWindows || _windows.Count == 0)
            {
                _windows.Clear();
                return;
            }

            Effect effect = SetComposite(_target, veil: 1f, headVis: MathHelper.Lerp(VisAt(_head), 1f, 0.6f * _light));
            void Windows(RenderTarget2D target)
            {
                foreach ((Rectangle area, Color murk) in _windows)
                {
                    var source = new Rectangle((int)(area.X - _origin.X) / Pixel, (int)(area.Y - _origin.Y) / Pixel,
                        area.Width / Pixel, area.Height / Pixel);
                    var screen = new Rectangle((int)(area.X - Main.screenPosition.X), (int)(area.Y - Main.screenPosition.Y),
                        area.Width, area.Height);
                    sb.Draw(target, screen, source, murk);
                }
            }

            // Immediate: два прохода одного эффекта подряд, каждый — своей целью
            sb.Begin(SpriteSortMode.Immediate, BlendState.AlphaBlend, SamplerState.PointClamp, DepthStencilState.None,
                rasterizer, null, Main.Transform);
            effect.CurrentTechnique.Passes["CompositePass"].Apply();
            Windows(_target);
            effect.CurrentTechnique.Passes["HeadPass"].Apply();
            Windows(_headTarget);
            sb.End();
            _windows.Clear();

            // Вдали свет до игрока не достаёт, но глаза горят сквозь муть: их видно раньше всего остального
            sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp, DepthStencilState.None,
                rasterizer, null, Main.Transform);
            DrawFarEye(sb);
            if (BehindWorld)
                DrawEyeFlare(sb);
            sb.End();
            if (_behind)
                DrawLight(Main.graphics.GraphicsDevice);
        }

        // Светит из-за корабля и ещё не бросился: глаза рисуются в толще, под стенами
        private static bool BehindWorld => _behind && _emerge <= 0f;

        private static Effect SetComposite(RenderTarget2D target, float veil, float headVis)
        {
            Effect effect = _effect.Value;
            EffectParameterCollection parameters = effect.Parameters;
            parameters["uTime"]?.SetValue(Main.GlobalTimeWrappedHourly);
            parameters["uWorldOrigin"]?.SetValue(_origin);
            parameters["uWorldSize"]?.SetValue(new Vector2(target.Width, target.Height) * Pixel);
            parameters["uVeil"]?.SetValue(veil);
            parameters["uHeadVis"]?.SetValue(headVis);
            parameters["uGlowColor"]?.SetValue(GlowColor);
            // Днём у поверхности огни едва тлеют, ночью и в глубине — видны издалека
            float sky = Main.ColorOfTheSkies.ToVector3().Length() / 1.732f;
            parameters["uGlow"]?.SetValue(_lair ? GlowDark * LairGlow : MathHelper.Lerp(GlowDark, GlowDay, sky));
            BindNoise(Main.graphics.GraphicsDevice);
            return effect;
        }

        // Поверх мира, игрока и воды: свет из глаз и то, что уже вышло из толщи. Ванильный батч открыт
        private static void DrawOverWorld(On_Main.orig_DrawInfernoRings orig, Main self)
        {
            orig(self);
            if (!_active || _broken || Main.gameMenu || Hidden || !Loaded || !_frontDrawn && _light <= 0.01f && _ember <= 0.01f && _shown <= 0f && _stage != Stage.Choke)
                return;

            SpriteBatch sb = Main.spriteBatch;
            GraphicsDevice device = Main.graphics.GraphicsDevice;
            sb.End();
            if (!_behind)
                DrawLight(device);
            DrawSpat(sb);

            if (_frontDrawn)
            {
                Effect effect = SetComposite(_target, veil: 0f, headVis: FrontWeight(_head));
                var murk = new Color(OceanBackdrop.MurkColor(Apparent(_head).Y));
                Vector2 at = _origin - Main.screenPosition;
                sb.Begin(SpriteSortMode.Immediate, BlendState.AlphaBlend, SamplerState.PointClamp, DepthStencilState.None,
                    RasterizerState.CullNone, null, Main.Transform);
                effect.CurrentTechnique.Passes["CompositePass"].Apply();
                sb.Draw(_frontTarget, at, null, murk, 0f, Vector2.Zero, Pixel, SpriteEffects.None, 0f);
                effect.CurrentTechnique.Passes["HeadPass"].Apply();
                sb.Draw(_headTarget, at, null, murk, 0f, Vector2.Zero, Pixel, SpriteEffects.None, 0f);
                sb.End();
            }

            sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, Main.DefaultSamplerState, DepthStencilState.None,
                Main.Rasterizer, null, Main.Transform);
            if (!BehindWorld)
                DrawEyeFlare(sb);
            DrawChoke(sb);
        }

        // Темнота пасти: закрывает мир, но не надпись о смерти
        public override void ModifyInterfaceLayers(List<GameInterfaceLayer> layers)
        {
            if (_black <= 0f)
                return;
            layers.Insert(0, new LegacyGameInterfaceLayer("SoADev: Deep Beast Swallow", () =>
            {
                Main.spriteBatch.Draw(TextureAssets.MagicPixel.Value, new Rectangle(0, 0, Main.screenWidth, Main.screenHeight),
                    Color.Black * MathHelper.SmoothStep(0f, 1f, _black));
                return true;
            }, InterfaceScaleType.None));
        }

        #endregion

        #region Голова

        private static readonly Vector3 HeadFloor = new(0.22f, 0.30f, 0.46f);
        private static readonly Vector3 HeadLit = new(0.62f, 0.72f, 0.72f);     // в отсвете собственных глаз

        private struct HeadPose
        {
            public Vector2 Joint;       // px мира
            public float Angle;
            public Vector2 Scale;       // арт-пиксель спрайта в пикселях цели
            public float Flip;          // -1 — смотрит влево
        }

        private static float _headTilt;         // голова довёрнута за взглядом, рад
        private static float _headFlip = 1f;

        private static HeadPose PoseHead()
        {
            float course = HeadingAngle;
            float scale = ScaleAt(_head);
            // Плывёт к зрителю или от него — голова укорачивается
            float flat = new Vector2(_heading.X, _heading.Y).Length();
            return new HeadPose
            {
                Joint = Apparent(_head),
                Angle = course + _headTilt,
                Scale = new Vector2(scale * Math.Max(flat, 0.62f), scale),
                Flip = _headFlip,
            };
        }

        private static void TurnHead()
        {
            if (Dimmed)
                return;
            float course = HeadingAngle;
            float side = MathF.Cos(course);
            if (Math.Abs(side) > 0.12f)
                _headFlip = Math.Sign(side);
            float want = _light > 0f ? MathHelper.Clamp(MathHelper.WrapAngle(_gaze - course) * 0.55f, -0.55f, 0.55f) : 0f;
            _headTilt = MathHelper.Lerp(_headTilt, want, 0.12f);
        }

        // Точка холста относительно шеи — в пикселях цели, с поворотом головы
        private static Vector2 Turned(Vector2 art, in HeadPose pose)
            => new Vector2(art.X * pose.Scale.X, art.Y * pose.Scale.Y * pose.Flip).RotatedBy(pose.Angle);

        private static Vector2 EyeWorld()
        {
            TurnHead();
            HeadPose pose = PoseHead();
            return pose.Joint + Turned(EyeSpot - NeckPivot, pose) * Pixel;
        }

        #endregion

        #region Тело

        // Толщина вдоль тела: шея, грудь, долгий хвост плетью
        private static float Girth(float t)
        {
            float neck = MathHelper.SmoothStep(0.60f, 1f, MathHelper.Clamp((t - 0.015f) / 0.17f, 0f, 1f));
            float tail = 1f - MathHelper.SmoothStep(0f, 1f, MathHelper.Clamp((t - 0.24f) / 0.80f, 0f, 1f));
            float lumps = 1f + 0.035f * MathF.Sin(t * 61f) + 0.02f * MathF.Sin(t * 143f + 1f);
            return BodyRadius * Math.Max(neck * (0.08f + 0.92f * tail), 0.05f) * lumps;
        }

        private static float Hash(int n)
        {
            float s = MathF.Sin(n * 127.1f + 11.7f) * 43758.547f;
            return s - MathF.Floor(s);
        }

        private static Vector3 SafeUnit(Vector3 v, Vector3 fallback)
        {
            float length = v.Length();
            return length > 1e-4f ? v / length : fallback;
        }

        private static void BuildMesh()
        {
            _vertexCount = 0;
            _indexCount = 0;
            _nearest = float.MaxValue;
            _limbDepth = null;
            BuildSpine();
            BuildTubeBody();
            BuildFins();
            BuildNape();
            BuildHarpoons();
            BuildLights();
        }

        private static void BuildSpine()
        {
            const float step = BodyLength / Rings;
            for (int i = 0; i <= Rings; i++)
            {
                float t = i / (float)Rings;
                Vector3 center = PathPoint(_traveled - i * step);
                Vector3 forward = SafeUnit(PathPoint(_traveled - i * step + 40f) - PathPoint(_traveled - i * step - 40f), Vector3.UnitX);
                Frame(forward, out Vector3 up, out Vector3 side);

                // Волна бежит от головы к хвосту и растёт: вверх-вниз и, с отставанием, вбок
                float wave = WaveTail * MathF.Pow(t, 1.2f);
                float phase = i * step / WaveLength * MathHelper.TwoPi - _wave;
                _ring[i] = center + up * (MathF.Sin(phase) * wave) + side * (MathF.Sin(phase - 1.1f) * wave * 0.8f);
            }
            for (int i = 0; i <= Rings; i++)
            {
                Vector3 along = _ring[Math.Max(i - 1, 0)] - _ring[Math.Min(i + 1, Rings)];
                _forward[i] = SafeUnit(along, Vector3.UnitX);
                Frame(_forward[i], out _up[i], out _side[i]);
            }
        }

        // Спина смотрит к поверхности и чуть к зрителю — на отвесных участках пути это спасает от переворота
        private static void Frame(Vector3 forward, out Vector3 up, out Vector3 side)
        {
            Vector3 sky = new(0f, -1f, -0.22f);
            up = SafeUnit(sky - forward * Vector3.Dot(sky, forward), new Vector3(0f, 0f, -1f));
            side = Vector3.Cross(forward, up);
        }

        private static void BuildTubeBody()
        {
            BeginStrip(KindTube);
            for (int i = 0; i <= Rings; i++)
            {
                float t = i / (float)Rings;
                TubeSection(_ring[i], _forward[i], Girth(t), i * (BodyLength / Rings), 1f, 1f);
            }

            // Где тело повёрнуто к зрителю, лента вырождается — там тело складывается из шаров
            for (int i = 0; i <= Rings; i++)
            {
                // Блик на шарах — только когда лента почти исчезла: иначе на сгибе выходит гладкий горб
                float facing = Math.Abs(_forward[i].Z);
                if (facing > 0.6f)
                    Ball(_ring[i], Girth(i / (float)Rings), 0.7f * MathHelper.Clamp((facing - 0.8f) / 0.16f, 0f, 1f));
            }
        }

        private static void BuildFins()
        {
            const float step = BodyLength / Rings;

            // Гребень: от загривка до хвоста, рваный, по нему идёт рябь
            BeginStrip(KindWeb);
            for (int i = 9; i <= Rings; i++)
            {
                float t = i / (float)Rings;
                float height = 62f * MathHelper.SmoothStep(0f, 1f, MathHelper.Clamp((t - 0.07f) / 0.16f, 0f, 1f))
                    * (1f - 0.45f * MathHelper.Clamp((t - 0.55f) / 0.45f, 0f, 1f)) * (0.7f + 0.45f * Hash(i / 3));
                Web(i, _up[i], Girth(t), height, i * step, 0f);
            }

            // Снизу у хвоста такой же, ниже: вместе они делают хвост веслом
            BeginStrip(KindWeb);
            for (int i = 66; i <= Rings; i++)
            {
                float t = i / (float)Rings;
                float height = 44f * MathHelper.Clamp((t - 0.55f) / 0.2f, 0f, 1f) * (0.7f + 0.45f * Hash(i / 3 + 70));
                Web(i, -_up[i], Girth(t), height, i * step + 13f, 1.7f);
            }

            Flippers(20, 250f, 40f, 0f);
            Flippers(38, 205f, 33f, 1.0f);
            Flippers(55, 150f, 24f, 2.0f);
        }

        private static void Web(int ring, Vector3 outward, float girth, float height, float along, float phase)
        {
            Vector3 root = _ring[ring] + outward * (girth * 0.8f);
            float ripple = MathF.Sin(along * 0.021f - _age * 0.045f + phase);
            Vector3 tip = root + outward * (height + girth * 0.2f) - _forward[ring] * (height * 0.55f) + _side[ring] * (ripple * height * 0.5f);
            _limbDepth = _ring[ring].Z;
            WebSection(root, tip, along, 0.62f);
            _limbDepth = null;
        }

        // Пара ласт: долгий гребок, конец запаздывает за основанием и гнётся
        private static void Flippers(int ring, float length, float width, float lag)
        {
            Vector3 forward = _forward[ring], up = _up[ring], side = _side[ring];
            float girth = Girth(ring / (float)Rings);
            const int Joints = 12;
            _limbDepth = _ring[ring].Z;
            for (int s = -1; s <= 1; s += 2)
            {
                Vector3 at = _ring[ring] + side * (s * girth * 0.6f) - up * (girth * 0.35f);
                BeginStrip(KindTube);
                for (int j = 0; j <= Joints; j++)
                {
                    float q = j / (float)Joints;
                    float beat = -0.5f + 0.62f * MathF.Sin(_wave * 0.85f - lag - q * 1.25f);
                    Vector3 reach = side * (s * MathF.Cos(beat)) + up * MathF.Sin(beat) - forward * (0.30f + 1.05f * q * q);
                    at += SafeUnit(reach, side) * (length / Joints);
                    float chord = width * MathF.Pow(1f - q, 0.75f) * (0.75f + 0.6f * MathF.Sin(MathF.Min(q * 2.4f, 1f) * MathHelper.Pi * 0.5f)) + 1.5f;
                    Vector3 across = forward * 0.92f + up * (0.39f * MathF.Cos(_wave * 0.85f - lag));
                    FlatSection(at, across * chord, 6f + chord * 0.15f, q * length, 0.92f, 0.35f);
                }
            }
            _limbDepth = null;
        }

        // Шипы на загривке и усы под горлом: закрывают стык спрайта головы с телом
        private static void BuildNape()
        {
            Vector3 forward = _forward[0], up = _up[0], side = _side[0];
            float neck = Girth(0f);
            Vector3 joint = _ring[0];

            for (int k = 0; k < 5; k++)
            {
                float lift = 0.30f + 0.24f * k;
                float breathe = 0.05f * MathF.Sin(_age * 0.02f + k);
                Vector3 direction = -forward + up * (lift + breathe) + side * (0.35f * (k % 2 == 0 ? 1f : -1f));
                Spike(joint + forward * (neck * (-0.2f + 0.2f * k)) + up * (neck * 0.7f), direction, 138f - 15f * k, 8f, 0.55f);
            }

            for (int k = -1; k <= 1; k += 2)
            {
                Vector3 chin = joint + forward * 40f - up * (neck * 0.9f) + side * (k * neck * 0.2f);
                BeginStrip(KindTube);
                for (int j = 0; j <= 18; j++)
                {
                    // Корень под горлом, дальше ус ложится на поток под телом
                    float q = j / 18f;
                    float sway = MathF.Sin(q * 6.5f - _wave * 0.9f + k) * 30f * q;
                    Vector3 flow = _ring[j] - _up[j] * (Girth(j / (float)Rings) + 34f + sway) + _side[j] * (k * (24f + 60f * q));
                    Vector3 at = Vector3.Lerp(chin - forward * (q * 160f), flow, MathHelper.SmoothStep(0f, 1f, Math.Min(q * 2.2f, 1f)));
                    TubeSection(at, _forward[j], MathHelper.Lerp(4.2f, 1.2f, q), 0f, 0.85f, 0f);
                }
            }
        }

        // Его уже пытались убить: три обломанных гарпуна в спине, за одним тянется канат
        private static void BuildHarpoons()
        {
            Harpoon(17, 104f, 0.5f, 0.35f);
            Harpoon(27, 132f, 0.75f, -0.3f);
            Harpoon(43, 92f, 0.35f, 0.2f);

            const int Ring = 27;
            Vector3 butt = HarpoonEnd(Ring, 132f, 0.75f, -0.3f);
            BeginStrip(KindTube);
            for (int j = 0; j <= 26; j++)
            {
                // От конца древка канат стелется над спиной, повторяя её изгиб с отставанием
                float q = j / 26f;
                int ring = Ring + 4 + j;
                float sway = MathF.Sin(q * 8f - _age * 0.028f) * 24f * q;
                Vector3 flow = _ring[ring] + _up[ring] * (Girth(ring / (float)Rings) + 92f - 46f * q + sway) - _side[ring] * (40f * q);
                Vector3 at = Vector3.Lerp(butt, flow, MathHelper.SmoothStep(0f, 1f, Math.Min(q * 3f, 1f)));
                TubeSection(at, _forward[ring], 2.6f, 0f, 0.8f, 0f);
            }
        }

        private static Vector3 HarpoonEnd(int ring, float length, float lean, float aside)
        {
            Vector3 direction = SafeUnit(_up[ring] - _forward[ring] * lean + _side[ring] * aside, _up[ring]);
            return _ring[ring] + direction * (Girth(ring / (float)Rings) + length);
        }

        private static void Harpoon(int ring, float length, float lean, float aside)
        {
            Vector3 end = HarpoonEnd(ring, length, lean, aside);
            Vector3 direction = SafeUnit(end - _ring[ring], _up[ring]);
            BeginStrip(KindTube);
            _limbDepth = _ring[ring].Z;
            TubeSection(_ring[ring], direction, 3.4f, 0f, 1f, 0f);
            TubeSection(end, direction, 3.2f, 0f, 1f, 0f);
            _limbDepth = null;
        }

        // Клетку воды, где света ровно ноль, игра закрашивает чёрным поверх задника — ночью и в глубине
        // тело обрывалось бы по краю клетки. Огни чуть подсвечивают воду вокруг: этого довольно
        private static void LightWater()
        {
            if (!_drawn)
                return;
            for (int i = 0; i <= Rings; i += 2)
            {
                Vector2 at = Apparent(_ring[i]);
                Vector2 screen = at - Main.screenPosition;
                if (screen.X < -64f || screen.X > Main.screenWidth + 64f || screen.Y < -64f || screen.Y > Main.screenHeight + 64f)
                    continue;
                Vector3 light = GlowColor * (WaterLight * VisAt(_ring[i]) * (_lair ? LairGlow : 1f));
                Lighting.AddLight(at, light.X, light.Y, light.Z);
            }
        }

        private static void BuildLights()
        {
            int count = (int)(BodyLength * 0.94f / LightSpacing);
            float pulse = _age % PulseTicks / (float)PulseTicks * 1.35f - 0.15f;
            for (int k = 0; k < count; k++)
            {
                if (k % 5 == 3)
                    continue;   // не гирлянда: группы с пропусками
                float at = 70f + k * LightSpacing + 9f * Hash(k);
                float f = at / (BodyLength / Rings);
                int i = Math.Min((int)f, Rings - 1);
                float w = f - i;
                float t = at / BodyLength;
                Vector3 center = Vector3.Lerp(_ring[i], _ring[i + 1], w);
                float girth = Girth(t);

                float wave = (t - pulse) / 0.085f;
                float bright = (0.20f + 0.14f * Hash(k + 40) + 0.95f * MathF.Exp(-wave * wave)) * (1f - 0.35f * t);
                for (int s = -1; s <= 1; s += 2)
                {
                    Vector3 outward = _side[i] * s;
                    Spot(center + outward * (girth * 0.95f) - _up[i] * (girth * 0.12f), outward, 5f + 3f * Hash(k + 90), bright);
                }
            }
        }

        #endregion

        #region Сетка

        private static float _stripKind;
        private static bool _stripOpen;
        private static Vector2 _lastAcross;

        private static void BeginStrip(float kind)
        {
            _stripKind = kind;
            _stripOpen = false;
            _lastAcross = Vector2.Zero;
        }

        private static Vector2 OnTarget(Vector3 p) => (Apparent(p) - _origin) / Pixel;

        // Плотность в точке: дымка по расстоянию, у самого зеркала воды тело растворяется
        private static float VisAt(Vector3 p)
        {
            float below = Apparent(p).Y - _surfaceY;
            return Visibility(p) * MathHelper.Clamp((below - 12f) / 70f, 0f, 1f);
        }

        // Насколько точка вышла из толщи к игроку: 1 — уже поверх мира
        private static float FrontWeight(Vector3 p)
            => _emerge * (1f - MathHelper.SmoothStep(0f, 1f, MathHelper.Clamp((p.Z - FrontNear) / (FrontFar - FrontNear), 0f, 1f)));

        private static float _nearest;

        // Ласты, гребень и древки выходят поверх мира вместе со своим куском тела: сами они торчат
        // к зрителю, и кончик повисал бы перед стеной, пока тело ещё за ней
        private static float? _limbDepth;

        private static float Front(Vector3 p)
        {
            if (_limbDepth.HasValue)
                p.Z = Math.Max(p.Z, _limbDepth.Value);
            _nearest = Math.Min(_nearest, p.Z);
            return FrontWeight(p);
        }

        private static float SoftAt(Vector3 p) => 0.9f + Math.Max(Depth(p), 0f) / 420f;

        private static void TubeSection(Vector3 at, Vector3 forward, float radius, float along, float density, float sheen)
        {
            Vector2 center = OnTarget(at);
            Vector2 ahead = OnTarget(at + forward * 12f) - center;
            float scale = ScaleAt(at) / Pixel;
            Vector2 across = ahead.LengthSquared() > 0.01f ? Vector2.Normalize(new Vector2(-ahead.Y, ahead.X)) : _lastAcross;
            if (across == Vector2.Zero)
                across = new Vector2(0f, 1f);
            PutSection(center, across, radius * scale, SoftAt(at), along, VisAt(at) * density, sheen, Front(at) * density);
        }

        // Плоское сечение: half — половина ширины в трёх измерениях, floor — тоньше не бывает
        private static void FlatSection(Vector3 at, Vector3 half, float thickness, float along, float density, float sheen)
        {
            Vector2 center = OnTarget(at);
            Vector2 across = OnTarget(at + half) - center;
            float scale = ScaleAt(at) / Pixel;
            float length = across.Length();
            float floor = Math.Min(thickness * scale, half.Length() * scale);
            across = length > 0.01f ? across / length : _lastAcross == Vector2.Zero ? new Vector2(1f, 0f) : _lastAcross;
            PutSection(center, across, Math.Max(length, floor), SoftAt(at), along, VisAt(at) * density, sheen, Front(at) * density);
        }

        private static void PutSection(Vector2 center, Vector2 across, float radius, float soft, float along, float vis, float gain, float front)
        {
            // Сторона не перескакивает от сечения к сечению — иначе лента перекрутится
            if (_stripOpen && Vector2.Dot(across, _lastAcross) < 0f)
                across = -across;
            _lastAcross = across;
            float half = radius + soft;
            Vector4 b = new(vis, across.Y, _stripKind, gain);
            PutPair(center - across * half, new Vector4(-1f, half, soft, along),
                center + across * half, new Vector4(1f, half, soft, along), b, front);
        }

        private static void WebSection(Vector3 root, Vector3 tip, float along, float gain)
        {
            Vector2 a = OnTarget(root), c = OnTarget(tip);
            float soft = SoftAt(root) * 0.8f;
            Vector4 b = new(VisAt(root), 0f, _stripKind, gain);
            float half = Math.Max(Vector2.Distance(a, c) / 2f, 0.5f);
            PutPair(a, new Vector4(-1f, half, soft, along), c, new Vector4(1f, half, soft, along), b, Front(root));
        }

        private static void PutPair(Vector2 p0, Vector4 a0, Vector2 p1, Vector4 a1, Vector4 b, float front)
        {
            Reserve(2, 6);
            int v = _vertexCount;
            _vertices[v] = new MeshVertex { Position = p0, A = a0, B = b, Front = front };
            _vertices[v + 1] = new MeshVertex { Position = p1, A = a1, B = b, Front = front };
            _vertexCount += 2;
            if (_stripOpen)
                Quad(v - 2, v - 1, v, v + 1);
            _stripOpen = true;
        }

        private static void Quad(int a, int b, int c, int d)
        {
            _indices[_indexCount++] = (short)a;
            _indices[_indexCount++] = (short)b;
            _indices[_indexCount++] = (short)c;
            _indices[_indexCount++] = (short)b;
            _indices[_indexCount++] = (short)d;
            _indices[_indexCount++] = (short)c;
        }

        // Сужается к концу; bend — загиб по дуге
        private static void Spike(Vector3 root, Vector3 direction, float length, float radius, float bend)
        {
            direction = SafeUnit(direction, Vector3.UnitX);
            BeginStrip(KindTube);
            for (int j = 0; j <= 4; j++)
            {
                float q = j / 4f;
                Vector3 at = root + direction * (length * q) + new Vector3(0f, bend * length * 0.25f * q * q, 0f);
                TubeSection(at, direction, MathHelper.Lerp(radius, 0.6f, q), 0f, 1f, 0f);
            }
        }

        private static void Ball(Vector3 at, float radius, float sheen)
        {
            float soft = SoftAt(at);
            float half = radius * ScaleAt(at) / Pixel + soft;
            Square(OnTarget(at), half, new Vector4(0f, half, soft, 0f), new Vector4(VisAt(at), 0f, KindBall, sheen), Front(at));
        }

        // Светящаяся точка на боку: гаснет, когда бок отворачивается от зрителя
        private static void Spot(Vector3 at, Vector3 outward, float radius, float strength)
        {
            float facing = MathHelper.Clamp(-outward.Z * 1.6f + 0.25f, 0f, 1f);
            float bright = strength * facing * MathF.Sqrt(VisAt(at));
            if (bright < 0.02f)
                return;
            float half = Math.Max(radius * ScaleAt(at) * 2.2f / Pixel, 3f);
            // Центр — в центре пикселя цели: ядро остаётся одной точкой, а не расплывается в четыре
            Vector2 center = OnTarget(at);
            center = new Vector2(MathF.Floor(center.X) + 0.5f, MathF.Floor(center.Y) + 0.5f);
            Square(center, half, new Vector4(0f, half, 0f, 0f), new Vector4(0f, 0f, KindLight, bright), Front(at));
        }

        private static void Square(Vector2 center, float half, Vector4 a, Vector4 b, float front)
        {
            Reserve(4, 6);
            int v = _vertexCount;
            for (int k = 0; k < 4; k++)
            {
                float x = (k & 1) * 2f - 1f, y = (k >> 1) * 2f - 1f;
                _vertices[v + k] = new MeshVertex
                {
                    Position = center + new Vector2(x, y) * half,
                    A = new Vector4(x, a.Y, a.Z, y),
                    B = b,
                    Front = front,
                };
            }
            _vertexCount += 4;
            Quad(v, v + 1, v + 2, v + 3);
        }

        private static void Reserve(int vertices, int indices)
        {
            if (_vertexCount + vertices > _vertices.Length)
                Array.Resize(ref _vertices, _vertices.Length * 2);
            if (_indexCount + indices > _indices.Length)
                Array.Resize(ref _indices, _indices.Length * 2);
        }

        #endregion
    }
}
