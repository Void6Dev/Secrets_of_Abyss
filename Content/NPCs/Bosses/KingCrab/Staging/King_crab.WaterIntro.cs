using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using SoA.Common.Graphics.Particles;

namespace SoA.Content.NPCs.Bosses.KingCrab
{
    // ПОЯВЛЕНИЕ ИЗ ВОДЫ. Призвали на воде или у воды — король не идёт к игроку под песком,
    // а ждёт в ближайшей воде перед ним: в тишине со дна поднимаются пузыри, вода вскипает,
    // корона всплывает и загорается, — и король выпрыгивает дугой на берег перед игроком.
    // Дальше всё как в обычном появлении: выпрямился, взгляд, рёв (King_crab.Cinematics.cs).
    //
    // Воду выбирает сервер в OnSpawn; флаг и уровень воды шлются в SendExtraAI — по ним клиенты
    // ставят корону на воду и рисуют пузыри вместо песка
    public partial class King_crab
    {
        private const int IntroWaterRangeTiles = 60;      // вода не дальше ~960 px от игрока или жемчужины
        private const int IntroWaterRiseTiles = 22;       // и не дальше этого по высоте
        private const int IntroWaterMinDepthTiles = 2;    // лужа в блок — не вода: выпрыгнуть неоткуда
        private const float IntroWaterPreferred = 340f;   // лучше всего — перед игроком, а не под ним
        private const float IntroWaterHideDepth = 160f;   // глубже поверхности, пока не начался выход
        private const float IntroWaterLandOffset = 230f;  // падает на берег между водой и игроком
        private const float IntroWaterLeapSpeedX = 11f;   // по горизонтали в прыжке, px за тик
        private const float IntroWaterMinLeap = 11f;      // выпрыгивает высоко, даже если берег вровень с водой

        private bool _introFromWater;  // шлётся
        private float _introWaterY;    // уровень воды в точке выхода (шлётся)

        // Поверхность, из которой выходит король: вода или песок
        private float IntroSurfaceY() => _introFromWater ? _introWaterY : SurfaceAbove(StateData, NPC.Center.Y);

        // Ближайшая вода у точки призыва. Только сервер (OnSpawn)
        private bool FindIntroWater(Vector2 anchor, out Vector2 surface)
        {
            surface = Vector2.Zero;
            int ax = (int)(anchor.X / 16f), ay = (int)(anchor.Y / 16f);
            float bestScore = float.MaxValue;
            for (int dx = -IntroWaterRangeTiles; dx <= IntroWaterRangeTiles; dx++)
            {
                int tx = ax + dx;
                if (tx < 2 || tx >= Main.maxTilesX - 2)
                    continue;
                for (int ty = Math.Max(2, ay - IntroWaterRiseTiles); ty <= Math.Min(Main.maxTilesY - 8, ay + IntroWaterRiseTiles); ty++)
                {
                    Tile t = Main.tile[tx, ty];
                    if (t.HasUnactuatedTile && Main.tileSolid[t.TileType] && !Main.tileSolidTop[t.TileType])
                        continue;
                    if (t.LiquidAmount < 128 || t.LiquidType != LiquidID.Water || Main.tile[tx, ty - 1].LiquidAmount >= 128)
                        continue;

                    // Поверхность столбца найдена — хватит ли глубины
                    int depth = 0;
                    while (depth < IntroWaterMinDepthTiles && Main.tile[tx, ty + depth].LiquidAmount >= 128
                           && Main.tile[tx, ty + depth].LiquidType == LiquidID.Water)
                        depth++;
                    if (depth >= IntroWaterMinDepthTiles)
                    {
                        float score = Math.Abs(Math.Abs(dx * 16f) - IntroWaterPreferred) + Math.Abs(ty - ay) * 4f;
                        if (score < bestScore)
                        {
                            bestScore = score;
                            surface = new Vector2(tx * 16f + 8f, ty * 16f + (255 - t.LiquidAmount) / 255f * 16f);
                        }
                    }
                    break;
                }
            }
            return bestScore < float.MaxValue;
        }

        // Призвали у воды: король сразу в воде под точкой выхода, подход под песком не нужен
        private bool TryBeginWaterIntro(Vector2 anchor)
        {
            if (!FindIntroWater(anchor, out Vector2 water))
                return false;
            _introFromWater = true;
            _introWaterY = water.Y;
            NPC.Center = new Vector2(water.X, water.Y + IntroWaterHideDepth);
            NPC.velocity = Vector2.Zero;
            NPC.noTileCollide = true;
            EnterState(CrabState.Intro, IntroHush, IntroSubCrown);
            StateData = water.X; // точка выхода
            return true;
        }

        // Тишина над водой: со дна поднимаются пузыри, к концу вода кипит и плещет
        private void WaterIntroHushFx(float surfaceY, float tremble)
        {
            if (Main.dedServ)
                return;
            if (EveryTicks(4))
            {
                Vector2 at = new(StateData + Main.rand.NextFloatDirection() * (40f + 80f * tremble), surfaceY + Main.rand.NextFloat(20f, 120f));
                SoAParticles.SpawnBubble(at, new Vector2(0f, -Main.rand.NextFloat(0.5f, 1.5f)), Main.rand.NextFloat(5f, 12f), new Color(200, 235, 255));
            }
            if (tremble > 0f && EveryTicks(Math.Max(2, 8 - (int)(6f * tremble))))
            {
                float x = StateData + Main.rand.NextFloatDirection() * 120f;
                SpawnWaterSpray(new Vector2(x, surfaceY - 2f), 4 + (int)(6f * tremble), 4f + 6f * tremble, -Vector2.UnitY, 0.35f);
            }
        }

        // Выпрыгивает из воды дугой на берег перед игроком (или жемчужиной алтаря)
        private void LeapFromWater(Player target)
        {
            Vector2 anchor = HasFeast ? _feastPearl : target.Center;
            int side = Math.Sign(StateData - anchor.X);
            if (side == 0)
                side = 1;
            float landX = anchor.X + side * IntroWaterLandOffset;
            float ground = FindGroundY(landX, anchor.Y - 300f, 700f, true);
            if (float.IsNaN(ground))
            {
                landX = anchor.X;
                ground = HasFeast ? anchor.Y : target.Bottom.Y;
            }

            // Баллистика под гравитацию вылета (IntroErupt): к земле в точке landX за ticks тиков
            float g = Gravity * EruptGravityShare;
            float dx = landX - NPC.Center.X;
            float ticks = MathHelper.Clamp(Math.Abs(dx) / IntroWaterLeapSpeedX, 40f, 80f);
            float vy = (ground - NPC.Bottom.Y - 0.5f * g * ticks * ticks) / ticks;
            NPC.velocity = new Vector2(dx / ticks, Math.Min(vy, -IntroWaterMinLeap));
            NPC.noTileCollide = true;
            NPC.netUpdate = true;

            Vector2 surface = new(StateData, _introWaterY);
            TriggerImpactRing(surface, 340f, 28f);
            ScreenPunch(BurrowEruptShake, 26);
            if (Main.dedServ)
                return;
            SpawnWaterSpray(surface, 70, 18f, -Vector2.UnitY, 0.7f);
            SpawnWaterSpray(surface, 30, 12f, new Vector2(-side, -1f), 0.5f);
            ImpactLight(surface, TideLightColor, 2.4f, 24);
            for (int i = 0; i < 24; i++)
            {
                Dust d = Dust.NewDustPerfect(surface + new Vector2(Main.rand.NextFloatDirection() * 120f, 0f), DustID.Water,
                    new Vector2(Main.rand.NextFloatDirection() * 4f, -Main.rand.NextFloat(4f, 12f)));
                d.scale = Main.rand.NextFloat(1.2f, 2f);
            }
            SoundEngine.PlaySound(SoundID.Splash with { Pitch = -0.6f, Volume = 1f }, surface);
            SoundEngine.PlaySound(CrabSounds.KingWaveRush, surface);
        }
    }
}
