using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Audio;
using Terraria.GameContent.Bestiary;
using Terraria.ID;
using Terraria.ModLoader;

namespace SoADev.Content.NPCs.Critters
{
    // Жареный червяк, живой: редкая зверушка Преисподней, ползает по берегу лавы. Повадка трюфельного
    // червя: постоишь рядом несколько секунд — ныряет в пепел и удирает прочь прямо сквозь блоки; пропадает
    // за экраном или в первой же лаве. Пойманный (FriedWorm) — наживка на Шлакоеда.
    // Состояние меняет только сервер. Лист 38x80, кадр 38x20: вытянут, горбик, горб, горбик; смотрит влево
    public class FriedWormNPC : ModNPC
    {
        private enum Mood { Rest, Crawl, Flee, Sink }

        private const int FrameCount = 4;
        private const float SpawnWeight = 0.02f;        // против 1 у всех ванильных тварей вместе
        private const float CrawlSpeed = 0.6f;
        private const float FleeSpeed = 6f, FleeTurn = 0.15f, FleeGravity = 0.11f;     // как у трюфельного
        private const float LostRadius = 1200f;         // дальше от всех игроков — уже за экраном
        private const float AlarmRadius = 160f;
        private const int AlarmTicks = 180;             // копится, пока игрок рядом, и не остывает
        private const int LavaTiles = 35;               // не дальше от лавы заводится
        private const int FleeTicks = 900;              // если гонятся следом: потом пропадает под землёй
        private const int BottomTiles = 60;             // глубже от края мира не роет
        private const int SinkTicks = 50;
        private const float DiveSpeed = 1.2f;
        private const int DropTiles = 12;

        private Mood State { get => (Mood)NPC.ai[0]; set => NPC.ai[0] = (float)value; }
        private ref float Timer => ref NPC.ai[1];
        private ref float Alarm => ref NPC.ai[2];
        private ref float Buried => ref NPC.localAI[0];
        private bool _splashed;

        public override void SetStaticDefaults()
        {
            Main.npcFrameCount[Type] = FrameCount;
            Main.npcCatchable[Type] = true;
            NPCID.Sets.CountsAsCritter[Type] = true;
            NPCID.Sets.SpecificDebuffImmunity[Type][BuffID.OnFire] = true;
        }

        public override void SetDefaults()
        {
            NPC.width = 26;
            NPC.height = 10;
            NPC.damage = 0;
            NPC.lifeMax = 5;
            NPC.aiStyle = -1;
            NPC.lavaImmune = true;
            NPC.dontTakeDamageFromHostiles = true;
            NPC.HitSound = SoundID.NPCHit1;
            NPC.DeathSound = SoundID.NPCDeath1;
            NPC.npcSlots = 0.15f;
            NPC.rarity = 4;                             // видит анализатор существ
            NPC.catchItem = ModContent.ItemType<FriedWorm>();
            DrawOffsetY = -2f;
        }

        public override void SetBestiary(BestiaryDatabase database, BestiaryEntry bestiaryEntry)
        {
            bestiaryEntry.Info.AddRange(
            [
                BestiaryDatabaseNPCsPopulator.CommonTags.SpawnConditions.Biomes.TheUnderworld,
                new FlavorTextBestiaryInfoElement("Mods.SoADev.NPCs.FriedWormNPC.Bestiary")
            ]);
        }

        public override float SpawnChance(NPCSpawnInfo spawnInfo)
        {
            if (!spawnInfo.Player.ZoneUnderworldHeight || spawnInfo.SpawnTileY < Main.UnderworldLayer || NPC.AnyNPCs(Type))
                return 0f;
            return NearLava(spawnInfo.SpawnTileX, spawnInfo.SpawnTileY - 1) ? SpawnWeight : 0f;
        }

        public override void AI()
        {
            bool server = Main.netMode != NetmodeID.MultiplayerClient;
            if (NPC.direction == 0)
                NPC.direction = NPC.whoAmI % 2 == 0 ? 1 : -1;
            Lighting.AddLight(NPC.Center, 0.35f, 0.15f, 0.04f);

            if (State != Mood.Sink)
            {
                if (State != Mood.Flee && Alarm < AlarmTicks && PlayerWithin(AlarmRadius))
                    Alarm++;
                // lavaWet у проходящих сквозь блоки не обновляется
                if (server && Collision.LavaCollision(NPC.position, NPC.width, NPC.height))
                    Enter(Mood.Sink, SinkTicks);
                else if (server && State != Mood.Flee && Alarm >= AlarmTicks)
                    Flee();
            }

            NPC.noTileCollide = NPC.noGravity = NPC.behindTiles = State is Mood.Flee or Mood.Sink;
            if (State == Mood.Sink)
            {
                NPC.velocity = new Vector2(NPC.velocity.X * 0.9f, DiveSpeed);
                if (!_splashed)
                    Splash();
            }
            else if (State == Mood.Flee)
                Burrow();
            else
                Walk();

            if (server && State == Mood.Flee && !PlayerWithin(LostRadius, orDead: true))
            {
                Vanish();
                return;
            }

            if (--Timer > 0 || !server)
                return;
            switch (State)
            {
                case Mood.Rest:
                    if (Main.rand.NextBool(3))
                        NPC.direction = -NPC.direction;
                    Enter(Mood.Crawl, Main.rand.Next(240, 700));
                    break;
                case Mood.Crawl:
                    Enter(Mood.Rest, Main.rand.Next(90, 300));
                    break;
                case Mood.Flee when Buried == 0f:       // на виду не пропадает
                    break;
                case Mood.Flee:
                case Mood.Sink:
                    Vanish();
                    break;
            }
        }

        private void Enter(Mood mood, int ticks)
        {
            State = mood;
            Timer = ticks;
            NPC.netUpdate = true;
        }

        private void Flee()
        {
            NPC.position.Y += NPC.height + 6f;          // сразу с головой в землю
            NPC.velocity = new Vector2(-DirectionToHunter().X * 2f, 2f);
            Enter(Mood.Flee, FleeTicks);
        }

        private Vector2 DirectionToHunter() =>
            NPC.DirectionTo(Main.player[Player.FindClosest(NPC.position, NPC.width, NPC.height)].Center);

        // В блоках гребёт прочь от игрока, в пустоте летит по инерции и падает до следующих блоков
        private void Burrow()
        {
            bool buried = Collision.SolidCollision(NPC.position, NPC.width, NPC.height);
            if (buried != (Buried == 1f))
            {
                Buried = buried ? 1f : 0f;
                NPC.netUpdate = true;
            }
            if (buried)
            {
                Vector2 wanted = -DirectionToHunter() * FleeSpeed;
                if (NPC.Center.Y / 16f > Main.maxTilesY - BottomTiles)
                    wanted.Y = -FleeSpeed * 0.5f;
                Vector2 turn = wanted - NPC.velocity;
                NPC.velocity += turn.Length() > FleeTurn ? Vector2.Normalize(turn) * FleeTurn : turn;
                DigEffects();
            }
            else
                NPC.velocity.Y = MathHelper.Min(NPC.velocity.Y + FleeGravity, FleeSpeed);

            if (NPC.velocity.X != 0f)
                NPC.direction = NPC.velocity.X > 0f ? 1 : -1;
            NPC.gfxOffY = 0f;
            NPC.spriteDirection = NPC.direction;
            NPC.rotation = (NPC.velocity * NPC.direction).ToRotation();
        }

        private void DigEffects()
        {
            if (Main.dedServ)
                return;
            if (NPC.soundDelay == 0)
            {
                NPC.soundDelay = 15;
                SoundEngine.PlaySound(SoundID.WormDig, NPC.Center);
            }
            Point at = NPC.Center.ToTileCoordinates();
            if (Main.rand.NextBool(4) && WorldGen.SolidTile(at.X, at.Y))
                WorldGen.KillTile(at.X, at.Y, fail: true, effectOnly: true);
        }

        private void Splash()
        {
            _splashed = true;
            if (Main.dedServ || NPC.wet)                // ползком в лаву плещет сама игра
                return;
            SoundEngine.PlaySound(SoundID.SplashWeak, NPC.Center);
            for (int i = 0; i < 12; i++)
            {
                Dust dust = Dust.NewDustDirect(NPC.position - new Vector2(6f, 8f), NPC.width + 12, 16, DustID.Lava);
                dust.velocity = new Vector2(dust.velocity.X * 2.5f, dust.velocity.Y - 1.5f);
                dust.noGravity = true;
            }
        }

        private void Walk()
        {
            float speed = State == Mood.Crawl ? CrawlSpeed : 0f;
            if (State == Mood.Crawl && (NPC.collideX || LavaAhead()))
                NPC.direction = -NPC.direction;
            NPC.velocity.X = MathHelper.Lerp(NPC.velocity.X, NPC.direction * speed, 0.25f);
            Collision.StepUp(ref NPC.position, ref NPC.velocity, NPC.width, NPC.height, ref NPC.stepSpeed, ref NPC.gfxOffY);
            NPC.spriteDirection = NPC.direction;
        }

        private void Vanish()
        {
            NPC.active = false;
            if (Main.netMode != NetmodeID.Server)
                return;
            NPC.netSkip = -1;
            NPC.life = 0;
            NetMessage.SendData(MessageID.SyncNPC, number: NPC.whoAmI);
        }

        private bool PlayerWithin(float radius, bool orDead = false)
        {
            foreach (Player player in Main.ActivePlayers)
                if ((orDead || !player.dead) && Vector2.DistanceSquared(player.Center, NPC.Center) < radius * radius)
                    return true;
            return false;
        }

        private bool LavaAhead()
        {
            int x = (int)((NPC.Center.X + NPC.direction * (NPC.width / 2 + 10f)) / 16f);
            int y = (int)(NPC.Center.Y / 16f);
            return StepTo(x, ref y) == Ground.Lava;
        }

        // Есть ли лава, до которой можно доползти не дальше LavaTiles блоков
        private static bool NearLava(int x, int y)
        {
            int rowLeft = y, rowRight = y;
            bool left = true, right = true;
            for (int away = 1; away <= LavaTiles && (left || right); away++)
                if (left && Reaches(x - away, ref rowLeft, ref left) || right && Reaches(x + away, ref rowRight, ref right))
                    return true;
            return false;
        }

        private static bool Reaches(int x, ref int y, ref bool open)
        {
            Ground ground = StepTo(x, ref y);
            open = ground == Ground.Floor;
            return ground == Ground.Lava;
        }

        private enum Ground { Blocked, Floor, Lava }

        // Шаг в столбец x из клетки на высоте y: влезает на один блок, падает до DropTiles
        private static Ground StepTo(int x, ref int y)
        {
            if (!WorldGen.InWorld(x, y, DropTiles + 10))
                return Ground.Blocked;
            if (WorldGen.SolidTile(x, y) && WorldGen.SolidTile(x, --y))
                return Ground.Blocked;
            for (int drop = 0; drop <= DropTiles; drop++, y++)
            {
                Tile tile = Main.tile[x, y];
                if (tile.LiquidAmount > 0 && tile.LiquidType == LiquidID.Lava)
                    return Ground.Lava;
                if (WorldGen.SolidTile(x, y + 1) || Main.tile[x, y + 1].HasUnactuatedTile && Main.tileSolidTop[Main.tile[x, y + 1].TileType])
                    return Ground.Floor;
            }
            return Ground.Blocked;
        }

        // Тлеет, поэтому виден и в темноте
        public override Color? GetAlpha(Color drawColor) => NPC.IsABestiaryIconDummy ? null : Color.Lerp(drawColor, Color.White, 0.45f);

        public override void FindFrame(int frameHeight)
        {
            if (State == Mood.Rest && !NPC.IsABestiaryIconDummy)
            {
                NPC.frame.Y = 0;
                return;
            }
            NPC.frameCounter++;
            NPC.frame.Y = (int)(NPC.frameCounter / (State == Mood.Flee ? 4 : 9)) % FrameCount * frameHeight;
        }

        public override void HitEffect(NPC.HitInfo hit)
        {
            if (Main.dedServ || NPC.life > 0)
                return;
            for (int i = 0; i < 10; i++)
                Dust.NewDust(NPC.position, NPC.width, NPC.height, i < 6 ? DustID.Ash : DustID.Torch, hit.HitDirection, -1f);
        }
    }
}
