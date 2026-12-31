using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using SoADev.Common.Graphics;

namespace SoADev.Content.NPCs.Bosses
{
    // Срыв: конец вознесения. Рывок сквозь остаток неба, врата раскрываются навстречу, он уже тянется через порог —
    // и на сильной доле они захлопываются и гаснут. Лестница рассыпается, он летит вниз, пробивает собой звёздный
    // круг, и дальше падают все вместе. Падение подхватывает Полярная звезда (.Pole.cs): она начинается прямо в нём.
    // Счёт — _slip, тики с начала рывка; рывок ждёт такта (.Turn.cs), а SlipShut — ровно два такта, поэтому и удар
    // врат — на такте, и с него же вступает новая часть песни.
    public partial class VoidWanderer
    {
        // Рвётся, у порога, врата захлопнулись, лестница сыплется, пробил круг, дальше — Полярная звезда
        private const int SlipRush = 22, SlipReach = 160, SlipShut = 180, SlipBreak = 208, SlipDisc = 238, SlipEnd = 262;
        private const float SillDrop = 64f, Recoil = 26f;       // порог ниже середины врат; удар отбрасывает его ещё на столько
        private const float DropSpeed = 18f;                    // так быстро круг и все на нём летят вниз
        private const int ShardTicks = 64;

        private float _slipHeard;       // до какого тика срыва звуки уже сыграны

        private int SlipAct => _slip switch
        {
            < SlipRush => BraceFirst + 1,
            < SlipReach => LeapFirst + 1,
            < SlipShut => HeaveFirst,               // обе руки вверх, к свету
            < SlipShut + 9 => HeaveFirst + 1,
            < SlipBreak + 8 => PuppetFirst + 3,     // руки опустились
            _ => DiveFirst + 1,
        };

        // true — срыв кончился, он уже под Полярной звездой
        private bool Slip(Vector2 stair)
        {
            if (Server && _slip >= SlipEnd)
            {
                Enter(EState.Pole);
                return true;
            }
            if (_slip < SlipBreak)
            {
                Vector2 sill = GateAt + new Vector2(0f, SillDrop + Recoil * Ease(Ramp(_slip, SlipShut, SlipShut + 7)));
                FlyTo(Vector2.Lerp(stair, sill, Ease(Ramp(_slip, SlipRush, SlipReach))), 1f, 30f);
            }
            else
                FlyTo(SceneAt + new Vector2(0f, SillDrop + Recoil - GateLow + Dropped(_slip - SlipBreak)), 1f, 44f);
            return false;
        }

        // На сколько он упал относительно круга: до самого круга разгоняется, а дальше летит вровень со всеми
        private static float Dropped(float t)
        {
            const float pull = 0.18f, free = SlipDisc - SlipBreak, slack = 20f;
            float past = MathF.Max(0f, t - free);
            t = MathF.Min(t, free);
            return pull * t * t + 2f * pull * free * slack * (1f - MathF.Exp(-past / slack));
        }

        // Тики с тех пор, как круг разбит; меньше нуля — цел
        private float DiscGone => State switch
        {
            EState.Ladder => _slip - SlipDisc,
            EState.Pole when Fell => SlipEnd - SlipDisc + Timer,
            _ => -1f,
        };

        // ---------- ЗВУК И ИСКРЫ ----------

        private void SlipSounds()
        {
            bool Now(int at) => _slip >= at && _slipHeard < at;

            if (Now(2))
            {
                SoundEngine.PlaySound(SoundID.Item35 with { Pitch = -0.8f, Volume = 1f }, NPC.Center);
                SoundEngine.PlaySound(SoundID.DD2_ExplosiveTrapExplode with { Pitch = -0.3f, Volume = 0.8f }, NPC.Center);
                Shake(NPC.Center, 8f);
            }
            if (Now(SlipRush))
                SoundEngine.PlaySound(SoundID.DD2_BetsyWindAttack with { Pitch = 0.1f, Volume = 1f }, SceneAt);
            if (Now(SlipReach - 40))
                SoundEngine.PlaySound(SoundID.DD2_EtherianPortalOpen with { Pitch = 0.2f, Volume = 1f }, GateAt);
            if (_slip > SlipRush && _slip < SlipReach && _slip % 7 == 0)
                Note((_slip - SlipRush) / 7, 0.55f);        // последний рывок — бегом по той же гамме
            if (Now(SlipShut))
            {
                SoundEngine.PlaySound(SoundID.Item37 with { Pitch = -1f, Volume = 1f }, GateAt);
                SoundEngine.PlaySound(SoundID.Item14 with { Pitch = -0.7f, Volume = 1f }, GateAt);
                SoundEngine.PlaySound(SoundID.DD2_ExplosiveTrapExplode with { Pitch = -0.7f, Volume = 1f }, GateAt);
                Shake(SceneAt, 15f);
                for (int i = 0; i < 70; i++)
                    Spark(GateAt + new Vector2(Main.rand.NextFloat(-10f, 10f), Main.rand.NextFloat(-260f, 260f)), new Vector2(Main.rand.NextFloat(-9f, 9f), Main.rand.NextFloat(-2f, 5f)), Main.rand.NextFloat(1f, 1.8f));
            }
            if (Now(SlipBreak))
                SoundEngine.PlaySound(SoundID.Item27 with { Pitch = -0.3f, Volume = 0.9f }, SceneAt);
            if (_slip > SlipBreak && _slip < SlipDisc && _slip % 4 == 0)
                Note((SlipDisc - _slip) / 4, 0.5f);         // и та же гамма — вниз
            if (Now(SlipDisc))
            {
                SoundEngine.PlaySound(SoundID.Item27 with { Pitch = -0.7f, Volume = 1f }, SceneAt);
                SoundEngine.PlaySound(SoundID.Shatter with { Pitch = -0.4f, Volume = 1f }, SceneAt);
                SoundEngine.PlaySound(SoundID.DD2_BetsyWindAttack with { Pitch = -0.6f, Volume = 1f }, SceneAt);
                Shake(SceneAt, 13f);
                for (int i = 0; i < 80; i++)
                    Spark(SceneAt + new Vector2(Main.rand.NextFloat(-DiscHalf, DiscHalf), Main.rand.NextFloat(-14f, 14f)), new Vector2(Main.rand.NextFloat(-5f, 5f), Main.rand.NextFloat(-9f, 2f)), Main.rand.NextFloat(1f, 1.8f));
            }
            _slipHeard = _slip;
        }

        private void SlipDust()
        {
            if (_slip < SlipRush)
                Spark(NPC.Center + Main.rand.NextVector2Circular(40f, 80f), Main.rand.NextVector2Circular(5f, 5f), 1.3f);
            else if (_slip < SlipShut)
            {
                // свет из-за врат тянется к нему навстречу
                Vector2 from = GateAt + Main.rand.NextVector2Circular(40f, 160f);
                Spark(from, (NPC.Center - from) * 0.05f, 1.2f);
            }
        }

        // ---------- РИСУНОК ----------

        private const int DiscShards = 34;

        // Осколки круга: разлетаются от того места, где он его пробил, и кувыркаются — то плашмя, то ребром
        private void DrawDiscShards(SpriteBatch sb)
        {
            float t = DiscGone;
            if (t < 0f || t >= ShardTicks)
                return;
            float fade = 1f - Ramp(t, ShardTicks - 26, ShardTicks);
            Vector2 middle = State == EState.Pole ? Hub + new Vector2(0f, HubAbove) : SceneAt;
            for (int i = 0; i < DiscShards; i++)
            {
                float side = (i + 0.5f) / DiscShards * 2f - 1f, x = side * DiscHalf * (0.92f + 0.08f * Hash(i + 3));
                Vector2 at = middle + new Vector2(x + side * t * (1.5f + 5f * Hash(i + 41)), (Hash(i + 11) - 0.5f) * 34f - t * (7f + 5f * Hash(i + 23)) * (1.1f - MathF.Abs(side)) - t * 1.5f);
                // Осколок — косая плита: каждый ряд сдвинут и короче предыдущего, у каждого свой скос
                int rows = 2 + (int)(MathF.Abs(MathF.Sin(t * (0.08f + 0.12f * Hash(i + 71)) + i)) * (5f + 7f * Hash(i + 83)));
                float wide = 16f + 44f * Hash(i + 61) * Hash(i + 62), lean = (Hash(i + 91) - 0.5f) * 5f, taper = wide / rows * (0.3f + 0.6f * Hash(i + 97));
                Vector2 corner = Snap(at - new Vector2(wide / 2f, rows));
                Color glass = Color.Lerp(NightEdge, IrisColor(Hash(i)), 0.38f) * fade;
                for (int row = 0; row < rows; row++)
                {
                    int from = (int)MathF.Round((lean + taper * 0.5f) * row / 2f) * 2, length = Math.Max(2, (int)((wide - taper * row) / 2f) * 2);
                    Pixels(sb, corner + new Vector2(from - 2f, row * 2f), length + 4, row == rows - 1 ? 4 : 2, NightEdge * (0.85f * fade));
                    Pixels(sb, corner + new Vector2(from, row * 2f), length, 2, row == 0 ? RayColor * fade : row == 1 && i % 2 == 0 ? Thread * (0.7f * fade) : glass);
                }
                if (i % 4 == 0)
                    DrawStar(sb, corner + new Vector2((int)wide / 4 * 2, 0f), 2, i % 8 == 0, 1f, 1f - Ramp(t, 0f, 16f), fade);
            }
        }
    }
}
