using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using SoADev.Common.Config;
using SoADev.Common.Graphics;
using SoADev.Common.Graphics.Particles;

namespace SoADev.Content.NPCs.Bosses.KingCrab
{
    // КОРОНА — ГРОМООТВОД. Металлический трезубец торчит выше всего на пустом берегу, поэтому шторм бьёт
    // именно в него, и это видно заранее:
    //   • шторм над ареной — по зубцам изредка проскакивает искра;
    //   • перед ударом (агония, созыв моря) искры учащаются, и с острия навстречу тучам растёт тонкий разряд;
    //   • молния приходит ровно в остриё. В сцене CrownCall на острие стоит шар: разряд растёт с его верхушки (King_crab.CallOrb.cs).
    // Только картинка, у каждого клиента своя. Погода босса выключена в настройках — нет ни искр, ни молний.
    public partial class King_crab
    {
        private const float RodStormMin = 0.3f;        // слабее шторм — зубцы молчат
        private const int RodSparkGapCalm = 150;       // тиков между искрами в начале шторма
        private const int RodSparkGapStorm = 70;       // и на его пике
        private const int RodSparkGapCharged = 4;      // и перед самым ударом
        private const int RodSparkLife = 7;
        private const int RodReseed = 3;               // разряд перескакивает, а не плывёт
        private const float RodStreamerMin = 26f;      // длина разряда с острия, px
        private const float RodStreamerMax = 210f;
        private const float RodStreamerOrb = 420f;     // с шара — почти до туч: по нему молния и придёт
        private const int AgonyChargeTicks = 34;       // агония: столько корона копит заряд до удара
        private const int RodStrikeLead = 3;           // = лидер молнии (KingCrabStorm.StrikeLeaderTicks)
        private const float AgonyStrikeSize = 1.3f;
        // Концы зубцов от основания короны, px спрайта (KingCrabCrown.png): острие и жемчужины по бокам
        private static readonly Vector2[] RodTips = { new(0f, -74f), new(-27f, -65f), new(27f, -65f), new(-41f, -61f), new(41f, -61f) };
        private static readonly Color RodCore = new(240, 248, 255);
        private static readonly Color RodEdge = new(140, 190, 255);
        private static readonly Color RodHalo = new(60, 110, 255, 110);

        private int _agonyCharge;      // тиков до удара агонии
        private int _rodWait = RodSparkGapCalm, _rodSpark, _rodFrom, _rodTo, _rodSeed;

        // Погода босса выключена — молний нет, даже если на море свой шторм: искрить не к чему
        private static float RodStorm => SoAClientConfig.Instance.BossWeather ? KingCrabStorm.Intensity : 0f;

        private bool RodUp => _crownMode == CrownMode.Seated && !BurrowBuried && !BodyInsideGround;

        // Конец зубца в мире; корона слетела — там, где она лежит
        private Vector2 RodTip(int prong = 0)
        {
            Vector2 seat = _crownMode == CrownMode.Seated ? CrownSeatWorld(out float rot) : CrownLooseSeat(out rot);
            return seat + (RodTips[prong] * NPC.scale).RotatedBy(rot);
        }

        private Vector2 CrownLooseSeat(out float rot)
        {
            rot = _crownRot;
            return _crownPos;
        }

        // Заряд 0..1: насколько близок удар в корону
        private float RodCharge()
        {
            if (_agonyCharge > 0)
                return 1f - _agonyCharge / (float)AgonyChargeTicks;
            if (State != CrabState.CrownCall || _callBurst >= 0)
                return 0f;
            float hush = MathHelper.Clamp((CallAge - CallHushTick) / (WarCallTicks - CallHushTick), 0f, 1f);
            return 0.35f * CallGather * CallGather + 0.65f * hush;
        }

        // Агония: сначала заряд, потом удар — молния не берётся ниоткуда. Без шторма такт сразу
        private void BeginAgonyCharge() => _agonyCharge = RodStorm >= RodStormMin ? AgonyChargeTicks : 1;

        // Клиент, каждый тик после UpdateCrown
        private void UpdateCrownRod()
        {
            if (_agonyCharge > 0)
            {
                if (State is CrabState.CrownCall or CrabState.Dying)
                    _agonyCharge = 0; // у этих сцен молния своя
                else if (--_agonyCharge == RodStrikeLead)
                    KingCrabStorm.StrikeAt(RodTip(), AgonyStrikeSize);
                else if (_agonyCharge == 0)
                    OnDesperateBeat();
            }

            if (_rodSpark > 0)
                _rodSpark--;
            float storm = RodStorm;
            if (storm < RodStormMin || !RodUp || State == CrabState.Dying)
                return;

            float charge = RodCharge();
            if (charge > 0f)
            {
                Vector2 tip = RodTip();
                SoAParticles.AddLight(tip, RodEdge, 0.25f + 0.9f * charge, 2);
                if (Main.rand.NextFloat() < 0.15f + 0.6f * charge)
                {
                    Dust d = Dust.NewDustPerfect(RodTip(Main.rand.Next(RodTips.Length)) + Main.rand.NextVector2Circular(6f, 6f),
                        DustID.Electric, new Vector2(Main.rand.NextFloatDirection() * 1.2f, -Main.rand.NextFloat(0.5f, 2.5f)));
                    d.noGravity = true;
                    d.scale = Main.rand.NextFloat(0.4f, 0.55f + 0.35f * charge);
                }
                if (EveryTicks(9))
                    SoundEngine.PlaySound(SoundID.Item93 with { Pitch = -0.3f + 0.8f * charge, Volume = 0.12f + 0.3f * charge, MaxInstances = 3 }, tip);
            }

            if (--_rodWait > 0)
                return;
            float calm = MathHelper.Lerp(RodSparkGapCalm, RodSparkGapStorm, MathHelper.Clamp(storm, 0f, 1f));
            _rodWait = (int)(MathHelper.Lerp(calm, RodSparkGapCharged, MathF.Sqrt(charge)) * Main.rand.NextFloat(0.6f, 1.4f)) + 1;
            _rodSpark = RodSparkLife;
            _rodSeed = Main.rand.Next(10000);
            // Соседние зубцы: острие с жемчужиной или жемчужина с крайней
            int side = Main.rand.Next(2);
            bool inner = Main.rand.NextBool();
            _rodFrom = inner ? 0 : 1 + side;
            _rodTo = inner ? 1 + side : 3 + side;
            if (charge <= 0f)
            {
                Vector2 at = RodTip(_rodTo);
                SoAParticles.AddLight(at, RodEdge, 0.5f, 5);
                SoundEngine.PlaySound(SoundID.Item93 with { Pitch = 0.6f, Volume = 0.1f, MaxInstances = 2 }, at);
            }
        }

        // Поверх короны и клешней
        private void DrawCrownRod(SpriteBatch sb)
        {
            if (!RodUp || RodStorm < RodStormMin || State == CrabState.Dying)
                return;
            float charge = RodCharge();
            if (_rodSpark <= 0 && charge <= 0f)
                return;

            if (charge > 0f)
            {
                SoAVfx.BeginAdditive(sb);
                Color glow = RodEdge * (0.25f + 0.5f * charge);
                glow.A = 0;
                SoAVfx.DrawTintedGlow(sb, RodTip(), new Vector2(26f + 50f * charge), glow);
                SoAVfx.EndAdditive(sb);
            }

            int step = (int)(Main.GameUpdateCount / RodReseed);
            SoAVfx.BeginPixelDeferred(sb);
            if (_rodSpark > 0)
            {
                PixelLightning.Draw(RodTip(_rodFrom), RodTip(_rodTo), _rodSeed + _rodSpark / RodReseed, RodCore, RodEdge,
                    segment: 9f, jag: 8f, forkChance: 0f, width: 1, halo: RodHalo);
            }
            if (charge > 0.12f)
            {
                DrawStreamer(0, charge, step);
                if (charge > 0.45f)
                {
                    DrawStreamer(1, (charge - 0.3f) * 0.7f, step + 311);
                    DrawStreamer(2, (charge - 0.3f) * 0.7f, step + 733);
                }
            }
            SoAVfx.EndPixelBatch(sb);
        }

        // Встречный разряд: с зубца к тучам, тем длиннее, чем ближе удар
        private void DrawStreamer(int prong, float charge, int seed)
        {
            float wave = 0.75f + 0.25f * MathF.Sin(seed * 2.4f);
            bool orb = State == CrabState.CrownCall;
            float length = MathHelper.Lerp(RodStreamerMin, orb ? RodStreamerOrb : RodStreamerMax, charge * charge) * wave;
            Vector2 from = orb ? _callOrbAt + (-MathHelper.PiOver2 + RodTips[prong].X * 0.02f).ToRotationVector2() * OrbSize() * 0.95f : RodTip(prong);
            Vector2 to = from + new Vector2(MathF.Sin(seed * 1.7f) * length * 0.22f, -length);
            PixelLightning.Draw(from, to, seed, RodCore, RodEdge, segment: 13f, jag: 8f, forkChance: 0.22f * charge,
                width: prong == 0 && charge > 0.7f ? 2 : 1, halo: RodHalo);
        }
    }
}
