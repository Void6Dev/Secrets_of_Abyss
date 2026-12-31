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
    // Рисунок чудовища. Тело — объёмная сетка, она каждый кадр строится заново (DeepBeast.Model.cs)
    // и ложится в цель величинами, цвет им даёт DeepBeast.fx. Голова — спрайт из четырёх слоёв на
    // одном холсте (DeepBeastHead*.png, исходник Docs/art_sources/DeepBeastHead.aseprite): череп,
    // челюсть на шарнире, нутро пасти и свечение.
    // Всё рисуется в цели вполразмера (On_Main.CheckMonoliths, камера уже обновлена). В толщу их
    // кладёт OceanBackdrop — только там, где за кадром вода (Draw). При броске то, что вышло
    // к игроку, рисуется ещё раз поверх мира и воды (DrawFront), там же — свет из глаз
    public sealed partial class DeepBeast
    {
        private const int Pixel = 2;                    // арт-пиксель
        private const int TargetPadding = 4;

        private const float FrontNear = 70f, FrontFar = 230f;   // ближе — поверх мира, дальше — в толще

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

        // Огни ложатся на готовое тело: только в свой канал и по максимуму
        private static readonly BlendState GlowBlend = new()
        {
            ColorSourceBlend = Blend.One,
            ColorDestinationBlend = Blend.One,
            ColorBlendFunction = BlendFunction.Max,
            AlphaSourceBlend = Blend.One,
            AlphaDestinationBlend = Blend.One,
            AlphaBlendFunction = BlendFunction.Max,
            ColorWriteChannels = ColorWriteChannels.Blue,
        };

        private static readonly SamplerState SkinSampler = new()
        {
            Filter = TextureFilter.Linear,
            AddressU = TextureAddressMode.Clamp,
            AddressV = TextureAddressMode.Clamp,
        };

        private static Asset<Effect> _meshEffect, _effect, _lightEffect;
        private static Asset<Texture2D> _skull, _jawbone, _mouth, _tongue, _headGlow, _skin, _palette;
        private static RenderTarget2D _target, _frontTarget, _headTarget;
        private static Vector2 _origin;                 // точка мира в пикселе (0, 0) целей
        private static bool _drawn;                     // цели этого кадра готовы
        private static bool _frontDrawn;
        private static bool _framed;                    // в этом кадре цели уже обновлены
        private static bool _broken;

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
            _skin = Mod.Assets.Request<Texture2D>("Assets/Textures/Ambience/DeepBeastSkin");
            _palette = Mod.Assets.Request<Texture2D>("Assets/Textures/Ambience/DeepBeastPalette");
            On_Main.CheckMonoliths += RenderBeforeFrame;
            On_Main.DoDraw_WallsAndBlacks += DrawOverWalls;
            On_Main.DrawInfernoRings += DrawOverWorld;
            On_Main.DrawInfernoRings += DrawPhantomJaws;
        }

        public override void Unload()
        {
            RenderTarget2D[] targets = { _target, _frontTarget, _headTarget, _phantomBody, _phantomHead, _phantomJaws, _scareBody, _scareHead };
            _target = _frontTarget = _headTarget = _phantomBody = _phantomHead = _phantomJaws = _scareBody = _scareHead = null;
            Scare = null;
            _effect = _meshEffect = _lightEffect = null;
            _skull = _jawbone = _mouth = _tongue = _headGlow = _skin = _palette = null;
            Main.QueueMainThreadAction(() =>
            {
                foreach (RenderTarget2D target in targets)
                    target?.Dispose();
            });
        }

        private static bool Loaded => _effect.IsLoaded && _meshEffect.IsLoaded && _lightEffect.IsLoaded
            && _skull.IsLoaded && _jawbone.IsLoaded && _mouth.IsLoaded && _tongue.IsLoaded && _headGlow.IsLoaded
            && _skin.IsLoaded && _palette.IsLoaded;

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
            if (!hunts && !AnyPhantoms() && Scare == null)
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
                (_viewWidth, _viewHeight) = (width, height);

                // Цели стоят на сетке арт-пикселей мира: при движении камеры рисунок не мерцает
                Vector2 corner = Main.screenPosition - new Vector2(TargetPadding * Pixel);
                _origin = new Vector2(MathF.Floor(corner.X / Pixel) * Pixel, MathF.Floor(corner.Y / Pixel) * Pixel);

                RenderPhantoms(device, width, height);
                RenderScare(device, width, height);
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

        private static void SetTarget(GraphicsDevice device, ref RenderTarget2D target, int width, int height, bool clear = true,
            DepthFormat depth = DepthFormat.None)
        {
            if (target == null || target.IsDisposed || target.Width != width || target.Height != height)
            {
                target?.Dispose();
                target = new RenderTarget2D(device, width, height, false, SurfaceFormat.Color, depth, 0,
                    RenderTargetUsage.PreserveContents);
            }
            device.SetRenderTarget(target);
            if (clear)
                device.Clear(Color.Transparent);
        }

        private static void RenderMesh(GraphicsDevice device, ref RenderTarget2D target, int width, int height, bool front, bool clear = true)
        {
            SetTarget(device, ref target, width, height, clear, DepthFormat.Depth24);
            device.Clear(ClearOptions.DepthBuffer, Color.Transparent, 1f, 0);
            device.RasterizerState = RasterizerState.CullNone;
            Effect effect = _meshEffect.Value;
            effect.Parameters["uMatrix"]?.SetValue(Matrix.CreateOrthographicOffCenter(0, width, height, 0, 0, -1));
            effect.Parameters["uFront"]?.SetValue(front ? 1f : 0f);
            BindNoise(device);
            device.Textures[2] = _skin.Value;
            device.SamplerStates[2] = SkinSampler;

            void Triangles(string pass, int firstVertex, int vertices, int from, int count)
            {
                if (count <= 0)
                    return;
                effect.CurrentTechnique.Passes[pass].Apply();
                device.DrawUserIndexedPrimitives(PrimitiveType.TriangleList, _vertices, firstVertex, vertices,
                    _indices, from, count / 3, MeshVertex.Declaration);
            }
            device.BlendState = BlendState.Opaque;
            device.DepthStencilState = DepthStencilState.Default;
            Triangles("MeshPass", 0, _solidVertices, 0, _solidIndices);
            device.BlendState = GlowBlend;
            device.DepthStencilState = DepthStencilState.DepthRead;
            // Номера вершин огней — от первой из них: всю сетку второй раз видеокарте не шлём
            Triangles("GlowPass", _solidVertices, _vertexCount - _solidVertices, _solidIndices, _indexCount - _solidIndices);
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

            float near = FrontWeight(_head);
            Vector3 light = MurkLight(pose.Joint.Y);
            Vector3 glare = Vector3.Lerp(HeadLit, HeadLit * new Vector3(1.35f, 0.62f, 0.62f), _alarm);
            light = Vector3.Max(light, glare * _light);
            if (BelowPort)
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
        internal static bool WantsWindows => _drawn && !BelowPort;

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

            Effect effect = SetComposite(_target, veil: 1f, headVis: MathHelper.Lerp(VisAt(_head), 1f, 0.6f * _light), near: FrontWeight(_head), HeadFloor, open: true);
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

        // near — насколько тело уже у самого стекла, light — свет на нём, open — в море к нему добавляется цвет каждого окна
        private static Effect SetComposite(RenderTarget2D target, float veil, float headVis, float near, Vector3 light, bool open = false)
        {
            Effect effect = _effect.Value;
            EffectParameterCollection parameters = effect.Parameters;
            parameters["uTime"]?.SetValue(Main.GlobalTimeWrappedHourly);
            parameters["uWorldOrigin"]?.SetValue(_origin);
            parameters["uWorldSize"]?.SetValue(new Vector2(target.Width, target.Height) * Pixel);
            parameters["uVeil"]?.SetValue(veil);
            parameters["uHeadVis"]?.SetValue(headVis);
            parameters["uNear"]?.SetValue(near);
            parameters["uFloor"]?.SetValue(light);
            parameters["uMurkLight"]?.SetValue(open ? 1f : 0f);
            parameters["uGain"]?.SetValue(BodyTone * (BelowPort ? LairHeadGain : open ? OpenGain : 1f));
            parameters["uGlowColor"]?.SetValue(GlowColor);
            // Днём у поверхности огни едва тлеют, ночью и в глубине — видны издалека
            float sky = Main.ColorOfTheSkies.ToVector3().Length() / 1.732f;
            parameters["uGlow"]?.SetValue(BelowPort ? GlowDark * LairGlow : MathHelper.Lerp(GlowDark, GlowDay, sky));
            GraphicsDevice device = Main.graphics.GraphicsDevice;
            BindNoise(device);
            device.Textures[2] = _palette.Value;
            device.SamplerStates[2] = SamplerState.PointClamp;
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
                Effect effect = SetComposite(_target, veil: 0f, headVis: FrontWeight(_head), near: FrontWeight(_head), MurkLight(Apparent(_head).Y));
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
        private const float BodyTone = 0.86f;           // тело чуть темнее головы: первой видно её
        private const float OpenGain = 1.5f;            // а в открытой толще светлее: иначе спина в ней теряется
        private static readonly Vector3 HeadLit = new(0.62f, 0.72f, 0.72f);     // в отсвете собственных глаз

        // Свет толщи на этой высоте: у поверхности синий, сверху, в глубине почти чернота, но контур угадывается
        private static Vector3 MurkLight(float worldY)
        {
            Vector3 murk = OceanBackdrop.MurkColor(worldY);
            return Vector3.Max(murk * 1.5f + new Vector3(murk.Z * 0.35f), HeadFloor) * (BelowPort ? ForestGloom.Light : 1f);
        }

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
    }
}
