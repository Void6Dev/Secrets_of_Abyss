using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Content.Projectiles.VoidWandererFight;

namespace SoADev.Content.NPCs.Bosses
{
    // Брошенное созвездие и заплатки
    public partial class VoidWanderer
    {
        // --- Брошенное созвездие: клетка из шести звёзд, в ней он играет на струнах, потом бьёт вся фигура ---
        // Тремя бросками вешает звёзды вокруг игрока; пока они летят, фигура едет за ним, убежать нельзя. На
        // FigureLock она встаёт, стороны — тугие струны, игрока они отбрасывают внутрь. ChordBeats раз внутри
        // вспыхивают и бьют струны между звёздами, а с ними и стороны: жаться к краю нельзя. Потом стороны отпускают, фигура заряжается вся: надо
        // успеть выйти или разбить одну звезду (до этого они неуязвимы).

        internal const int FigureSize = 6;
        private const int FigureFirst = 12, FigurePair = 13, FigureLock = 62;
        private const int ChordFirst = FigureLock + 6, ChordGap = 42, ChordWarn = 30, ChordBurn = 8, ChordBeats = 3, ChordLines = 3;
        private const int FigureOpen = ChordFirst + ChordGap * ChordBeats;
        private const int FigureStrike = FigureOpen + 44, FigureHold = 8, FigureGone = FigureStrike + 24, FigureEnd = FigureGone + 10;
        private const float FigureNear = 272f, FigureFar = 312f;       // ближе друг к другу — чтобы фигура оставалась выпуклой
        private const float FigureLine = 12f, FigurePad = 16f;

        private readonly int[] _figure = new int[FigureSize];       // номер NPC звезды или -1
        private readonly float[] _twang = new float[FigureSize];    // дрожь стороны, 1 — только что ударились
        private bool _caged;                                        // игрок этой машины заперт внутри

        internal bool FigureUp => State == EState.Stars && Timer < FigureGone;
        internal bool FigureFragile => State == EState.Stars && Timer >= FigureOpen;

        private int StarsAct
        {
            get
            {
                float t = Timer - FigureFirst + 9f;
                if (t < 0f)
                    return -1;
                if (t < FigurePair * 3)
                    return Clip(t % FigurePair, ThrowFirst, [4, 5, 6]);
                if (Timer < FigureLock)
                    return -1;
                // Играет на струнах: руки вверх — сейчас ударит, упали — ударил
                int beat = (int)(Timer - ChordFirst) / ChordGap;
                if (Timer < ChordFirst || beat >= ChordBeats)
                    return Timer < FigureStrike - 4 ? PuppetFirst : Timer < FigureGone ? PuppetFirst + 3 : -1;
                float clock = ChordClock(beat);
                return clock < ChordWarn - 2 || clock > ChordWarn + 12 ? PuppetFirst : PuppetFirst + 1 + ChordKind(beat);
            }
        }

        // Точки по кругу, но неровно: на каждое созвездие своя фигура
        internal Vector2 FigurePoint(int i)
        {
            float angle = (i + (HashOf(_seed, i) - 0.5f) * 0.5f) / FigureSize * MathHelper.TwoPi + _seed;
            float radius = Roll(i + 10, FigureNear, FigureFar);
            return _anchor + new Vector2(MathF.Cos(angle) * radius, MathF.Sin(angle) * radius * 0.88f);
        }

        // Что звенит в этот раз: 0 — три струны через середину, 1 и 2 — два треугольника
        private int ChordKind(int beat) => (beat + _seed) % 3;

        private static (int A, int B) Chord(int kind, int k)
            => kind == 0 ? (k, k + 3) : ((k * 2 + kind - 1) % FigureSize, (k * 2 + kind + 1) % FigureSize);

        // Тики удара n: до ChordWarn — вспыхивает, дальше бьёт
        private float ChordClock(int beat) => Timer - ChordFirst - beat * ChordGap;

        private void ThrowFigure(Player target)
        {
            FaceTarget(target);
            // клетка встала — держится у неё, а не у игрока: рядом с ней, но не поверх
            StepTo((Timer < FigureLock ? target.Center : _anchor) + new Vector2(Side * (WalkDistance + 190f), -WalkHeight));

            if (Timer <= FigureLock)
            {
                _anchor = target.Center + target.velocity * 3f;
                if (Timer == FigureLock && Server)
                    NPC.netUpdate = true;
            }
            if (Server && Timer >= FigureFirst && Timer < FigureFirst + FigurePair * 3 && (Timer - FigureFirst) % FigurePair == 0f)
            {
                int pair = (int)(Timer - FigureFirst) / FigurePair;
                Vector2 hand = StarWorld(Star.HandNear);
                foreach (int k in stackalloc[] { pair, pair + 3 })
                    NPC.NewNPC(NPC.GetSource_FromAI(), (int)hand.X, (int)hand.Y, ModContent.NPCType<ConstellationStar>(), 0, NPC.whoAmI, k);
            }
            FindFigure();
            for (int i = 0; i < FigureSize; i++)
                _twang[i] *= 0.9f;

            if (Timer <= FigureLock)        // погибший не заперт: иначе, ожив, попал бы в чужую клетку
                _caged = MeAlive && Vector2.Distance(Main.LocalPlayer.Center, _anchor) < FigureNear * 0.8f;
            if (MeAlive)
            {
                if (Timer < FigureOpen)
                    StrikeChords(Main.LocalPlayer);
                else if (Timer >= FigureStrike && Timer < FigureStrike + FigureHold && FigureTouches(Main.LocalPlayer))
                    Strike(FigureDamage, _anchor.X);
            }
            if (Timer >= FigureEnd)
                Finish(target);
        }

        private void StrikeChords(Player me)
        {
            for (int beat = 0; beat < ChordBeats; beat++)
            {
                float t = ChordClock(beat);
                if (t < ChordWarn || t >= ChordWarn + ChordBurn)
                    continue;
                for (int k = 0; k < ChordLines; k++)
                {
                    (int a, int b) = Chord(ChordKind(beat), k);
                    float at = 0f;
                    if (Collision.CheckAABBvLineCollision(me.position, me.Size, FigurePoint(a), FigurePoint(b), FigureLine, ref at))
                        Strike(FigureDamage, _anchor.X);
                }
                // Стороны звенят вместе со струнами: иначе у середины стороны было бы вечное безопасное место
                for (int i = 0; i < FigureSize; i++)
                {
                    float at = 0f;
                    if (Collision.CheckAABBvLineCollision(me.position, me.Size, FigurePoint(i), FigurePoint((i + 1) % FigureSize), FigureLine, ref at))
                        Strike(FigureDamage, _anchor.X);
                }
            }
        }

        // Стороны клетки отбрасывают внутрь. Фигура выпуклая, каждая сторона — своя полуплоскость
        private void CageHolds(Player me)
        {
            if (!_caged || Timer < FigureLock || Timer >= FigureOpen)
                return;
            for (int i = 0; i < FigureSize; i++)
            {
                Vector2 a = FigurePoint(i), along = FigurePoint((i + 1) % FigureSize) - a;
                Vector2 inward = Vector2.Normalize(new Vector2(-along.Y, along.X));
                if (Vector2.Dot(_anchor - a, inward) < 0f)
                    inward = -inward;
                float room = Vector2.Dot(me.Center + me.velocity - a, inward) - FigurePad;
                if (room >= 0f)
                    continue;
                if (room < -70f)
                    WandererHoldPlayer.Return(me, me.Center - inward * room, _anchor);     // телепорт из клетки не выведет
                WandererHoldPlayer.Bounce(me, inward, 4f);
                if (_twang[i] < 0.3f)
                    SoundEngine.PlaySound(SoundID.Item25 with { Pitch = 0.5f + i * 0.06f, Volume = 0.6f, MaxInstances = 3 }, me.Center);
                _twang[i] = 1f;
            }
        }

        private void FindFigure()
        {
            Array.Fill(_figure, -1);
            foreach (NPC npc in Main.ActiveNPCs)
            {
                if (npc.ModNPC is ConstellationStar star && star.Owner == NPC.whoAmI && star.Order < FigureSize)
                    _figure[star.Order] = npc.whoAmI;
            }
        }

        private bool FigureWhole => Array.IndexOf(_figure, -1) < 0;

        // Сбил звезду — пропали обе её линии, контур разомкнут, и внутри больше не бьёт
        private bool FigureLink(int i, int j, out Vector2 a, out Vector2 b)
        {
            int from = _figure[i], to = _figure[j];
            a = from < 0 ? default : Main.npc[from].Center;
            b = to < 0 ? default : Main.npc[to].Center;
            return from >= 0 && to >= 0;
        }

        private bool FigureTouches(Player player)
        {
            for (int i = 0; i < FigureSize; i++)
            {
                float at = 0f;
                if (FigureLink(i, (i + 1) % FigureSize, out Vector2 a, out Vector2 b)
                    && Collision.CheckAABBvLineCollision(player.position, player.Size, a, b, FigureLine, ref at))
                    return true;
            }
            return FigureWhole && InFigure(player.Center);
        }

        private bool InFigure(Vector2 p)
        {
            bool inside = false;
            for (int i = 0, j = FigureSize - 1; i < FigureSize; j = i++)
            {
                Vector2 a = Main.npc[_figure[i]].Center, b = Main.npc[_figure[j]].Center;
                if (a.Y > p.Y != b.Y > p.Y && p.X < (b.X - a.X) * (p.Y - a.Y) / (b.Y - a.Y) + a.X)
                    inside = !inside;
            }
            return inside;
        }

        internal float FigureFlare
        {
            get
            {
                if (State != EState.Stars || Timer < ChordFirst)
                    return 0f;
                if (Timer >= FigureOpen)
                    return Timer < FigureStrike ? 0.7f * Ramp(Timer, FigureOpen, FigureStrike) : 1f - Ramp(Timer, FigureStrike, FigureGone);
                float t = ChordClock((int)(Timer - ChordFirst) / ChordGap);
                return t < ChordWarn ? 0.6f * Ramp(t, 8f, ChordWarn) : 1f - Ramp(t, ChordWarn, ChordGap);
            }
        }

        private void StarsSounds()
        {
            float thrown = Timer - FigureFirst;
            if (thrown >= 0f && thrown < FigurePair * 3 && thrown % FigurePair == 0f)
                SoundEngine.PlaySound(SoundID.Item25 with { Pitch = -0.4f + thrown / FigurePair * 0.2f, Volume = 0.8f, MaxInstances = 6 }, NPC.Center);
            else if (Heard(FigureLock))
            {
                SoundEngine.PlaySound(SoundID.Item29 with { Pitch = 0.1f, Volume = 0.9f }, _anchor);
                Shake(_anchor, 3f);
            }
            else if (Timer == FigureOpen)
                SoundEngine.PlaySound(SoundID.Item15 with { Pitch = 0.3f, Volume = 1f }, _anchor);
            else if (Timer == FigureStrike)
            {
                SoundEngine.PlaySound(SoundID.Item122 with { Pitch = 0.2f, Volume = 0.8f }, _anchor);
                Shake(_anchor, 5f);
            }
            for (int beat = 0; beat < ChordBeats; beat++)
            {
                float t = ChordClock(beat);
                if (t == 0f)
                    SoundEngine.PlaySound(SoundID.Item25 with { Pitch = -0.3f + beat * 0.2f, Volume = 0.8f, MaxInstances = 4 }, _anchor);
                else if (t == ChordWarn)
                {
                    SoundEngine.PlaySound(SoundID.Item122 with { Pitch = 0.5f + beat * 0.15f, Volume = 0.6f, MaxInstances = 3 }, _anchor);
                    Shake(_anchor, 2.5f);
                }
            }
        }

        private void DrawFigure(SpriteBatch sb)
        {
            if (Timer >= FigureGone)
                return;         // догорела: иначе ещё тик рисуется как заряжающаяся
            float charge = Ramp(Timer, FigureOpen, FigureStrike);
            float strike = Timer >= FigureStrike ? 1f - Ramp(Timer, FigureStrike + FigureHold - 2, FigureGone) : 0f;
            if (FigureWhole && charge > 0f && !FillNight(sb, charge, strike))
                FillFigure(sb, charge, strike);

            bool shut = Timer >= FigureLock && Timer < FigureOpen;
            float grown = Ramp(Timer, FigureLock - 14f, FigureLock);
            for (int i = 0; i < FigureSize; i++)
            {
                if (!FigureLink(i, (i + 1) % FigureSize, out Vector2 a, out Vector2 b) || grown <= 0f)
                    continue;
                a = Snap(a);
                b = Snap(b);
                if (strike > 0f)
                {
                    if (WandererNight.DrawCord(sb, a, b, 0f, 5f + 6f * strike, strike, 0f, 1f - strike, i * 0.29f))
                        continue;
                    DrawLink(sb, a, b, 1f, RayTip * (0.7f * strike), 6);
                    DrawLink(sb, a, b, 1f, RayColor * strike, 2);
                    DrawLink(sb, a, b, 1f, Color.White * strike, 0);
                    continue;
                }
                if (shut)
                {
                    // запертая сторона — тугая толстая струна; задели — дрожит
                    float ring = Timer < ChordFirst ? 0f : ChordClock((int)(Timer - ChordFirst) / ChordGap);
                    bool blink = ring > ChordWarn - 10 && ring < ChordWarn && (int)ring / 2 % 2 == 0;
                    float burn = ring < ChordWarn ? 0f : 1f - Ramp(ring, ChordWarn + ChordBurn - 2, ChordWarn + ChordBurn + 8);
                    float wave = MathF.Sin(Timer * 1.1f) * _twang[i] * 22f;
                    if (WandererNight.DrawCord(sb, a, b, wave, 8f + 4f * burn, MathF.Max(_twang[i], burn), blink ? 1f : 0f, 0f, i * 0.29f))
                        continue;
                    DrawString(sb, a, b, wave, RayTip * (0.45f + 0.4f * MathF.Max(_twang[i], burn)), 4 + (int)(burn * 2f) * 2);
                    DrawString(sb, a, b, wave, blink ? Color.White : Color.Lerp(RayColor, Color.White, 0.3f + 0.7f * MathF.Max(_twang[i], burn)), blink || burn > 0.3f ? 2 : 1);
                    continue;
                }
                // заряжаясь, линия тоньше струны, но мерцает всё чаще: пройти можно, а стоять внутри — нет
                bool lit = charge > 0f && (int)(Timer / MathHelper.Lerp(6f, 2f, charge)) % 2 == 0;
                if (charge > 0f)
                    DrawLink(sb, a, b, grown, RayTip * (0.2f + 0.35f * charge), 2);
                DrawLink(sb, a, b, grown, (lit ? Color.White : LineColor) * (0.4f + 0.4f * charge), 0);
            }
            if (shut)
                DrawChords(sb);
        }

        private void DrawChords(SpriteBatch sb)
        {
            for (int beat = 0; beat < ChordBeats; beat++)
            {
                float t = ChordClock(beat);
                if (t < 0f || t >= ChordWarn + ChordBurn + 10)
                    continue;
                for (int k = 0; k < ChordLines; k++)
                {
                    (int i, int j) = Chord(ChordKind(beat), k);
                    if (!FigureLink(i, j, out Vector2 a, out Vector2 b))
                        continue;
                    if (t < ChordWarn)
                    {
                        // тянется от звезды к звезде, наливается и перед ударом мигает
                        float warn = t / ChordWarn;
                        bool lit = t > ChordWarn - 10 && (int)t / 2 % 2 == 0;
                        DrawLink(sb, a, b, Ease(Ramp(t, 0f, 12f)), RayTip * (0.2f + 0.35f * warn), 2);
                        DrawLink(sb, a, b, Ease(Ramp(t, 0f, 12f)), (lit ? Color.White : LineColor) * (0.55f + 0.45f * warn), 0);
                        continue;
                    }
                    float left = 1f - Ramp(t, ChordWarn + ChordBurn - 2, ChordWarn + ChordBurn + 10);
                    float shake = MathF.Sin(t * 1.9f + k) * 10f * left;
                    if (WandererNight.DrawCord(sb, a, b, shake, 5f + 9f * left, left, 0f, 1f - left, beat * 0.31f + k * 0.17f + 0.4f))
                        continue;
                    DrawString(sb, a, b, shake, RayTip * (0.6f * left), 8);
                    DrawString(sb, a, b, shake, RayColor * left, 4);
                    DrawString(sb, a, b, shake, Color.White * left, 1);
                }
            }
        }

        // Струна между точками, выгнута посередине на bend
        private static void DrawString(SpriteBatch sb, Vector2 a, Vector2 b, float bend, Color color, int edge)
        {
            if (MathF.Abs(bend) < 1f)
            {
                DrawLink(sb, a, b, 1f, color, edge);
                return;
            }
            Vector2 way = b - a, side = Vector2.Normalize(new Vector2(-way.Y, way.X));
            int steps = (int)(way.Length() / 1.7f);
            var pen = new Pen(sb, color, edge);
            for (int i = 4; i <= steps - 4; i++)
            {
                float t = i / (float)steps;
                Vector2 p = a + way * t + side * (MathF.Sin(t * MathHelper.Pi) * bend);
                pen.Put((int)MathF.Round(p.X / 2f), (int)MathF.Round(p.Y / 2f));
            }
            pen.Lift();
        }

        // Внутренность фигуры: перед ударом в ней проступает звёздная рябь, в удар она вспыхивает вся
        private void FillFigure(SpriteBatch sb, float charge, float strike)
        {
            Span<float> cross = stackalloc float[FigureSize];
            float top = float.MaxValue, bottom = float.MinValue;
            foreach (int star in _figure)
            {
                top = MathF.Min(top, Main.npc[star].Center.Y);
                bottom = MathF.Max(bottom, Main.npc[star].Center.Y);
            }
            int gap = strike > 0f ? 2 : 6;          // заряжается — редкими строками, бьёт — сплошь
            for (int y = (int)(top / 2f) * 2; y < bottom; y += gap)
            {
                // Вспышка — полосами перелива, как подкладка мешка, а не ровным стеклом
                Color wash = strike > 0f ? Color.Lerp(IrisColor(y * 0.0016f + _seed * 0.1f), Color.White, 0.25f * strike) * ((y / 2 % 3 == 0 ? 0.40f : 0.68f) * strike)
                    : new Color(92, 60, 220) * (0.26f * charge);
                wash.A = (byte)(wash.A * 0.2f);
                int n = 0;
                for (int i = 0, j = FigureSize - 1; i < FigureSize; j = i++)
                {
                    Vector2 a = Main.npc[_figure[i]].Center, b = Main.npc[_figure[j]].Center;
                    if (a.Y > y != b.Y > y)
                        cross[n++] = a.X + (y - a.Y) / (b.Y - a.Y) * (b.X - a.X);
                }
                for (int i = 1; i < n; i++)
                    for (int j = i; j > 0 && cross[j - 1] > cross[j]; j--)
                        (cross[j - 1], cross[j]) = (cross[j], cross[j - 1]);
                for (int i = 0; i + 1 < n; i += 2)
                {
                    int x0 = (int)(cross[i] / 2f) * 2, x1 = (int)(cross[i + 1] / 2f) * 2;
                    Pixels(sb, new Vector2(x0, y), x1 - x0, 2, wash);
                }
            }
            // звёздочки внутри: чем ближе удар, тем их больше
            int specks = (int)(charge * 60f);
            for (int i = 0; i < specks; i++)
            {
                Vector2 p = _anchor + new Vector2((HashOf(_seed, i + 50) - 0.5f) * 600f, (HashOf(_seed, i + 150) - 0.5f) * 540f);
                if (InFigure(p))
                    Cross(sb, Snap(p), (int)(Timer / 4f + i) % 3 == 0 ? 2 : 1, (strike > 0f ? Color.White : IrisColor(i * 0.13f)) * (strike > 0f ? strike : 0.5f + 0.5f * charge));
            }
        }

        // --- Заплатки: срывает с мешка три, они держатся у игрока; он колет посохом в подкладку, а конец ---
        // выходит из заплатки. Ритм: по одной, парой, все три; после каждого удара они на новых местах.

        internal const int PatchCount = 3;
        private const int PatchTear = 10, PatchTearGap = 12, PatchEnd = 262;
        internal const int PatchWarn = 24, PatchJab = 24;
        // Когда удар и кто бьёт (биты)
        internal static readonly (int At, int Who)[] PatchBeats = { (84, 1), (112, 2), (140, 4), (172, 3), (218, 7) };

        private static readonly Color[] PatchPaints = { new(240, 140, 70), new(120, 220, 130), new(200, 130, 250) };

        internal static Color PatchTone(int paint) => PatchPaints[paint];

        internal bool PatchesUp => State == EState.Patches;

        internal int Seed => _seed;

        // Цвет заплатки: 0 — рыжая, 1 — зелёная, 2 — лиловая
        internal int PatchPaint(int order) => (order + _seed) % PatchCount;

        private int PatchesAct
        {
            get
            {
                float tear = Timer - PatchTear;
                if (tear < 0f)
                    return -1;
                if (tear < PatchTearGap * PatchCount)
                    return Clip(tear % PatchTearGap, ThrowFirst, [4, 4, 4]);
                foreach ((int at, _) in PatchBeats)
                {
                    float since = Timer - at;
                    if (since >= -PatchWarn && since < PatchJab)
                        return since < -4f ? StabFirst : since < 13f ? StabFirst + 1 : StabFirst + 2;
                }
                return -1;
            }
        }

        private float PatchFlare
        {
            get
            {
                float flare = 0f;
                foreach ((int at, _) in PatchBeats)
                    flare = MathF.Max(flare, Pulse(Ramp(Timer, at - PatchWarn, at)));
                return flare;
            }
        }

        private void Patches(Player target)
        {
            FaceTarget(target);
            StepTo(target.Center + new Vector2(Side * (WalkDistance + 150f), -WalkHeight));    // заплаткам нужно место
            float tear = Timer - PatchTear - 8f;
            if (Server && tear >= 0f && tear < PatchTearGap * PatchCount && tear % PatchTearGap == 0f)
                Throw(ModContent.ProjectileType<WandererPatch>(), StarWorld(Star.HandNear), new Vector2(NPC.direction * 16f, -5f), StaffDamage, NPC.whoAmI, (int)tear / PatchTearGap);
            foreach ((int at, _) in PatchBeats)
            {
                if (Timer == at)
                    NPC.velocity -= new Vector2(NPC.direction * 2f, 0f);        // всем весом в удар
            }
            if (Timer >= PatchEnd)
                Finish(target);
        }

        private void PatchesSounds()
        {
            float tear = Timer - PatchTear - 8f;
            if (tear >= 0f && tear < PatchTearGap * PatchCount && tear % PatchTearGap == 0f)
                SoundEngine.PlaySound(SoundID.Item17 with { Pitch = -0.5f + tear / PatchTearGap * 0.2f, Volume = 1f, MaxInstances = 3 }, NPC.Center);
            foreach ((int at, _) in PatchBeats)
            {
                if (Timer != at)
                    continue;
                SoundEngine.PlaySound(SoundID.DD2_MonkStaffSwing with { Pitch = 0.1f, Volume = 0.9f, MaxInstances = 3 }, NPC.Center);
                Shake(NPC.Center, 2f);
            }
        }

        // Дыра в подкладке, куда уходит посох: горит цветом той заплатки, из которой он выйдет
        private void DrawStab(SpriteBatch sb)
        {
            foreach ((int at, int who) in PatchBeats)
            {
                float since = Timer - at;
                if (since < -PatchWarn || since >= PatchJab)
                    continue;
                float power = since < 0f ? Ramp(since, -PatchWarn, -2f) : 1f - Ramp(since, 8f, PatchJab);
                Vector2 hole = Snap(StarWorld(since < -4f ? Star.Clasp : Star.StaffTop));
                if (since < -4f)
                    hole = Snap(Mouth);
                int ring = 0;
                for (int k = 0; k < PatchCount; k++)
                {
                    if ((who & 1 << k) == 0)
                        continue;
                    Color paint = PatchPaints[PatchPaint(k)];
                    float radius = 10f + ring * 9f + (since < 0f ? 26f * (1f - power) : since * 2.4f);
                    DrawArc(sb, hole, radius, 0f, MathHelper.TwoPi, paint * power, 2);
                    DrawArc(sb, hole, radius, 0f, MathHelper.TwoPi, Color.White * (power * 0.7f), 0);
                    ring++;
                }
                if (since is >= 0f and < 10f)
                    DrawStar(sb, hole, 5, false, 1f, 1f - since / 10f, 1f);
            }
        }
    }
}
