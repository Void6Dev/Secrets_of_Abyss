using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;
using SoA.Common.Graphics;
using SoA.Common.Graphics.Particles;
using SoA.Content.Projectiles;

namespace SoA.Content.NPCs.Bosses.KingCrab
{
    // ==========================================================================================
    //  ПОД ЗЕМЛЁЙ. Король внизу — не невидимка, а ход под песком, который видно и слышно.
    //    • СЛЕД: кочки на поверхности (сами тайлы не двигаются — см. SpawnHeave), ванильные трещины
    //      на настоящих блоках, подскакивающие камешки. Сила следа — от скорости и глубины. Пока
    //      король далеко, след размыт шире (видно «где-то там»), вблизи стягивается к точке.
    //    • ВЫХОД: тремор → кочка растёт на ширину туши → затишье → разрыв: летят настоящие блоки,
    //      клешни первыми, за ними панцирь. Вокруг остаются кучи и оседающий песок.
    //    • ЛОЖНЫЙ ВЫХОД (подкоп в фазе 2): кочка без зоны и без глубоких трещин, опадает — и след
    //      уходит к игроку, настоящий выход с полным телеграфом.
    //    • ВСПЛЫТИЕ (бой свиты): выныривает дугой на виду и уходит обратно в грунт. Это окно,
    //      когда короля можно бить, пока жива свита.
    //  Решения — на сервере через ai[]. Всё, что рисуется, считается на клиенте из этих стадий.
    // ==========================================================================================
    public partial class King_crab
    {
        // ---------- СЛЕД ----------
        private const float WakeHeaveStepFast = 64f;   // кочка на столько пройденных px при полном ходу
        private const float WakeHeaveStepSlow = 130f;  // и при медленном
        private const float WakeBlurNear = 18f;        // размытие следа рядом с игроком
        private const float WakeBlurFar = 110f;        // и вдали: издали виден только район
        private const float WakeBlurRange = 700f;
        private const int TremorCrackLife = 70;

        private float _wakeLastX = float.NaN;
        private float _wakeTravel;
        private int _grindTimer;

        // ---------- ВЫХОД ----------
        private const int EmergeHushTicks = 5;         // затишье перед разрывом
        private const float SwellHeightPx = 44f;
        private const float RimHeapHeightPx = 18f;
        private const int RimHeapLife = 170;
        private const int ChunkCount = 20;

        private bool _swellSpawned;
        private int _lastCrackStep;
        private int _emergeRumble;

        // Куда и как далеко до выхода, если король сейчас готовится выйти
        private bool InEmergenceWarn(out float exitX, out float total)
        {
            if (State == CrabState.Burrow && SubState == BurrowSubWarn)
            {
                exitX = StateData;
                total = BurrowWarnTicks;
                return true;
            }
            if (State == CrabState.CourtDuel && SubState == CourtSubReturn)
            {
                exitX = StateData;
                total = CourtReturnTicks;
                return true;
            }
            if (State == CrabState.CourtDuel && SubState == CourtSubBreachWarn)
            {
                exitX = StateData;
                total = CourtBreachWarnTicks;
                return true;
            }
            exitX = 0f;
            total = 1f;
            return false;
        }

        // ---------- СЛЕД: КАЖДЫЙ ТИК, ТОЛЬКО КЛИЕНТ ----------

        private void WakeTick()
        {
            float x = NPC.Center.X;
            if (float.IsNaN(_wakeLastX))
            {
                _wakeLastX = x;
                return;
            }
            _wakeTravel += Math.Abs(x - _wakeLastX);
            _wakeLastX = x;

            float speedT = MathHelper.Clamp(Math.Abs(NPC.velocity.X) / BurrowTravelSpeed, 0f, 1f);
            float surfaceY = SurfaceAbove(x, NPC.Center.Y);
            float depth = NPC.Center.Y - surfaceY;
            float shallow = 1f - MathHelper.Clamp((depth - BurrowWarnDepth) / (CourtDuelDepth - BurrowWarnDepth), 0f, 1f);
            float intensity = speedT * (0.45f + 0.55f * shallow);
            float blur = MathHelper.Lerp(WakeBlurNear, WakeBlurFar,
                MathHelper.Clamp(Math.Abs(x - Main.LocalPlayer.Center.X) / WakeBlurRange, 0f, 1f)) * (1f - 0.4f * shallow);

            if (--_tremorTimer <= 0)
            {
                _tremorTimer = Main.rand.Next(3, 8) + (int)((1f - intensity) * 6f);
                float crackX = x + Main.rand.NextFloatDirection() * blur;
                Vector2 surface = new(crackX, SurfaceAbove(crackX, NPC.Center.Y));
                if (!WaterAt(surface - new Vector2(0f, 8f)))
                {
                    HopStones(surface, 1 + (int)(3f * intensity), 2f + 2.4f * intensity);
                    // Чем ближе след к игроку и к поверхности, тем горячее трещины: по жару видно, где он
                    float near = 1f - MathHelper.Clamp(Math.Abs(crackX - Main.LocalPlayer.Center.X) / 520f, 0f, 1f);
                    int heat = (int)(TunnelCrackLife * 0.85f * near * (0.4f + 0.6f * shallow));
                    CrackSurface(surface, intensity > 0.55f ? Main.rand.Next(2) : 0, TunnelCrackLife, heat);
                    if (near > 0.45f && Main.rand.NextBool(2))
                        SoAParticles.SpawnEmber(surface - new Vector2(0f, 4f), new Vector2(Main.rand.NextFloatDirection() * 0.8f, -Main.rand.NextFloat(1f, 2.6f)), HotRim, 2f, Main.rand.Next(20, 36));
                }
                else
                {
                    SoAParticles.SpawnBubble(surface - new Vector2(0f, 6f), new Vector2(Main.rand.NextFloatDirection() * 0.5f, -Main.rand.NextFloat(1f, 2.5f)),
                        Main.rand.NextFloat(6f, 12f), new Color(170, 220, 255), Main.rand.Next(50, 90));
                }
            }

            float step = MathHelper.Lerp(WakeHeaveStepSlow, WakeHeaveStepFast, intensity);
            if (_wakeTravel >= step && intensity > 0.12f)
            {
                _wakeTravel = 0f;
                float heaveX = x - Math.Sign(NPC.velocity.X) * Main.rand.NextFloat(8f, 40f) + Main.rand.NextFloatDirection() * blur * 0.5f;
                Vector2 surface = new(heaveX, SurfaceAbove(heaveX, NPC.Center.Y));
                if (!WaterAt(surface - new Vector2(0f, 8f)))
                {
                    SoAParticles.SpawnHeave(heaveX, surface.Y, MathHelper.Lerp(44f, 104f, intensity), MathHelper.Lerp(6f, 22f, intensity),
                        GroundColor(surface), (int)MathHelper.Lerp(30f, 60f, intensity));
                    HopStones(surface, 2, 3.2f);
                }
            }

            // Гул: близко и быстро — громче; рядом с игроком тряска тоже чуть сильнее
            float closeness = 1f - MathHelper.Clamp(Math.Abs(x - Main.LocalPlayer.Center.X) / BurrowRumbleRange, 0f, 1f);
            if (--_grindTimer <= 0)
            {
                _grindTimer = Main.rand.Next(14, 22);
                float loud = MathHelper.Clamp(0.25f + 0.75f * closeness, 0f, 1f) * (0.4f + 0.6f * intensity);
                SoundEngine.PlaySound(CrabSounds.UndergroundGrind with { Volume = 0.5f * loud }, new Vector2(x, surfaceY));
            }
        }

        // ---------- ВЫХОД: ТЕЛЕГРАФ, КЛИЕНТ ----------

        private void EmergenceTick(float exitX, float total)
        {
            float surfaceY = SurfaceAbove(exitX, NPC.Center.Y);
            Vector2 surface = new(exitX, surfaceY);
            float progress = MathHelper.Clamp(1f - Timer / Math.Max(total, 1f), 0f, 1f);

            if (WaterAt(surface - new Vector2(0f, 24f)))
            {
                if (EveryTicks(2))
                    SoAParticles.SpawnBubble(surface + new Vector2(Main.rand.NextFloatDirection() * 100f, -8f),
                        new Vector2(Main.rand.NextFloatDirection() * 0.5f, -Main.rand.NextFloat(2f, 4f) * (0.5f + progress)),
                        Main.rand.NextFloat(6f, 16f), new Color(170, 220, 255), Main.rand.Next(60, 110));
                return;
            }

            if (!_swellSpawned)
            {
                _swellSpawned = true;
                _lastCrackStep = -1;
                Color ground = GroundColor(surface);
                SoAParticles.SpawnHeave(exitX, surfaceY, NPC.width * 0.85f, SwellHeightPx, ground, (int)total + 20, total * 0.95f / (total + 20f));
                SoundEngine.PlaySound(CrabSounds.GroundHeave, surface);
            }

            // Затишье: всё замирает, тишина даёт удару вес
            if (Timer <= EmergeHushTicks)
                return;

            // Трещины идут от центра наружу ступенями: видно, какая ширина рванёт
            int crackStep = (int)(progress * 4f);
            if (crackStep != _lastCrackStep)
            {
                _lastCrackStep = crackStep;
                int radius = 2 + crackStep * 2;
                int centerX = (int)(exitX / 16f);
                for (int tx = centerX - radius; tx <= centerX + radius; tx++)
                {
                    float y = SurfaceAbove(tx * 16f + 8f, NPC.Center.Y);
                    // Жар растёт с каждой ступенью: к концу телеграфа щели горят
                    CrackSurface(new Vector2(tx * 16f + 8f, y), Math.Clamp(crackStep - Math.Abs(tx - centerX) / 3, 0, 3), WarnCrackLife,
                        (int)(WarnCrackLife * (0.35f + 0.65f * progress)));
                }
                SoAImpactFx.Arc(surface, 120f + 110f * crackStep, ChitinCore, HotCore, 12, half: true);
                SoundEngine.PlaySound(CrabSounds.GroundCrack with { Pitch = -0.4f + 0.15f * crackStep }, surface);
            }

            // Свет из-под кочки: разгорается к выходу, искры выбивает из щелей
            if (EveryTicks(3))
            {
                SoAParticles.SpawnGlow(surface - new Vector2(Main.rand.NextFloatDirection() * 60f * progress, 4f), Vector2.Zero,
                    HotRim * (0.12f + 0.4f * progress), 60f + 110f * progress, 30f, 8);
                SoAParticles.AddLight(surface - new Vector2(0f, 16f), HotRim, 0.3f + 0.9f * progress, 4);
                if (progress > 0.3f)
                    SoAParticles.SpawnEmber(surface + new Vector2(Main.rand.NextFloatDirection() * (40f + 90f * progress), -4f),
                        new Vector2(Main.rand.NextFloatDirection(), -Main.rand.NextFloat(1.5f, 4f)), HotRim, Main.rand.NextBool(3) ? 4f : 2f, Main.rand.Next(24, 44));
            }

            int rate = (int)MathHelper.Lerp(7f, 2f, progress);
            if (--_tremorTimer <= 0)
            {
                _tremorTimer = rate;
                float reach = 60f + 100f * progress;
                HopStones(new Vector2(exitX + Main.rand.NextFloatDirection() * reach, surfaceY), 2 + (int)(2f * progress), 3f + 4f * progress);
                if (progress > 0.35f)
                {
                    float spurtX = exitX + Main.rand.NextFloatDirection() * (50f + 100f * progress);
                    SandSpurt(new Vector2(spurtX, SurfaceAbove(spurtX, NPC.Center.Y)), 5f + 7f * progress);
                }
            }

            if (++_emergeRumble >= BurrowRumbleInterval)
            {
                _emergeRumble = 0;
                ScreenRumble(MathHelper.Lerp(BurrowRumbleMin * 1.5f, BurrowRumbleMax, progress));
            }
        }

        // Клешни выходят первыми: кончики поднимаются по краям кочки в самом конце телеграфа
        private void DrawEmergenceClawTips()
        {
            if (!InEmergenceWarn(out float exitX, out float total) || Timer > EmergeTipTicks || Timer <= EmergeHushTicks)
                return;
            float surfaceY = SurfaceAbove(exitX, NPC.Center.Y);
            float rise = 1f - MathHelper.Clamp((Timer - EmergeHushTicks) / (float)(EmergeTipTicks - EmergeHushTicks), 0f, 1f);
            rise = rise * rise * (3f - 2f * rise);
            float shake = (_aiTicks % 2 == 0 ? 1f : -1f) * rise * 1.4f;
            for (int side = -1; side <= 1; side += 2)
            {
                float x = exitX + side * (NPC.width * 0.34f);
                KingCrabSandClaw.DrawPincer(new Vector2(x + shake, surfaceY + 70f - 54f * rise), KingCrabSandClaw.AxisRotation(0.28f, side < 0),
                    0.28f, new Vector2(0.9f), side < 0, Lighting.GetColor((int)(x / 16f), (int)(surfaceY / 16f) - 1), surfaceY);
            }
        }

        private const int EmergeTipTicks = 22;

        // ---------- ВЫХОД: РАЗРЫВ ----------

        // Многослойный разрыв: блоки → комья → вал пыли → кучи вдоль кромки и висящий песок
        private void RuptureGround(Vector2 surface, float width)
        {
            if (Main.dedServ)
                return;
            if (WaterAt(surface - new Vector2(0f, 24f)))
            {
                WaterImpact(surface, Tier.Climax, -Vector2.UnitY, 0.7f);
                return;
            }
            Color ground = GroundColor(surface);
            int surfaceTileY = (int)(surface.Y / 16f);
            int centerTileX = (int)(surface.X / 16f);
            int span = (int)(width * 0.5f / 16f);

            // Настоящие блоки: тяжёлые, поднимаются низко и отскакивают от грунта
            for (int i = 0; i < ChunkCount; i++)
            {
                float spread = Main.rand.NextFloatDirection();
                int tileX = centerTileX + (int)(spread * span);
                Vector2 velocity = new(spread * 6.5f + Main.rand.NextFloatDirection() * 1.4f, -Main.rand.NextFloat(6.5f, 14f));
                SoAParticles.SpawnTileChunk(new Vector2(tileX * 16f + 8f, surface.Y - 8f), velocity, tileX, surfaceTileY + Main.rand.Next(2), ground, Main.rand.Next(70, 115));
            }

            // Кромка: кучи, в которых заметно, откуда вышел король. Лежат дольше всего
            for (int side = -1; side <= 1; side += 2)
            {
                float x = surface.X + side * (width * 0.5f + 34f);
                Vector2 rim = new(x, SurfaceAbove(x, surface.Y + 100f));
                SoAParticles.SpawnHeave(x, rim.Y, 92f, RimHeapHeightPx, ground, RimHeapLife, 0.1f);
            }

            // Столб грунта выше туши: три струи — центральная и две по кромке разрыва
            Color dust = DustTone(surface);
            Color shade = DustShade(surface);
            SoAImpactFx.Pillar(surface, width * 0.95f, 400f, dust, shade, 50);
            for (int side = -1; side <= 1; side += 2)
                SoAImpactFx.Pillar(surface + new Vector2(side * width * 0.52f, 0f), 96f, 230f, dust, shade, 44, delay: 2);
            ScheduleFx(4, () => SoAImpactFx.Arc(surface, 820f, HotCore, HotRim, 20, half: true));

            SandImpact(surface, Tier.Climax);
        }

        // Пока туша выбирается, по кромке бьёт песок; в воздухе сыплется только с панциря
        private void EmergeSpray()
        {
            if (Main.dedServ)
                return;
            if (!float.IsNaN(_emergeSurfaceY) && NPC.Bottom.Y > _emergeSurfaceY - 6f)
            {
                Color ground = GroundColor(new Vector2(NPC.Center.X, _emergeSurfaceY));
                for (int side = -1; side <= 1; side += 2)
                {
                    Vector2 at = new(NPC.Center.X + side * Main.rand.NextFloat(70f, 130f), _emergeSurfaceY - 2f);
                    SoAParticles.SpawnGrain(at, new Vector2(side * Main.rand.NextFloat(0.5f, 3f), -Main.rand.NextFloat(5f, 13f)),
                        Color.Lerp(ground, Color.White, 0.2f), Main.rand.Next(24, 40));
                    if (EveryTicks(3))
                        SoAParticles.SpawnClod(at, new Vector2(side * Main.rand.NextFloat(1f, 5f), -Main.rand.NextFloat(7f, 14f)),
                            new Color(ground.ToVector3() * Main.rand.NextFloat(0.65f, 0.95f)), Main.rand.NextFloat(4f, 10f), Main.rand.Next(50, 80));
                }
                return;
            }

            if (EveryTicks(4))
            {
                Vector2 from = NPC.Bottom + new Vector2(Main.rand.NextFloatDirection() * 100f, -8f);
                SoAParticles.SpawnGrain(from, new Vector2(Main.rand.NextFloatDirection() * 0.8f, Main.rand.NextFloat(0.5f, 2f)), GroundColor(NPC.Bottom), Main.rand.Next(20, 32));
            }
        }

        // ---------- ЛОЖНЫЙ ВЫХОД ----------

        private const float BurrowSubFeint = 1.4f;
        private const int BurrowFeintTicks = 48;
        private const int BurrowFeintDashTicks = 34;
        private bool _burrowFeintUsed;     // только сервер
        private bool _burrowSkipClaws;     // только сервер: ложный выход съел залп клешнями
        private const int BurrowFeintChancePercent = 50;

        // Без зоны и без глубоких трещин: можно прочитать, если смотреть. Опадает — идёт настоящий
        private void BurrowFeint(Player target)
        {
            NPC.noTileCollide = true;
            float surfaceY = SurfaceAbove(StateData, NPC.Center.Y);
            Vector2 goal = new(StateData, surfaceY + BurrowWarnDepth);
            NPC.velocity = Vector2.Lerp(NPC.velocity, (goal - NPC.Center) * 0.1f, 0.3f);

            if (!Main.dedServ)
                FeintFx(new Vector2(StateData, surfaceY), 1f - Timer / BurrowFeintTicks);

            if (Timer > 0f || Main.netMode == NetmodeID.MultiplayerClient)
                return;

            _burrowFeintUsed = true;
            _burrowSkipClaws = true;
            EnterSubState(BurrowSubTravel, BurrowFeintDashTicks);
        }

        private void FeintFx(Vector2 surface, float progress)
        {
            if (!_swellSpawned)
            {
                _swellSpawned = true;
                Color ground = GroundColor(surface);
                SoAParticles.SpawnHeave(surface.X, surface.Y, NPC.width * 0.7f, SwellHeightPx * 0.8f, ground, BurrowFeintTicks + 16, BurrowFeintTicks * 0.9f / (BurrowFeintTicks + 16f));
                SoundEngine.PlaySound(CrabSounds.GroundHeave with { Pitch = 0.15f, Volume = 0.5f }, surface);
            }
            if (EveryTicks(9))
            {
                HopStones(surface + new Vector2(Main.rand.NextFloatDirection() * 70f, 0f), 2, 2.8f);
                CrackSurface(surface + new Vector2(Main.rand.NextFloatDirection() * 60f, 0f), 0, 60);
            }
            if (progress > 0.96f && EveryTicks(6))
                SoundEngine.PlaySound(CrabSounds.GroundHeave with { Pitch = 0.45f, Volume = 0.35f }, surface); // вздох: куча опала
        }

        // ---------- ВОЗВРАЩЕНИЕ КОРОЛЯ: СВИТА ПОВЕРЖЕНА ----------

        private const float CourtSubReturn = 1.5f;
        private const int CourtReturnTicks = 96;

        private void BeginCourtReturn(Player target)
        {
            StateData = target.Center.X;
            NPC.netUpdate = true;
            EnterSubState(CourtSubReturn, CourtReturnTicks);
            if (!Main.dedServ)
                SoundEngine.PlaySound(CrabSounds.KingBark with { Pitch = -0.5f, Volume = 0.55f }, target.Center);
        }

        private void CourtReturnTick(Player target)
        {
            NPC.noTileCollide = true;
            float surfaceY = SurfaceAbove(StateData, NPC.Center.Y);
            Vector2 goal = new(StateData, surfaceY + BurrowWarnDepth);
            NPC.velocity = Vector2.Lerp(NPC.velocity, (goal - NPC.Center) * 0.12f, 0.3f);

            if (Timer > 0f)
                return;

            Vector2 surface = new(StateData, surfaceY);
            EruptFromGround(surface);
            if (!Main.dedServ)
                ScheduleFx(6, () =>
                {
                    SoundEngine.PlaySound(CrabSounds.KingRoar with { Volume = 0.95f }, NPC.Center);
                    PlayClip("roar_release", once: true);
                });
            EnterSubState(2f, BurrowMaxAir);
        }

        // ---------- ВСПЛЫТИЕ ----------

        private const float CourtSubBreachWarn = 1.75f;
        private const float CourtSubBreach = 2.5f;
        private const int CourtBreachWarnTicks = 58;
        private const float BreachSpan = 560f;          // от точки выхода до нырка
        private const float BreachClearance = 150f;     // над грунтом в верхней точке
        private const float BreachGravity = 0.5f;

        private bool InBreach => State == CrabState.CourtDuel && SubState == CourtSubBreach;
        private int _breachDir = 1;

        private void BeginBreachWarn(Player target, int dir)
        {
            StateData = target.Center.X;
            _breachDir = dir;
            EnterSubState(CourtSubBreachWarn, CourtBreachWarnTicks);
        }

        private void BreachWarnTick(Player target)
        {
            NPC.noTileCollide = true;
            float surfaceY = SurfaceAbove(StateData, NPC.Center.Y);
            Vector2 goal = new(StateData, surfaceY + BurrowWarnDepth);
            NPC.velocity = Vector2.Lerp(NPC.velocity, (goal - NPC.Center) * 0.12f, 0.3f);

            if (Timer > 0f || Main.netMode == NetmodeID.MultiplayerClient)
                return;

            // Прыгает ОТ точки под игроком: вылет опасен, дальше дуга уходит прочь
            int dir = _breachDir;
            float depth = Math.Max(0f, NPC.Bottom.Y - surfaceY);
            float vy = (float)Math.Sqrt(2f * BreachGravity * (depth + BreachClearance));
            float airTicks = 2f * vy / BreachGravity;
            NPC.velocity = new Vector2(dir * BreachSpan / airTicks, -vy);
            _burrowSurfaceY = 0f;
            EruptFromGround(new Vector2(StateData, surfaceY), breach: true);
            EnterSubState(CourtSubBreach, BurrowMaxAir);
            NPC.netUpdate = true;
        }

        private void BreachFlightTick()
        {
            NPC.noTileCollide = true;
            NPC.velocity.Y += BreachGravity;

            if (NPC.velocity.Y > 0f && _burrowSurfaceY <= 0f)
            {
                _burrowSurfaceY = SurfaceAbove(NPC.Center.X, NPC.Center.Y + 400f);
            }
            if (NPC.velocity.Y > 0f && NPC.Bottom.Y > _burrowSurfaceY - 40f && _breachLandedFx == false && !Main.dedServ)
            {
                _breachLandedFx = true;
                RuptureGround(new Vector2(NPC.Center.X, _burrowSurfaceY), NPC.width * 0.7f);
                SoundEngine.PlaySound(CrabSounds.GroundRupture with { Volume = 0.8f, Pitch = 0.15f }, NPC.Center);
                Feel(Tier.Heavy, Vector2.UnitY);
            }

            // Ушёл под грунт целиком — ждёт снизу дальше
            if (_burrowSurfaceY > 0f && NPC.Center.Y - BurrowHideMargin > _burrowSurfaceY)
            {
                _breachLandedFx = false;
                ResetCourtStrikeTimer();
                EnterSubState(1f, CourtDuelMaxTicks);
                return;
            }
            if (Timer <= 0f)
            {
                // Предохранитель: что-то пошло не так — возвращаемся вниз
                _breachLandedFx = false;
                NPC.velocity = new Vector2(0f, BurrowSinkSpeedMax);
                ResetCourtStrikeTimer();
                EnterSubState(1f, CourtDuelMaxTicks);
            }
        }

        private bool _breachLandedFx;

        // Дуга всплытия: рисует, где король пролетит и куда нырнёт
        private void DrawBreachZones(Microsoft.Xna.Framework.Graphics.SpriteBatch sb)
        {
            if (State != CrabState.CourtDuel || SubState != CourtSubBreachWarn)
                return;
            float surfaceY = SurfaceAbove(StateData, NPC.Center.Y);
            float progress = 1f - Timer / CourtBreachWarnTicks;
            SoAVfx.DrawDangerZone(sb, new Vector2(StateData, surfaceY), new Vector2(NPC.width, NPC.height * 0.9f), progress, 0.9f, style: SoAVfx.ZoneStyle.King);
            float landX = StateData + _breachDir * BreachSpan;
            float landY = SurfaceAbove(landX, NPC.Center.Y + 300f);
            SoAVfx.DrawDangerZone(sb, new Vector2(landX, landY), new Vector2(NPC.width, NPC.height * 0.6f), progress, 0.65f, style: SoAVfx.ZoneStyle.King);
        }

        // ---------- КОРОЛЬ БЬЁТ ИЗ-ПОД ЗЕМЛИ В БОЮ СВИТЫ ----------

        private enum CourtStrike { Trap, FinRun, Scissors, Breach }

        private const int CourtStrikeFirstDelay = 260;
        private const int CourtStrikePeriod = 600;      // пауза между ударами короля
        private const int ComboStrikeGap = 110;         // так близко к связке король не начинает: удары не накладываются
        private const int CourtBreachCooldown = 1400;   // всплытие редко: окно для ответа, а не осада
        private const int FinWarnTicks = 62;
        private const int ScissorWarnTicks = 72;
        private const float FinLaneLength = 900f;
        private const float ScissorLaneLength = 560f;
        private const float ScissorPocketHalf = 72f;    // половина безопасной щели между плавниками
        private const float PocketOffsetMin = 130f;
        private const float PocketOffsetMax = 260f;

        private int _strikeTimer;
        private int _breachCooldown;
        private CourtStrike _lastStrike = CourtStrike.Scissors;

        private void ResetCourtStrikeTimer() => _strikeTimer = CourtStrikePeriod;

        private void ResetCourtStrikes()
        {
            _strikeTimer = CourtStrikeFirstDelay;
            _breachCooldown = CourtBreachCooldown / 2;
            ResetUndergroundClaws();
        }

        // Удар короля в паузах между связками. Только сервер
        private void CourtStrikeTick(Player target)
        {
            if (Main.netMode == NetmodeID.MultiplayerClient)
                return;
            if (_breachCooldown > 0)
                _breachCooldown--;

            TickClawVolley(target); // залп клешнями, если король начал его раньше
            if (_clawVolleyLeft > 0)
                return;
            if (--_strikeTimer > 0)
                return;
            // Связка вот-вот начнётся: подождём её, а не положим удар поверх
            if (EscortsAlive() >= 2 && _courtComboTimer <= ComboStrikeGap)
            {
                _strikeTimer = 20;
                return;
            }

            Span<CourtStrike> order = stackalloc[] { CourtStrike.FinRun, CourtStrike.Scissors, CourtStrike.Trap, CourtStrike.Breach };
            int start = Main.rand.Next(order.Length);
            for (int i = 0; i < order.Length; i++)
            {
                CourtStrike strike = order[(start + i) % order.Length];
                if (strike == _lastStrike || !TryCourtStrike(strike, target))
                    continue;
                _lastStrike = strike;
                _strikeTimer = CourtStrikePeriod;
                HoldCourt();
                return;
            }
            _strikeTimer = 40; // нигде не подошло: попробуем скоро
        }

        private bool TryCourtStrike(CourtStrike strike, Player target)
        {
            switch (strike)
            {
                case CourtStrike.Trap:
                    StartClawVolley(Math.Min(SandClawCount, CourtDuelClawMax));
                    return true;
                case CourtStrike.Breach:
                    if (_breachCooldown > 0 || target.velocity.Y != 0f || !GroundedNear(target))
                        return false;
                    // Нырок — только туда, где есть грунт: сначала в случайную сторону, потом в другую
                    int dir = Main.rand.NextBool() ? 1 : -1;
                    if (!LaneClear(target.Center.X, dir, BreachSpan + 120f, target.Bottom.Y, out _))
                    {
                        dir = -dir;
                        if (!LaneClear(target.Center.X, dir, BreachSpan + 120f, target.Bottom.Y, out _))
                            return false;
                    }
                    _breachCooldown = CourtBreachCooldown;
                    BeginBreachWarn(target, dir);
                    return true;
                case CourtStrike.FinRun:
                    return TryFinRun(target);
                default:
                    return TryScissors(target);
            }
        }

        // Плавник: клешня режет песок через всю арену и проходит по игроку
        private bool TryFinRun(Player target)
        {
            int dir = Main.rand.NextBool() ? 1 : -1;
            float startX = target.Center.X - dir * FinLaneLength * 0.5f;
            if (!LaneClear(startX, dir, FinLaneLength, target.Bottom.Y, out float groundY))
                return false;
            SpawnFin(startX, groundY, dir, FinLaneLength, FinWarnTicks);
            return true;
        }

        // Ножницы: два плавника сходятся к щели — в неё надо встать или прыгать вовремя
        private bool TryScissors(Player target)
        {
            int side = Main.rand.NextBool() ? 1 : -1;
            float pocketX = target.Center.X + side * Main.rand.NextFloat(PocketOffsetMin, PocketOffsetMax);
            float leftStart = pocketX - ScissorPocketHalf - ScissorLaneLength;
            float rightStart = pocketX + ScissorPocketHalf + ScissorLaneLength;
            if (!LaneClear(leftStart, 1, ScissorLaneLength, target.Bottom.Y, out float leftY)
                || !LaneClear(rightStart, -1, ScissorLaneLength, target.Bottom.Y, out float rightY))
                return false;
            SpawnFin(leftStart, leftY, 1, ScissorLaneLength, ScissorWarnTicks);
            SpawnFin(rightStart, rightY, -1, ScissorLaneLength, ScissorWarnTicks);
            return true;
        }

        private void SpawnFin(float startX, float groundY, int dir, float length, int warnTicks)
        {
            Projectile.NewProjectile(NPC.GetSource_FromAI(), new Vector2(startX, groundY - KingCrabFin.HitHeight / 2f), Vector2.Zero,
                ModContent.ProjectileType<KingCrabFin>(), ProjDamage(FinDamage), 3f, Main.myPlayer, warnTicks, dir * length, AttackTag);
        }

        private const int FinDamage = 20;

        // Полоса пригодна: сплошной грунт без обрывов и стен, не под водой
        private bool LaneClear(float startX, int dir, float length, float aroundY, out float groundY)
        {
            groundY = FindGroundY(startX, aroundY - 120f, 420f, true);
            if (float.IsNaN(groundY))
                return false;
            float y = groundY;
            for (float d = 16f; d <= length; d += 16f)
            {
                float x = startX + dir * d;
                float next = FindGroundY(x, y - 60f, 140f, true);
                if (float.IsNaN(next) || Math.Abs(next - y) > 32f)
                    return false;
                if (WaterAt(new Vector2(x, next - 8f)))
                    return false;
                y = next;
            }
            return true;
        }

        private bool GroundedNear(Player target)
        {
            float g = FindGroundY(target.Center.X, target.Bottom.Y - 20f, 160f, true);
            return !float.IsNaN(g) && !WaterAt(new Vector2(target.Center.X, g - 8f));
        }
    }
}
