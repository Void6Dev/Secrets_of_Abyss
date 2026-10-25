using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.GameContent;
using Terraria.GameContent.Bestiary;
using Terraria.ID;
using Terraria.ModLoader;
using SoA.Common.Graphics;
using SoA.Content.Biomes;
using SoA.Content.Buffs;
using SoA.Content.NPCs.Bosses.KingCrab;

namespace SoA.Content.NPCs.Enemies
{
    // Приливный краб: ритм «защита — выпад — открыт».
    // Бегает боком перебежками; вблизи приседает в стойку: панцирь светлеет, удары звенят
    // и проходят на четверть. Из стойки — привстаёт (телеграф) и бросается боком с щелчком,
    // после выпада шатается без защиты — это окно. Раз за жизнь, когда ранен, зарывается
    // в грунт, бежит под землёй (виден только след) и выскакивает у игрока за спиной.
    // Стойка держит только удары спереди — в поднятую клешню; со спины бьётся в полную.
    // Спрайт — Docs/art_refs/tidecrab/make_tidecrab.py, вид сбоку, смотрит вправо
    internal class TideCrab : ModNPC, IStunReactive
    {
        private enum CrabState
        {
            Wander,
            Approach,
            Guard,
            Windup,
            Lunge,
            Recover,
            Burrow,
            Emerge
        }

        // Кадры листа: 0 стоит, 1–4 ход, 5 стойка, 6 замах, 7 выпад (клешня раскрыта),
        // 8 щелчок, 9 оглушён
        private const int FrameCount = 10;
        private const int FrameIdle = 0;
        private const int FrameWalkFirst = 1;
        private const int WalkFrames = 4;
        private const int FrameGuard = 5;
        private const int FrameWindup = 6;
        private const int FrameLungeOpen = 7;
        private const int FrameSnap = 8;
        private const int FrameDazed = 9;
        // Кадр 68x44: тело с клешнёй в покое — левее центра, справа запас под выдвинутую
        // клешню. Хитбокс садится на краба, а не на пустоту перед ним
        private const float BodyCenterFrameX = 30f;

        // Ходьба
        private const float WanderSpeed = 1.1f;
        private const float ScuttleSpeed = 2.7f;
        private const float Accel = 0.18f;
        private const int DartTicks = 30;            // перебежка: 30 тиков бег, 12 — замер
        private const int DartPause = 12;
        private const float HopVelocity = -5.5f;

        // Бой
        private const float NoticeRange = 480f;
        private const float GuardRange = 120f;
        private const int GuardMinTicks = 40;
        private const int GuardMaxTicks = 75;
        private const float GuardDamageMultiplier = 0.25f;
        private const int WindupTicks = 14;
        private const int LungeTicks = 22;
        private const float LungeSpeed = 8.5f;
        private const float LungeHop = -3.5f;
        private const int LungeDamageBonus = 10;
        private const int RecoverTicks = 45;
        private const int ContactDamage = 16;

        // Зарывание
        private const float BurrowLifeFraction = 0.35f;
        private const int SinkTicks = 20;
        private const float BurrowSpeed = 7f;
        private const int BurrowMaxTicks = 180;
        private const float EmergeBehind = 56f;       // на сколько px за спиной игрока вылезает
        private const float EmergeVelocity = -7.5f;
        private const int EmergeTicks = 24;
        private const int EmergeDamageBonus = 8;

        private static readonly Color GuardGlint = new(200, 220, 255);

        // NPC.ai синхронизирует ваниль
        private CrabState State
        {
            get => (CrabState)NPC.ai[0];
            set => NPC.ai[0] = (float)value;
        }

        private ref float Timer => ref NPC.ai[1];
        private ref float Duration => ref NPC.ai[2];    // длительность стойки / брожения, решает сервер; < 0 — отрезок отдыха
        private ref float BurrowUsed => ref NPC.ai[3];

        public override void SetStaticDefaults()
        {
            Main.npcFrameCount[Type] = FrameCount;
        }

        public override void SetDefaults()
        {
            NPC.width = 44;
            NPC.height = 26;
            NPC.damage = ContactDamage;
            NPC.defense = 8;
            NPC.lifeMax = 55;
            NPC.HitSound = SoundID.NPCHit4;
            NPC.DeathSound = SoundID.NPCDeath1;
            NPC.value = 40f;
            NPC.knockBackResist = 0.5f;
            NPC.aiStyle = -1;

            SpawnModBiomes = [ModContent.GetInstance<TideOfShadowsBiome>().Type];
        }

        public override void SetBestiary(BestiaryDatabase database, BestiaryEntry bestiaryEntry)
        {
            bestiaryEntry.Info.AddRange(
            [
                BestiaryDatabaseNPCsPopulator.CommonTags.SpawnConditions.Biomes.Ocean,
                new FlavorTextBestiaryInfoElement("Mods.SoA.NPCs.TideCrab.Bestiary")
            ]);
        }

        public override float SpawnChance(NPCSpawnInfo spawnInfo)
        {
            // Только сухой берег Прилива Теней
            if (!spawnInfo.Player.InModBiome<TideOfShadowsBiome>() || spawnInfo.Water)
                return 0f;
            return 0.3f;
        }

        private bool Server => Main.netMode != NetmodeID.MultiplayerClient;

        private bool Grounded => NPC.velocity.Y == 0f || NPC.collideY && NPC.oldVelocity.Y > 0f;

        private void SetState(CrabState state, float duration = 0f)
        {
            State = state;
            Timer = 0f;
            Duration = duration;
            NPC.netUpdate = true;
        }

        public override void AI()
        {
            NPC.TargetClosest(faceTarget: false);
            Player target = Main.player[NPC.target];
            bool targetValid = target.active && !target.dead;

            NPC.defense = State == CrabState.Recover ? 0 : NPC.defDefense;
            NPC.damage = State switch
            {
                CrabState.Lunge => ContactDamage + LungeDamageBonus,
                CrabState.Emerge => ContactDamage + EmergeDamageBonus,
                CrabState.Burrow => 0,
                _ => ContactDamage
            };
            NPC.knockBackResist = State is CrabState.Guard or CrabState.Windup or CrabState.Lunge ? 0f : 0.5f;

            Timer++;

            // Ранен — один раз за жизнь уходит под землю
            if (Server && BurrowUsed == 0f && targetValid && NPC.life < NPC.lifeMax * BurrowLifeFraction
                && Grounded && State is CrabState.Approach or CrabState.Guard or CrabState.Recover)
            {
                BurrowUsed = 1f;
                SetState(CrabState.Burrow);
            }

            switch (State)
            {
                case CrabState.Wander:
                    UpdateWander(target, targetValid);
                    break;
                case CrabState.Approach:
                    UpdateApproach(target, targetValid);
                    break;
                case CrabState.Guard:
                    UpdateGuard(target, targetValid);
                    break;
                case CrabState.Windup:
                    UpdateWindup(target);
                    break;
                case CrabState.Lunge:
                    UpdateLunge();
                    break;
                case CrabState.Recover:
                    UpdateRecover(target, targetValid);
                    break;
                case CrabState.Burrow:
                    UpdateBurrow(target, targetValid);
                    break;
                case CrabState.Emerge:
                    UpdateEmerge();
                    break;
            }

            if (State is not (CrabState.Burrow or CrabState.Lunge))
                Collision.StepUp(ref NPC.position, ref NPC.velocity, NPC.width, NPC.height, ref NPC.stepSpeed, ref NPC.gfxOffY);

            NPC.spriteDirection = NPC.direction;
        }

        private bool Sees(Player target, float range)
        {
            return Vector2.Distance(NPC.Center, target.Center) < range
                && Collision.CanHitLine(NPC.position, NPC.width, NPC.height, target.position, target.width, target.height);
        }

        private void Run(float speed)
        {
            NPC.velocity.X = MathHelper.Clamp(NPC.velocity.X + Math.Sign(speed - NPC.velocity.X) * Accel,
                -Math.Abs(speed), Math.Abs(speed));
            if (Math.Abs(NPC.velocity.X - speed) < Accel)
                NPC.velocity.X = speed;
        }

        // Бродит по берегу: бег в одну сторону, пауза, разворот у стены и обрыва
        private void UpdateWander(Player target, bool targetValid)
        {
            if (targetValid && Sees(target, NoticeRange))
            {
                if (Server)
                    SetState(CrabState.Approach);
                return;
            }

            if (!targetValid)
                NPC.EncourageDespawn(300);

            if (Server && Timer >= Math.Abs(Duration))
            {
                // Следующий отрезок: направление, длина и отдых — случайные, решает сервер
                NPC.direction = Main.rand.NextBool() ? 1 : -1;
                int length = Main.rand.Next(60, 180);
                SetState(CrabState.Wander, Main.rand.NextBool(3) ? -length : length);
                return;
            }

            bool resting = Duration < 0f;
            Run(resting ? 0f : NPC.direction * WanderSpeed);

            if (Grounded && (NPC.collideX || !GroundAhead()))
            {
                NPC.direction *= -1;
                NPC.velocity.X = 0f;
            }
        }

        // Перебежками к игроку; у стены — подскок
        private void UpdateApproach(Player target, bool targetValid)
        {
            if (!targetValid || !Sees(target, NoticeRange * 1.3f))
            {
                if (Server)
                    SetState(CrabState.Wander, 30f);
                return;
            }

            float distance = Math.Abs(target.Center.X - NPC.Center.X);
            if (Server && distance < GuardRange && Grounded)
            {
                SetState(CrabState.Guard, Main.rand.Next(GuardMinTicks, GuardMaxTicks + 1));
                return;
            }

            int side = target.Center.X > NPC.Center.X ? 1 : -1;
            NPC.direction = side;
            bool darting = Timer % (DartTicks + DartPause) < DartTicks;
            Run(darting ? side * ScuttleSpeed : 0f);

            if (Grounded && NPC.collideX)
                NPC.velocity.Y = HopVelocity;
        }

        // Стойка: присел, панцирь светлеет, урон режется (ModifyIncomingHit), клешни щёлкают
        private void UpdateGuard(Player target, bool targetValid)
        {
            NPC.velocity.X *= 0.8f;
            // Клешня всё время развёрнута к игроку — обойти можно только быстро
            if (targetValid)
                NPC.direction = target.Center.X > NPC.Center.X ? 1 : -1;

            if (Main.netMode != NetmodeID.Server && Timer % 20 == 1)
                SoundEngine.PlaySound(SoundID.Item10 with { Volume = 0.35f, Pitch = 0.6f }, NPC.Center);

            if (!Server || Timer < Duration)
                return;

            if (targetValid && Sees(target, GuardRange * 1.6f))
            {
                NPC.direction = target.Center.X > NPC.Center.X ? 1 : -1;
                SetState(CrabState.Windup);
            }
            else
            {
                SetState(CrabState.Approach);
            }
        }

        // Привстаёт и дрожит — последний миг перед броском
        private void UpdateWindup(Player target)
        {
            NPC.velocity.X *= 0.7f;
            if (Timer < WindupTicks)
                return;

            NPC.velocity = new Vector2(NPC.direction * LungeSpeed, LungeHop);
            SoundEngine.PlaySound(SoundID.Item1 with { Pitch = 0.4f }, NPC.Center);
            SetState(CrabState.Lunge);
        }

        // Скорость не перезаписываем: бросок затухает сам, о стену — сразу открыт
        private void UpdateLunge()
        {
            NPC.velocity.X *= 0.97f;

            if (Main.netMode != NetmodeID.Server && Timer == LungeTicks / 2)
                SoundEngine.PlaySound(SoundID.Item10 with { Volume = 0.6f, Pitch = 0.9f }, NPC.Center);

            if (Server && (Timer >= LungeTicks || NPC.collideX))
                SetState(CrabState.Recover);
        }

        // Шатается без защиты
        private void UpdateRecover(Player target, bool targetValid)
        {
            NPC.velocity.X *= 0.88f;
            // Duration > 0 — оглушение молотом: держится столько, сколько дебафф
            if (Server && Timer >= (Duration > 0f ? Duration : RecoverTicks))
                SetState(targetValid ? CrabState.Approach : CrabState.Wander, 30f);
        }

        // Уходит в грунт: оседает на месте, потом бежит под землёй к точке за спиной игрока
        private void UpdateBurrow(Player target, bool targetValid)
        {
            NPC.noGravity = true;
            NPC.noTileCollide = true;
            NPC.dontTakeDamage = Timer > SinkTicks / 2;

            if (Timer <= SinkTicks)
            {
                NPC.velocity = Vector2.Zero;
                if (Main.netMode != NetmodeID.Server)
                {
                    if (Timer == 1)
                        SoundEngine.PlaySound(SoundID.Dig, NPC.Center);
                    SpawnGroundDust(NPC.Bottom, 2, 2f);
                }
                return;
            }

            if (!targetValid)
            {
                StartEmerge();
                return;
            }

            float goalX = target.Center.X - target.direction * EmergeBehind;
            float dx = goalX - NPC.Center.X;
            NPC.velocity = new Vector2(Math.Sign(dx) * Math.Min(Math.Abs(dx), BurrowSpeed), 0f);

            // Держим низ хитбокса на поверхности грунта под новой точкой — след идёт по рельефу
            if (FindSurface(NPC.Center.X + NPC.velocity.X, NPC.Bottom.Y, out float surfaceY))
                NPC.Bottom = new Vector2(NPC.Bottom.X, surfaceY);

            if (Main.netMode != NetmodeID.Server && Timer % 2 == 0)
                SpawnGroundDust(NPC.Bottom, 1, 1.5f);
            if (Server && Timer % 10 == 0)
                NPC.netUpdate = true;

            if (Server && (Math.Abs(dx) < 12f || Timer > BurrowMaxTicks))
                StartEmerge();
        }

        private void StartEmerge()
        {
            NPC.noGravity = false;
            NPC.noTileCollide = false;
            NPC.dontTakeDamage = false;
            NPC.velocity = new Vector2(0f, EmergeVelocity);
            SetState(CrabState.Emerge);
        }

        // Выскакивает из грунта с фонтаном песка
        private void UpdateEmerge()
        {
            NPC.noGravity = false;
            NPC.noTileCollide = false;
            NPC.dontTakeDamage = false;

            if (Main.netMode != NetmodeID.Server && Timer == 1)
            {
                SoundEngine.PlaySound(SoundID.Dig with { Pitch = -0.2f }, NPC.Center);
                SoundEngine.PlaySound(SoundID.Item10 with { Volume = 0.6f, Pitch = 0.9f }, NPC.Center);
                SpawnGroundDust(NPC.Bottom, 18, 5f);
            }

            if (Server && Timer >= EmergeTicks && Grounded)
                SetState(CrabState.Recover);
        }

        // Есть ли куда ступить: под передним краем в пределах трёх тайлов вниз
        private bool GroundAhead()
        {
            int x = (int)((NPC.Center.X + NPC.direction * (NPC.width / 2f + 8f)) / 16f);
            int y = (int)(NPC.Bottom.Y / 16f);
            for (int i = 0; i < 3; i++)
            {
                Tile tile = Framing.GetTileSafely(x, y + i);
                if (tile.HasTile && (Main.tileSolid[tile.TileType] || Main.tileSolidTop[tile.TileType]))
                    return true;
            }
            return false;
        }

        // Верх грунта под точкой x: первый твёрдый тайл с пустотой над ним, рядом с fromY
        private static bool FindSurface(float x, float fromY, out float surfaceY)
        {
            int tx = (int)(x / 16f);
            int start = (int)(fromY / 16f) - 6;
            for (int ty = start; ty < start + 14; ty++)
            {
                Tile tile = Framing.GetTileSafely(tx, ty);
                Tile above = Framing.GetTileSafely(tx, ty - 1);
                bool solid = tile.HasTile && Main.tileSolid[tile.TileType];
                bool openAbove = !(above.HasTile && Main.tileSolid[above.TileType]);
                if (solid && openAbove)
                {
                    surfaceY = ty * 16f;
                    return true;
                }
            }
            surfaceY = fromY;
            return false;
        }

        private static void SpawnGroundDust(Vector2 at, int count, float speed)
        {
            int type = King_crab.GroundDustType(at + new Vector2(0f, 4f));
            for (int i = 0; i < count; i++)
            {
                Dust dust = Dust.NewDustDirect(at - new Vector2(16f, 4f), 32, 6, type);
                dust.velocity = new Vector2(Main.rand.NextFloat(-1f, 1f) * speed * 0.5f, -Main.rand.NextFloat(0.5f, 1f) * speed);
            }
        }

        // Удар спереди — в клешню: отдача толкает краба назад, против его взгляда
        private bool BlocksFrom(int hitDirection) => State == CrabState.Guard && hitDirection != NPC.direction;

        // Оглушение молотом — та же поза, что после выпада: шатается, защиты нет.
        // Под землёй позы нет — там обычная заморозка
        public bool TryEnterStun(int ticks)
        {
            if (State == CrabState.Burrow)
                return false;
            NPC.noGravity = false;
            NPC.noTileCollide = false;
            NPC.dontTakeDamage = false;
            SetState(CrabState.Recover, ticks);
            return true;
        }

        public override void ModifyIncomingHit(ref NPC.HitModifiers modifiers)
        {
            if (BlocksFrom(modifiers.HitDirection))
            {
                modifiers.FinalDamage *= GuardDamageMultiplier;
                modifiers.Knockback *= 0f;
            }
        }

        public override void FindFrame(int frameHeight)
        {
            float speed = Math.Abs(NPC.velocity.X);
            int frame;
            switch (State)
            {
                case CrabState.Guard:
                    frame = FrameGuard;
                    break;
                case CrabState.Windup:
                    frame = FrameWindup;
                    break;
                case CrabState.Lunge:
                    frame = Timer < LungeTicks / 2 ? FrameLungeOpen : FrameSnap;
                    break;
                case CrabState.Emerge:
                    frame = Grounded ? FrameIdle : FrameLungeOpen;
                    break;
                case CrabState.Recover when speed < 0.6f:
                    frame = FrameDazed;
                    break;
                default:
                    if (!Grounded || speed < 0.1f)
                    {
                        frame = FrameIdle;
                        NPC.frameCounter = 0.0;
                        break;
                    }
                    NPC.frameCounter += 1.0 + speed * 0.6;
                    frame = FrameWalkFirst + (int)(NPC.frameCounter / 6.0) % WalkFrames;
                    break;
            }
            NPC.frame.Y = frame * frameHeight;
        }

        public override bool PreDraw(SpriteBatch spriteBatch, Vector2 screenPos, Color drawColor)
        {
            Texture2D texture = TextureAssets.Npc[Type].Value;
            // При развороте лист отражается, и точка привязки отражается вместе с ним
            float originX = NPC.spriteDirection == -1 ? NPC.frame.Width - BodyCenterFrameX : BodyCenterFrameX;
            Vector2 origin = new(originX, NPC.frame.Height);
            Vector2 at = NPC.Bottom + new Vector2(0f, NPC.gfxOffY) - screenPos;
            SpriteEffects flip = NPC.spriteDirection == -1 ? SpriteEffects.FlipHorizontally : SpriteEffects.None;

            if (NPC.IsABestiaryIconDummy)
            {
                spriteBatch.Draw(texture, NPC.Center - screenPos, NPC.frame, drawColor, 0f, NPC.frame.Size() / 2f,
                    NPC.scale, flip, 0f);
                return false;
            }

            // Под землёй его не видно — только след пыли
            if (State == CrabState.Burrow && Timer > SinkTicks)
                return false;

            // Позы — в кадрах; здесь только движение поверх них
            Vector2 scale = Vector2.One;
            float rotation = 0f;
            switch (State)
            {
                case CrabState.Guard:
                    // щелчок клешнёй в такт звуку
                    if (Timer % 20 < 3)
                        scale = new Vector2(1.04f, 0.97f);
                    break;
                case CrabState.Windup:
                    at += Main.rand.NextVector2Circular(1f, 0.5f);
                    break;
                case CrabState.Lunge:
                    rotation = NPC.velocity.X * 0.02f;
                    break;
                case CrabState.Recover:
                    float daze = Duration > 0f ? Duration : RecoverTicks;
                    rotation = (float)Math.Sin(Timer * 0.5f) * 0.12f * Math.Max(0f, 1f - Timer / daze);
                    break;
            }

            Color color = NPC.GetAlpha(NPC.GetNPCColorTintedByBuffs(drawColor));

            if (State == CrabState.Burrow)
            {
                // Оседает в грунт: всё ниже поверхности обрезано
                float sink = Math.Min(1f, Timer / SinkTicks) * NPC.frame.Height;
                SoAVfx.BeginClippedAbove(spriteBatch, NPC.Bottom.Y + 2f);
                spriteBatch.Draw(texture, at + new Vector2(0f, sink), NPC.frame, color, 0f, origin, NPC.scale,
                    flip, 0f);
                SoAVfx.EndClipped(spriteBatch);
                return false;
            }

            spriteBatch.Draw(texture, at, NPC.frame, color, rotation, origin, scale * NPC.scale, flip, 0f);

            // В стойке панцирь отсвечивает — видно, что спереди бить сейчас бесполезно
            if (State == CrabState.Guard)
            {
                float glint = 0.16f + 0.06f * (float)Math.Sin(Timer * 0.3f);
                spriteBatch.Draw(texture, at, NPC.frame, SoAVfx.Additive(GuardGlint * glint), rotation, origin,
                    scale * NPC.scale, flip, 0f);
            }

            return false;
        }

        public override void HitEffect(NPC.HitInfo hit)
        {
            if (Main.netMode == NetmodeID.Server)
                return;

            // Удар в клешню — звон и искры, а не кровь
            if (BlocksFrom(hit.HitDirection) && NPC.life > 0)
            {
                SoundEngine.PlaySound(SoundID.Tink with { Pitch = 0.3f }, NPC.Center);
                for (int i = 0; i < 5; i++)
                {
                    Dust spark = Dust.NewDustDirect(NPC.position, NPC.width, NPC.height / 2, DustID.SilverCoin,
                        hit.HitDirection * 2f, -2f);
                    spark.noGravity = true;
                    spark.scale = 0.8f;
                }
                return;
            }

            int count = NPC.life <= 0 ? 12 : 3;
            for (int i = 0; i < count; i++)
            {
                Dust.NewDust(NPC.position, NPC.width, NPC.height, DustID.PurpleTorch,
                    hit.HitDirection, -1f, 0, default, 0.9f);
            }
        }
    }
}
