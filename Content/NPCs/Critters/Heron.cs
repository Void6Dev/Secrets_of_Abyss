using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.GameContent;
using Terraria.GameContent.Bestiary;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics.Atmosphere;
using SoADev.Common.Systems.JungleLake;
using SoADev.Content.Buffs;

namespace SoADev.Content.NPCs.Critters
{
    // Цапля на озере у деревни: днём стоит на мелководье, бьёт клювом рыбу, переступает.
    // Заметила игрока — вытягивает шею; подошёл ближе — улетает. К ночи улетает сама.
    // Лист 68x576, кадр 68x64: стоит, насторожилась, удар, глотает, шаг, шаг, три кадра крыльев.
    // Кадр 0 нарисован пользователем, остальные выведены из него (~/.cache/soa-art/life/heron3.py)
    public class Heron : ModNPC, IDrawsOwnBody
    {
        private enum Mood { Stand, Walk, Strike, Fly }

        private const int FrameCount = 9;
        private const int FeetX = 40, FeetY = 62;       // точка опоры в кадре, смотрящем влево
        private const int MaxOnLake = 2;
        private const float AlertRadius = 22f * 16f, FleeRadius = 11f * 16f;
        private const float RunnerSpeed = 4.5f;         // бегущего боится с расстояния тревоги
        private const float WalkSpeed = 0.5f;
        private const float ForgetDistance = 1500f;
        private const int WadeDepth = 2;                // глубже не заходит, тайлов воды
        private const int BankMargin = 8;               // кромка бывает чуть за обмерами озера
        private const int BankHeight = 2, BankReach = 3;  // сухая кромка: не выше над водой и не дальше от неё
        // Удар: замах, клюв в воде, глотает (если поймала)
        private const int StrikeWindup = 16, StrikeHit = 28, StrikeEnd = 80;

        private Mood State { get => (Mood)NPC.ai[0]; set => NPC.ai[0] = (float)value; }
        private ref float Timer => ref NPC.ai[1];       // Strike и Fly считают вверх, остальные вниз
        private bool Caught => NPC.ai[2] == 1f;
        private bool _alert;
        private int _gruntCooldown;

        // Голос, как у ванильных криттеров: тип Ambient, тихо, редко и только на клиенте.
        // Взлёт — громкое хриплое «фраанк», на мелководье — редкое «кек-кек», насторожилась — короткое «гок»
        private const string SoundPath = "SoADev/Assets/Sounds/Swamp/";
        private static readonly SoundStyle FlushSound = new(SoundPath + "HeronFlush", 1, 2, SoundType.Ambient) { Volume = 0.5f, PitchVariance = 0.15f, MaxInstances = 2 };
        private static readonly SoundStyle CallSound = new(SoundPath + "HeronCall", 1, 2, SoundType.Ambient) { Volume = 0.3f, PitchVariance = 0.15f, MaxInstances = 2 };
        private static readonly SoundStyle GruntSound = new(SoundPath + "HeronGrunt", 1, 2, SoundType.Ambient) { Volume = 0.25f, PitchVariance = 0.1f, MaxInstances = 2 };
        private const int CallChance = 1500;            // раз в ~25 с на птицу, пока спокойна
        private const int FlightCallChance = 300;

        public override void SetStaticDefaults()
        {
            Main.npcFrameCount[Type] = FrameCount;
            NPCID.Sets.CountsAsCritter[Type] = true;
        }

        public override void SetDefaults()
        {
            NPC.width = 22;
            NPC.height = 44;
            NPC.damage = 0;
            NPC.lifeMax = 5;
            NPC.aiStyle = -1;
            NPC.knockBackResist = 0.5f;
            NPC.HitSound = SoundID.NPCHit1;
            NPC.DeathSound = SoundID.NPCDeath4;
            NPC.npcSlots = 0.25f;
        }

        public override void SetBestiary(BestiaryDatabase database, BestiaryEntry bestiaryEntry)
        {
            bestiaryEntry.Info.AddRange(
            [
                BestiaryDatabaseNPCsPopulator.CommonTags.SpawnConditions.Biomes.Jungle,
                BestiaryDatabaseNPCsPopulator.CommonTags.SpawnConditions.Times.DayTime,
                new FlavorTextBestiaryInfoElement("Mods.SoADev.NPCs.Heron.Bestiary")
            ]);
        }

        public override float SpawnChance(NPCSpawnInfo spawnInfo)
        {
            if (!Main.dayTime || Main.eclipse || !JungleLakeWorldData.IsNear(spawnInfo.SpawnTileX, spawnInfo.SpawnTileY)
                || NPC.CountNPCS(Type) >= MaxOnLake)
                return 0f;
            return 0.2f;
        }

        // Движок выбирает место где придётся, а цапле нужна кромка воды — берём любую на озере, вне кадра
        public override int SpawnNPC(int tileX, int tileY)
        {
            var places = new List<Point>();
            for (int x = JungleLakeWorldData.LeftX - BankMargin; x <= JungleLakeWorldData.RightX + BankMargin; x++)
            {
                if (Perch(x, out int groundY) && !SeenByPlayer(x, groundY))
                    places.Add(new Point(x, groundY));
            }
            if (places.Count == 0)
                return Main.maxNPCs;

            Point place = Main.rand.Next(places);
            return NPC.NewNPC(null, place.X * 16 + 8, place.Y * 16, Type);
        }

        // Где цапля может стоять: мелководье до WadeDepth тайлов или сухая кромка рядом с водой.
        // Берега озера крутые, одного мелководья почти не находится. Выше — воздух в рост птицы
        internal static bool Perch(int x, out int groundY)
        {
            groundY = 0;
            if (!JungleLakeWorldData.Exists || x < JungleLakeWorldData.LeftX - BankMargin || x > JungleLakeWorldData.RightX + BankMargin)
                return false;

            int water = 0;
            for (int y = JungleLakeWorldData.WaterTopY - BankHeight; y <= JungleLakeWorldData.WaterTopY + WadeDepth + 2; y++)
            {
                Tile tile = Framing.GetTileSafely(x, y);
                if (tile.HasUnactuatedTile && Main.tileSolid[tile.TileType])
                {
                    groundY = y;
                    return water <= WadeDepth && !Main.tileSolidTop[tile.TileType] && (water > 0 || WaterBeside(x, y))
                        && !Collision.SolidCollision(new Vector2(x * 16 - 4, y * 16 - 60), 24, 58);
                }
                if (IsWater(tile))
                    water++;
            }
            return false;
        }

        private static bool IsWater(Tile tile) => tile.LiquidAmount > 60 && tile.LiquidType == LiquidID.Water;

        private static bool WaterBeside(int x, int groundY)
        {
            for (int dx = -BankReach; dx <= BankReach; dx++)
                for (int y = groundY - 1; y <= groundY + BankHeight; y++)
                    if (IsWater(Framing.GetTileSafely(x + dx, y)))
                        return true;
            return false;
        }

        private static bool SeenByPlayer(int tileX, int tileY)
        {
            foreach (Player player in Main.ActivePlayers)
            {
                if (Math.Abs(player.Center.X / 16f - tileX) < 66f && Math.Abs(player.Center.Y / 16f - tileY) < 40f)
                    return true;
            }
            return false;
        }

        private void Enter(Mood mood, int ticks = 0)
        {
            State = mood;
            Timer = ticks;
            NPC.netUpdate = true;
        }

        public override void AI()
        {
            if (State == Mood.Fly)
            {
                Fly();
                return;
            }

            if (NPC.direction == 0)
                NPC.direction = 1;
            bool wasAlert = _alert;
            if (Startled(out int away))
            {
                NPC.direction = away;
                Enter(Mood.Fly);
                return;
            }
            Voice(wasAlert);

            NPC.velocity.X = 0f;
            switch (State)
            {
                case Mood.Walk:
                    if (CanStep())
                        NPC.velocity.X = NPC.direction * WalkSpeed;
                    else
                        Timer = Math.Min(Timer, 1f);
                    break;
                case Mood.Strike:
                    Strike();
                    break;
            }
            NPC.spriteDirection = NPC.direction;

            if (State == Mood.Strike || --Timer > 0 || Main.netMode == NetmodeID.MultiplayerClient)
                return;

            if (State == Mood.Walk)
                Enter(Mood.Stand, Main.rand.Next(120, 320));
            else if (!_alert && Main.rand.NextBool())
            {
                NPC.ai[2] = Main.rand.NextBool(2, 5) ? 1f : 0f;
                Enter(Mood.Strike);
            }
            else
            {
                if (!CanStep() || Main.rand.NextBool(3))
                    NPC.direction = -NPC.direction;
                Enter(Mood.Walk, Main.rand.Next(50, 130));
            }
        }

        private bool Startled(out int away)
        {
            away = NPC.direction;
            _alert = false;
            if (!Main.dayTime || NPC.life < NPC.lifeMax)
                return true;

            foreach (Player player in Main.ActivePlayers)
            {
                float distance = Vector2.Distance(player.Center, NPC.Center);
                if (player.dead || distance > AlertRadius)
                    continue;
                _alert = true;
                if (distance > FleeRadius && player.velocity.Length() < RunnerSpeed)
                    continue;
                away = player.Center.X < NPC.Center.X ? 1 : -1;
                return true;
            }
            return false;
        }

        private void Voice(bool wasAlert)
        {
            if (_gruntCooldown > 0)
                _gruntCooldown--;
            if (Main.dedServ)
                return;
            if (_alert && !wasAlert && _gruntCooldown == 0)
            {
                SoundEngine.PlaySound(GruntSound, NPC.Top);
                _gruntCooldown = 300;
            }
            else if (!_alert && State != Mood.Strike && Main.rand.NextBool(CallChance))
                SoundEngine.PlaySound(CallSound, NPC.Top);
        }

        // Вперёд можно, если там дно примерно на том же уровне и не глубоко
        private bool CanStep()
            => !NPC.collideX && Perch((int)((NPC.Center.X + NPC.direction * 18f) / 16f), out int groundY)
                && Math.Abs(groundY * 16f - NPC.Bottom.Y) <= 20f;

        private void Strike()
        {
            Timer++;
            if (Timer == StrikeWindup && !Main.dedServ)
            {
                Vector2 beak = new(NPC.Center.X + NPC.direction * 30f, NPC.Bottom.Y);
                if (SwampAmbience.WaterSurfaceAt(beak.X, out float surface))
                {
                    SwampWaterSurface.Poke(beak.X, 3f, 1);
                    for (int i = 0; i < 6; i++)
                    {
                        Dust dust = Dust.NewDustDirect(new Vector2(beak.X - 6f, surface - 4f), 12, 4, ModContent.DustType<Dusts.SwampSplash>());
                        dust.velocity = new Vector2(Main.rand.NextFloat(-1.2f, 1.2f), Main.rand.NextFloat(-2.4f, -0.8f));
                    }
                }
                SoundEngine.PlaySound(SoundID.SplashWeak with { Volume = 0.45f, Pitch = 0.3f, PitchVariance = 0.15f }, beak);
            }
            if (Timer == StrikeHit + 6 && Caught)
                SoundEngine.PlaySound(SoundID.Item2 with { Volume = 0.3f, Pitch = 0.35f, PitchVariance = 0.1f }, NPC.Top);
            if (Timer >= (Caught ? StrikeEnd : StrikeHit + 8) && Main.netMode != NetmodeID.MultiplayerClient)
                Enter(Mood.Stand, Main.rand.Next(150, 400));
        }

        private void Fly()
        {
            NPC.noGravity = true;
            NPC.noTileCollide = true;
            NPC.spriteDirection = NPC.direction;
            if (Timer++ == 0)
            {
                NPC.velocity = new Vector2(NPC.direction * 1.5f, -4f);
                SoundEngine.PlaySound(FlushSound, NPC.Top);
                if (!Main.dedServ && SwampAmbience.WaterSurfaceAt(NPC.Center.X, out _))
                    SwampWaterSurface.Poke(NPC.Center.X, 4f, 2);
            }
            if (Timer % 24 == 4)
                SoundEngine.PlaySound(SoundID.Item32 with { Volume = 0.5f, Pitch = -0.35f, PitchVariance = 0.1f }, NPC.Center);
            if (Timer > 90 && Main.rand.NextBool(FlightCallChance))
                SoundEngine.PlaySound(FlushSound with { Volume = 0.3f }, NPC.Center);

            // Взмах подбрасывает, между взмахами чуть проседает
            float lift = Timer % 24 < 10 ? -0.16f : 0.06f;
            NPC.velocity.X = MathHelper.Lerp(NPC.velocity.X, NPC.direction * 5f, 0.02f);
            NPC.velocity.Y = MathHelper.Clamp(NPC.velocity.Y + lift, -4f, -0.8f);

            if (Main.netMode == NetmodeID.MultiplayerClient)
                return;
            foreach (Player player in Main.ActivePlayers)
            {
                if (Vector2.DistanceSquared(player.Center, NPC.Center) < ForgetDistance * ForgetDistance)
                    return;
            }
            NPC.active = false;
            NPC.netUpdate = true;
        }

        public override void FindFrame(int frameHeight)
        {
            int frame = State switch
            {
                Mood.Fly => ((int)(Timer / 6) % 4) switch { 0 => 6, 1 => 7, 2 => 8, _ => 7 },
                Mood.Strike when Timer < StrikeWindup => 1,
                Mood.Strike when Timer < StrikeHit => 2,
                Mood.Strike when Caught => 3,
                Mood.Walk when NPC.velocity.X != 0f => 4 + (int)(Timer / 14) % 2,
                _ => _alert ? 1 : 0,
            };
            NPC.frame.Y = frame * frameHeight;
        }

        public override bool PreDraw(SpriteBatch spriteBatch, Vector2 screenPos, Color drawColor)
        {
            bool flip = NPC.spriteDirection == 1;
            Vector2 feet = new(NPC.Center.X, NPC.Bottom.Y + NPC.gfxOffY);
            BuffedBody.Draw(spriteBatch, NPC, TextureAssets.Npc[Type].Value, feet - screenPos, NPC.frame, NPC.GetAlpha(drawColor), NPC.rotation,
                new Vector2(flip ? NPC.frame.Width - FeetX : FeetX, FeetY), new Vector2(NPC.scale),
                flip ? SpriteEffects.FlipHorizontally : SpriteEffects.None);
            return false;
        }

        public override void HitEffect(NPC.HitInfo hit)
        {
            if (Main.dedServ || NPC.life > 0)
                return;
            for (int i = 0; i < 16; i++)
                Dust.NewDust(NPC.position, NPC.width, NPC.height, i < 6 ? DustID.Blood : DustID.Cloud, hit.HitDirection, -1f);
        }
    }
}
