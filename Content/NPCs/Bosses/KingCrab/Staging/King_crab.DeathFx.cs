using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.GameContent;
using Terraria.Graphics.Shaders;
using Terraria.ID;
using SoADev.Common.Config;
using SoADev.Common.Graphics;
using SoADev.Common.Graphics.Particles;

namespace SoADev.Content.NPCs.Bosses.KingCrab
{
    // ЭФФЕКТЫ СЦЕНЫ СМЕРТИ (раскладка по тикам — King_crab.Cinematics.cs).
    //   • Удар током: молния бьёт в корону — король на миг белый силуэт, дальше силуэт мигает
    //     вразнобой, по контуру голубое сияние, от макушки толстые разряды бегут в клешни и лапы
    //     и уходят в грунт (там искры), по панцирю ползут ванильные искры тока (DustID.Electric).
    //     Короля трясёт. Гаснет к DeathShockEndTick; пока он лежит, изредка ещё щёлкает остаток.
    //   • Трещины — ломаные, с ответвлениями; всю сцену тлеют, после падения накаляются.
    //   • Свет из-под панциря (лучи за тушей) — только после падения: до того кадр занят короной и ключом.
    //   • Панцирь лопается тихо: треск, вспышка — и сгорает в песок шейдером (CrabRegalia DissolvePass):
    //     рваная раскалённая кромка ползёт сверху вниз, ноги и клешни крошатся по пикселям.
    public partial class King_crab
    {
        private const int DeathCrackBranches = 9;
        private const float DeathCrackCoreWidth = 2.5f;
        private const float DeathCrackGlowWidth = 8f;
        private const int DeathEdgeLights = 3;         // огоньков вдоль кромки рассыпания
        private const int DeathImpactTicks = 3;        // кадр удара в две краски, когда молния дошла (FinaleScreenFx)
        private const float DeathImpactAfterFlash = 0.3f;  // белая вспышка за ним — короткая, без молочной пелены
        private const int DeathRayCount = 9;
        private const int DeathRayBurstTicks = 40;     // вспышка лучей на кульминации
        private static readonly Color DeathRayColor = new(255, 214, 140);

        private const int DeathShockStart = 3;         // = лидер молнии (KingCrabStorm.StrikeLeaderTicks): разряд дошёл
        private const int DeathShockTicks = DeathShockEndTick - DeathShockStart;
        private const int DeathShockWhiteTicks = DeathImpactTicks + 2; // за кадром удара король ещё два тика — белый силуэт
        private const int DeathShockReseed = 2;        // разряды перескакивают, а не плывут
        private const int DeathShockCrackleInterval = 9;
        private const float DeathShockAuraPx = 4f;     // сияние за контуром, мировых px (2 арт-пикселя)
        private static readonly Vector2 DeathShockHub = new(4f, -58f); // куда ударила молния: корона на макушке
        private static readonly Color DeathShockCore = new(240, 248, 255);
        private static readonly Color DeathShockEdge = new(140, 190, 255);
        private static readonly Color DeathShockFill = new(200, 232, 255); // поверх красного панциря даёт белый
        private static readonly Color DeathShockHalo = new(60, 110, 255, 130);
        // Остаточные щелчки, пока король лежит без сознания и встаёт (тики сцены)
        private static readonly int[] DeathZapTicks = { 57, 66, 81, 99, 118 };
        private const int DeathZapTicksLong = 4;

        private bool _dissolveActive;
        private MiscShaderData _dissolveShader;

        private bool Dissolving => State == CrabState.Dying && DeathWipe() > 0f;

        // Ноги и клешни рассыпаются чуть быстрее панциря — как раньше гасли
        private float DissolvePartProgress => MathHelper.Clamp(DeathWipe() * 1.4f, 0f, 1f);

        // Линия рассыпания в долях высоты спрайта — та же формула, что в DissolvePS
        private static float DissolveLine(float wipe) => wipe * (1f + 2f * 0.05f + 0.14f) - 0.05f - 0.07f;

        // Насколько трещины накалены: всю сцену тлеют, после падения накаляются втрое
        private const float DeathCrackIdle = 0.55f;

        private float DeathCrackCharge()
        {
            float t = MathHelper.Clamp((DeathElapsed - DeathCollapseTick) / (float)(DeathBurstTick - DeathCollapseTick), 0f, 1f);
            return DeathCrackIdle + 1.15f * t * t;
        }

        #region Рассыпание

        // Всё, что нарисовано между Begin и End, рассыпается. Вне рассыпания — ничего не делает
        private void BeginDissolve(SpriteBatch sb, float progress, bool crumble)
        {
            if (!Dissolving)
                return;
            SoAVfx.BeginPixelImmediate(sb);
            _dissolveShader ??= GameShaders.Misc["SoADev:CrabDissolve"];
            _dissolveShader.Shader.Parameters["uProgress"]?.SetValue(progress);
            _dissolveShader.Shader.Parameters["uMode"]?.SetValue(crumble ? 1f : 0f);
            _dissolveActive = true;
        }

        // Перед каждым Draw части: шейдеру нужен размер именно её текстуры (пиксели 2x2)
        private void PrepareDissolve(Texture2D tex)
        {
            if (!_dissolveActive || tex == null)
                return;
            _dissolveShader.Shader.Parameters["uTexSize"]?.SetValue(new Vector2(tex.Width, tex.Height));
            _dissolveShader.Apply();
        }

        private void EndDissolve(SpriteBatch sb)
        {
            if (!_dissolveActive)
                return;
            _dissolveActive = false;
            SoAVfx.EndPixelBatch(sb);
        }

        #endregion

        #region Разряд

        // Часы разряда: сцена смерти — или молния, ударившая в шар над короной (King_crab.CallOrb.cs)
        private float ShockClock => State == CrabState.Dying ? DeathElapsed
            : _callBurst >= 0 ? _callBurst + DeathShockStart : 0f;

        // Сила разряда: 1 сразу после удара, держится и гаснет к DeathShockEndTick; 0 вне его
        private float DeathShock()
        {
            if (TideDeath) // от волны умирает без разряда
                return 0f;
            float t = (ShockClock - DeathShockStart) / DeathShockTicks;
            return t < 0f || t >= 1f ? 0f : 1f - t * t * t;
        }

        private int DeathShockStep => (int)(ShockClock / DeathShockReseed);

        private static float StepHash(int step, int salt)
            => new Terraria.Utilities.UnifiedRandom(step * 7919 + salt * 131).NextFloat();

        // Белый силуэт поверх туши: первые тики — целиком, дальше мигает вразнобой, всё реже.
        // Только «есть» или «нет»: полупрозрачная заливка поверх красного выходила бледно-розовой
        private float DeathShockStrobe()
        {
            float shock = DeathShock();
            if (shock <= 0f)
                return 0f;
            float e = ShockClock - DeathShockStart;
            if (e < DeathShockWhiteTicks)
                return 1f;
            // Не больше одного шага подряд: вспышка, а не белое пятно. Частое мигание — вспышки:
            // их число и сила идут за настройкой «Сила вспышек» (0 — не мигает)
            float flash = SoAClientConfig.FlashScale;
            return DeathShockStep % 2 == 0 && StepHash(DeathShockStep, 3) < (0.25f + 0.6f * shock) * flash ? 1f : 0f;
        }

        // Остаточный щелчок: 0..1 в его тики, иначе 0
        private float DeathZap(out int zapTick)
        {
            zapTick = 0;
            if (State != CrabState.Dying || TideDeath)
                return 0f;
            float e = DeathElapsed;
            foreach (int tick in DeathZapTicks)
            {
                if (e >= tick && e < tick + DeathZapTicksLong)
                {
                    zapTick = tick;
                    return 1f - (e - tick) / DeathZapTicksLong;
                }
            }
            return 0f;
        }

        // Точки, по которым идёт ток: макушка, клешни, лапы (мировые)
        private Vector2 ShockHubWorld() => BodyAnchorToWorld(DeathShockHub);

        private Vector2 ShockFoot(int index) => _legs == null || _legs.Length == 0 ? NPC.Bottom : _legs[index % _legs.Length].Foot;

        private int ShockLegCount => _legs?.Length ?? 0;

        // Свет, искры, треск, тряска (клиент, из UpdateDeathScene)
        private void UpdateDeathShock()
        {
            if (TideDeath)
                return;
            if (DeathBeat(DeathShockStart))
                OnLightningHit();
            UpdateShockBody();

            float zap = DeathZap(out int zapTick);
            if (zap > 0f && DeathBeat(zapTick))
            {
                Vector2 at = BodyAnchorToWorld(ZapPoint(zapTick, 0));
                SoundEngine.PlaySound(SoundID.Item93 with { Pitch = 0.2f, Volume = 0.3f }, at);
                SoAParticles.AddLight(at, DeathShockEdge, 0.9f, 6);
                ShockBody(new Vector2(Main.rand.NextFloatDirection() * 1.2f, -0.6f), 0.6f);
                for (int i = 0; i < 6; i++)
                {
                    Dust d = Dust.NewDustPerfect(at, DustID.Electric, Main.rand.NextVector2Circular(3f, 3f));
                    d.noGravity = true;
                    d.scale = Main.rand.NextFloat(0.6f, 1f);
                }
            }
        }

        // Ток по туше: свет, судороги, искры
        private void UpdateShockBody()
        {
            float shock = DeathShock();
            if (shock > 0f)
            {
                Vector2 hub = ShockHubWorld();
                float strobe = DeathShockStrobe();
                SoAParticles.AddLight(hub, DeathShockEdge, 1.2f * shock + 1.2f * strobe, 2);
                SoAParticles.AddLight(NPC.Center, DeathShockEdge, 0.8f * shock + strobe, 2);

                // Короля бьёт током: тушу и клешни дёргает (пружины рига), чем дальше — тем слабее
                if (EveryTicks(3))
                    ShockBody(new Vector2(Main.rand.NextFloatDirection() * 2.4f, Main.rand.NextFloat(-1.8f, 0.8f)) * shock, 1.4f * shock);
                if (EveryTicks(DeathShockCrackleInterval))
                    SoundEngine.PlaySound(SoundID.Item93 with { Pitch = -0.2f + Main.rand.NextFloat(0.3f), Volume = 0.45f * shock }, hub);

                // Искры тока ползут по панцирю, клешням и лапам — ванильные, как у «Электризации»
                int count = Main.rand.NextFloat() < 2.5f * shock - (int)(2.5f * shock) ? (int)(2.5f * shock) + 1 : (int)(2.5f * shock);
                for (int i = 0; i < count; i++)
                {
                    Vector2 at = Main.rand.Next(4) switch
                    {
                        0 => _clawFrame[Main.rand.Next(2)].Tip,
                        1 => ShockFoot(Main.rand.Next(Math.Max(1, ShockLegCount))) - new Vector2(0f, Main.rand.NextFloat(4f, 30f)),
                        _ => BodyAnchorToWorld(new Vector2(Main.rand.NextFloat(-100f, 100f), Main.rand.NextFloat(-55f, 25f))),
                    };
                    Dust d = Dust.NewDustPerfect(at, DustID.Electric, Main.rand.NextVector2Circular(1.6f, 1.6f));
                    d.noGravity = true;
                    d.scale = Main.rand.NextFloat(0.55f, 1f);
                }

                // Разряд уходит в грунт через лапу: там, где он касается песка, — сноп искр
                if (ShockClock % DeathShockReseed == 0 && ShockLegCount > 0 && StepHash(DeathShockStep, 11) < 0.7f * shock + 0.2f)
                    GroundDischarge(ShockFoot((int)(StepHash(DeathShockStep, 13) * ShockLegCount)), shock);
            }
        }

        // Молния дошла до короны: кадр в две краски, удар камеры, белый силуэт
        private void OnLightningHit()
        {
            Vector2 hub = ShockHubWorld();
            HitStop(4);
            ScreenPunch(9f, 30);
            if (LocalPlayerInFight())
            {
                FinaleScreenFx.Impact(DeathImpactTicks, DeathImpactAfterFlash);
                CameraFocusFx.ZoomPunch(0.08f);
            }
            ScreenWaveFollow(0.8f, 40f);
            SpawnFlash(hub, 360f, Color.White, 4);
            ImpactLight(hub, DeathShockEdge, 3f, 30);
            SpawnSparks(hub, 16, 9f);
            SoundEngine.PlaySound(SoundID.Item94 with { Pitch = -0.4f, Volume = 0.9f }, hub);
            for (int i = 0; i < ShockLegCount; i += 2)
                GroundDischarge(ShockFoot(i), 1f);
        }

        // Ток ушёл в грунт: искры веером от песка и пара ванильных искр тока
        private void GroundDischarge(Vector2 foot, float power)
        {
            for (int i = 0; i < 3; i++)
            {
                Vector2 velocity = new(Main.rand.NextFloatDirection() * 4f, -Main.rand.NextFloat(1.5f, 5f));
                SoAParticles.SpawnStreak(foot, velocity * (0.6f + 0.6f * power), DeathShockCore, 2f, gravity: 0.3f,
                    life: Main.rand.Next(8, 14), lengthPerSpeed: 2f);
            }
            Dust d = Dust.NewDustPerfect(foot, DustID.Electric, new Vector2(Main.rand.NextFloatDirection() * 2f, -Main.rand.NextFloat(1f, 3f)));
            d.noGravity = true;
            d.scale = 1f;
            SoAParticles.AddLight(foot, DeathShockEdge, 0.7f * power, 3);
        }

        // Точка остаточного щелчка на панцире, лицевые координаты
        private static Vector2 ZapPoint(int tick, int end)
        {
            var rand = new Terraria.Utilities.UnifiedRandom(tick * 97 + end * 13);
            return new Vector2(rand.NextFloat(-90f, 90f), rand.NextFloat(-45f, 15f));
        }

        // Всю тушу целиком — ноги, руки, панцирь, клешни, корону на голове — светом разряда.
        // offset — сдвиг силуэта: со сдвигами под тушей выходит сияние вокруг контура
        private void DrawShockSilhouette(SpriteBatch sb, Vector2 screenPos, Color color, float opacity)
        {
            MiscShaderData shader = GameShaders.Misc["SoADev:CrabElectric"];
            shader.UseColor(color);
            shader.UseOpacity(opacity);
            shader.Apply();
            // Не второй проход тела: глотку тоже заливаем, иначе в белом силуэте темнеет пасть
            DrawLegs(sb, screenPos, Color.White);
            DrawArmRoots(sb, screenPos, Color.White);
            DrawBody(sb, screenPos, Color.White);
            if (_crownMode == CrownMode.Seated)
                DrawCrown(sb, screenPos, Color.White);
            DrawEyeStalks(screenPos, Color.White);
            DrawClawBack(sb, screenPos, Color.White);
            DrawClawFront(sb, screenPos, Color.White);
        }

        // Сияние за контуром: силуэт со сдвигами в восемь сторон, ПОД тушей — видна только кайма.
        // Ширина дёргается в такт перескоку разрядов. Рисовать до ног и тела
        private void DrawDeathShockAura(SpriteBatch sb, Vector2 screenPos)
        {
            float shock = DeathShock();
            if (shock <= 0f || BurrowBuried)
                return;
            float reach = DeathShockAuraPx * (StepHash(DeathShockStep, 7) < 0.5f ? 1f : 1.5f);
            float strength = (0.6f + 0.4f * DeathShockStrobe()) * shock;
            SoAVfx.BeginAdditive(sb);
            for (int i = 0; i < 8; i++)
            {
                Vector2 offset = (i * MathHelper.PiOver4).ToRotationVector2() * reach;
                offset = new Vector2((float)Math.Round(offset.X / 2f) * 2f, (float)Math.Round(offset.Y / 2f) * 2f);
                DrawShockSilhouette(sb, screenPos - offset, DeathShockEdge, 0.32f * strength);
            }
            SoAVfx.EndAdditive(sb);
        }

        // Белый силуэт поверх туши и разряды по ней. Рисовать ПОВЕРХ клешней:
        // молния идёт по всему королю, а не прячется под ним
        private void DrawDeathShock(SpriteBatch sb, Vector2 screenPos)
        {
            float shock = DeathShock();
            float zap = DeathZap(out int zapTick);
            if (shock <= 0f && zap <= 0f)
                return;

            float strobe = DeathShockStrobe();
            if (strobe > 0f)
            {
                SoAVfx.BeginAdditive(sb);
                bool white = ShockClock - DeathShockStart < DeathShockWhiteTicks;
                // Без вспышек (настройка 0) первый кадр — заливка цветом каймы, не белым
                float flash = SoAClientConfig.FlashScale;
                Color fill = Color.Lerp(DeathShockEdge, white ? DeathShockCore : DeathShockFill, flash);
                DrawShockSilhouette(sb, screenPos, fill, MathHelper.Lerp(0.5f, 1f, flash));
                Color halo = DeathShockEdge * (0.4f * shock);
                halo.A = 0;
                SoAVfx.DrawTintedGlow(sb, ShockHubWorld(), new Vector2(260f), halo);
                SoAVfx.EndAdditive(sb);
            }

            // Не Immediate: разряд — тысячи штрихов по пикселю, каждый ушёл бы отдельным вызовом
            SoAVfx.BeginPixelDeferred(sb);
            if (shock > 0f)
                DrawShockChannels(shock);
            if (zap > 0f)
            {
                Vector2 a = BodyAnchorToWorld(ZapPoint(zapTick, 0));
                Vector2 b = BodyAnchorToWorld(ZapPoint(zapTick, 1));
                PixelLightning.Draw(a, b, zapTick * 31 + (int)(DeathElapsed / 2f), DeathShockCore * zap, DeathShockEdge * zap,
                    segment: 10f, jag: 8f, forkChance: 0.3f, width: 1, halo: DeathShockHalo * zap);
            }
            SoAVfx.EndPixelBatch(sb);
        }

        // Каналы тока: от макушки через плечо в каждую клешню, по боку в лапу и в грунт, поверху —
        // по панцирю. Форма меняется рывками раз в DeathShockReseed тиков; с ослаблением каналов
        // меньше и они тоньше
        private void DrawShockChannels(float shock)
        {
            int step = DeathShockStep;
            int seed = NPC.whoAmI * 7919 + step * 131;
            int width = shock > 0.6f ? 2 : 1;
            float flicker = StepHash(step, 17) < 0.25f ? 0.6f : 1f;
            Color core = DeathShockCore * flicker;
            Color edge = DeathShockEdge * flicker;
            Color halo = DeathShockHalo * (shock * flicker);
            Vector2 hub = ShockHubWorld();
            int channels = Math.Max(1, (int)Math.Ceiling(3f * shock));

            for (int c = 0; c < channels; c++)
            {
                switch ((c + step) % 4)
                {
                    case 0:
                    case 1:
                        // В клешню: макушка → плечо → кончик
                        int claw = (c + step) % 2;
                        Vector2 shoulder = FacingToWorld(new Vector2(claw == 0 ? ClawShoulderX : -ClawShoulderX * 0.6f, ClawShoulderY));
                        PixelLightning.Draw(hub, shoulder, seed + c * 17, core, edge, segment: 16f, jag: 12f, forkChance: 0.3f,
                            width: width, halo: halo);
                        PixelLightning.Draw(shoulder, _clawFrame[claw].Tip, seed + c * 17 + 5, core, edge, segment: 14f, jag: 10f, forkChance: 0.25f,
                            width: 1, halo: halo);
                        break;
                    case 2:
                        // В грунт: макушка → бок → стопа → песок
                        if (ShockLegCount == 0)
                            break;
                        Vector2 foot = ShockFoot((int)(StepHash(step, 13) * ShockLegCount));
                        Vector2 flank = BodyAnchorToWorld(new Vector2(Math.Sign(foot.X - NPC.Center.X) * VisualDir * 80f, -6f));
                        PixelLightning.Draw(hub, flank, seed + c * 17, core, edge, segment: 16f, jag: 14f, forkChance: 0.3f,
                            width: width, halo: halo);
                        PixelLightning.Draw(flank, foot, seed + c * 17 + 3, core, edge, segment: 14f, jag: 10f, forkChance: 0.35f,
                            width: 1, halo: halo, twigs: true);
                        break;
                    default:
                        // Поверху по панцирю, от края до края через макушку
                        Vector2 left = BodyAnchorToWorld(new Vector2(-100f, -20f + 20f * StepHash(step, 19)));
                        Vector2 right = BodyAnchorToWorld(new Vector2(100f, -20f + 20f * StepHash(step, 23)));
                        PixelLightning.Draw(left, hub, seed + c * 17, core, edge, segment: 16f, jag: 12f, forkChance: 0.35f, width: 1, halo: halo);
                        PixelLightning.Draw(hub, right, seed + c * 17 + 9, core, edge, segment: 16f, jag: 12f, forkChance: 0.35f, width: 1, halo: halo);
                        break;
                }
            }
        }

        #endregion

        #region Трещины

        // Последний удар: трещины разбегаются по панцирю ломаными и ветвятся
        private void GenerateDeathCracks()
        {
            _deathCracks.Clear();
            int first = TideDeath ? TideCrackDelay : 0; // под водой их не видно
            for (int i = 0; i < DeathCrackCount; i++)
            {
                Vector2 start = new(Main.rand.NextFloat(-95f, 95f), Main.rand.NextFloat(-45f, 30f));
                float length = Main.rand.NextFloat(28f, 70f);
                Vector2[] points = CrackPolyline(start, Main.rand.NextFloat(MathHelper.TwoPi), length, 4);
                _deathCracks.Add(new DeathCrack { Points = points, Length = length, Delay = first + i * DeathCrackStagger, Width = 1f });

                // Ответвление от середины — позже и тоньше: трещина «ползёт» дальше
                if (i < DeathCrackBranches)
                {
                    float angle = (points[3] - points[1]).ToRotation() + Main.rand.NextFloatDirection() * 1.1f;
                    float branchLength = length * Main.rand.NextFloat(0.35f, 0.55f);
                    _deathCracks.Add(new DeathCrack
                    {
                        Points = CrackPolyline(points[2], angle, branchLength, 2),
                        Length = branchLength,
                        Delay = first + i * DeathCrackStagger + DeathCrackGrowTicks / 2,
                        Width = 0.6f,
                    });
                }
            }
        }

        private static Vector2[] CrackPolyline(Vector2 start, float angle, float length, int segments)
        {
            Vector2[] points = new Vector2[segments + 1];
            points[0] = start;
            for (int k = 1; k <= segments; k++)
            {
                angle += Main.rand.NextFloatDirection() * 0.55f;
                points[k] = points[k - 1] + angle.ToRotationVector2() * (length / segments) * Main.rand.NextFloat(0.75f, 1.2f);
            }
            return points;
        }

        // Рисовать внутри BeginAdditive: трещины светятся изнутри панциря
        private void DrawDeathCracks(SpriteBatch sb)
        {
            if (State != CrabState.Dying || _deathCracks.Count == 0)
                return;

            Texture2D tex = TextureAssets.Npc[Type].Value;
            float halfH = tex == null ? 0f : tex.Height / Math.Max(1, Main.npcFrameCount[Type]) / 2f;
            float wipe = DeathWipe();
            float wipeLocalY = -halfH + DissolveLine(wipe) * halfH * 2f; // выше — панцирь уже рассыпался
            float pulse = 0.8f + 0.2f * (float)Math.Sin(Main.GameUpdateCount * 0.3f);
            float heat = pulse * DeathCrackCharge();
            Color core = Color.Lerp(DeathCrackColor, Color.White, 0.55f) * Math.Min(heat, 1.4f);
            Color glow = DeathCrackColor * (0.45f * heat);

            foreach (DeathCrack crack in _deathCracks)
            {
                float grow = MathHelper.Clamp((DeathElapsed - crack.Delay) / DeathCrackGrowTicks, 0f, 1f);
                if (grow <= 0f)
                    continue;

                // Идём по ломаной на длину grow * Length — трещина растёт от начала
                float left = crack.Length * grow;
                for (int k = 1; k < crack.Points.Length && left > 0f; k++)
                {
                    Vector2 a = crack.Points[k - 1];
                    Vector2 b = crack.Points[k];
                    if (wipe > 0f && (a.Y < wipeLocalY || b.Y < wipeLocalY))
                        break;
                    float segment = Vector2.Distance(a, b);
                    if (left < segment)
                        b = a + (b - a) * (left / segment);
                    left -= segment;

                    Vector2 wa = BodyAnchorToWorld(a);
                    Vector2 wb = BodyAnchorToWorld(b);
                    Vector2 mid = (wa + wb) * 0.5f;
                    float len = Vector2.Distance(wa, wb);
                    float rot = (wb - wa).ToRotation();
                    SoAVfx.DrawTintedQuad(sb, mid, new Vector2(len + DeathCrackGlowWidth * 0.5f, DeathCrackGlowWidth * crack.Width), rot, glow);
                    SoAVfx.DrawTintedQuad(sb, mid, new Vector2(len, DeathCrackCoreWidth * crack.Width), rot, core);
                }
                SoAVfx.DrawTintedGlow(sb, BodyAnchorToWorld(crack.Points[0]), new Vector2(22f * grow * crack.Width), glow);
            }
        }

        // Трещины светят на мир — сильнее по мере накала
        private void LightDeathCracks()
        {
            if (_deathCracks.Count == 0 || !EveryTicks(3))
                return;
            float heat = DeathCrackCharge();
            for (int i = 0; i < _deathCracks.Count; i += 3)
            {
                DeathCrack crack = _deathCracks[i];
                if (DeathElapsed - crack.Delay < DeathCrackGrowTicks * 0.3f)
                    continue;
                SoAParticles.AddLight(BodyAnchorToWorld(crack.Points[0]), DeathCrackColor, 0.35f * heat, 4);
            }
        }

        #endregion

        // Накалившийся панцирь лопается — тихо: громкие такты сцены уже были (молния, плевок,
        // падение). Треск, вспышка, искры; цвет возвращается в кадр
        private void OnShellBurst()
        {
            Vector2 at = NPC.Center - new Vector2(0f, BodyLift);
            ScreenPunch(3f, 14);
            if (LocalPlayerInFight())
                FinaleScreenFx.Flash(0.3f);
            SpawnFlash(at, 420f, DeathCrackColor, 5);
            ImpactLight(at, DeathCrackColor, 2.4f, 30);
            SpawnImpactDebris(at, 12, 1.1f);
            SpawnSparks(at, 16, 8f);
            SoundEngine.PlaySound(SoundID.Item27 with { Pitch = -0.7f, Volume = 0.8f }, at);
            SoundEngine.PlaySound(CrabSounds.KingHit with { Pitch = -0.6f, Volume = 0.7f }, at);
        }

        // Свет из-под треснувшего панциря: лучи веером за тушей — силуэт короля тёмный на фоне
        // собственного света. Появляются после падения, копят силу вместе с трещинами, вспыхивают,
        // когда панцирь лопается, и гаснут с рассыпанием. Рисовать в BeginAdditive, ДО тела
        private void DrawDeathRays(SpriteBatch sb)
        {
            if (State != CrabState.Dying)
                return;
            float grow = MathHelper.Clamp((DeathElapsed - DeathCollapseTick) / (float)(DeathBurstTick - DeathCollapseTick), 0f, 1f);
            float burst = DeathElapsed >= DeathDissolveStart
                ? MathHelper.Clamp(1f - (DeathElapsed - DeathDissolveStart) / DeathRayBurstTicks, 0f, 1f) : 0f;
            float charge = DeathCrackCharge() - DeathCrackIdle; // 0 .. 1.15
            float strength = grow * (0.4f + 0.45f * charge) * (1f - DeathWipe()) + burst * 0.9f;
            if (strength <= 0.01f)
                return;

            Vector2 origin = NPC.Center - new Vector2(0f, BodyLift + 20f);
            float time = (float)Main.timeForVisualEffects;
            var rand = new Terraria.Utilities.UnifiedRandom(NPC.whoAmI * 977 + 31);
            for (int i = 0; i < DeathRayCount; i++)
            {
                // Веером вверх и в стороны: в песок свет не уходит
                float fan = (i + rand.NextFloat(0.2f, 0.8f)) / DeathRayCount;
                float angle = MathHelper.Lerp(-MathHelper.Pi + 0.3f, -0.3f, fan) + 0.06f * (float)Math.Sin(time * 0.02f + i * 1.7f);
                float flicker = 0.75f + 0.25f * (float)Math.Sin(time * 0.13f + i * 2.3f);
                float length = (260f + 240f * charge + 300f * burst) * rand.NextFloat(0.75f, 1.25f);
                float width = rand.NextFloat(16f, 34f) + 30f * burst;
                Color ray = DeathRayColor * (0.32f * strength * flicker);
                ray.A = 0;
                Vector2 dir = angle.ToRotationVector2();
                SoAVfx.DrawTintedQuad(sb, origin + dir * length * 0.5f, new Vector2(length, width), angle, ray);
            }
            Color core = DeathRayColor * (0.4f * strength);
            core.A = 0;
            SoAVfx.DrawTintedGlow(sb, origin, new Vector2(240f + 260f * burst), core);
        }

        // Кромка рассыпания светит на мир, пока ползёт вниз
        private void LightDissolveEdge(float wipe)
        {
            Texture2D tex = TextureAssets.Npc[Type].Value;
            if (tex == null || !EveryTicks(2))
                return;
            float halfH = tex.Height / Math.Max(1, Main.npcFrameCount[Type]) / 2f;
            float y = -halfH + DissolveLine(wipe) * halfH * 2f;
            for (int i = 0; i < DeathEdgeLights; i++)
            {
                float x = MathHelper.Lerp(-90f, 90f, i / (float)(DeathEdgeLights - 1));
                SoAParticles.AddLight(BodyAnchorToWorld(new Vector2(x, y)), DeathCrackColor, 0.7f, 3);
            }
        }
    }
}
