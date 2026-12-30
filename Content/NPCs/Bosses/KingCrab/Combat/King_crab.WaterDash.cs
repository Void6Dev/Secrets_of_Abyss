using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Audio;
using SoADev.Common.Graphics;
using SoADev.Common.Graphics.Particles;

namespace SoADev.Content.NPCs.Bosses.KingCrab
{
    // ==========================================================================================
    //  РЫВОК ИЗ-ПОД ВОДЫ. Подкоп пришёл под игрока, а над точкой выхода — море. Раньше вода гасила
    //  вылет у самого дна, и король вяло всплывал. Теперь:
    //    1. ТЕЛЕГРАФ (BurrowSubWarn): со дна до поверхности встаёт столб пузырей шириной с тушу,
    //       поверхность над ним закипает — точку видно и со дна, и с лодки.
    //    2. РЫВОК (BurrowSubDash): вертикально вверх сквозь всю толщу воды, с разгоном.
    //    3. ВЫЛЕТ (BurrowSubBreach): пробивает поверхность, поднимается до игрока и падает обратно.
    //       Промахнулся — оглушён в воде.
    //  Точка выхода и вертикаль фиксируются в начале телеграфа, как и на суше.
    //  Над дном скала (грот, арка) — рывок до высоты игрока, дальше плывёт.
    //  StateData в обеих стадиях — верх рывка: поверхность воды.
    // ==========================================================================================
    public partial class King_crab
    {
        // Обе больше BurrowSubErupt: для рига и отрисовки это тоже вылет наружу
        private const float BurrowSubDash = 2.25f;
        private const float BurrowSubBreach = 2.5f;

        // Те же две стадии, когда король возвращается после боя со свитой (CourtDuel). 2.5 там занято всплытием
        private const float CourtSubDash = 2.25f;
        private const float CourtSubWaterBreach = 2.75f;

        private const float DashMinDepth = 96f;       // мельче — обычный выход: туша и так торчит из воды
        private const float DashMaxRise = 1600f;      // выше не ищем поверхность: слишком глубоко
        private const float DashCeilingGap = 140f;    // столько оставляет до скалы над головой
        private const float DashStartSpeed = 13f;
        private const float DashAccel = 1.1f;
        private const float DashMaxSpeed = 23f;
        private const int DashMaxTicks = 130;         // предохранитель
        private const int BreachMaxTicks = 150;
        private const float BreachMinClearance = 180f; // низ туши над водой, если игрок у поверхности
        private const float BreachWaterDrag = 0.86f;   // упал обратно: вода гасит падение за несколько тиков
        private const float BreachSettleSpeed = 4f;    // медленнее клип падения успевал мелькнуть зависанием

        private bool InWaterDash => (State == CrabState.Burrow && SubState == BurrowSubDash)
            || (State == CrabState.CourtDuel && SubState == CourtSubDash);
        private bool InWaterBreach => (State == CrabState.Burrow && SubState == BurrowSubBreach)
            || (State == CrabState.CourtDuel && SubState == CourtSubWaterBreach);

        // Подкоп мимо игрока оглушает короля, возвращение после свиты — нет: как и на суше
        private void FinishWaterExit()
        {
            if (State == CrabState.CourtDuel)
                EnterState(CrabState.Scuttle, PauseBetweenAttacks());
            else
                ReturnToScuttle(heavyAttack: true);
        }

        // Есть ли над дном в точке x вода, сквозь которую стоит рваться, и докуда
        private bool WaterDashTop(float x, float seabedY, out float top, out bool openSky)
        {
            top = seabedY;
            openSky = false;
            float y = seabedY - 8f;
            for (; seabedY - y < DashMaxRise; y -= 16f)
            {
                if (WaterAt(new Vector2(x, y)))
                    continue;
                Tile tile = Framing.GetTileSafely(new Vector2(x, y).ToTileCoordinates());
                openSky = !(tile.HasUnactuatedTile && Main.tileSolid[tile.TileType] && !Main.tileSolidTop[tile.TileType]);
                break;
            }

            float end = y + 8f; // низ первого тайла без воды
            if (seabedY - end < DashMinDepth)
                return false;
            if (openSky)
            {
                top = end;
                return true;
            }

            float ceiling = end + DashCeilingGap;
            if (seabedY - ceiling < DashMinDepth)
                return false;
            top = MathHelper.Clamp(Main.player[NPC.target].Center.Y, ceiling, seabedY - DashMinDepth);
            return true;
        }

        private void BeginWaterDash(Vector2 seabed, float top)
        {
            EruptFromGround(seabed, breach: true);
            NPC.noTileCollide = true;
            NPC.velocity = new Vector2(0f, -DashStartSpeed);
            StateData = top;
            EnterSubState(State == CrabState.CourtDuel ? CourtSubDash : BurrowSubDash, DashMaxTicks);
        }

        private void WaterDash()
        {
            NPC.noTileCollide = true;
            NPC.velocity.X = 0f;
            NPC.velocity.Y = Math.Max(NPC.velocity.Y - DashAccel, -DashMaxSpeed);
            if (!Main.dedServ)
                WaterDashFx();

            if (NPC.Center.Y > StateData && Timer > 0f)
                return;

            // Поверхности над ним нет: рывок кончился в толще воды, дальше плывёт
            if (WaterAt(NPC.Center))
            {
                NPC.velocity *= 0.5f;
                NPC.noTileCollide = false;
                FinishWaterExit();
                return;
            }

            float above = StateData - Main.player[NPC.target].Bottom.Y + EruptClearanceMargin;
            float rise = MathHelper.Clamp(above, BreachMinClearance, EruptMaxClearance) + NPC.height * 0.5f;
            NPC.velocity = new Vector2(0f, -(float)Math.Sqrt(2f * Gravity * rise));
            EnterSubState(State == CrabState.CourtDuel ? CourtSubWaterBreach : BurrowSubBreach, BreachMaxTicks);
        }

        private void WaterBreach()
        {
            // Упал обратно в море
            if (NPC.velocity.Y > 0f && WaterAt(NPC.Center))
            {
                NPC.velocity.Y *= BreachWaterDrag;
                if (NPC.velocity.Y > BreachSettleSpeed && !NPC.collideY && Timer > 0f)
                    return;
                NPC.noTileCollide = false;
                FinishWaterExit();
                return;
            }

            NPC.velocity.Y = Math.Min(NPC.velocity.Y + Gravity, MaxFallSpeed);
            if (NPC.velocity.Y > 0f && NPC.noTileCollide)
            {
                NPC.noTileCollide = false; // на спуске ловит причал или палубу
                NPC.collideY = false; // осталось от стойки перед нырком
                UnstickFromTiles();
            }

            if (!Main.dedServ && EveryTicks(2))
                SoAParticles.SpawnDroplet(NPC.Bottom + new Vector2(Main.rand.NextFloatDirection() * 95f, -Main.rand.NextFloat(70f)),
                    new Vector2(Main.rand.NextFloatDirection(), Main.rand.NextFloat(0.5f, 2.5f)), JetWater,
                    Main.rand.NextBool(3) ? 4f : 2f, Main.rand.Next(26, 44));

            if (!Landed() && Timer > 0f)
                return;
            LandFromEruption();
            FinishWaterExit();
        }

        // ---------- КОСМЕТИКА (клиент) ----------

        // Телеграф: столб пузырей по всей высоте рывка и кипящая поверхность
        private void WaterEmergenceTick(Vector2 seabed, float progress)
        {
            bool dash = WaterDashTop(seabed.X, seabed.Y, out float top, out bool openSky);
            if (!dash)
                top = seabed.Y - DashMinDepth;

            if (!_swellSpawned)
            {
                _swellSpawned = true;
                _lastCrackStep = -1;
                float earY = MathHelper.Clamp(Main.LocalPlayer.Center.Y, top, seabed.Y);
                SoundEngine.PlaySound(CrabSounds.GroundHeave, new Vector2(seabed.X, earY));
            }

            // Затишье перед рывком — как на суше
            if (Timer <= EmergeHushTicks)
                return;

            int count = 1 + (int)(progress * 2.5f);
            for (int i = 0; i < count; i++)
            {
                Vector2 at = new(seabed.X + Main.rand.NextFloatDirection() * NPC.width * 0.45f, MathHelper.Lerp(seabed.Y - 8f, top + 20f, Main.rand.NextFloat()));
                SoAParticles.SpawnBubble(at, new Vector2(Main.rand.NextFloatDirection() * 0.5f, -Main.rand.NextFloat(2f, 4f) * (0.5f + progress)),
                    Main.rand.NextFloat(6f, 16f), new Color(170, 220, 255), Main.rand.Next(30, 60));
            }

            if (openSky)
                BoilSurface(new Vector2(seabed.X, top), progress);
            EmergeRumble(progress);
        }

        // Поверхность над точкой выхода: кольца ступенями, как трещины на суше, и всё более высокие брызги
        private void BoilSurface(Vector2 at, float progress)
        {
            int step = (int)(progress * 4f);
            if (step != _lastCrackStep)
            {
                _lastCrackStep = step;
                SoAImpactFx.Shock(at, 120f + 110f * step, FoamCore, FoamRim, 14, half: true);
                SoundEngine.PlaySound(CrabSounds.KingSplash with { Pitch = -0.5f + 0.15f * step, Volume = 0.2f + 0.1f * step }, at);
            }

            float half = NPC.width * 0.45f;
            for (int i = 0; i < 1 + (int)(3f * progress); i++)
                SoAParticles.SpawnDroplet(at + new Vector2(Main.rand.NextFloatDirection() * half, -2f),
                    new Vector2(Main.rand.NextFloatDirection() * 1.2f, -Main.rand.NextFloat(2f, 4f + 7f * progress)), JetWater,
                    Main.rand.NextBool(3) ? 4f : 2f, Main.rand.Next(22, 38));
            if (EveryTicks(Math.Max(2, 6 - (int)(4f * progress))))
                SoAParticles.SpawnCloud(at + new Vector2(Main.rand.NextFloatDirection() * half, -8f),
                    new Vector2(Main.rand.NextFloatDirection() * 0.8f, -0.4f - 0.6f * progress), new Color(215, 240, 255),
                    progress > 0.6f ? 4 : 2, 0.8f, 32, drag: 0.92f);
        }

        // Туша рвёт толщу: пузыри и пена срываются с боков и остаются за ней столбом
        private void WaterDashFx()
        {
            if (!float.IsNaN(_emergeSurfaceY) && NPC.Bottom.Y > _emergeSurfaceY - 6f)
                EmergeSpray();
            if (!WaterAt(NPC.Center))
                return;

            for (int side = -1; side <= 1; side += 2)
            {
                Vector2 at = NPC.Center + new Vector2(side * Main.rand.NextFloat(70f, 125f), Main.rand.NextFloat(-30f, 90f));
                SoAParticles.SpawnBubble(at, new Vector2(side * Main.rand.NextFloat(0.5f, 2.5f), -Main.rand.NextFloat(0.5f, 2f)),
                    Main.rand.NextFloat(5f, 15f), new Color(200, 235, 255), Main.rand.Next(30, 60));
            }
            if (EveryTicks(3))
            {
                SoAParticles.SpawnCloud(NPC.Bottom + new Vector2(Main.rand.NextFloatDirection() * 80f, -10f), new Vector2(Main.rand.NextFloatDirection(), 1f),
                    new Color(215, 240, 255), 2, 0.6f, 26, drag: 0.92f);
                ScreenRumble(BurrowRumbleMin * 2f);
            }
        }

        // Пробил поверхность. Общий всплеск любого пересечения воды — в UpdateBreachFx, здесь то, что сверх него
        private void WaterBreachFx()
        {
            Vector2 at = new(NPC.Center.X, StateData);
            Feel(Tier.Climax, -Vector2.UnitY);
            WaterImpact(at, Tier.Climax, -Vector2.UnitY, 0.5f);
            for (int side = -1; side <= 1; side += 2)
                SoAImpactFx.Plume(at + new Vector2(side * NPC.width * 0.45f, 0f), 90f, 190f, FoamCore, FoamRim, 40, delay: 2, lit: false);
            ImpactLight(at, TideLightColor, 1.8f, 22);
            ScreenWave(at, 0.6f, 32f);
            SoundEngine.PlaySound(CrabSounds.KingWaveRush, at);
            if (State == CrabState.CourtDuel)
                ReturnRoar();
        }

        // Метка burrow_out над водой: с панциря срывается вода, а не комья грунта
        private void ShedWater()
        {
            ShockBody(new Vector2(0f, -3f), 3.5f);
            for (int i = 0; i < 26; i++)
            {
                Vector2 at = NPC.Center + Main.rand.NextVector2Circular(110f, 60f);
                SoAParticles.SpawnDroplet(at, new Vector2(Main.rand.NextFloatDirection() * 6f, -Main.rand.NextFloat(5f, 14f)), JetWater,
                    Main.rand.NextBool(3) ? 4f : 2f, Main.rand.Next(34, 56));
            }
        }
    }
}
