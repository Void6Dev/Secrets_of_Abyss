using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Common.Graphics.Particles;
using SoADev.Content.Projectiles;

namespace SoADev.Content.NPCs.Bosses.KingCrab
{
    // ==========================================================================================
    //  КОРОЛЕВСКИЙ ВЗЛЁТ (Т13, Expert и Master). Игрок забрался высоко над королём — тот
    //  достаёт его сам:
    //    1. Присед: король сжимается пружиной, корона разгорается золотом, из-под лап сочится
    //       и бурлит вода. Над ним — вертикальная полоса до самой вершины взлёта (это прыжок,
    //       а рамки у прыжков остаются — решение пользователя 2026-11-22).
    //    2. Взлёт: из-под туши бьёт струя воды, король уходит ракетой вверх сквозь платформы.
    //       На подъёме ранит касанием. Струя стоит от грунта до него и опадает после вершины.
    //    3. Вершина: зависает, раскрывается звездой и выпускает веер пузырей вниз, в игрока.
    //       Master — ещё и кольцо пузырей во все стороны.
    //    4. Падение: сквозь платформы до сплошного грунта (зона посадки — под ним), удар и
    //       две водяные волны в стороны. Промахнулся — оглушение, как после прыжка.
    //  Пока игрок наверху, король бьёт его подземным залпом без перерыва, а взлёт перебивает залп
    //  раз в 20 с (Master — раз в 12 с): см. TryHighGroundAttack в King_crab.SandVolley.cs.
    //  Решения — сервер. StateData — высота вершины (низ туши, мир).
    // ==========================================================================================
    public partial class King_crab
    {
        // ---------- СТАДИИ ----------
        private const float AscentSubCrouch = 0f;
        private const float AscentSubLaunch = 1f;
        private const float AscentSubApex = 2f;
        private const float AscentSubFall = 3f;
        private const float AscentSubLand = 4f;

        // ---------- ТАЙМИНГИ ----------
        private const int AscentCrouchTicks = 60;    // = клип ascent_crouch; телеграф быстрее 1 не идёт
        private const int AscentLaunchMaxTicks = 90; // предохранитель на подъём
        private const int AscentApexTicks = 24;      // = клип ascent_apex
        private const int AscentVolleyTick = 9;      // от начала вершины — выстрел веером (метка ascent_volley)
        private const int AscentFallMaxTicks = 240;
        private const int AscentJetFadeTicks = 34;   // струя опадает после вершины
        private const int AscentCooldownExpert = 1200; // игрок наверху: взлёт перебивает подземный залп раз в 20 с
        private const int AscentCooldownMaster = 720;  // в Master — чаще, раз в 12 с

        // ---------- ВЫСОТА ----------
        private const float AscentHighMargin = 260f; // «игрок высоко»: ноги выше ног короля на столько
        private const float AscentOverTarget = 40f;  // низ туши на вершине — над макушкой игрока
        private const float AscentMinRise = 300f;
        private const float AscentMaxRise = 780f;
        private const float AscentRiseDrag = 0.6f;   // струя слабеет: торможение на подъёме, px/тик²
        private const float AscentFallGravity = 0.75f;
        private const float AscentMaxFall = 22f;

        // ---------- УДАР ----------
        private const int AscentContactDamage = 36;
        private const int AscentFanCount = 7;
        private const float AscentFanSpread = 0.95f;  // полураствор веера, рад
        private const float AscentFanSpeed = 6.5f;
        private const int AscentRingCount = 10;      // Master
        private const float AscentRingSpeed = 4.5f;
        private const int AscentWaveTravel = 70;     // волны после посадки — недалеко

        private static readonly Color JetWater = new(120, 200, 255);

        private int _ascentCooldown;          // только сервер (Master)
        private Vector2 _ascentBase;          // косметика: устье струи — где стоял на приседе
        private int _ascentJetAge = -1;       // косметика: тиков с начала взлёта (-1 — струи нет)
        private int _ascentJetFadeFrom = -1;  // на каком тике струя начала опадать

        private bool InAscent => State == CrabState.RoyalAscent;
        private bool AscentAirborne => InAscent && SubState is AscentSubLaunch or AscentSubApex or AscentSubFall;

        // Expert+, игрок высоко, над королём хватает неба на взлёт
        private bool RoyalAscentReady()
        {
            if (!Main.expertMode || _swimming || !Landed())
                return false;
            Player target = Main.player[NPC.target];
            if (target.Bottom.Y > NPC.Bottom.Y - AscentHighMargin)
                return false;
            return !float.IsNaN(AscentApexFor(target));
        }

        private void TickAscentCooldown()
        {
            if (_ascentCooldown > 0)
                _ascentCooldown--;
        }

        // Высота вершины (низ туши, мир): над макушкой игрока, но ниже потолка. NaN — не взлететь
        private float AscentApexFor(Player target)
        {
            float ground = NPC.Bottom.Y;
            float apex = target.Top.Y - AscentOverTarget;
            apex = MathHelper.Clamp(apex, ground - AscentMaxRise, ground - AscentMinRise);

            // Потолок: первый сплошной блок над тушей (платформы не в счёт — сквозь них и летит)
            float ceiling = CeilingAbove(apex - NPC.height - 16f);
            if (!float.IsNaN(ceiling))
                apex = Math.Max(apex, ceiling + 16f + NPC.height);
            return ground - apex < AscentMinRise ? float.NaN : apex;
        }

        // Самый нижний сплошной блок над тушей до высоты topY (три колонки по ширине)
        private float CeilingAbove(float topY)
        {
            float best = float.NaN;
            int fromY = (int)((NPC.Top.Y - 1f) / 16f);
            int toY = Math.Max(0, (int)(topY / 16f));
            for (int k = -1; k <= 1; k++)
            {
                int tx = (int)((NPC.Center.X + k * NPC.width * 0.4f) / 16f);
                for (int ty = fromY; ty >= toY; ty--)
                {
                    Tile t = Framing.GetTileSafely(tx, ty);
                    if (t.HasUnactuatedTile && Main.tileSolid[t.TileType] && !Main.tileSolidTop[t.TileType])
                    {
                        float y = ty * 16f + 16f;
                        if (float.IsNaN(best) || y > best)
                            best = y;
                        break;
                    }
                }
            }
            return best;
        }

        // На входе в атаку (сервер): вершина фиксируется сразу — её показывает полоса-телеграф
        private void StartRoyalAscent(Player target)
        {
            float apex = AscentApexFor(target);
            StateData = float.IsNaN(apex) ? NPC.Bottom.Y - AscentMinRise : apex;
            _ascentCooldown = Main.masterMode ? AscentCooldownMaster : AscentCooldownExpert;
        }

        private void AIRoyalAscent(Player target)
        {
            if (!Main.dedServ)
                AscentJetTick();

            switch (SubState)
            {
                case AscentSubCrouch: AscentCrouch(target); break;
                case AscentSubLaunch: AscentRise(); break;
                case AscentSubApex: AscentApex(target); break;
                case AscentSubFall: AscentFall(); break;
                default:
                    ApplyGravity();
                    Brake();
                    if (Timer <= 0f)
                        ReturnToScuttle(heavyAttack: true);
                    break;
            }
        }

        // 1. Присед: стоит, сжимается, корона разгорается. Разворот не трогаем — взлёт вертикальный
        private void AscentCrouch(Player target)
        {
            ApplyGravity();
            Brake();
            FaceTarget(target);
            _ascentBase = NPC.Bottom;
            _ascentJetAge = -1;

            if (!Main.dedServ)
                AscentCrouchFx(1f - Timer / AscentCrouchTicks);

            if (Timer > 0f)
                return;

            // Скорость — ровно на высоту вершины при торможении струи
            float rise = Math.Max(AscentMinRise, NPC.Bottom.Y - StateData);
            NPC.velocity = new Vector2(0f, -(float)Math.Sqrt(2f * AscentRiseDrag * rise));
            NPC.noTileCollide = true;
            _ascentJetAge = 0;
            _ascentJetFadeFrom = -1;
            EnterSubState(AscentSubLaunch, AscentLaunchMaxTicks);
        }

        // 2. Ракетой вверх — сквозь платформы. Дошёл до вершины — зависает
        private void AscentRise()
        {
            NPC.noTileCollide = true;
            NPC.velocity.X = 0f;
            NPC.velocity.Y += AscentRiseDrag;
            if (NPC.velocity.Y < 0f && Timer > 0f)
                return;
            NPC.velocity = Vector2.Zero;
            EnterSubState(AscentSubApex, AscentApexTicks);
        }

        // 3. Вершина: виснет на опадающей струе, веер пузырей вниз
        private void AscentApex(Player target)
        {
            NPC.noTileCollide = true;
            NPC.velocity = new Vector2(0f, Timer > AscentApexTicks - AscentVolleyTick ? -0.4f : 0.25f);
            FaceTarget(target);
            if (_ascentJetFadeFrom < 0)
                _ascentJetFadeFrom = Math.Max(0, _ascentJetAge);

            if (TimerPassed(AscentApexTicks - AscentVolleyTick))
                AscentVolley(target);

            if (Timer > 0f)
                return;
            NPC.velocity.Y = 2f;
            EnterSubState(AscentSubFall, AscentFallMaxTicks);
        }

        private void AscentVolley(Player target)
        {
            SoundEngine.PlaySound(CrabSounds.BubbleShot with { Pitch = -0.25f, Volume = 0.9f }, NPC.Center);
            if (Main.netMode == NetmodeID.MultiplayerClient)
                return;

            Vector2 from = NPC.Center + new Vector2(0f, 46f);
            Vector2 aim = (target.Center - from).SafeNormalize(Vector2.UnitY);
            if (aim.Y < 0.35f) // веер всегда вниз: игрок сбоку — веер наискось, но не вверх
                aim = Vector2.Normalize(new Vector2(aim.X, 0.35f));
            int bubble = ModContent.ProjectileType<KingCrabBubble>();
            for (int i = 0; i < AscentFanCount; i++)
            {
                float t = AscentFanCount <= 1 ? 0.5f : i / (float)(AscentFanCount - 1);
                Vector2 v = aim.RotatedBy(MathHelper.Lerp(-AscentFanSpread, AscentFanSpread, t)) * AscentFanSpeed;
                Projectile.NewProjectile(NPC.GetSource_FromAI(), from, v, bubble, ProjDamage(BubbleDamage), 2f,
                    Main.myPlayer, KingCrabBubble.ModeRain, 0f, AttackTag);
            }
            if (!Main.masterMode)
                return;
            for (int i = 0; i < AscentRingCount; i++)
            {
                Vector2 v = Vector2.UnitX.RotatedBy(MathHelper.TwoPi * (i + 0.5f) / AscentRingCount) * AscentRingSpeed;
                Projectile.NewProjectile(NPC.GetSource_FromAI(), NPC.Center, v, bubble, ProjDamage(BubbleDamage), 2f,
                    Main.myPlayer, KingCrabBubble.ModeRain, 0f, AttackTag);
            }
        }

        // 4. Падение: сквозь платформы, до сплошного грунта. Ловим его сами — столкновения
        // выключены, иначе встал бы на первой же платформе над игроком
        private void AscentFall()
        {
            NPC.noTileCollide = true;
            NPC.velocity.X = 0f;
            NPC.velocity.Y = Math.Min(NPC.velocity.Y + AscentFallGravity, AscentMaxFall);
            if (!Main.dedServ)
                JumpDescentFx();

            // Упал в воду — дальше плывёт: всплеск вместо удара
            if (WaterAt(NPC.Center))
            {
                NPC.noTileCollide = false;
                if (!Main.dedServ)
                    WaterImpact(NPC.Center, Tier.Heavy, -Vector2.UnitY);
                ReturnToScuttle();
                return;
            }

            float ground = SolidGroundBelow(NPC.Bottom.Y - 8f, NPC.velocity.Y + 24f);
            if (!float.IsNaN(ground) && NPC.Bottom.Y + NPC.velocity.Y >= ground)
            {
                NPC.position.Y = ground - NPC.height;
                NPC.velocity = Vector2.Zero;
                NPC.noTileCollide = false;
                AscentImpact();
                EnterSubState(AscentSubLand, RecoverTicks);
                return;
            }

            if (Timer > 0f)
                return;
            NPC.noTileCollide = false; // предохранитель: дальше обычная гравитация
            ReturnToScuttle();
        }

        // Сплошной грунт под тушей (три колонки по ширине, платформы не в счёт)
        private float SolidGroundBelow(float fromY, float probe)
        {
            float best = float.NaN;
            for (int k = -1; k <= 1; k++)
            {
                float g = FindGroundY(NPC.Center.X + k * NPC.width * 0.35f, fromY, probe, false);
                if (!float.IsNaN(g) && (float.IsNaN(best) || g < best))
                    best = g;
            }
            return best;
        }

        // Посадка: удар как у прыжка (метка jump_impact клипа jump_land) + вода, что падала с ним,
        // расходится двумя волнами
        private void AscentImpact()
        {
            SoundEngine.PlaySound(CrabSounds.KingSlam with { Pitch = -0.2f }, NPC.Center);
            if (!Main.dedServ)
            {
                SoundEngine.PlaySound(CrabSounds.KingSplash with { Pitch = -0.2f }, NPC.Bottom);
                WaterImpact(NPC.Bottom, Tier.Heavy, -Vector2.UnitY, 0.9f);
            }

            if (Main.netMode == NetmodeID.MultiplayerClient)
                return;
            for (int side = -1; side <= 1; side += 2)
            {
                Projectile.NewProjectile(NPC.GetSource_FromAI(), NPC.Bottom, new Vector2(side * 7f, 0f),
                    ModContent.ProjectileType<KingCrabWave>(), ProjDamage(TsunamiWaveDamage), 5f, Main.myPlayer,
                    0f, AscentWaveTravel, AttackTag);
            }
        }

        // ---------- КОСМЕТИКА (клиент) ----------

        private float AscentCrouchProgress => InAscent && SubState == AscentSubCrouch
            ? MathHelper.Clamp(1f - Timer / AscentCrouchTicks, 0f, 1f) : 0f;

        // Присед: из-под лап сочится вода и закипает, с короны летят золотые искры
        private void AscentCrouchFx(float t)
        {
            Vector2 feet = NPC.Bottom;
            if (Main.rand.NextFloat() < 0.25f + 0.7f * t)
            {
                Vector2 at = feet + new Vector2(Main.rand.NextFloatDirection() * (110f - 50f * t), -4f);
                SoAParticles.SpawnDroplet(at, new Vector2(Main.rand.NextFloatDirection() * 0.6f, -Main.rand.NextFloat(1f, 2f + 6f * t)),
                    JetWater, Main.rand.NextBool(3) ? 4f : 2f, Main.rand.Next(16, 28));
            }
            if (t > 0.35f && EveryTicks(3))
                SoAParticles.SpawnBubble(feet + new Vector2(Main.rand.NextFloatDirection() * 70f, -6f),
                    new Vector2(Main.rand.NextFloatDirection() * 0.4f, -Main.rand.NextFloat(0.8f, 2.2f)),
                    Main.rand.NextFloat(4f, 9f), new Color(170, 220, 255), Main.rand.Next(30, 50));
            if (t > 0.6f && EveryTicks(4))
                SoAParticles.SpawnGlow(feet - new Vector2(0f, 6f), Vector2.Zero, JetWater * (0.2f + 0.3f * t), 60f, 150f, 10);

            // Корона горит: искры вверх, гуще к концу
            if (Main.rand.NextFloat() < 0.2f + 0.6f * t)
            {
                Vector2 crown = CrownSeatWorld(out _) - new Vector2(0f, 16f);
                SoAParticles.SpawnEmber(crown + new Vector2(Main.rand.NextFloatDirection() * 22f, 0f),
                    new Vector2(Main.rand.NextFloatDirection() * 0.6f, -Main.rand.NextFloat(1.5f, 3.5f + 2f * t)),
                    Main.rand.NextBool(3) ? RoyalCore : RoyalRim, Main.rand.NextBool(4) ? 4f : 2f, Main.rand.Next(20, 36));
            }
            SoAParticles.AddLight(CrownSeatWorld(out _), RoyalRim, 0.3f + 0.9f * t, 2);
            if (EveryTicks(6))
                ScreenRumble(0.6f + 1.4f * t);
        }

        // Струя: растёт вместе со взлётом, после вершины опадает. Брызги — у устья и у туши
        private void AscentJetTick()
        {
            if (_ascentJetAge < 0)
                return;
            _ascentJetAge++;
            if (_ascentJetFadeFrom >= 0 && _ascentJetAge - _ascentJetFadeFrom > AscentJetFadeTicks)
            {
                _ascentJetAge = -1;
                return;
            }
            if (_ascentBase == Vector2.Zero)
                _ascentBase = new Vector2(NPC.Center.X, SurfaceAbove(NPC.Center.X, NPC.Bottom.Y + 800f));

            float fade = AscentJetFade;
            Vector2 mouth = _ascentBase;
            float top = Math.Min(mouth.Y, NPC.Bottom.Y);
            Lighting.AddLight(mouth - new Vector2(0f, 30f), JetWater.ToVector3() * 0.6f * (1f - fade));

            if (fade < 0.8f)
            {
                for (int i = 0; i < 2; i++)
                    SoAParticles.SpawnDroplet(mouth + new Vector2(Main.rand.NextFloatDirection() * 40f, -4f),
                        new Vector2(Main.rand.NextFloatDirection() * 3.5f, -Main.rand.NextFloat(3f, 9f)), JetWater,
                        Main.rand.NextBool(3) ? 4f : 2f, Main.rand.Next(24, 40));
                if (EveryTicks(3))
                    SoAParticles.SpawnCloud(mouth + new Vector2(Main.rand.NextFloatDirection() * 50f, -10f),
                        new Vector2(Main.rand.NextFloatDirection() * 1.6f, -0.6f), new Color(215, 240, 255), 2, 0.75f, 30, drag: 0.92f);
            }

            // С кромки струи срываются капли по всей высоте; пока король на ней — пена у его брюха
            float height = mouth.Y - top;
            if (height > 40f && Main.rand.NextFloat() < 0.8f - 0.6f * fade)
            {
                float y = top + Main.rand.NextFloat(height);
                float side = Main.rand.NextBool() ? 1f : -1f;
                SoAParticles.SpawnDroplet(new Vector2(mouth.X + side * 30f, y), new Vector2(side * Main.rand.NextFloat(0.5f, 2.5f), Main.rand.NextFloat(-1f, 1f)),
                    JetWater, 2f, Main.rand.Next(20, 34));
            }
            if (SubState == AscentSubLaunch && InAscent)
            {
                for (int i = 0; i < 2; i++)
                    SoAParticles.SpawnDroplet(NPC.Bottom + new Vector2(Main.rand.NextFloatDirection() * 70f, -6f),
                        new Vector2(Main.rand.NextFloatDirection() * 4f, Main.rand.NextFloat(-2f, 2f)), JetWater,
                        Main.rand.NextBool(2) ? 4f : 2f, Main.rand.Next(18, 30));
                if (EveryTicks(4))
                    ScreenRumble(1.2f);
            }
        }

        // 0 — струя бьёт, 1 — опала
        private float AscentJetFade => _ascentJetFadeFrom < 0 ? 0f
            : MathHelper.Clamp((_ascentJetAge - _ascentJetFadeFrom) / (float)AscentJetFadeTicks, 0f, 1f);

        // Метка ascent_kindle: корона вспыхивает — сигнал, что сейчас будет взлёт
        private void OnAscentKindle()
        {
            Vector2 crown = CrownSeatWorld(out _) - new Vector2(0f, 12f);
            SoundEngine.PlaySound(SoundID.Item29 with { Pitch = -0.2f, Volume = 0.6f }, crown);
            SoundEngine.PlaySound(CrabSounds.KingInhale with { Pitch = 0.1f }, NPC.Center);
            RoyalBurst(crown, 10, 4f);
            SoAImpactFx.Shock(crown, 140f, RoyalCore, RoyalRim, 14);
        }

        // Метка ascent_launch: струя бьёт из-под туши
        private void OnAscentLaunch()
        {
            Vector2 at = _ascentBase == Vector2.Zero ? NPC.Bottom : _ascentBase;
            SoundEngine.PlaySound(CrabSounds.RoyalAscent, at);
            Feel(Tier.Heavy, -Vector2.UnitY);
            WaterImpact(at, Tier.Climax, -Vector2.UnitY, 0.35f);
            SoAImpactFx.Burst(at, 200f, FoamCore, FoamRim, 10, half: true);
            SoAImpactFx.Shock(at, 420f, FoamCore, FoamRim, 18, half: true, delay: 1);
            ImpactLight(at, JetWater, 2f, 18);
            ScreenWave(at, 0.5f, 26f);
            SandImpact(at, Tier.Medium, hot: false);
        }

        // Метка ascent_volley: отдача выстрела веером — пасть, вспышка, брызги
        private void OnAscentVolley()
        {
            Vector2 at = NPC.Center + new Vector2(0f, 46f);
            HitStop(3);
            SoAImpactFx.Burst(at, 120f, FoamCore, FoamRim, 8);
            SoAImpactFx.Shock(at, 260f, FoamCore, FoamRim, 14);
            ImpactLight(at, JetWater, 1.6f, 12);
            for (int i = 0; i < 16; i++)
            {
                Vector2 v = Vector2.UnitY.RotatedBy(Main.rand.NextFloatDirection() * 1.3f) * Main.rand.NextFloat(3f, 8f);
                SoAParticles.SpawnDroplet(at, v, FoamRim, Main.rand.NextBool(3) ? 4f : 2f, Main.rand.Next(20, 34));
            }
        }

        // ---------- ОТРИСОВКА ----------

        // Полоса взлёта на приседе (до вершины, во всю высоту туши на ней) и зона посадки на падении.
        // Внутри BeginAlphaImmediate/EndAdditive (DrawDangerZones)
        private void DrawAscentZones(SpriteBatch sb)
        {
            if (!InAscent)
                return;
            if (SubState == AscentSubCrouch)
            {
                // От макушки туши, а не от грунта: рамка поверх всего и красила бы самого короля
                float bottom = NPC.Top.Y - 20f;
                float top = StateData - NPC.height;
                if (bottom - top < 40f)
                    return;
                SoAVfx.DrawDangerZone(sb, new Vector2(NPC.Center.X, bottom), new Vector2(NPC.width * 0.9f, bottom - top),
                    AscentCrouchProgress, 1f, style: SoAVfx.ZoneStyle.King);
                return;
            }
            if (SubState is AscentSubApex or AscentSubFall)
            {
                float landing = SolidGroundBelow(NPC.Bottom.Y, 1600f);
                if (float.IsNaN(landing))
                    return;
                float closeness = 1f - MathHelper.Clamp((landing - NPC.Bottom.Y) / 700f, 0f, 1f);
                SoAVfx.DrawDangerZone(sb, new Vector2(NPC.Center.X, landing), new Vector2(NPC.width * 0.95f, 90f),
                    0.2f + 0.8f * closeness);
            }
        }

        // Струя воды от устья до брюха короля — позади туши. Внутри BeginAlphaImmediate/EndAdditive
        private void DrawAscentJet(SpriteBatch sb)
        {
            if (_ascentJetAge < 0 || _ascentBase == Vector2.Zero)
                return;
            float top = InAscent && SubState is AscentSubLaunch or AscentSubApex ? NPC.Bottom.Y - 30f : NPC.Bottom.Y;
            float height = _ascentBase.Y - top;
            if (height < 24f)
                return;
            float fade = AscentJetFade;
            // Тело струи — 1/1.18 квада по высоте и 0.38 по ширине (CrabGeyser.fx)
            SoAVfx.DrawGeyser(sb, _ascentBase, new Vector2(96f * 2.6f, height * 1.18f), 1f, fade * 0.95f, JetWater);
        }

        // Пламя короны на приседе: золотое свечение и языки вверх. Внутри аддитивного батча
        private void DrawAscentCrown(SpriteBatch sb)
        {
            float t = AscentCrouchProgress;
            if (t <= 0f || BurrowBuried)
                return;
            Vector2 crown = CrownSeatWorld(out float rot) - new Vector2(0f, 14f);
            float flicker = 0.85f + 0.15f * (float)Math.Sin(Main.GameUpdateCount * 0.9f);
            Color rim = RoyalRim * ((0.25f + 0.6f * t) * flicker);
            rim.A = 0;
            Color core = RoyalCore * ((0.2f + 0.6f * t) * flicker);
            core.A = 0;
            SoAVfx.DrawTintedGlow(sb, crown, new Vector2(90f + 70f * t), rim);
            SoAVfx.DrawTintedGlow(sb, crown, new Vector2(40f + 30f * t), core);
            // Три языка пламени вверх, к концу — длиннее
            for (int i = -1; i <= 1; i++)
            {
                float length = (26f + 46f * t) * (i == 0 ? 1f : 0.7f) * (0.85f + 0.15f * (float)Math.Sin(Main.GameUpdateCount * 0.5f + i * 2f));
                Vector2 at = crown + new Vector2(i * 16f, -length * 0.5f).RotatedBy(rot);
                SoAVfx.DrawTintedQuad(sb, at, new Vector2(length, 10f), rot - MathHelper.PiOver2, core);
            }
        }
    }
}
