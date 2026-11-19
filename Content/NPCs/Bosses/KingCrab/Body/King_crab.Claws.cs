using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.GameContent;
using Terraria.ModLoader;
using SoA.Common.Graphics.Animation;

namespace SoA.Content.NPCs.Bosses.KingCrab
{
    // Клешни Короля-краба — четырёхчастный риг: плечевой сегмент → локоть → предплечье →
    // запястье → клешня (основание + подвижный коготь). Рука решается двухкостным IK
    // (как ноги). ПОЗУ ЦЕЛИКОМ ДИКТУЮТ КЕЙФРЕЙМОВЫЕ КЛИПЫ (King_crab.Animation.cs):
    // Offset слоя — сдвиг запястья от позы покоя, Rotation — подъём клешни, Aux — раскрытие
    // пинцера. Здесь остались только геометрия рига и отрисовка.
    // Чистая косметика: клипы тикаются локально из синхронизированного State/SubState/Timer,
    // по сети ничего не шлём и ai[] не тратим.
    // Обе клешни рисуются ПЕРЕД панцирем: задняя — под передней.
    // Индекс: 0 — передняя (со стороны взгляда, активная в атаках), 1 — задняя.
    public partial class King_crab
    {
        // Все числа рига (плечо, кости руки, стойка клешни, анкеры) — в King_crab.Rig.cs

        private Asset<Texture2D> _clawBase;
        private Asset<Texture2D> _clawTip;
        private Asset<Texture2D> _armUpper;
        private Asset<Texture2D> _armLower;
        private Asset<Texture2D> _armBone;
        private readonly Vector2[] _clawWrist = new Vector2[2];
        private readonly float[] _clawPitch = new float[2];
        private readonly float[] _clawOpen = new float[2];
        private readonly Vector2[] _clawWristWorld = new Vector2[2]; // кэш для шлейфа (см. DrawClawGhost)

        // Решение рига за тик: где что стоит. Считается в TickVisuals, рисование только читает:
        // точки удара и росчерк не зависят от того, был ли этот кадр отрисован
        private struct ClawFrame
        {
            public Vector2 Shoulder;
            public Vector2 Wrist;
            public Vector2 Hinge;
            public Vector2 Spike;    // верхний рог: им клешня бьёт в грунт
            public Vector2 Tip;      // кончик подвижного когтя
            public Vector2 Contact;  // самая нижняя точка клешни: ей она и касается грунта
            public float BaseRot;
            public float TipRot;
            public bool Flip;
            public Vector2 Scale;
        }

        private readonly ClawFrame[] _clawFrame = new ClawFrame[2];

        // Поза клешней — из кейфреймовых клипов; поверх ложится инерция (King_crab.Physique.cs):
        // затухающий остаток по ускорению запястья и туши. Клип остаётся хозяином траектории и
        // момента удара, а масса добавляет перелёт на остановках и запаздывание на старте.
        // До первого тика аниматора (бестиарий) AnimPose даёт Identity = поза покоя.
        private void UpdateClaws()
        {
            float facing = VisualDir;
            Vector2 bodyAccel = new(_rootAccel.X * facing, _rootAccel.Y);

            for (int i = 0; i < 2; i++)
            {
                LayerPose pose = AnimPose(i == 0 ? LayerClawFront : LayerClawBack);
                Vector2 wrist = ClawWristRest + pose.Offset; // в координатах от центра тела
                wrist.Y += _bodySquash * ClawSquashDip                  // плюха тела продавливает и руки
                         + Math.Max(0f, _squashImpact) * ClawSquashDipExtra; // на приземлении — сильнее

                // Дыхание клешней: период 76 тиков не совпадает ни с одним клипом, поэтому
                // в стойке рисунок не повторяется. В атаках гасится _calmness.
                wrist.Y += _breathClaw * (1f + i * 0.4f) * _calmness;

                // Ярость: руки выставлены вперёд и ниже — туша готова хватать
                wrist += new Vector2(14f, 12f) * _rageHeat;

                // Позвали с алтаря: передняя клешня тянется в чашу за жемчужиной
                if (i == 0)
                    wrist = FeastReach(wrist, pose);

                float pitch = ClawStanceRaise + pose.Rotation; // подъём от авторской позы текстуры
                float open = ClawRestOpen + pose.Aux;

                wrist += StepClawInertia(i, wrist, bodyAccel);
                pitch += StepPitchInertia(i, pitch);
                open += StepPincerInertia(i, open);

                // Дрожь после тяжёлого удара. Ключами такую частоту не записать —
                // интерполяция её съест, поэтому это шум, а не кейфреймы.
                if (_clawShake > 0)
                {
                    float amp = ClawShakeAmp * (_clawShake / (float)ClawShakeTicks);
                    wrist += Main.rand.NextVector2Circular(amp, amp);
                }

                _clawWrist[i] = wrist;
                _clawPitch[i] = pitch;
                _clawOpen[i] = MathHelper.Clamp(open, 0f, 1f);
                SolveClaw(i, pose);
            }
        }

        private Vector2 StepClawInertia(int i, Vector2 wrist, Vector2 bodyAccel)
        {
            Vector2 velocity = wrist - _wristPrev[i];
            Vector2 acceleration = velocity - _wristPrevVel[i];
            _wristPrev[i] = wrist;
            _wristPrevVel[i] = velocity;

            ref Spring2 spring = ref _clawInertia[i];
            spring.Velocity -= acceleration * ClawFollowGain[i] + bodyAccel * ClawBodyGain[i];
            spring.Step(Vector2.Zero, ClawInertiaStiffness[i], ClawInertiaDamping[i]);
            spring.Limit(new Vector2(ClawInertiaMax));
            return spring.Value;
        }

        private float StepPitchInertia(int i, float pitch)
        {
            float velocity = pitch - _pitchPrev[i];
            float acceleration = velocity - _pitchPrevVel[i];
            _pitchPrev[i] = pitch;
            _pitchPrevVel[i] = velocity;

            ref Spring1 spring = ref _clawPitchInertia[i];
            spring.Velocity -= acceleration * ClawPitchInertiaGain;
            spring.Step(0f, ClawInertiaStiffness[i], ClawInertiaDamping[i]);
            spring.Limit(ClawPitchInertiaMax);
            return spring.Value;
        }

        // Пинцер смыкается с перелётом и отскоком: «клац», а не плавное закрытие
        private float StepPincerInertia(int i, float open)
        {
            float velocity = open - _openPrev[i];
            float acceleration = velocity - _openPrevVel[i];
            _openPrev[i] = open;
            _openPrevVel[i] = velocity;

            ref Spring1 spring = ref _pincerInertia[i];
            spring.Velocity -= acceleration * PincerInertiaGain;
            spring.Step(0f, 0.3f, 0.26f);
            spring.Limit(PincerInertiaMax);
            return spring.Value;
        }

        private void SolveClaw(int idx, in LayerPose pose)
        {
            int aimSign = idx == 0 ? 1 : -1; // передняя тянется вперёд, задняя — назад
            float yaw = YawRaw;
            float bodyRot = AnimatedBodyRotation();

            // Экранная сторона клешни: -1 = левая (авторская ориентация текстур),
            // +1 = правая (текстуры зеркалятся горизонтально, как и панцирь)
            bool flip = aimSign * VisualDir > 0f;
            float side = flip ? 1f : -1f;

            // Подъём — отклонение от авторской позы; экранный знак зависит от стороны.
            // Задняя клешня чуть развёрнута наружу, чтобы не сливалась с передней
            float raise = _clawPitch[idx] + (idx == 1 ? ClawBackRestBias : 0f);
            float rot = bodyRot - side * raise;

            // Плечо приклеено к панцирю, поэтому берём его через BodyAnchorToWorld — оно обязано
            // деформироваться вместе с телом, иначе рука отваливается на каждой плюхе
            Vector2 shoulderLocal = new(ClawShoulderX, ClawShoulderY);
            Vector2 shoulderWorld = BodyAnchorToWorld(new Vector2(aimSign * shoulderLocal.X, shoulderLocal.Y));

            // Запястье задано от центра тела, поэтому от плеча его отделяет разность. Саму руку
            // держим ЖЁСТКОЙ: с деформацией тела едет только точка крепления (плечо), иначе на
            // плюхе клешню отбрасывало бы от корпуса на треть ширины панциря.
            // Через yaw, а не через знак: на развороте клешни проходят одна перед другой
            Vector2 wristFromShoulder = _clawWrist[idx] - shoulderLocal;
            Vector2 wristWorld = shoulderWorld
                + new Vector2(aimSign * wristFromShoulder.X * yaw, wristFromShoulder.Y).RotatedBy(bodyRot) * NPC.scale;

            // В профиль клешня видна с ребра
            Vector2 scale = new Vector2(NPC.scale * ClawScale) * pose.Scale;
            scale.X *= MathHelper.Lerp(ClawYawMinWidth, 1f, Math.Abs(yaw));

            // Клешня упирается в грунт, а не проходит сквозь него: рука сгибается, удар читается
            Vector2 contact = LowestClawPoint(wristWorld, flip, scale, rot);
            if (!NPC.IsABestiaryIconDummy && !PassingThroughTiles && !_swimming && contact.Y > NPC.Bottom.Y - ClawContactCheckBand)
            {
                float ground = FindGroundY(contact.X, contact.Y - ClawContactProbeUp, ClawContactProbeUp + 96f, true);
                if (!float.IsNaN(ground) && contact.Y > ground)
                {
                    wristWorld.Y -= contact.Y - ground;
                    contact.Y = ground;
                }
            }

            ref ClawFrame frame = ref _clawFrame[idx];
            frame.Shoulder = shoulderWorld;
            frame.Wrist = wristWorld;
            frame.Flip = flip;
            frame.Scale = scale;
            frame.BaseRot = rot;
            // Коготь раскрывается, отходя вверх от неподвижной половины пинцера
            frame.TipRot = rot + side * _clawOpen[idx] * ClawOpenAngle;
            frame.Hinge = wristWorld + ClawTexOffset(ClawBaseHinge - ClawBaseShoulder, flip, scale, rot);
            frame.Spike = wristWorld + ClawTexOffset(ClawBaseSpike - ClawBaseShoulder, flip, scale, rot);
            frame.Tip = frame.Hinge + ClawTexOffset(ClawMovingTip - ClawTipHinge, flip, scale, frame.TipRot);
            frame.Contact = contact;

            _clawWristWorld[idx] = wristWorld; // шлейфу нужна мировая точка запястья
            _clawGripWorld[idx] = wristWorld + ClawTexOffset(ClawBaseGrip - ClawBaseShoulder, flip, scale, rot); // там лежит жемчужина
        }

        // Внешняя дуга клешни: какая её точка сейчас ниже всех
        private static Vector2 LowestClawPoint(Vector2 wrist, bool flip, Vector2 scale, float rotation)
        {
            Vector2 lowest = wrist;
            foreach (Vector2 point in ClawOutline)
            {
                Vector2 world = wrist + ClawTexOffset(point - ClawBaseShoulder, flip, scale, rotation);
                if (world.Y > lowest.Y)
                    lowest = world;
            }
            return lowest;
        }

        private static Vector2 ClawTexOffset(Vector2 tex, bool flip, Vector2 scale, float rotation)
            => (new Vector2(flip ? -tex.X : tex.X, tex.Y) * scale).RotatedBy(rotation);

        // Силуэт клешни для шлейфа: только основание пинцера в сохранённой мировой точке
        // запястья. Полный риг руки шлейфу не нужен — важен читаемый контур целой туши,
        // а не рой оторванных панцирей (именно так шлейф и выглядел раньше).
        private void DrawClawGhost(SpriteBatch spriteBatch, int idx, Vector2 wristWorld, float bodyRot,
            Vector2 screenPos, Color color, Texture2D silhouette = null)
        {
            if (_clawBase?.Value == null)
                return;

            Texture2D baseTex = silhouette ?? _clawBase.Value;
            int aimSign = idx == 0 ? 1 : -1;
            bool flip = aimSign * VisualDir > 0f;
            float side = flip ? 1f : -1f;
            float raise = _clawPitch[idx] + (idx == 1 ? ClawBackRestBias : 0f);
            float rot = bodyRot - side * raise;

            Vector2 origin = flip ? new Vector2(baseTex.Width - ClawBaseShoulder.X, ClawBaseShoulder.Y) : ClawBaseShoulder;
            SpriteEffects fx = flip ? SpriteEffects.FlipHorizontally : SpriteEffects.None;
            Main.EntitySpriteDraw(baseTex, wristWorld - screenPos, null, color, rot, origin,
                NPC.scale * ClawScale, fx, 0);
        }

        // Задняя клешня. Зовётся после DrawBody, до передней (лежит под ней).
        private void DrawClawBack(SpriteBatch spriteBatch, Vector2 screenPos, Color drawColor)
            => DrawClaw(spriteBatch, 1, screenPos, drawColor);

        // Передняя клешня. Зовётся последней — поверх тела и задней клешни.
        private void DrawClawFront(SpriteBatch spriteBatch, Vector2 screenPos, Color drawColor)
            => DrawClaw(spriteBatch, 0, screenPos, drawColor);

        private void DrawClaw(SpriteBatch spriteBatch, int idx, Vector2 screenPos, Color drawColor)
        {
            if (_clawBase?.Value == null || _clawTip?.Value == null || _armUpper?.Value == null || _armLower?.Value == null)
                return;

            Texture2D baseTex = _clawBase.Value;
            Texture2D tipTex = _clawTip.Value;
            ref ClawFrame frame = ref _clawFrame[idx];
            float armScale = NPC.scale * ArmScale;
            bool flip = frame.Flip;
            SpriteEffects fx = flip ? SpriteEffects.FlipHorizontally : SpriteEffects.None;

            // При зеркалировании XNA не отражает origin — отражаем сами, чтобы пивот остался на суставе
            Vector2 baseOrigin = flip ? new Vector2(baseTex.Width - ClawBaseShoulder.X, ClawBaseShoulder.Y) : ClawBaseShoulder;
            Vector2 tipOrigin = flip ? new Vector2(tipTex.Width - ClawTipHinge.X, ClawTipHinge.Y) : ClawTipHinge;

            if (ArmLook == ArmStyle.Chain)
                DrawArmChain(spriteBatch, frame, flip, armScale, screenPos, drawColor);
            else if (ArmLook == ArmStyle.Segments)
                DrawArmSegments(spriteBatch, frame, armScale, screenPos, drawColor);

            // Рисуем коготь ПОД базой: в авторском спрайте кромка серпа перекрывает коготь.
            PrepareDissolve(tipTex);
            spriteBatch.Draw(tipTex, frame.Hinge - screenPos, null, drawColor, frame.TipRot, tipOrigin, frame.Scale, fx, 0f);

            DrawPearlInClaw(spriteBatch, idx, screenPos, drawColor);

            PrepareDissolve(baseTex);
            spriteBatch.Draw(baseTex, frame.Wrist - screenPos, null, drawColor, frame.BaseRot, baseOrigin, frame.Scale, fx, 0f);

            DrawArm(spriteBatch, frame, flip, armScale, screenPos, drawColor);
        }

        // Рука: два сегмента стоят вертикально на «кубике» клешни (см. ArmUpperOnClaw в риге).
        // Точки берутся в осях клешни — сегменты едут с её поворотом, — а сами не вращаются,
        // только наклоняются вместе с панцирем. Рисуются ПОВЕРХ базы: они и есть сустав.
        private void DrawArm(SpriteBatch spriteBatch, in ClawFrame frame, bool flip, float armScale, Vector2 screenPos, Color drawColor)
        {
            float bodyRot = AnimatedBodyRotation();
            DrawArmPiece(spriteBatch, _armLower.Value, ArmPieceWorld(frame, ArmLowerOnClaw), bodyRot, flip, armScale, screenPos, drawColor);
            DrawArmPiece(spriteBatch, _armUpper.Value, ArmPieceWorld(frame, ArmUpperOnClaw), bodyRot, flip, armScale, screenPos, drawColor);
        }

        private static Vector2 ArmPieceWorld(in ClawFrame frame, Vector2 onClaw)
            => frame.Wrist + ClawTexOffset(onClaw, frame.Flip, frame.Scale, frame.BaseRot);

        // Звенья от плеча до ближнего к нему сегмента: клешня отходит в выпаде — звеньев
        // становится больше, подходит — меньше. Рисуются ПОД клешнёй, поверх кромки панциря
        private void DrawArmChain(SpriteBatch spriteBatch, in ClawFrame frame, bool flip, float armScale, Vector2 screenPos, Color drawColor)
        {
            Vector2 a = ArmPieceWorld(frame, ArmUpperOnClaw);
            Vector2 b = ArmPieceWorld(frame, ArmLowerOnClaw);
            Vector2 end = Vector2.DistanceSquared(frame.Shoulder, a) < Vector2.DistanceSquared(frame.Shoulder, b) ? a : b;
            float length = Vector2.Distance(frame.Shoulder, end);
            float step = ArmChainStep * armScale;
            int links = (int)(length / step);
            if (links <= 0)
                return;
            float bodyRot = AnimatedBodyRotation();
            for (int i = 0; i < links; i++)
            {
                Vector2 at = Vector2.Lerp(frame.Shoulder, end, i / (float)links);
                DrawArmPiece(spriteBatch, _armLower.Value, at, bodyRot, flip, armScale, screenPos, drawColor);
            }
        }

        // Ближняя к плечу точка руки на кубике клешни — туда приходит кость или последнее звено
        private static Vector2 ArmAttach(in ClawFrame frame)
        {
            Vector2 a = ArmPieceWorld(frame, ArmUpperOnClaw);
            Vector2 b = ArmPieceWorld(frame, ArmLowerOnClaw);
            return Vector2.DistanceSquared(frame.Shoulder, a) < Vector2.DistanceSquared(frame.Shoulder, b) ? a : b;
        }

        // Плечо, утопленное к центру тела на inset px
        private Vector2 ArmRoot(in ClawFrame frame, float inset)
            => frame.Shoulder + (AnimatedBodyCenter() - frame.Shoulder).SafeNormalize(Vector2.Zero) * inset * NPC.scale;

        // Текстура, растянутая вдоль отрезка from→to. Светом всегда вверх: на руке, смотрящей влево,
        // текстура отражается по вертикали, а не переворачивается вверх ногами
        private void DrawStretched(SpriteBatch spriteBatch, Texture2D tex, Vector2 from, Vector2 to, float length,
            float thickness, Vector2 screenPos, Color drawColor, bool centered)
        {
            Vector2 d = to - from;
            float rot = d.ToRotation();
            SpriteEffects fx = Math.Cos(rot) < 0 ? SpriteEffects.FlipVertically : SpriteEffects.None;
            Vector2 at = centered ? (from + to) / 2f : from;
            Vector2 origin = centered ? tex.Size() / 2f : new Vector2(2f, tex.Height / 2f);
            float usable = centered ? tex.Width : tex.Width - 4f;
            PrepareDissolve(tex);
            spriteBatch.Draw(tex, at - screenPos, null, drawColor, rot, origin,
                new Vector2(length / usable, thickness), fx, 0f);
        }

        // Under: кость от корня под кромкой до кубика клешни. Зовётся ДО тела — панцирь её перекрывает
        private void DrawArmRoots(SpriteBatch spriteBatch, Vector2 screenPos, Color drawColor)
        {
            if (ArmLook != ArmStyle.Under || _armBone?.Value == null || _clawFrame == null)
                return;
            for (int idx = 1; idx >= 0; idx--)
            {
                ref ClawFrame frame = ref _clawFrame[idx];
                Vector2 root = ArmRoot(frame, ArmRootInset);
                Vector2 end = ArmAttach(frame);
                DrawStretched(spriteBatch, _armBone.Value, root, end, Vector2.Distance(root, end),
                    ArmBoneThickness * NPC.scale, screenPos, drawColor, centered: false);
            }
        }

        // Segments: три звена нахлёстом, от гнезда к клешне крупнее. Число звеньев не меняется —
        // на вылете они вытягиваются, поэтому рука не превращается в гусеницу
        private void DrawArmSegments(SpriteBatch spriteBatch, in ClawFrame frame, float armScale, Vector2 screenPos, Color drawColor)
        {
            Vector2 root = ArmRoot(frame, ArmSegmentInset);
            Vector2 end = ArmAttach(frame);
            float third = Vector2.Distance(root, end) / 3f;
            for (int i = 0; i < 3; i++)
            {
                Texture2D tex = i == 2 ? _armUpper.Value : _armLower.Value;
                float size = (i == 0 ? 0.85f : 1f) * armScale;
                Vector2 a = Vector2.Lerp(root, end, i / 3f);
                Vector2 b = Vector2.Lerp(root, end, (i + 1) / 3f);
                float length = Math.Max(tex.Width * size, third * ArmSegmentOverlap);
                DrawStretched(spriteBatch, tex, a, b, length, size, screenPos, drawColor, centered: true);
            }
        }

        // Тёмное гнездо на кромке панциря там, где в него входит рука (Under и Segments).
        // Пиксельный эллипс сеткой 2x2 — как арт
        private void DrawArmSockets(SpriteBatch spriteBatch, Vector2 screenPos, Color drawColor)
        {
            if (ArmLook == ArmStyle.Chain || _clawFrame == null || BurrowBuried)
                return;
            Texture2D px = TextureAssets.MagicPixel.Value;
            Color outer = new Color(48, 8, 10).MultiplyRGB(drawColor) * 0.6f;
            Color inner = new Color(22, 3, 5).MultiplyRGB(drawColor) * 0.75f;
            for (int idx = 1; idx >= 0; idx--)
            {
                Vector2 c = ArmRoot(_clawFrame[idx], ArmLook == ArmStyle.Under ? 4f : 0f) - screenPos;
                DrawPixelEllipse(spriteBatch, px, c, 9f * NPC.scale, 6f * NPC.scale, outer);
                DrawPixelEllipse(spriteBatch, px, c, 6f * NPC.scale, 4f * NPC.scale, inner);
            }
        }

        private static void DrawPixelEllipse(SpriteBatch spriteBatch, Texture2D px, Vector2 c, float rx, float ry, Color color)
        {
            int cx = (int)MathF.Round(c.X / 2f) * 2, cy = (int)MathF.Round(c.Y / 2f) * 2;
            for (float y = -ry; y < ry; y += 2f)
            {
                float t = (y + 1f) / ry;
                float half = rx * MathF.Sqrt(Math.Max(0f, 1f - t * t));
                int w = (int)MathF.Round(half / 2f) * 2;
                if (w > 0)
                    spriteBatch.Draw(px, new Rectangle(cx - w, cy + (int)y, w * 2, 2), new Rectangle(0, 0, 1, 1), color);
            }
        }

        private void DrawArmPiece(SpriteBatch spriteBatch, Texture2D tex, Vector2 center, float rot, bool flip,
            float armScale, Vector2 screenPos, Color drawColor)
        {
            PrepareDissolve(tex);
            SpriteEffects fx = flip ? SpriteEffects.FlipHorizontally : SpriteEffects.None;
            spriteBatch.Draw(tex, center - screenPos, null, drawColor, rot, tex.Size() / 2f, armScale, fx, 0f);
        }

        // «Лицевое» пространство → мир: отражаем X по направлению взгляда, наклоняем на угол тела,
        // сдвигаем к приподнятому центру тела (та же привязка, что у ног и панциря).
        // БОЕВАЯ версия — без смещений клипов (зона короны, точки для пыли).
        private Vector2 FacingToWorld(Vector2 forwardOffset)
        {
            float fx = forwardOffset.X * (NPC.spriteDirection * ClawDirFix);
            Vector2 bodyCenter = NPC.Center - new Vector2(0f, BodyLift);
            return bodyCenter + new Vector2(fx, forwardOffset.Y).RotatedBy(NPC.rotation);
        }
    }
}
