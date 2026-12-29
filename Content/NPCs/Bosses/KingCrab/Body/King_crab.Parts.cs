using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.ModLoader;
using SoADev.Common.Graphics.Animation;

namespace SoADev.Content.NPCs.Bosses.KingCrab
{
    // ==========================================================================================
    //  МОРДА ПО ЧАСТЯМ. Снизу вверх: пасть, нижняя челюсть с зубами, панцирь с верхним рядом
    //  зубов, два бивня; глаза на стебельках — отдельно, поверх.
    //  King_crab.png — та же морда без глаз, сведённая в одну картинку: рассыпание, шлейфы, песок.
    //  Нет KingCrabShell.png — король рисуется по-старому, одной картинкой с вырезанной челюстью.
    //  Генератор слоёв — ~/.cache/soa-art/kingcrab_v4, старые спрайты — Docs/art_refs/king_crab_old_look.
    // ==========================================================================================
    public partial class King_crab
    {
        private const string PartsPath = "SoADev/Content/NPCs/Bosses/KingCrab/";

        // Точки на текстуре туши, px
        private const float TuskSpread = 36f;        // основания бивней: от середины морды в стороны
        private const float TuskRootY = 116f;
        private const float FaceMiddleX = 114f;      // морда на спрайте смещена к стороне взгляда
        private static readonly Vector2 TuskPivot = new(16f, 41f); // основание внутри KingCrabMandible.png
        private const float TuskOpenAngle = 0.2f;    // бивни чуть расходятся, когда пасть открыта
        private const float JawPartMaxPx = 22f;      // ход нижней челюсти: из-под губы открывается пасть
        private const float JawChewPx = 2f;          // жуёт в покое

        // Глаза на стебельках, KingCrabEyeStalk.png: три кадра в ряд — глаз, кольцо угрозы, раскалённый зрачок
        private const float EyeSocketSpread = 60f;   // глазницы на панцире, от середины морды в стороны
        private const float EyeSocketY = 40f;
        private static readonly Vector2 EyeStalkPivot = new(13f, 57f); // сустав внизу стебелька
        private const int EyeStalkFrames = 3;
        private const float EyeStalkRest = 0.2f;     // развал наружу в покое; в угрозе глаза встают торчком
        private const float EyeStalkAlert = 0.04f;
        private const float EyeStalkFolded = 1.75f;  // мёртвый король роняет глаза на панцирь
        private const float EyeStalkLean = 0.16f;    // наклон к игроку
        private const float EyeStalkLagPerPx = 0.018f; // отстают от рывков туши
        private const int EyeDuckTicks = 12;         // краб не моргает, а на миг прижимает глаз
        private const int EyeDuckPeriod = 210;

        // Концы нарисованных плетей: с них свисают живые, уже поверх панциря
        private static readonly Vector2[] KelpPartRoots = { new(-76f, 24f), new(-86f, 12f), new(80f, 14f) };
        private static readonly Color KelpPartDark = new(11, 26, 34);
        private static readonly Color KelpPartLight = new(51, 128, 67);

        private static bool? _hasParts;
        private static WearSheet _shellWear;
        private Asset<Texture2D> _shellPart, _jawPart, _mouthPart, _tuskPart, _eyeStalk, _kelpLeaf;

        private bool EnsureParts()
        {
            _hasParts ??= ModContent.HasAsset(PartsPath + "KingCrabShell");
            if (_hasParts != true)
                return false;
            _shellPart ??= Part("KingCrabShell");
            _jawPart ??= Part("KingCrabJaw");
            _mouthPart ??= Part("KingCrabMouth");
            _tuskPart ??= Part("KingCrabMandible");
            _eyeStalk ??= Part("KingCrabEyeStalk");
            _kelpLeaf ??= Part("KingCrabKelpLeaf");
            return true;
        }

        private static Asset<Texture2D> Part(string name)
            => ModContent.Request<Texture2D>(PartsPath + name, AssetRequestMode.ImmediateLoad);

        private static void UnloadParts()
        {
            _hasParts = null;
            _shellWear = null;
        }

        private void DrawBodyParts(Vector2 center, float rotation, Vector2 scale, Color color, Vector2 screenPos)
        {
            float open = MathHelper.Clamp(_jaw.Value, 0f, 1.15f);
            float t = Main.GameUpdateCount;
            float chew = State == CrabState.Dying ? 0f
                : Math.Max(0f, (float)Math.Sin(t * 0.19f)) * Math.Max(0f, (float)Math.Sin(t * 0.017f)) * _calmness;
            Vector2 jawShift = new Vector2(0f, (open * JawPartMaxPx + chew * JawChewPx) * scale.Y).RotatedBy(rotation);
            Vector2 jawAt = center + jawShift;

            // Второй проход (ярость, вспышка) — только крупные формы: внахлёст части засветились бы вдвое
            if (_bodyOverlayPass)
            {
                DrawWholePart(_jawPart.Value, jawAt, rotation, scale, color, screenPos);
                DrawShellStrips(_shellPart.Value, center, rotation, scale, color, screenPos);
                return;
            }

            DrawWholePart(_mouthPart.Value, center, rotation, scale, color, screenPos);
            if (_throatGlow.R + _throatGlow.G + _throatGlow.B > 0 && open > 0.1f)
            {
                Color glow = _throatGlow * (0.55f * Math.Min(open, 1f));
                glow.A = 0;
                DrawWholePart(_mouthPart.Value, center, rotation, scale, glow, screenPos);
            }
            DrawWholePart(_jawPart.Value, jawAt, rotation, scale, color, screenPos);
            DrawShellStrips(WornPart(_shellPart.Value, ref _shellWear), center, rotation, scale, color, screenPos);
            DrawTusks(center, rotation, scale, color, screenPos, jawShift, open);
        }

        private void DrawWholePart(Texture2D tex, Vector2 at, float rotation, Vector2 scale, Color color, Vector2 screenPos)
            => Main.EntitySpriteDraw(tex, at - screenPos, null, color, rotation, tex.Size() / 2f, scale, BodyFlip, 0);

        // Точка текстуры туши → мир, вместе с рябью и креном панциря
        private Vector2 PartPoint(Vector2 center, float rotation, Vector2 scale, float x, float y)
        {
            Texture2D shell = _shellPart.Value;
            ShellRow(y / shell.Height, out float dx, out _);
            float mirror = BodyFlip == SpriteEffects.None ? 1f : -1f;
            return center + new Vector2((x - shell.Width / 2f) * mirror * scale.X + dx, (y - shell.Height / 2f) * scale.Y).RotatedBy(rotation);
        }

        // Бивни растут из нижней челюсти: ходят вместе с ней и чуть расходятся в стороны
        private void DrawTusks(Vector2 center, float rotation, Vector2 scale, Color color, Vector2 screenPos, Vector2 jawShift, float open)
        {
            Texture2D tex = _tuskPart.Value;
            float angle = Math.Min(open, 1f) * TuskOpenAngle;
            bool mirrored = BodyFlip != SpriteEffects.None;
            for (int side = -1; side <= 1; side += 2)
            {
                bool flip = side > 0 != mirrored;
                Vector2 at = PartPoint(center, rotation, scale, FaceMiddleX + side * TuskSpread, TuskRootY) + jawShift;
                Vector2 origin = flip ? new Vector2(tex.Width - TuskPivot.X, TuskPivot.Y) : TuskPivot;
                Main.EntitySpriteDraw(tex, at - screenPos, null, color, rotation + (flip ? angle : -angle), origin, scale,
                    flip ? SpriteEffects.FlipHorizontally : SpriteEffects.None, 0);
            }
        }

        // Чёрные бусины на стебельках. Угроза зажигает в них кольцо цвета атаки, в ярости — и зрачок.
        // Рисуются отдельно от панциря: выше его текстуры и крошатся в смерти сами, как клешни
        private void DrawEyeStalks(Vector2 screenPos, Color color)
        {
            if (!EnsureParts())
                return;
            Texture2D sheet = _eyeStalk.Value;
            int width = sheet.Width / EyeStalkFrames;
            BodySpriteTransform(out Vector2 center, out float rotation, out Vector2 scale);
            float heat = MathHelper.Clamp(_eyesGlow * 1.7f, 0f, 1f) * (color.A / 255f);
            bool plain = _bodyOverlayPass || _dissolveActive;
            PrepareDissolve(sheet);
            for (int side = -1; side <= 1; side += 2)
            {
                // side — сторона экрана; свет на спрайте слева, правый глаз отражён
                bool flip = side > 0;
                Vector2 at = PartPoint(center, rotation, scale, FaceMiddleX + side * EyeSocketSpread * BodyMirror, EyeSocketY);
                Vector2 origin = flip ? new Vector2(width - EyeStalkPivot.X, EyeStalkPivot.Y) : EyeStalkPivot;
                SpriteEffects fx = flip ? SpriteEffects.FlipHorizontally : SpriteEffects.None;
                float angle = rotation + EyeStalkAngle(side);
                for (int frame = 0; frame < EyeStalkFrames; frame++)
                {
                    if (frame > 0 && (plain || heat <= 0.05f) || frame == 2 && _eyesGlow < 0.75f)
                        break;
                    Color tint = frame == 0 ? color : frame == 1 ? _eyesColor * heat : Color.Lerp(_eyesColor, Color.White, 0.55f) * heat;
                    Main.EntitySpriteDraw(sheet, at - screenPos, new Rectangle(frame * width, 0, width, sheet.Height), tint, angle, origin,
                        new Vector2(NPC.scale), fx, 0);
                }
            }
        }

        private float BodyMirror => BodyFlip == SpriteEffects.None ? 1f : -1f;

        private float EyeStalkAngle(int side)
        {
            float alert = MathHelper.Clamp(_eyesGlow * 1.6f, 0f, 1f);
            float spread = MathHelper.Lerp(EyeStalkRest, EyeStalkAlert, alert);
            if (NPC.IsABestiaryIconDummy)
                return side * spread;
            if (State == CrabState.Dying)
                return side * MathHelper.Lerp(EyeStalkFolded, spread, MathHelper.Clamp(_eyesGlow * 4f, 0f, 1f));

            float t = Main.GameUpdateCount;
            float sway = (float)Math.Sin(t * 0.045f + side * 1.3f) * 0.06f * (1f - alert);
            // Глаза прижимаются по одному, вразнобой
            float duck = (t + NPC.whoAmI * 37 + (side > 0 ? 70 : 0)) % EyeDuckPeriod;
            float fold = duck < EyeDuckTicks ? (float)Math.Sin(duck / EyeDuckTicks * MathHelper.Pi) * (1f - alert) : 0f;
            float lag = MathHelper.Clamp(-_chassis.Value.X * EyeStalkLagPerPx, -0.4f, 0.4f);
            return side * (spread + fold * 0.9f) + sway + lag + _eyesLook.X / 4f * EyeStalkLean;
        }

        // Слой с трещинами (King_crab.Wear.cs): та же маска, но поверх панциря без пасти
        private Texture2D WornPart(Texture2D source, ref WearSheet sheet)
        {
            if (_wearStage <= 0 || NPC.IsABestiaryIconDummy)
                return source;
            if (sheet == null || sheet.SourceTex != source)
                sheet = LoadWear(source, PartsPath + "KingCrabWear");
            return sheet == null ? source : WearTexture(sheet, sheet.Full, null, false) ?? source;
        }

        private Vector2 KelpRoot(int k) => EnsureParts() ? KelpPartRoots[k] : KelpRoots[k];

        // Плети с листьями поверх панциря: продолжают нарисованные
        private void DrawKelpParts(SpriteBatch spriteBatch, Vector2 screenPos, Color drawColor)
        {
            if (!_appendagesReady)
                return;
            Texture2D leaf = _kelpLeaf.Value;
            foreach (VerletChain kelp in _kelp)
            {
                DrawPixelChain(spriteBatch, kelp, 4f, 2f, KelpPartDark.MultiplyRGBA(drawColor), KelpPartLight.MultiplyRGBA(drawColor), screenPos);
                for (int i = 1; i < kelp.Count; i += 2)
                {
                    float along = (kelp[i] - kelp[i - 1]).ToRotation();
                    float side = i == kelp.Count - 1 ? 0f : i % 4 == 1 ? 0.8f : -0.8f;
                    spriteBatch.Draw(leaf, kelp[i] - screenPos, null, drawColor, along + side, new Vector2(2f, leaf.Height / 2f),
                        NPC.scale, SpriteEffects.None, 0f);
                }
            }
        }
    }
}
