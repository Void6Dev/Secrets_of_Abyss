using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.GameContent;
using SoADev.Content.Projectiles;

namespace SoADev.Common.Graphics.Atmosphere
{
    // Чудовище на зов «Дурного глаза» (EvilEyeBite): то же тело и та же голова, но ведёт его снаряд, а не охота.
    // Поза — в Phantom; на время сетки и головы она меняется местами с полями охоты (Swap), поэтому
    // рисует его тот же код, и обе могут идти сразу. Тело и голова — за блоками и мобами, челюсти на укусе —
    // поверх добычи. Цели общие на всех призванных
    public sealed partial class DeepBeast
    {
        internal const float PhantomReach = HeadLength * MouthAhead;    // от шеи до середины пасти
        internal const float PhantomDrop = MouthDrop;
        internal const float PhantomLength = BodyLength;

        private const int UnlitLevel = 5;           // из 255
        private const float NoSurface = -1e7f;      // над сушей зеркала воды нет: тело у него не растворяется
        private static readonly Vector3 PhantomMurk = new(0.10f, 0.20f, 0.32f);
        private static readonly Vector3 EyeRed = new(1f, 0.20f, 0.12f);

        internal sealed class Phantom
        {
            public Vector3[] Trail = new Vector3[TrailSize];
            public float[] TrailAt = new float[TrailSize];
            public int TrailCount, Age;
            public float Traveled, Wave, SurfaceY = NoSurface;
            public Vector3 Head, Heading;
            public Vector2 Anchor;
            public float Jaw, Tilt, Flip = 1f, Alarm = 1f, Light = 1f, Emerge = 1f, Ember;
            public bool Blind;
            public float JawsShown;                 // 0..1: челюсти поверх добычи
            public Vector2 Eye;

            public Phantom(Vector2 anchor, Vector3 head, Vector3 heading)
            {
                Anchor = anchor;
                Head = head;
                Heading = heading;
                Flip = heading.X >= 0f ? 1f : -1f;
                TrailCount = 1;
                Trail[0] = head;
            }

            public void MoveTo(Vector3 head)
            {
                Vector3 way = head - Head;
                float length = way.Length();
                Age++;
                Wave += WaveSpeed * 1.8f;
                if (length < 0.01f)
                    return;
                Heading = way / length;
                Traveled += length;
                Head = head;
                int last = (TrailCount - 1) & (TrailSize - 1);
                if (Traveled - TrailAt[last] < TrailStep)
                    return;
                int next = TrailCount++ & (TrailSize - 1);
                Trail[next] = head;
                TrailAt[next] = Traveled;
            }
        }

        private static RenderTarget2D _phantomBody, _phantomHead, _phantomJaws;
        private static bool _phantomsDrawn, _phantomsPlaced, _jawsDrawn;

        private static void Swap(Phantom p)
        {
            (_trail, p.Trail) = (p.Trail, _trail);
            (_trailAt, p.TrailAt) = (p.TrailAt, _trailAt);
            (_trailCount, p.TrailCount) = (p.TrailCount, _trailCount);
            (_traveled, p.Traveled) = (p.Traveled, _traveled);
            (_age, p.Age) = (p.Age, _age);
            (_wave, p.Wave) = (p.Wave, _wave);
            (_surfaceY, p.SurfaceY) = (p.SurfaceY, _surfaceY);
            (_head, p.Head) = (p.Head, _head);
            (_heading, p.Heading) = (p.Heading, _heading);
            (_anchor, p.Anchor) = (p.Anchor, _anchor);
            (_jaw, p.Jaw) = (p.Jaw, _jaw);
            (_headTilt, p.Tilt) = (p.Tilt, _headTilt);
            (_headFlip, p.Flip) = (p.Flip, _headFlip);
            (_alarm, p.Alarm) = (p.Alarm, _alarm);
            (_light, p.Light) = (p.Light, _light);
            (_emerge, p.Emerge) = (p.Emerge, _emerge);
            (_ember, p.Ember) = (p.Ember, _ember);
            (_blind, p.Blind) = (p.Blind, _blind);
        }

        private static bool AnyPhantoms()
        {
            foreach (Projectile projectile in Main.ActiveProjectiles)
                if (projectile.ModProjectile is EvilEyeBite { Beast: not null })
                    return true;
            return false;
        }

        // Зовёт RenderBeforeFrame: _origin уже посчитан, состояние устройства вернёт он же
        private static void RenderPhantoms(GraphicsDevice device, int width, int height)
        {
            _jawsDrawn = false;
            _phantomsPlaced = false;
            foreach (Projectile projectile in Main.ActiveProjectiles)
            {
                if (projectile.ModProjectile is not EvilEyeBite { Beast: Phantom beast })
                    continue;
                bool first = !_phantomsDrawn;
                Swap(beast);
                try
                {
                    BuildMesh();
                    RenderMesh(device, ref _phantomBody, width, height, front: false, clear: first);
                    RenderHead(device, ref _phantomHead, width, height, clear: first);
                    if (beast.JawsShown > 0f)
                    {
                        RenderHead(device, ref _phantomJaws, width, height, clear: !_jawsDrawn, jawsOnly: true, show: beast.JawsShown);
                        _jawsDrawn = true;
                    }
                    HeadPose pose = PoseHead();
                    beast.Eye = pose.Joint + Turned(EyeSpot - NeckPivot, pose) * Pixel;
                }
                finally
                {
                    Swap(beast);
                }
                _phantomsDrawn = true;
            }
        }

        // Зовёт снаряд из слоя «за мобами и блоками». Цель одна на всех, поэтому кладёт её первый. Батч открыт
        internal static void DrawPhantoms(SpriteBatch sb)
        {
            if (!_phantomsDrawn || _phantomsPlaced)
                return;
            _phantomsPlaced = true;
            sb.End();
            PlacePhantoms(sb, body: true);
            sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, Main.DefaultSamplerState, DepthStencilState.None,
                Main.Rasterizer, null, Main.Transform);
            DrawPhantomEyes(sb, jaws: false);
            HideInDarkGround(sb);
        }

        // Блоки, до которых не доходит свет, игра не рисует вовсе: сквозь такую землю зверя было бы видно.
        // Закрываем их чёрным сами — ровно тем, что на их месте и так видно
        private static void HideInDarkGround(SpriteBatch sb)
        {
            Texture2D pixel = TextureAssets.MagicPixel.Value;
            int left = (int)(Main.screenPosition.X / 16f) - 1, right = left + Main.screenWidth / 16 + 3;
            int top = (int)(Main.screenPosition.Y / 16f) - 1, bottom = top + Main.screenHeight / 16 + 3;
            for (int y = top; y <= bottom; y++)
            {
                int from = -1;
                for (int x = left; x <= right + 1; x++)
                {
                    if (x <= right && UnlitGround(x, y))
                    {
                        if (from < 0)
                            from = x;
                        continue;
                    }
                    if (from < 0)
                        continue;
                    var area = new Rectangle(from * 16 - (int)Main.screenPosition.X, y * 16 - (int)Main.screenPosition.Y, (x - from) * 16, 16);
                    sb.Draw(pixel, area, new Rectangle(0, 0, 1, 1), Color.Black);
                    from = -1;
                }
            }
        }

        private static bool UnlitGround(int x, int y)
        {
            if (!WorldGen.InWorld(x, y, 1) || !SightVision.BlocksSight(x, y))
                return false;
            Color light = Lighting.GetColor(x, y);
            return Math.Max(light.R, Math.Max(light.G, light.B)) <= UnlitLevel;
        }

        private static void PlacePhantoms(SpriteBatch sb, bool body)
        {
            RenderTarget2D head = body ? _phantomHead : _phantomJaws;
            Effect effect = SetComposite(_phantomBody, veil: 0f, headVis: 1f, near: 1f, HeadFloor);
            var murk = new Color(PhantomMurk);
            Vector2 at = _origin - Main.screenPosition;
            sb.Begin(SpriteSortMode.Immediate, BlendState.AlphaBlend, SamplerState.PointClamp, DepthStencilState.None,
                RasterizerState.CullNone, null, Main.Transform);
            if (body)
            {
                effect.CurrentTechnique.Passes["CompositePass"].Apply();
                sb.Draw(_phantomBody, at, null, murk, 0f, Vector2.Zero, Pixel, SpriteEffects.None, 0f);
            }
            effect.CurrentTechnique.Passes["HeadPass"].Apply();
            sb.Draw(head, at, null, murk, 0f, Vector2.Zero, Pixel, SpriteEffects.None, 0f);
            sb.End();
        }

        private static void DrawPhantomEyes(SpriteBatch sb, bool jaws)
        {
            Texture2D glow = SoAVfx.SoftGlow;
            Color color = new Color(EyeRed) { A = 0 };
            foreach (Projectile projectile in Main.ActiveProjectiles)
            {
                if (projectile.ModProjectile is not EvilEyeBite { Beast: Phantom beast })
                    continue;
                float shown = jaws ? beast.JawsShown : 1f;
                Vector2 at = beast.Eye - Main.screenPosition;
                sb.Draw(glow, at, null, color * (0.6f * shown), 0f, glow.Size() / 2f, 150f / glow.Width, SpriteEffects.None, 0f);
                sb.Draw(glow, at, null, color * shown, 0f, glow.Size() / 2f, 48f / glow.Width, SpriteEffects.None, 0f);
            }
        }

        // Челюсти поверх мобов и игроков. Ванильный батч открыт
        private static void DrawPhantomJaws(On_Main.orig_DrawInfernoRings orig, Main self)
        {
            orig(self);
            if (!_phantomsDrawn || !_jawsDrawn || Main.gameMenu || !Loaded)
                return;
            SpriteBatch sb = Main.spriteBatch;
            sb.End();
            PlacePhantoms(sb, body: false);
            sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, Main.DefaultSamplerState, DepthStencilState.None,
                Main.Rasterizer, null, Main.Transform);
            DrawPhantomEyes(sb, jaws: true);
        }
    }
}
