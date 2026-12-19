using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.ID;

namespace SoA.Content.NPCs.Bosses
{
    // Полярная звезда: посох в небо, звёзды кружат длинными дугами, как на фото с выдержкой. Кольца медленно
    // сходятся к полюсу, поэтому стоять между ними нельзя: надо идти вместе со всеми и проходить в разрывы.
    // Вокруг — граница (PoleBound): стянулась — и наружу не выйти, пока всё не догорит. Зато внутри летают
    // все, даже без крыльев, и сколько угодно (WandererHoldPlayer).
    public partial class VoidWanderer
    {
        private const int PoleRise = 54, PoleGrow = 100, PoleBurn = PoleRise + 60, PoleFade = 450, PoleEnd = 486;
        private const int PoleRings = 4, PoleArcs = 4;
        private const float PoleInner = 70f, PoleSpacing = 114f;
        private const float PoleBound = PoleInner + PoleRings * PoleSpacing, PoleWide = 980f;
        private const float PoleConverge = 0.62f, PoleSpin = 0.0062f;
        private const float PoleHeight = 170f, PoleDrift = 1.3f;
        private const float PoleFill = 0.56f;           // доля кольца под дугами
        private const float PoleThick = 7f;

        private float _poleHit;         // граница вспыхивает, когда о неё ударились
        private float _poleHitAt;       // где, радианы

        private int PoleAct => Timer < 6f || Timer >= PoleFade + 10 ? -1 : Clip(Timer - 6f, PlantFirst, [PoleRise - 18, 8, 10]);

        private void Pole(Player target)
        {
            FaceTarget(target);
            Vector2 over = target.Center - new Vector2(0f, PoleHeight);
            if (Timer <= 1f)
                _anchor = over;
            else if (Timer > PoleRise)
            {
                Vector2 way = over - _anchor;
                _anchor += way.Length() > PoleDrift ? Vector2.Normalize(way) * PoleDrift : way;
            }
            // Держит звезду на конце посоха: она и есть полюс
            Vector2 stand = _anchor + (NPC.Center - StarWorld(Star.StaffTop));
            Vector2 step = (stand - NPC.Center) * (Timer < PoleRise ? 0.09f : 0.4f);
            NPC.velocity = step.Length() > 14f ? Vector2.Normalize(step) * 14f : step;
            _poleHit *= 0.92f;

            if (Timer >= PoleBurn && Timer < PoleFade && MeAlive && PoleTouches(Main.LocalPlayer))
                Strike(ArcDamage, _anchor.X);
            if (Server && NPC.life <= NPC.lifeMax * AscendLife && Timer > PoleBurn && Timer < PoleFade)
            {
                Timer = PoleFade;           // хватит: звёзды гаснут, пора домой
                NPC.netUpdate = true;
            }
            if (Timer >= PoleEnd)
                Finish(target);
        }

        // Граница стягивается снаружи и по дороге заносит внутрь всех
        private float PoleEdge => MathHelper.Lerp(PoleWide, PoleBound, Ease(Ramp(Timer, PoleRise - 20, PoleRise + 34)));

        private void PoleHolds(Player me)
        {
            if (Timer < PoleRise - 20 || Timer >= PoleFade)
                return;
            float edge = PoleEdge - 14f;
            Vector2 from = me.Center + me.velocity - _anchor;
            float far = from.Length();
            if (far <= edge || far > LoseRange / 2f)
                return;
            Vector2 outward = from / far;
            if (far > edge + 60f && Timer > PoleRise + 34)
                WandererHoldPlayer.Return(me, _anchor + outward * (edge - 20f), _anchor);
            WandererHoldPlayer.Bounce(me, -outward, MathF.Min(3f + (far - edge) * 0.12f, 15f));
            if (_poleHit < 0.3f)
                SoundEngine.PlaySound(SoundID.Item25 with { Pitch = -0.5f, Volume = 0.6f, MaxInstances = 3 }, me.Center);
            _poleHit = 1f;
            _poleHitAt = outward.ToRotation();
        }

        private float PoleTurn => (Timer - PoleRise) * PoleSpin * (_seed % 2 == 0 ? 1f : -1f);

        // Кольцо i сейчас: радиус и сила 0..1 — у полюса и на краю оно гаснет
        private float PoleRing(int i, out float power, out int id)
        {
            const float span = PoleRings * PoleSpacing;
            float way = i * PoleSpacing + 40f - MathF.Max(0f, Timer - PoleBurn) * PoleConverge;
            int laps = (int)MathF.Floor(way / span);
            id = i - laps * PoleRings;          // вернувшись с края, кольцо уже с другими разрывами
            float at = way - laps * span;
            power = Ramp(at, 0f, 26f) * (1f - Ramp(at, span - 50f, span));
            return PoleInner + at;
        }

        // Дуга k кольца id: начало и длина, радианы
        private void PoleArc(int id, int k, out float from, out float length)
        {
            float share = MathHelper.TwoPi / PoleArcs;
            float full = share * PoleFill * (0.85f + 0.3f * HashOf(_seed, id * 11 + k));
            from = k * share + HashOf(_seed, id * 5 + 2) * MathHelper.TwoPi + PoleTurn;
            length = full * Ease(Ramp(Timer, PoleRise, PoleRise + PoleGrow));
        }

        private bool PoleTouches(Player player)
        {
            Vector2 half = player.Size / 2f;
            Vector2 near = Vector2.Clamp(_anchor, player.Center - half, player.Center + half);
            if (Vector2.Distance(near, _anchor) < 26f)
                return true;                    // сам полюс жжётся
            for (int i = 0; i < PoleRings; i++)
            {
                float radius = PoleRing(i, out float power, out int id);
                if (power < 0.6f)
                    continue;
                // Пять точек тела: у звёздной дуги нет толщины, и проверка по прямоугольнику била бы в разрывах
                for (int c = 0; c < 5; c++)
                {
                    Vector2 d = player.Center + new Vector2((c % 2 * 2 - 1) * half.X * 0.7f, (c / 2 * 2 - 1) * half.Y * 0.8f) * (c == 4 ? 0f : 1f) - _anchor;
                    if (MathF.Abs(d.Length() - radius) > PoleThick + 4f)
                        continue;
                    for (int k = 0; k < PoleArcs; k++)
                    {
                        PoleArc(id, k, out float from, out float length);
                        float at = d.ToRotation() - from;
                        at -= MathF.Floor(at / MathHelper.TwoPi) * MathHelper.TwoPi;
                        if (at < length)
                            return true;
                    }
                }
            }
            return false;
        }

        // --- Рисунок и звук ---

        private void PoleSounds()
        {
            if (Timer == 8f)
                SoundEngine.PlaySound(SoundID.Item29 with { Pitch = -0.2f, Volume = 0.8f }, NPC.Center);
            else if (Timer == PoleRise)
            {
                SoundEngine.PlaySound(SoundID.Item29 with { Pitch = -0.6f, Volume = 1f }, _anchor);
                SoundEngine.PlaySound(SoundID.Item122 with { Pitch = -0.4f, Volume = 0.6f }, _anchor);
                Shake(_anchor, 5f);
            }
            else if (Timer > PoleRise && Timer < PoleFade && Timer % 70f == 0f)
                SoundEngine.PlaySound(SoundID.Item25 with { Pitch = -0.8f, Volume = 0.6f }, _anchor);
        }

        // Граница: тонкое двойное кольцо с бусинами-звёздами; там, куда ударились, горит
        private void DrawPoleEdge(SpriteBatch sb)
        {
            float power = Ramp(Timer, PoleRise - 20, PoleRise) * (1f - Ramp(Timer, PoleFade, PoleEnd));
            if (power <= 0f)
                return;
            float edge = PoleEdge;
            DrawArc(sb, _anchor, edge, 0f, MathHelper.TwoPi, RayTip * (0.4f * power), 4);
            DrawArc(sb, _anchor, edge, 0f, MathHelper.TwoPi, RayColor * (0.9f * power), 0);
            DrawArc(sb, _anchor, edge + 8f, 0f, MathHelper.TwoPi, IrisColor(Timer * 0.004f) * (0.5f * power), 0);
            for (int i = 0; i < 24; i++)
            {
                float angle = i / 24f * MathHelper.TwoPi - PoleTurn * 0.6f;
                DrawStar(sb, Snap(_anchor + angle.ToRotationVector2() * edge), i % 4 == 0 ? 3 : 2, false, 0.5f + 0.5f * MathF.Sin(Timer * 0.1f + i), 0f, power);
            }
            if (_poleHit > 0.05f)
            {
                DrawArc(sb, _anchor, edge, _poleHitAt - 0.34f * _poleHit, 0.68f * _poleHit, RayColor * _poleHit, 8);
                DrawArc(sb, _anchor, edge, _poleHitAt - 0.3f * _poleHit, 0.6f * _poleHit, Color.White * _poleHit, 2);
            }
        }

        private void DrawPole(SpriteBatch sb)
        {
            DrawPoleEdge(sb);
            if (Timer < PoleRise)
                return;
            float fade = 1f - Ramp(Timer, PoleFade, PoleEnd);
            float burn = Ramp(Timer, PoleBurn - 12, PoleBurn);         // пока дуги не разгорелись — не бьют
            float ahead = _seed % 2 == 0 ? 1f : -1f;
            for (int i = 0; i < PoleRings; i++)
            {
                float radius = PoleRing(i, out float power, out int id);
                float alpha = power * fade;
                if (alpha <= 0.02f)
                    continue;
                for (int k = 0; k < PoleArcs; k++)
                {
                    PoleArc(id, k, out float from, out float length);
                    float hue = HashOf(_seed, id * 3 + k);
                    Color tone = Color.Lerp(IrisColor(hue), RayColor, 0.55f);
                    if (burn > 0f)
                        DrawArc(sb, _anchor, radius, from, length, RayTip * (0.35f * alpha * burn), 4);
                    DrawArc(sb, _anchor, radius, from, length, tone * (alpha * (0.45f + 0.55f * burn)), burn > 0.5f ? 2 : 0);
                    DrawArc(sb, _anchor, radius, from, length, Color.White * (alpha * (0.4f + 0.6f * burn)), 0);
                    // звезда в голове дуги: видно, в какую сторону всё кружит
                    float head = ahead > 0f ? from + length : from;
                    DrawStar(sb, Snap(_anchor + head.ToRotationVector2() * radius), 3 + k % 2, hue > 0.8f, 0.8f, 0f, alpha);
                }
            }
            DrawStar(sb, Snap(_anchor), 7, false, 0.5f + 0.5f * MathF.Sin(Timer * 0.2f), 0.8f, fade);
        }
    }
}
