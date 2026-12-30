using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Common.Graphics.Particles;
using SoADev.Common.Graphics.Screen;
using SoADev.Common.Systems;
using SoADev.Content.Buffs;
using SoADev.Content.NPCs.Bosses.KingCrab;
using SoADev.Content.NPCs.Enemies;
using SoADev.Content.Projectiles.DrownedElderFight;

namespace SoADev.Content.NPCs.Bosses
{
    // Смерть старосты. Добитый, он падает на колено, осколок в груди качает в него воду: пять глотков,
    // каждый — своя поза (DrownedElder_Swell.png), паузы между ними всё короче. Вдох, тишина — и лопается.
    // Игрока взрыв отбрасывает, но не ранит: бой уже выигран. Мешок вылетает из взрыва (ElderCatch).
    // Добили в прыжке — сперва долетает по своей дуге (Param < 0 — её тик со знаком минус): скорость дуги
    // под одной тяжестью унесла бы его на десятки тайлов вверх, и лопнул бы он там.
    // Конец решает сервер: Param = 1 уходит клиентам раньше последнего удара, поэтому взрыв у всех один
    // и не зависит от того, докрутил ли клиент свой таймер.
    // Генератор поз — ~/.cache/soa-art/bloodmoon/swell.py, исходник — Docs/art_sources/DrownedElderSwell.aseprite
    public partial class DrownedElder
    {
        private static readonly int[] GulpTicks = [26, 58, 86, 108, 124];
        private const int InhaleTick = 140;
        private const int SwellTicks = 156;
        private const int PostPlantTick = 12;       // до этого опирается на сваю, потом она остаётся торчать

        private const float SwellBodyX = 51f;       // ось и подошвы на листе раздувания
        private const float SwellFootY = 96f;
        // Осколок в каждой позе, в координатах обычного кадра (ArtPoint)
        private static readonly Vector2[] SwellShard = [new(38f, 50f), new(40f, 48f), new(42f, 45f), new(44f, 42f), new(45f, 41f)];

        private const float BlastPushRange = 340f;
        private const float BlastPush = 11f;

        private static readonly SoundStyle Gulp = new("SoADev/Assets/Sounds/Swamp/LeechGulp", 1, 2) { Volume = 1f, Pitch = -0.7f, MaxInstances = 3 };
        private static readonly SoundStyle SwellHeart = new("SoADev/Assets/Sounds/Tide/Heartbeat") { MaxInstances = 2 };

        private static Asset<Texture2D> _swell, _swellGlow;

        private bool Bursting => State == EState.Swell && Param > 0f;
        private bool DyingInAir => State == EState.Swell && Param < 0f;

        // Тик дуги, которая кончается на земле; 0 — не летит. Вход в воду не в счёт: там дуга ведёт под дно
        private float LandingHopTick
        {
            get
            {
                float tick = State switch
                {
                    EState.Rise => Timer - RiseBoilTicks,
                    EState.Leap => Timer - LeapCrouch,
                    EState.Dive => Timer - DiveHopTicks - DiveTicks,
                    _ => 0f
                };
                return tick > 0f && tick < _hop.Ticks ? tick : 0f;
            }
        }

        // Номер позы, -1 — ещё стоит на колене
        private int SwellPose
        {
            get
            {
                int pose = -1;
                while (State == EState.Swell && pose + 1 < GulpTicks.Length && Timer >= GulpTicks[pose + 1])
                    pose++;
                return pose;
            }
        }

        private Vector2 SwellCore => ArtPoint(SwellShard[Math.Max(0, SwellPose)]);

        public override bool CheckDead()
        {
            if (Bursting)
                return true;
            NPC.life = 1;
            NPC.dontTakeDamage = true;
            if (State != EState.Swell)
                StartSwell();
            return false;
        }

        private void StartSwell()
        {
            float hopTick = LandingHopTick;
            if (hopTick == 0f)
                NPC.velocity.Y = Math.Max(0f, NPC.velocity.Y);
            SetState(EState.Swell, -hopTick);
            ReleaseHaulers();
            if (!Server)
                return;
            MooringLine.HeldBy(NPC.whoAmI)?.LetGo();
            // Бой кончен: волны и невод, пущенные перед смертью, уже никого не тронут
            foreach (Projectile projectile in Main.ActiveProjectiles)
            {
                if (projectile.owner == Main.myPlayer && projectile.ModProjectile is ElderNet or ElderWave or ElderSmash)
                    projectile.Kill();
            }
        }

        private void UpdateSwell()
        {
            NPC.alpha = Math.Max(0, NPC.alpha - 15);   // убит, уходя: снова виден целиком
            if (DyingInAir)
            {
                Timer = 0f;
                Param--;
                NPC.noGravity = NPC.noTileCollide = true;
                _hop.Move(NPC, -Param);
                if (-Param >= _hop.Ticks)
                {
                    Land();
                    Param = 0f;
                }
                return;
            }

            NPC.velocity.X *= 0.85f;
            if (Timer == 1f)
                StaggerEffects();
            if (Array.IndexOf(GulpTicks, (int)Timer) is int gulp and >= 0)
                GulpEffects(gulp);
            if (Timer == InhaleTick)
                InhaleEffects();
            if (!Server || Timer < SwellTicks)
                return;

            Param = 1f;
            if (Main.netMode == NetmodeID.Server)
                NetMessage.SendData(MessageID.SyncNPC, number: NPC.whoAmI);
            NPC.StrikeInstantKill();
        }

        // Яд и огонь не добьют раньше взрыва
        public override void UpdateLifeRegen(ref int damage)
        {
            if (State == EState.Swell)
                NPC.lifeRegen = Math.Max(0, NPC.lifeRegen);
        }

        public override bool? DrawHealthBar(byte hbPosition, ref float scale, ref Vector2 position)
            => State == EState.Swell ? false : null;

        // ---------- эффекты ----------

        private void GulpEffects(int pose)
        {
            if (Main.netMode == NetmodeID.Server)
                return;
            _flash = 1f;
            SoundEngine.PlaySound(Gulp with { Pitch = -0.75f + pose * 0.12f }, NPC.Center);
            SoundEngine.PlaySound(SwellHeart with { Pitch = pose * 0.08f, Volume = 0.6f + pose * 0.1f }, NPC.Center);
            ScreenShake.Punch(NPC.Center, Vector2.UnitY, 2f + pose, 6f, 10, 1000f, "SoAElderGulp");

            // Вода выступает сквозь сеть во все стороны
            float radius = 34f + pose * 8f;
            for (int i = 0; i < 10 + pose * 6; i++)
            {
                Vector2 dir = Main.rand.NextVector2CircularEdge(1f, 1f);
                SoAParticles.SpawnBloodDrop(SwellCore + dir * radius * 0.8f, dir * Main.rand.NextFloat(1.5f, 3f + pose * 0.7f) - new Vector2(0f, 1.2f),
                    Main.rand.NextBool(3) ? DrownedHauler.BloodFoam : DrownedHauler.BloodWater, Main.rand.NextBool(3) ? 4f : 2f, Main.rand.Next(24, 40));
            }
            // Пояс лопнул
            if (pose == 3)
            {
                SoundEngine.PlaySound(SoundID.Item153 with { Pitch = -0.4f }, NPC.Center);
                for (int i = 0; i < 14; i++)
                    Dust.NewDust(NPC.position, NPC.width, NPC.height, DustID.Rope, Main.rand.NextFloat(-4f, 4f), -2f);
            }
        }

        private void InhaleEffects()
        {
            if (Main.netMode == NetmodeID.Server)
                return;
            SoundEngine.PlaySound(CrabSounds.KingInhale with { Pitch = -0.3f, Volume = 0.8f }, NPC.Center);
            SoAImpactFx.Arc(SwellCore, 300f, DrownedHauler.BloodFoam, DrownedHauler.BloodWater, SwellTicks - InhaleTick, reverse: true);
        }

        private void SwellDust()
        {
            int pose = SwellPose;
            Lighting.AddLight(SwellCore, ShardLight * (1.2f + pose * 0.9f + _flash));
            if (pose < 1 || Timer >= InhaleTick || !Main.rand.NextBool(5 - pose))
                return;
            // Струйки из прорех
            Vector2 dir = Main.rand.NextVector2CircularEdge(1f, 1f);
            SoAParticles.SpawnBloodDrop(SwellCore + dir * (24f + pose * 8f), dir * (2f + pose), DrownedHauler.BloodFoam, 2f, 30);
        }

        private void BurstEffects()
        {
            Vector2 core = SwellCore;
            Vector2 ground = NPC.Bottom;
            SoundEngine.PlaySound(SoundID.DD2_ExplosiveTrapExplode with { Pitch = -0.35f }, core);
            SoundEngine.PlaySound(CrabSounds.KingSplash with { Pitch = -0.2f }, core);
            SoundEngine.PlaySound(SoundID.NPCDeath1 with { Pitch = -0.6f }, core);
            ScreenShake.Punch(core, Vector2.UnitY, 14f, 8f, 34, 1600f, "SoAElderDeath");
            RoarShockwaveFx.Trigger(core, 34f, 0.9f);
            SoAParticles.AddLight(core, new Color(255, 150, 90), 1.8f, 26);

            SoAImpactFx.Burst(core, 420f, new Color(255, 224, 138), DrownedHauler.BloodFoam, 12);
            SoAImpactFx.Arc(core, 460f, DrownedHauler.BloodFoam, DrownedHauler.BloodWater, 24);
            SoAImpactFx.Crown(ground, 420f, 190f, 0f, 40, onGround: false);
            SoAImpactFx.Dust(ground, 360f, 56f, MudDust, MudShade, 56);
            DrownedHauler.Breach(ground, 3f);

            for (int i = 0; i < 110; i++)
            {
                Vector2 dir = Main.rand.NextVector2CircularEdge(1f, 1f);
                dir.Y -= 0.35f;
                SoAParticles.SpawnBloodDrop(core + dir * Main.rand.NextFloat(10f, 46f), dir * Main.rand.NextFloat(3f, 13f),
                    Main.rand.NextBool(3) ? DrownedHauler.BloodFoam : DrownedHauler.BloodWater, Main.rand.NextBool(3) ? 4f : 2f, Main.rand.Next(36, 70));
            }
            for (int i = 0; i < 40; i++)
            {
                Dust dust = Dust.NewDustDirect(NPC.position, NPC.width, NPC.height, Main.rand.NextBool(3) ? DustID.Rope : DustID.Blood);
                dust.velocity = Main.rand.NextVector2Circular(8f, 8f) - new Vector2(0f, 2f);
                dust.scale = Main.rand.NextFloat(1f, 1.6f);
            }

            Piece("DrownedElderHat", new Vector2(58f, 6f), new Vector2(1.5f, -11f));
            Piece("DrownedElderArm", new Vector2(12f, 34f), new Vector2(-7f, -5f));
            Piece("DrownedElderFoot", new Vector2(16f, 62f), new Vector2(-4f, -3f));
            Piece("DrownedElderFoot", new Vector2(52f, 62f), new Vector2(5f, -4f));
            Piece("DrownedElderPostHead", new Vector2(8f, 20f), new Vector2(-2f, -8f));
            Piece("DrownedElderPostButt", new Vector2(8f, 50f), new Vector2(-3f, -3f));
            for (int i = 0; i < 4; i++)
                Piece("DrownedElderNet", new Vector2(14f + i * 11f, 22f), new Vector2(-4.5f + i * 3f, -6f - i % 2 * 2f));

            PushLocalPlayer(core);
        }

        // Каждый клиент двигает только своего героя
        private static void PushLocalPlayer(Vector2 core)
        {
            Player player = Main.LocalPlayer;
            float distance = Vector2.Distance(player.Center, core);
            if (!player.active || player.dead || distance > BlastPushRange)
                return;
            Vector2 away = (player.Center - core).SafeNormalize(-Vector2.UnitY);
            float power = BlastPush * (1f - 0.6f * distance / BlastPushRange);
            player.velocity += new Vector2(away.X * power, away.Y * power * 0.5f - power * 0.4f);
            player.fallStart = (int)(player.position.Y / 16f);
        }

        // ---------- рисунок ----------

        private void DrawSwell(SpriteBatch sb, Vector2 screenPos, Color light, int pose)
        {
            Texture2D tex = _swell.Value;
            int height = tex.Height / GulpTicks.Length;
            Rectangle frame = new(0, pose * height, tex.Width, height);
            SpriteEffects flip = NPC.direction == 1 ? SpriteEffects.None : SpriteEffects.FlipHorizontally;
            Vector2 origin = new(NPC.direction == 1 ? SwellBodyX * 2f : tex.Width - SwellBodyX * 2f, SwellFootY * 2f);

            // Дрожь по сетке 2 px: после глотка — подскок, к концу трясёт без остановки, на вдохе замирает
            Vector2 shake = Vector2.Zero;
            float since = Timer - GulpTicks[pose];
            if (Timer < InhaleTick)
            {
                if (since < 3f)
                    shake.Y = -4f;
                else if (since < 5f)
                    shake.Y = -2f;
                if (since < 8f || pose >= 3)
                    shake.X = (int)Timer / 2 % 2 == 0 ? 2f : -2f;
            }

            Vector2 feet = ArtPoint(new Vector2(BodyX, FootY)) - screenPos + shake;
            BuffedBody.Draw(sb, NPC, tex, feet, frame, light, 0f, origin, new Vector2(NPC.scale), flip);
            sb.Draw(_swellGlow.Value, feet, frame, Color.White, 0f, origin, NPC.scale, flip, 0f);
            // Перед самым взрывом просветы раскаляются добела
            float heat = Math.Max(_flash * 0.5f, MathHelper.Clamp((Timer - InhaleTick) / (SwellTicks - InhaleTick), 0f, 1f));
            if (heat > 0.05f)
                sb.Draw(_swellGlow.Value, feet, frame, SoAVfx.Additive(new Color(255, 210, 150)) * heat, 0f, origin, NPC.scale, flip, 0f);
        }
    }
}
