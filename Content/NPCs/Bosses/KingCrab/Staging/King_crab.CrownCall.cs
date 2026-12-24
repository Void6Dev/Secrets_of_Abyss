using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.GameContent;
using Terraria.ID;
using SoA.Common.Config;
using SoA.Common.Graphics;
using SoA.Common.Graphics.Particles;
using SoA.Content.Projectiles;

namespace SoA.Content.NPCs.Bosses.KingCrab
{
    // ВСТУПЛЕНИЕ БОРЬБЫ ЗА КОРОНУ (стейт CrownCall). Ни слова на экране: что корону сбило и что за неё
    // теперь дерутся, видно из самой сцены.
    //   • оседает — корона съехала, мир теряет цвет, ветер тянет к морю;
    //   • зовёт море — вода бежит к нему по песку и смыкается вокруг, толчки всё чаще;
    //   • тишина — водоворот сжался, вокруг короны трещат искры;
    //   • молния в корону — вода лопается, по берегу в обе стороны бежит вал;
    //   • камера провожает корону, пока та не упадёт в песок.
    // Сервер в конце только сбивает корону (BreakWarShield), всё остальное — картинка клиента по Timer
    // и меткам клипа crown_call.
    public partial class King_crab
    {
        private const int WarCallTicks = 210;
        private const int CallRiseTick = 44;           // вода пошла из песка
        private const int CallFullTick = 150;          // сомкнулась над королём
        private const int CallHushTick = 174;
        private const int CallBoltLead = 3;            // лидер молнии: разряд бьёт ровно в конце
        private const int CallBurstTicks = 26;
        private const int CallCrownCamTicks = 130;     // предел: обычно камеру отпускает упавшая корона
        private const int CallCrownRestTicks = 28;     // столько ещё смотрим на неё в песке
        private const float CallLaunchSpeed = 4.5f;
        private const float CallLaunchLift = 13.5f;    // взлетает высоко: успеть её проводить и добежать
        private const float CallFlowMin = 2.4f;
        private const float CallFlowMax = 11f;
        private const float CallDesaturate = 0.6f;
        private const float CallBoltSize = 2.4f;
        private const int CallSurgeTicks = 54;         // вал, что расходится от короля после удара
        private const float CallSurgeSpeed = 21f;
        private const float CallSurgeHeight = 112f;
        private const float CallSheetReach = 860f;     // накат: отсюда вода бежит по песку к королю
        private const float CallSheetInner = 150f;     // здесь уходит под водоворот
        private const float CallSheetSpeed = 24f;      // первый вал и последний отлив, px за тик
        private const int CallSheetColumn = 4;
        private const float CallSheetAlpha = 0.9f;
        private static readonly Color CallSheetBody = new(58, 158, 222);
        private static readonly Color CallSheetDeep = new(28, 92, 168);

        // Только клиент
        private bool _callRunning, _callBolt, _callCrownFell;
        private int _callPulse;
        private float _callPulseGlow, _callFlow;
        private int _callBurst = -1;                   // тиков с разрыва, < 0 — не было
        private int _callCrownCam;

        private float CallAge => WarCallTicks - Timer;
        private float CallGather => MathHelper.Clamp((CallAge - CallRiseTick) / (CallFullTick - CallRiseTick), 0f, 1f);
        private float CallHush => MathHelper.Clamp((CallAge - CallHushTick) / 12f, 0f, 1f);

        // Каждый тик из UpdateWarCrown
        private void UpdateCrownCall()
        {
            _callPulseGlow *= 0.86f;
            if (_callBurst >= 0 && _callBurst < CallSurgeTicks)
            {
                _callBurst++;
                SpraySurge();
            }

            // У клиента Timer дойдёт до нуля раньше, чем сервер пришлёт новый стейт
            if (State == CrabState.CrownCall && _callBurst < 0)
            {
                _callRunning = true;
                _callFlow += MathHelper.Lerp(CallFlowMin, CallFlowMax, CallGather * CallGather) * (1f - 0.75f * CallHush) / 60f;
                if (CallAge >= CallRiseTick && CallAge < CallHushTick)
                    GatherCallWater();
                if (CallAge >= CallHushTick)
                    CrackleCrown();
                if (Timer <= CallBoltLead && !_callBolt)
                {
                    _callBolt = true;
                    KingCrabStorm.StrikeAt(CrownSeatWorld(out _), CallBoltSize);
                }
            }
            if (_callRunning && (State != CrabState.CrownCall || Timer <= 0f))
            {
                _callRunning = false;
                CallClimax();
            }
            FollowFallingCrown();
        }

        // Море бежит к королю по песку с обеих сторон и поднимается вокруг него
        private void GatherCallWater()
        {
            float gather = CallGather;
            int count = 1 + (int)(4f * gather);
            for (int i = 0; i < count; i++)
            {
                float side = Main.rand.NextBool() ? 1f : -1f;
                float x = NPC.Center.X + side * Main.rand.NextFloat(300f, 820f);
                float ground = KingCrabTidalWall.GroundBelow(x, NPC.Bottom.Y - 200f, 500f);
                if (float.IsNaN(ground))
                    continue;
                float speed = Main.rand.NextFloat(7f, 11f) + 7f * gather;
                Vector2 from = new(x, ground - Main.rand.NextFloat(4f, 26f));
                Vector2 to = new(NPC.Center.X + side * 170f, NPC.Bottom.Y - Main.rand.NextFloat(6f, 60f));
                Vector2 velocity = (to - from).SafeNormalize(Vector2.UnitX) * speed;
                int life = (int)(Vector2.Distance(from, to) / speed);
                if (i % 2 == 0)
                    SoAParticles.SpawnStreak(from, velocity, FoamRim, 2f, gravity: 0f, life: life, lengthPerSpeed: 4f);
                else
                    SoAParticles.SpawnDroplet(from, velocity, WaterSprayColor, Main.rand.NextBool(3) ? 4f : 2f, life, gravity: 0f, drag: 1f);
            }
            // Капли срываются с песка вверх: дождь здесь идёт наоборот
            if (Main.rand.NextFloat() < 0.35f + 0.65f * gather)
            {
                Vector2 at = NPC.Bottom + new Vector2(Main.rand.NextFloatDirection() * 420f, -4f);
                SoAParticles.SpawnDroplet(at, new Vector2(0f, -Main.rand.NextFloat(2f, 5f + 4f * gather)), WaterSprayColor,
                    Main.rand.NextBool(4) ? 4f : 2f, Main.rand.Next(40, 70), gravity: -0.03f, drag: 0.995f);
            }
        }

        private void CrackleCrown()
        {
            if (!EveryTicks(2))
                return;
            Vector2 at = CrownSeatWorld(out _) + Main.rand.NextVector2Circular(46f, 30f);
            Dust spark = Dust.NewDustPerfect(at, DustID.Electric, Main.rand.NextVector2Circular(1.6f, 1.6f));
            spark.noGravity = true;
            spark.scale = Main.rand.NextFloat(0.5f, 0.9f);
        }

        // ---------- Метки клипа crown_call ----------

        private void OnCallSlump()
        {
            SandImpact(NPC.Bottom, Tier.Medium, hot: false);
            ShockBody(new Vector2(0f, 3f), 2f);
            SoundEngine.PlaySound(CrabSounds.ShellCrack, NPC.Center);
            SoundEngine.PlaySound(CrabSounds.KingInhale with { Pitch = -0.5f, Volume = 0.8f }, NPC.Center);
        }

        // Толчок: кольцо сходится к королю, водоворот вспыхивает. Каждый следующий выше и громче
        private void OnCallPulse()
        {
            int n = _callPulse++;
            _callPulseGlow = 0.35f + 0.1f * n;
            Vector2 heart = AnimatedBodyCenter();
            SoAImpactFx.Shock(heart, 760f + 90f * n, FoamCore, FoamRim, Math.Max(16, 28 - 2 * n), reverse: true);
            ShockBody(new Vector2(0f, -1.5f), 1f + 0.4f * n);
            ScreenRumble(0.8f + 0.5f * n);
            SoundEngine.PlaySound(CrabSounds.KingSplash with { Pitch = -0.7f + 0.17f * n, Volume = 0.4f + 0.08f * n }, NPC.Center);
            SoundEngine.PlaySound(CrabSounds.KingSlam with { Pitch = -0.8f + 0.12f * n, Volume = 0.3f + 0.08f * n }, NPC.Center);
            if (n == 0)
                SoundEngine.PlaySound(CrabSounds.KingWaveRush with { Pitch = -0.4f, Volume = 0.9f }, NPC.Center);
            ImpactLight(heart, FoamRim, 0.8f + 0.2f * n, 12);
        }

        private void OnCallHush()
        {
            SoAParticles.SpawnGlint(CrownSeatWorld(out _), CrownGoldColor, 170f, 26);
            SoundEngine.PlaySound(SoundID.Item29 with { Pitch = 0.4f, Volume = 0.5f }, NPC.Center);
        }

        private void CallClimax()
        {
            _callBurst = 0;
            _callCrownCam = CallCrownCamTicks;
            Vector2 crown = CrownSeatWorld(out _);
            Vector2 heart = NPC.Center - new Vector2(0f, 20f);

            if (LocalPlayerInFight())
                FinaleScreenFx.Impact(3, 0.6f * SoAClientConfig.FlashScale);
            Feel(Tier.Climax, Vector2.UnitY);
            ShockBody(new Vector2(0f, 5f), 4.5f);

            SoAImpactFx.Burst(crown, 420f, RoyalCore, RoyalRim, 14);
            SoAImpactFx.Shock(crown, 1000f, RoyalCore, RoyalRim, 26, delay: 2);
            SoAImpactFx.Shock(heart, 1700f, FoamCore, FoamRim, 36, delay: 5);
            SoAImpactFx.Shock(heart, 2500f, FoamCore, FoamRim, 46, delay: 11);
            SoAImpactFx.Dust(NPC.Bottom, 1500f, 80f, DustTone(NPC.Bottom), DustShade(NPC.Bottom), 100, delay: 2);
            RoyalBurst(crown, 26, 8f);
            SandImpact(NPC.Bottom, Tier.Heavy, hot: false);
            SpawnWaterSpray(NPC.Center, 70, 15f, -Vector2.UnitY, 1.6f);
            ImpactLight(crown, new Color(200, 230, 255), 3.5f, 34);
            ScreenWaveFollow(1.2f, 60f, waves: 3);
            SoundEngine.PlaySound(CrabSounds.KingRoar with { Pitch = -0.25f }, NPC.Center);
            SoundEngine.PlaySound(CrabSounds.KingSplash with { Pitch = -0.3f, Volume = 1f }, NPC.Center);

            // Водоворот разлетелся: вал бежит от короля в обе стороны, гул уходит за ним
            for (int i = 0; i < 6; i++)
            {
                float fade = 1f - i / 6f;
                ScheduleFx(4 + i * 6, () => ScreenRumble(3.5f * fade));
            }
        }

        // Корона летит с золотым хвостом; упала — вспыхивает, и камера возвращается к игроку
        private void FollowFallingCrown()
        {
            if (_callCrownCam <= 0)
                return;
            _callCrownCam--;
            if (_warOwner == CrownOnKing)
                return; // сервер ещё не прислал, что корону сбило
            if (_warOwner >= 0)
            {
                _callCrownCam = 0; // поймали
                return;
            }
            if (_warVel != Vector2.Zero)
            {
                SoAParticles.SpawnEmber(_warPos - new Vector2(0f, 14f) + Main.rand.NextVector2Circular(12f, 8f), -_warVel * 0.12f,
                    CrownGoldColor, Main.rand.NextBool(3) ? 4f : 2f, Main.rand.Next(26, 44));
                return;
            }
            if (_callCrownFell)
                return;
            _callCrownFell = true;
            _callCrownCam = Math.Min(_callCrownCam, CallCrownRestTicks);
            RoyalBurst(_warPos - new Vector2(0f, 14f), 14, 4f);
            SoundEngine.PlaySound(SoundID.Item35 with { Pitch = 0.2f }, _warPos);
        }

        // Из UpdateDirection. true — кадр ведёт вступление
        private bool DirectCrownCall()
        {
            if (State == CrabState.CrownCall)
            {
                CameraFocusFx.Frame(NPC.Center - new Vector2(0f, 70f), MathHelper.Lerp(0.45f, 0.65f, CallGather), 0.3f);
                CameraFocusFx.HoldZoom(MathHelper.Lerp(1.03f, 1.12f, CallGather) + 0.05f * CallHush);
                FinaleScreenFx.Desaturate(CallDesaturate * MathHelper.Clamp(CallAge / 30f, 0f, 1f));
                CrabSummonFx.RequestLetterbox();
                return true;
            }
            if (!InCrownWar || _callCrownCam <= 0)
                return false;
            CameraFocusFx.Frame(_crownPos - new Vector2(0f, 20f), 0.6f, 0.36f);
            CrabSummonFx.RequestLetterbox();
            return true;
        }

        // Море на горизонте поднимается вместе с королём; удар — и шквал летит уже от моря
        private bool RequestCallStorm()
        {
            if (State == CrabState.CrownCall)
            {
                KingCrabStorm.HoldLightning(); // следующая молния — та, что в корону
                KingCrabStorm.RequestSwell(MathHelper.Lerp(0.05f, 0.8f, CallGather));
                KingCrabStorm.RequestWind(WarWindInhale * (0.4f + 0.9f * CallGather) * (1f - CallHush));
                return true;
            }
            if (_callCrownCam <= 0)
                return false;
            KingCrabStorm.RequestWind(WarWindSurge);
            return true;
        }

        // Водоворот вокруг короля: тот же водяной купол, что потом станет щитом
        private bool DrawCallWater(SpriteBatch sb)
        {
            bool bursting = _callBurst >= 0;
            if (bursting ? _callBurst >= CallSurgeTicks : State != CrabState.CrownCall)
                return false;
            if (bursting)
                DrawCallSurge(sb);
            else
                DrawCallSheet(sb);
            if (bursting && _callBurst >= CallBurstTicks)
                return false;
            if (!bursting && CallAge <= CallRiseTick)
                return true;
            float squeeze = bursting ? 0.94f : 1f - 0.06f * CallHush; // перед ударом вода сжимается
            SoAVfx.BeginPixelImmediate(sb);
            new WaterDome
            {
                Center = AnimatedBodyCenter() + (bursting ? Vector2.Zero : new Vector2(0f, -10f)),
                Axes = WarShieldSize / 2f * squeeze,
                Quad = WarShieldQuad,
                Ground = FindGroundY(NPC.Center.X, NPC.Center.Y, WarShieldQuad.Y, true),
                Flow = _callFlow,
                Flash = MathHelper.Clamp(_callPulseGlow, 0f, 1f),
                Grow = bursting ? 1f : MathHelper.SmoothStep(0f, 1f, CallGather),
                Burst = bursting ? (_callBurst + 1f) / CallBurstTicks : 0f,
                Swell = bursting ? 1f : 1f + 0.8f * CallGather - 1.5f * CallHush,
                Light = 0.9f,
                Break = WaterDome.PointOn(new Vector2(0f, -0.8f)), // рвётся сверху, где ударила молния
                Hits = CallHits,
            }.Draw();
            SoAVfx.EndPixelBatch(sb);
            return true;
        }

        // Накат: тонкий слой воды на песке, гребни бегут к королю и растут вместе с водоворотом.
        // Перед ударом море отдало всё — хвост наката уходит под короля
        private void DrawCallSheet(SpriteBatch sb)
        {
            float head = CallSheetReach - (CallAge - CallRiseTick + 26f) * CallSheetSpeed;
            float tail = CallSheetReach - (CallAge - CallFullTick) * CallSheetSpeed;
            float outer = Math.Min(CallSheetReach, tail);
            float inner = Math.Max(CallSheetInner, head);
            if (outer <= inner)
                return;
            for (int side = -1; side <= 1; side += 2)
            {
                int tile = int.MinValue;
                float ground = float.NaN;
                for (float d = inner; d < outer; d += CallSheetColumn)
                {
                    float x = MathF.Floor((NPC.Center.X + side * d) / CallSheetColumn) * CallSheetColumn;
                    if ((int)(x / 16f) != tile)
                    {
                        tile = (int)(x / 16f);
                        ground = KingCrabTidalWall.GroundBelow(x, NPC.Bottom.Y - 200f, 500f);
                    }
                    if (float.IsNaN(ground))
                        continue;
                    // Гребни разной длины и скорости; к краям наката вода сходит на нет, к королю поднимается
                    float a = Math.Max(0f, MathF.Sin(d * 0.031f + CallAge * 0.26f + side));
                    float b = Math.Max(0f, MathF.Sin(d * 0.067f + CallAge * 0.41f + side * 2f));
                    float height = 5f + a * a * a * (8f + 16f * CallGather) + b * b * 5f + 14f * MathHelper.Clamp((260f - d) / 110f, 0f, 1f);
                    height *= MathHelper.Clamp((outer - d) / 120f, 0f, 1f) * MathHelper.Clamp((d - inner + 14f) / 30f, 0f, 1f);
                    int h = (int)(height / 2f) * 2;
                    if (h < 2)
                        continue;
                    DrawWaterColumn(sb, x, ground, h, a > 0.8f ? 6 : a > 0.4f ? 4 : 2);
                }
            }
        }

        // Вал после удара: крутой гребень бежит от короля, за ним тянется пологий хвост
        private void DrawCallSurge(SpriteBatch sb)
        {
            float t = _callBurst / (float)CallSurgeTicks;
            float front = SurgeFront;
            float crest = CallSurgeHeight * (1f - t * t);
            for (int side = -1; side <= 1; side += 2)
            {
                int tile = int.MinValue;
                float ground = float.NaN;
                for (float d = Math.Max(0f, front - 420f); d < front + 40f; d += CallSheetColumn)
                {
                    float x = MathF.Floor((NPC.Center.X + side * d) / CallSheetColumn) * CallSheetColumn;
                    if ((int)(x / 16f) != tile)
                    {
                        tile = (int)(x / 16f);
                        ground = KingCrabTidalWall.GroundBelow(x, NPC.Bottom.Y - 200f, 500f);
                    }
                    if (float.IsNaN(ground))
                        continue;
                    float behind = front - d;
                    float shape = behind < 0f ? MathF.Pow(1f + behind / 40f, 2.2f) : MathF.Exp(-behind / 95f);
                    float ripple = MathF.Sin(d * 0.09f - _callBurst * 0.7f) + 0.6f * MathF.Sin(d * 0.21f + _callBurst * 0.5f);
                    int h = (int)((crest * shape + 5f * ripple * Math.Min(1f, shape * 3f)) / 2f) * 2;
                    if (h < 2)
                        continue;
                    DrawWaterColumn(sb, x, ground, h, 2 + (int)(5f * shape + 1f + ripple * 0.7f) * 2);
                }
            }
        }

        private float SurgeFront => 130f + _callBurst * CallSurgeSpeed;

        // Брызги срывает с гребня вала
        private void SpraySurge()
        {
            float t = _callBurst / (float)CallSurgeTicks;
            for (int side = -1; side <= 1; side += 2)
            {
                float x = NPC.Center.X + side * SurgeFront;
                float ground = KingCrabTidalWall.GroundBelow(x, NPC.Bottom.Y - 200f, 500f);
                if (float.IsNaN(ground))
                    continue;
                for (int i = 0; i < 4; i++)
                {
                    Vector2 at = new(x - side * Main.rand.NextFloat(50f), ground - CallSurgeHeight * (1f - t * t) * Main.rand.NextFloat(0.6f, 1f));
                    SoAParticles.SpawnDroplet(at, new Vector2(side * Main.rand.NextFloat(4f, 14f), -Main.rand.NextFloat(2f, 9f)) * (1f - 0.5f * t),
                        WaterSprayColor, Main.rand.NextBool(3) ? 4f : 2f, Main.rand.Next(24, 44));
                }
            }
        }

        // Столбик воды на песке: пена сверху, тело, тёмный низ
        private static void DrawWaterColumn(SpriteBatch sb, float x, float ground, int height, int foam)
        {
            foam = Math.Clamp(foam, 2, height);
            int deep = height > 10 ? (height - foam) / 4 * 2 : 0;
            int body = height - foam - deep;
            int left = (int)(x - Main.screenPosition.X);
            int top = (int)(MathF.Floor(ground / 2f) * 2f - height - Main.screenPosition.Y);
            Texture2D pixel = TextureAssets.MagicPixel.Value;
            Rectangle source = new(0, 0, 1, 1);
            sb.Draw(pixel, new Rectangle(left, top, CallSheetColumn, foam), source, FoamCore * CallSheetAlpha);
            if (body > 0)
                sb.Draw(pixel, new Rectangle(left, top + foam, CallSheetColumn, body), source, CallSheetBody * CallSheetAlpha);
            if (deep > 0)
                sb.Draw(pixel, new Rectangle(left, top + height - deep, CallSheetColumn, deep), source, CallSheetDeep * CallSheetAlpha);
        }

        private static readonly Vector4[] CallHits = { -Vector4.UnitW, -Vector4.UnitW, -Vector4.UnitW, -Vector4.UnitW };
    }
}
