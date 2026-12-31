using System;
using System.IO;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.DataStructures;
using Terraria.Audio;
using Terraria.GameContent.Bestiary;
using Terraria.GameContent.ItemDropRules;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Players;
using SoADev.Common.Systems.JungleLake;
using SoADev.Common.Utils;
using SoADev.Content.Buffs;
using SoADev.Content.Items.Materials.MonsterDrops;

namespace SoADev.Content.NPCs.Enemies
{
    // Тинная пиявка: единственный, кто выиграл от падения деревни. Не ранит — пьёт:
    // присосавшись, глоток за глотком забирает максимальное здоровье (LeechDrainPlayer)
    // и раздувается. Напилась — отваливается сама и уходит, а здоровье понемногу
    // возвращается. Стряхнуть раньше: ударить её или сделать рывок (dash).
    // В воде ждёт: держится под зеркалом поближе к добыче, но бросается, только когда та
    // сама зашла в воду. На суше ползёт волной и, подобравшись, прыгает с короткого замаха.
    // В дождь выползает по всем наземным джунглям и иногда прячется под кустом, папоротником
    // или камнем: оттуда не видна, только листья изредка шевелятся, — а подошёл — выпрыгивает.
    // В эксперте и мастере пьёт вдвое быстрее. Убитая сытая роняет сердечко.
    // Решает сервер, смены фаз уходят через ai[]; глотки идут по таймеру на всех сторонах.
    // Лист 36x96: кадры 0–3 — плавание/ползание, 4 — пасть с зубами, 5 — раскрыта. Арт смотрит влево
    internal class MireLeech : ModNPC, IHidesBody
    {
        private enum Phase { Wait, Chase, Crawl, Crouch, Leap, Latch, Fall, Leave, Hide, Ambush }

        // Тело в кадре 34x14 (строки 2–15); хитбокс по телу без хвостового плавника.
        // Сытая раздувается — вместе с картинкой растёт и хитбокс
        private const int BaseWidth = 30;
        private const int BaseHeight = 14;
        private const float MaxGrowth = 0.8f;           // сытая — в 1.8 раза больше
        private const float HalfLength = 15f;           // от середины тела до пасти, при масштабе 1
        private const float GulpSwell = 0.1f;

        // Вода
        private const float WaitSpeed = 0.7f;
        private const float ChaseSpeed = 3.6f;
        private const float WaterResponse = 0.04f;
        private const float ChaseResponse = 0.08f;
        private const float WaitDepth = 28f;            // ждёт под зеркалом, не на виду
        private const float SurfaceSink = 0.25f;        // высунулась из воды — тянет обратно
        private const float AwareRange = 28f * 16f;
        private const float LoseRange = 40f * 16f;

        // Суша
        private const float Gravity = 0.3f;
        private const float MaxFall = 10f;
        private const float CrawlSpeed = 1.6f;
        private const float CrawlStride = 0.12f;        // фаза волны тела за тик
        private const float MaxStepUp = 18f;
        private const float StepVisualDecay = 0.75f;
        private const float HopSpeed = 5.5f;            // стена выше ступеньки — подскок

        // Прыжок
        private const float LeapRange = 10f * 16f;
        private const float LeapMaxRise = 6f * 16f;
        private const float LeapMaxDrop = 4f * 16f;
        private const float LeapMaxSpeed = 10f;
        private const float LeadTicks = 6f;
        private const int CrouchTicks = 20;             // замах: поджалась и дрожит — видно, что прыгнет
        private const int LeapCooldown = 70;
        private const int LeapMaxTicks = 120;

        // Засада под кустом или камнем
        private const float AmbushRange = 8f * 16f;
        private const int AmbushTicks = 14;             // куст трясётся — и прыжок
        private const int HideChance = 120;             // без добычи рядом: в среднем раз в 2 с над укрытием
        private const int CoverReach = 2;               // на сколько блоков вбок ищет укрытие

        // Присосалась
        private const int GulpTicks = 45;               // в эксперте и мастере вдвое чаще
        private const float GulpAmount = 3f;            // 4 ед. макс. здоровья в секунду (8 в эксперте)
        private const float MaxFeed = 40f;
        private const float MaxLatchDistance = 320f;
        private const float Droop = 0.45f;              // тело обвисает от места укуса
        private const int RelatchCooldown = 120;

        // Сытая уходит и тает: в мути — быстро, на суше — подольше
        private const float LeaveSpeed = 0.6f;
        private const int FadeAfterInWater = 480;
        private const int FadeAfterOnLand = 900;
        private const int FadePerTick = 4;

        // Анимация
        private const int SwimFrames = 4;
        private const int BiteFrame = 4;
        private const int OpenFrame = 5;
        private const int FrameCount = 6;
        private const double SwimFrameTicks = 5.0;
        private const double CrawlFrameTicks = 4.0;
        private const double BiteFrameTicks = 4.0;
        private const float BiteRange = 56f;

        private Phase State
        {
            get => (Phase)NPC.ai[0];
            set => NPC.ai[0] = (float)value;
        }

        private ref float Timer => ref NPC.ai[1];
        private ref float Fed => ref NPC.ai[2];
        private ref float Cooldown => ref NPC.ai[3];    // до следующего прыжка или захвата

        private int _side = 1;                          // с какой стороны игрока висит
        private float _attachY;
        private Vector2 _bitePoint;
        private float _pulse;
        private Phase _lastState;

        // Свои звуки (ElevenLabs по промптам автора, обрезана только тишина; глотки выровнены по громкости)
        private const string SoundPath = "SoADev/Assets/Sounds/Swamp/";
        private static readonly SoundStyle LatchSound = new(SoundPath + "LeechLatch") { Volume = 0.8f, PitchVariance = 0.1f, MaxInstances = 3 };
        // Глоток звучит часто — два варианта вперемешку и тише остальных
        private static readonly SoundStyle GulpSound = new(SoundPath + "LeechGulp", 1, 2) { Volume = 0.4f, PitchVariance = 0.1f, MaxInstances = 3 };
        // Сама напилась и отвалилась
        private static readonly SoundStyle DetachSound = new(SoundPath + "LeechDetach") { Volume = 0.8f, PitchVariance = 0.1f, MaxInstances = 3 };
        // Сбили ударом или стряхнули рывком
        private static readonly SoundStyle KnockOffSound = new(SoundPath + "LeechKnockOff") { Volume = 0.7f, PitchVariance = 0.1f, MaxInstances = 3 };
        // Выпрыгивает из-под куста
        private static readonly SoundStyle RustleSound = new(SoundPath + "LeechRustle", 1, 2) { Volume = 0.8f, PitchVariance = 0.05f, MaxInstances = 3 };

        private float GrowScale => 1f + MaxGrowth * Fed / MaxFeed;

        private static int Gulp => Main.expertMode ? GulpTicks / 2 : GulpTicks;

        private bool Hidden => State is Phase.Hide or Phase.Ambush;
        public bool BodyHidden => Hidden;

        // На склонах и полублоках ваниль оставляет скорости по Y крохи — одной проверки на 0 мало
        private bool OnGround => NPC.velocity.Y == 0f || (NPC.collideY && NPC.oldVelocity.Y >= 0f);

        public override void SetStaticDefaults()
        {
            Main.npcFrameCount[Type] = FrameCount;
        }

        public override void SetDefaults()
        {
            NPC.width = BaseWidth;
            NPC.height = BaseHeight;
            DrawOffsetY = -4f;                  // ваниль рисует кадр на 4px ниже: верх тела — на верх хитбокса
            NPC.damage = 0;
            NPC.defense = 4;
            NPC.lifeMax = 45;
            NPC.HitSound = SoundID.NPCHit1;
            NPC.DeathSound = SoundID.NPCDeath1;
            NPC.value = 60f;
            NPC.knockBackResist = 0.5f;
            NPC.noGravity = true;               // тяжесть своя: в воде плывёт, на суше ползёт
            NPC.waterMovementSpeed = 1f;
            NPC.aiStyle = -1;
        }

        public override void SetBestiary(BestiaryDatabase database, BestiaryEntry bestiaryEntry)
        {
            bestiaryEntry.Info.AddRange(
            [
                BestiaryDatabaseNPCsPopulator.CommonTags.SpawnConditions.Biomes.Jungle,
                BestiaryDatabaseNPCsPopulator.CommonTags.SpawnConditions.Events.Rain,
                new FlavorTextBestiaryInfoElement("Mods.SoADev.NPCs.MireLeech.Bestiary")
            ]);
        }

        public override float SpawnChance(NPCSpawnInfo spawnInfo)
        {
            // Дома — в воде озера; в дождь выползает по всем наземным джунглям
            if (spawnInfo.Water)
                return JungleLakeWorldData.IsNear(spawnInfo.SpawnTileX, spawnInfo.SpawnTileY, 6) ? 0.35f : 0f;

            Player player = spawnInfo.Player;
            return Main.raining && player.ZoneJungle && player.ZoneOverworldHeight ? 0.2f : 0f;
        }

        // Выползла на суше рядом с кустом или камнем — сразу в укрытие
        public override void OnSpawn(IEntitySource source)
        {
            if (!InWater(NPC.Center) && FindCover(out float coverX) && Main.rand.NextBool(2))
                HideAt(coverX);
        }

        // Сытая уносит чужую кровь: убьёшь — выпадет сердечко, тем вернее, чем она сытее
        public override void OnKill()
        {
            if (Fed > 0f && Main.rand.NextFloat() < Fed / MaxFeed)
                Item.NewItem(NPC.GetSource_Loot(), NPC.Hitbox, ItemID.Heart);
        }

        // В укрытии её не выдают ни подпись под курсором, ни полоска здоровья
        public override void ModifyHoverBoundingBox(ref Rectangle boundingBox)
        {
            if (Hidden)
                boundingBox = Rectangle.Empty;
        }

        public override bool? DrawHealthBar(byte hbPosition, ref float scale, ref Vector2 position) =>
            Hidden ? false : null;

        public override bool PreDraw(SpriteBatch spriteBatch, Vector2 screenPos, Color drawColor) => !Hidden;

        public override void ModifyNPCLoot(NPCLoot npcLoot)
        {
            npcLoot.Add(ItemDropRule.Common(ItemID.Worm, 3, 1, 2));
            npcLoot.Add(ItemDropRule.Common(ModContent.ItemType<Leech>(), 2));
        }

        // Касание не ранит: пиявка только пьёт
        public override bool CanHitPlayer(Player target, ref int cooldownSlot) => false;

        // Чем сытее, тем краснее — сквозь тело просвечивает выпитая кровь
        public override Color? GetAlpha(Color drawColor)
        {
            if (Fed <= 0f)
                return null;

            Color tint = Color.Lerp(Color.White, new Color(255, 160, 160), Fed / MaxFeed);
            return drawColor.MultiplyRGBA(tint) * ((255 - NPC.alpha) / 255f);
        }

        public override void SendExtraAI(BinaryWriter writer)
        {
            writer.Write((sbyte)_side);
            writer.Write((sbyte)_attachY);
        }

        public override void ReceiveExtraAI(BinaryReader reader)
        {
            _side = reader.ReadSByte();
            _attachY = reader.ReadSByte();
        }

        public override void AI()
        {
            bool authority = Main.netMode != NetmodeID.MultiplayerClient;
            bool submerged = InWater(NPC.Center);
            Timer++;
            if (Cooldown > 0f)
                Cooldown--;
            _pulse *= 0.85f;

            if (authority)
                SwitchMedium(submerged);

            ApplySize();
            NPC.noTileCollide = State == Phase.Latch
                || (State == Phase.Fall && InBlocks());

            switch (State)
            {
                case Phase.Wait: Wait(authority, submerged); break;
                case Phase.Chase: Chase(authority, submerged); break;
                case Phase.Crawl: Crawl(authority); break;
                case Phase.Crouch: Crouch(authority); break;
                case Phase.Leap: Leap(authority); break;
                case Phase.Latch: Latch(authority); break;
                case Phase.Fall: Fall(authority); break;
                case Phase.Leave: Leave(authority, submerged); break;
                case Phase.Hide: Hide(authority); break;
                case Phase.Ambush: Ambush(authority); break;
            }

            if (State != Phase.Latch)
                NPC.spriteDirection = NPC.direction;

            StateChangeEffects();
            _lastState = State;

            // Ступенька по ходу — шагом вверх, картинка догоняет плавно
            NPC.gfxOffY *= StepVisualDecay;
            if (State is Phase.Crawl or Phase.Leave && !NPC.wet)
                NPC.gfxOffY += SoAPhysics.TryStepUp(NPC, MaxStepUp * GrowScale);
        }

        // Collision.SolidCollision считает склон целым блоком: упавшую на склон вечно выбрасывало бы вверх
        private bool InBlocks()
        {
            if (!Collision.SolidCollision(NPC.position, NPC.width, NPC.height))
                return false;

            for (int x = (int)(NPC.Left.X / 16f); x * 16f < NPC.Right.X; x++)
            {
                for (int y = (int)(NPC.Top.Y / 16f); y * 16f < NPC.Bottom.Y; y++)
                {
                    Tile tile = Framing.GetTileSafely(x, y);
                    float top = y * 16f + (tile.IsHalfBlock ? 8f : 0f);
                    if (tile.Slope == SlopeType.Solid && WorldGen.SolidOrSlopedTile(tile) && NPC.Bottom.Y > top)
                        return true;
                }
            }
            return false;
        }

        // Вынесло из воды — падает и ползёт; упала в воду — плывёт
        private void SwitchMedium(bool submerged)
        {
            switch (State)
            {
                case Phase.Wait or Phase.Chase when !NPC.wet:
                    Enter(Phase.Fall);
                    break;
                case Phase.Crawl or Phase.Crouch or Phase.Fall or Phase.Hide or Phase.Ambush when submerged:
                    Enter(Phase.Wait);
                    break;
                case Phase.Leap when submerged && Timer > 3f:
                    Enter(Phase.Wait);
                    break;
            }
        }

        private void Enter(Phase next)
        {
            State = next;
            Timer = 0f;
            NPC.netUpdate = true;
        }

        // Добыча на берегу: подплывает поближе и ждёт под водой. Без добычи — бродит
        private void Wait(bool authority, bool submerged)
        {
            if (authority)
            {
                NPC.TargetClosest(false);
                if (CanChase())
                {
                    Enter(Phase.Chase);
                    return;
                }
            }

            float goalX;
            if (NPC.HasValidTarget && NPC.Distance(Main.player[NPC.target].Center) < AwareRange)
            {
                goalX = Main.player[NPC.target].Center.X;
                FaceX(goalX);
            }
            else
            {
                if (NPC.direction == 0)
                    NPC.direction = NPC.whoAmI % 2 == 0 ? 1 : -1;
                if (NPC.collideX)
                    NPC.direction = -NPC.direction;
                goalX = NPC.Center.X + NPC.direction * 60f;
            }

            float drift = MathF.Sin(Timer * 0.03f + NPC.whoAmI) * 12f;
            float goalY = Math.Max(NPC.Center.Y + drift, SurfaceY() + WaitDepth);
            Swim(new Vector2(goalX, goalY), WaitSpeed, WaterResponse);
            if (!submerged)
                NPC.velocity.Y += SurfaceSink;
            TiltWithSwim();
        }

        private bool CanChase()
        {
            if (Cooldown > 0f || !NPC.HasValidTarget)
                return false;

            Player target = Main.player[NPC.target];
            return PreyInWater(target) && NPC.Distance(target.Center) < AwareRange && Sees(target);
        }

        // Добыча сама зашла в воду: плывёт к ней и присасывается на касании
        private void Chase(bool authority, bool submerged)
        {
            if (authority)
            {
                NPC.TargetClosest(false);
                if (!NPC.HasValidTarget || !PreyInWater(Main.player[NPC.target])
                    || NPC.Distance(Main.player[NPC.target].Center) > LoseRange)
                {
                    Enter(Phase.Wait);
                    return;
                }
            }

            if (!NPC.HasValidTarget)
                return;

            Player target = Main.player[NPC.target];
            Swim(target.Center, ChaseSpeed, ChaseResponse);
            if (!submerged)
                NPC.velocity.Y += SurfaceSink;

            if (Math.Abs(NPC.velocity.X) > 0.5f)
                NPC.direction = Math.Sign(NPC.velocity.X);
            else
                FaceX(target.Center.X);
            float heading = MathHelper.Clamp((NPC.velocity * NPC.direction).ToRotation(), -0.6f, 0.6f);
            NPC.rotation = MathHelper.Lerp(NPC.rotation, heading, 0.15f);

            if (authority && Cooldown <= 0f && Touches(target))
                Attach(target);
        }

        // Суша: ползёт к добыче, без неё — обратно к озеру
        private void Crawl(bool authority)
        {
            bool grounded = OnGround;
            NPC.velocity.Y = Math.Min(NPC.velocity.Y + Gravity, MaxFall);

            if (authority)
                NPC.TargetClosest(false);

            Player target = NPC.HasValidTarget && NPC.Distance(Main.player[NPC.target].Center) < AwareRange
                ? Main.player[NPC.target] : null;

            int dir = target != null
                ? (Math.Abs(target.Center.X - NPC.Center.X) > 4f ? Math.Sign(target.Center.X - NPC.Center.X) : NPC.direction)
                : PiranhaHoldPlayer.ToWater(NPC.Center);
            if (dir == 0)
                dir = NPC.direction != 0 ? NPC.direction : 1;

            CrawlMove(dir, CrawlSpeed, grounded);
            NPC.rotation = MathHelper.WrapAngle(NPC.rotation) * 0.8f;

            if (!authority)
                return;

            // Добычи рядом нет — иногда забирается под куст или камень и ждёт там
            if (target == null && grounded && Main.rand.NextBool(HideChance) && FindCover(out float coverX))
            {
                HideAt(coverX);
                return;
            }

            if (target == null || Cooldown > 0f)
                return;

            // Доползла вплотную — цепляется и без прыжка
            if (Touches(target))
                Attach(target);
            else if (grounded && CanLeap(target))
                Enter(Phase.Crouch);
        }

        // Пиявка ползёт волной: тело выбрасывается вперёд и подтягивается
        private void CrawlMove(int dir, float speed, bool grounded)
        {
            NPC.direction = dir;
            if (!grounded)
            {
                NPC.velocity.X *= 0.99f;
                return;
            }

            float surge = Math.Max(0f, MathF.Sin(Timer * CrawlStride));
            NPC.velocity.X = dir * speed * (0.15f + 0.85f * surge);

            // Ступеньку берёт TryStepUp, сюда доходит только стена выше
            if (NPC.collideX)
                NPC.velocity.Y = -HopSpeed;
        }

        private bool CanLeap(Player target)
        {
            if (!target.active || target.dead || target.GetModPlayer<LeechDrainPlayer>().Room < 1f)
                return false;

            Vector2 to = target.Center - NPC.Center;
            return Math.Abs(to.X) < LeapRange && to.Y > -LeapMaxRise && to.Y < LeapMaxDrop && Sees(target);
        }

        // Своя видимость: луч от тела к добыче, мешают только полные твёрдые блоки.
        // Collision.CanHitLine на кочках из склонов и полублоков слепла даже в трёх блоках
        // от игрока — пиявка подползала вплотную и так и не прыгала
        private bool Sees(Player target)
        {
            Vector2 from = NPC.Center - new Vector2(0f, 4f);
            Vector2 to = target.Center;
            int steps = (int)(Vector2.Distance(from, to) / 8f) + 1;
            for (int i = 1; i < steps; i++)
            {
                Point at = Vector2.Lerp(from, to, i / (float)steps).ToTileCoordinates();
                Tile tile = Framing.GetTileSafely(at);
                if (tile.HasUnactuatedTile && Main.tileSolid[tile.TileType] && !Main.tileSolidTop[tile.TileType]
                    && !tile.IsHalfBlock && tile.Slope == SlopeType.Solid)
                    return false;
            }
            return true;
        }

        private void Crouch(bool authority)
        {
            bool grounded = OnGround;
            NPC.velocity.Y = Math.Min(NPC.velocity.Y + Gravity, MaxFall);
            NPC.velocity.X *= 0.8f;

            if (!NPC.HasValidTarget)
            {
                if (authority)
                    Enter(Phase.Crawl);
                return;
            }

            Player target = Main.player[NPC.target];
            if (authority && Touches(target))
            {
                Attach(target);
                return;
            }

            FaceX(target.Center.X);
            NPC.rotation = -NPC.direction * 0.25f * Math.Min(1f, Timer / 8f) + MathF.Sin(Timer * 1.4f) * 0.06f;

            if (!authority || Timer < CrouchTicks)
                return;

            if (grounded && CanLeap(target))
            {
                Launch(target);
                Enter(Phase.Leap);
            }
            else
            {
                Enter(Phase.Crawl);
                Cooldown = 20f;
            }
        }

        // Баллистика с упреждением: низкая дуга, чтобы прыжок читался и от него можно было уйти
        private void Launch(Player target)
        {
            Vector2 to = target.Center + target.velocity * LeadTicks - NPC.Center;
            float flight = MathHelper.Clamp(Math.Abs(to.X) / 6f, 14f, 30f);
            Vector2 velocity = new Vector2(to.X / flight, to.Y / flight - 0.5f * Gravity * flight);
            if (velocity.Length() > LeapMaxSpeed)
                velocity = velocity.SafeNormalize(-Vector2.UnitY) * LeapMaxSpeed;

            NPC.velocity = velocity;
            NPC.direction = velocity.X >= 0f ? 1 : -1;
        }

        private void Leap(bool authority)
        {
            if (Timer > 2f && OnGround && NPC.velocity.Y >= 0f)
            {
                if (authority)
                {
                    Enter(Phase.Crawl);
                    Cooldown = LeapCooldown;
                }
                return;
            }

            NPC.velocity.Y = Math.Min(NPC.velocity.Y + Gravity, MaxFall);
            if (Math.Abs(NPC.velocity.X) > 0.5f)
                NPC.direction = Math.Sign(NPC.velocity.X);
            NPC.rotation = (NPC.velocity * NPC.direction).ToRotation();

            if (!authority)
                return;

            if (NPC.HasValidTarget && Touches(Main.player[NPC.target]))
            {
                Attach(Main.player[NPC.target]);
                return;
            }

            if (Timer > LeapMaxTicks)
            {
                Enter(Phase.Crawl);
                Cooldown = LeapCooldown;
            }
        }

        private bool Touches(Player target) =>
            target.active && !target.dead && NPC.Hitbox.Intersects(target.Hitbox)
            && target.GetModPlayer<LeechDrainPlayer>().Room >= 1f;

        private void Attach(Player target)
        {
            Enter(Phase.Latch);
            _side = NPC.Center.X < target.Center.X ? -1 : 1;
            _attachY = MathHelper.Clamp(NPC.Center.Y - target.Center.Y, -14f, 12f);
            NPC.velocity = Vector2.Zero;
        }

        // Висит на боку игрока, пастью в него, тело обвисает и мотается от его движения.
        // Сторона — мировая, а не «спина/грудь»: развернулся к ней — и бей
        private void Latch(bool authority)
        {
            Player target = Main.player[NPC.target];
            if (!target.active || target.dead || NPC.Distance(target.Center) > MaxLatchDistance)
            {
                if (authority)
                    Release(fling: false);
                return;
            }

            LeechDrainPlayer drain = target.GetModPlayer<LeechDrainPlayer>();
            drain.Hold();

            float droop = Droop + MathF.Sin(Timer * 0.07f + NPC.whoAmI) * 0.1f
                + _side * target.velocity.X * 0.03f - target.velocity.Y * 0.04f;
            droop = MathHelper.Clamp(droop, 0.05f, 1.2f);

            _bitePoint = target.Center + new Vector2(_side * (target.width * 0.5f - 3f), _attachY);

            // Хвост не ниже ног игрока: сытая и длинная иначе уходила телом в землю
            float bodyLength = 2f * HalfLength * GrowScale;
            float room = target.Bottom.Y - 4f - _bitePoint.Y;
            droop = Math.Min(droop, MathF.Asin(MathHelper.Clamp(room / bodyLength, 0f, 1f)));

            Vector2 outward = new Vector2(_side * MathF.Cos(droop), MathF.Sin(droop));
            NPC.velocity = target.velocity;
            // Ваниль ещё сдвинет NPC на скорость — ставим на тик раньше
            NPC.Center = _bitePoint + outward * HalfLength * GrowScale - NPC.velocity;
            NPC.direction = NPC.spriteDirection = -_side;
            NPC.rotation = _side * droop;

            if ((int)Timer % Gulp != 0)
                return;

            float amount = Math.Min(GulpAmount, Math.Min(MaxFeed - Fed, drain.Room));
            if (amount > 0f)
            {
                Fed += amount;
                drain.Drink(amount);
                _pulse = 1f;
                GulpEffects();
            }

            if (authority && (Fed >= MaxFeed || drain.Room < 1f))
                Detach();
        }

        // Удар или рывок: отлетает и какое-то время не цепляется снова
        private void Release(bool fling)
        {
            Player target = Main.player[NPC.target];
            Enter(Phase.Fall);
            Cooldown = RelatchCooldown;
            NPC.velocity = target.velocity * 0.5f;
            if (fling)
                NPC.velocity += new Vector2(_side * 4.5f, -3.5f);
            NPC.direction = _side;
            // Сытая висит чуть ниже ног игрока — поднять на его уровень, иначе она уже в земле
            float sunk = NPC.Bottom.Y - target.Bottom.Y;
            if (sunk > 0f && sunk < NPC.height)
                NPC.position.Y -= sunk;
        }

        // Напилась — отваливается сама и уходит прочь от игрока
        private void Detach()
        {
            Enter(Phase.Leave);
            NPC.velocity = new Vector2(_side * 2.5f, -2f);
            NPC.direction = _side;
        }

        private void Fall(bool authority)
        {
            // Висела в стене — сперва выбирается назад к игроку (не вышло — вверх): тяжесть утянула бы сквозь землю
            if (NPC.noTileCollide)
            {
                NPC.velocity = Timer < 40f ? new Vector2(-_side * 3f, 0f) : new Vector2(0f, -2f);
                NPC.rotation += NPC.direction * 0.15f;
                return;
            }

            if (Timer > 2f && OnGround && NPC.velocity.Y >= 0f)
            {
                if (authority)
                    Enter(Phase.Crawl);
                return;
            }

            NPC.velocity.Y = Math.Min(NPC.velocity.Y + Gravity, MaxFall);
            NPC.velocity.X *= 0.98f;
            NPC.rotation += NPC.direction * 0.15f;  // кувыркается
        }

        private void Leave(bool authority, bool submerged)
        {
            if (NPC.wet)
            {
                if (NPC.collideX)
                    NPC.direction = -NPC.direction;
                Swim(NPC.Center + new Vector2(NPC.direction * 80f, 40f), ChaseSpeed * 0.5f, WaterResponse);
                if (!submerged)
                    NPC.velocity.Y += SurfaceSink;
                TiltWithSwim();
            }
            else
            {
                bool grounded = OnGround;
                NPC.velocity.Y = Math.Min(NPC.velocity.Y + Gravity, MaxFall);
                CrawlMove(NPC.direction, CrawlSpeed * LeaveSpeed, grounded);
                NPC.rotation = MathHelper.WrapAngle(NPC.rotation) * 0.8f;
            }

            if (Timer > (submerged ? FadeAfterInWater : FadeAfterOnLand))
                NPC.alpha = Math.Min(255, NPC.alpha + FadePerTick);

            if (authority && NPC.alpha >= 255)
            {
                NPC.active = false;
                NPC.netUpdate = true;
            }
        }

        private void HideAt(float coverX)
        {
            NPC.Bottom = new Vector2(coverX, NPC.Bottom.Y);
            NPC.velocity = Vector2.Zero;
            NPC.rotation = 0f;
            Enter(Phase.Hide);
        }

        // Сидит под укрытием. Выдаёт себя только листьями, изредка. Укрытие срубили — вылезает
        private void Hide(bool authority)
        {
            NPC.velocity.X = 0f;
            NPC.velocity.Y = Math.Min(NPC.velocity.Y + Gravity, MaxFall);

            if (Main.netMode != NetmodeID.Server && Main.rand.NextBool(150))
                CoverDust(1, 0.5f);

            if (!authority)
                return;

            if (!FindCover(out _, 0))
            {
                Enter(Phase.Crawl);
                return;
            }

            NPC.TargetClosest(false);
            if (Cooldown <= 0f && NPC.HasValidTarget)
            {
                Player target = Main.player[NPC.target];
                if (NPC.Distance(target.Center) < AmbushRange && CanLeap(target))
                    Enter(Phase.Ambush);
            }
        }

        // Куст затрясся — и она уже летит
        private void Ambush(bool authority)
        {
            NPC.velocity.X = 0f;
            NPC.velocity.Y = Math.Min(NPC.velocity.Y + Gravity, MaxFall);

            if (Main.netMode != NetmodeID.Server)
            {
                if (Timer == 1f)
                    SoundEngine.PlaySound(RustleSound, NPC.Center);
                if ((int)Timer % 3 == 0)
                    CoverDust(2, 1.5f);
            }

            if (!authority || Timer < AmbushTicks)
                return;

            if (NPC.HasValidTarget && CanLeap(Main.player[NPC.target]))
            {
                Player target = Main.player[NPC.target];
                FaceX(target.Center.X);
                Launch(target);
                Enter(Phase.Leap);
            }
            else
            {
                Enter(Phase.Hide);
            }
        }

        // Укрытие — наземная мелочь джунглей и не только: кусты, папоротники, трава, камни
        private static bool IsCover(Tile tile) => tile.HasTile && tile.TileType is TileID.JunglePlants
            or TileID.JunglePlants2 or TileID.Plants or TileID.Plants2 or TileID.SmallPiles
            or TileID.LargePiles or TileID.LargePiles2 or TileID.MushroomPlants;

        // Ближайшее укрытие на уровне тела, в пределах reach блоков вбок; X — середина его тайла
        private bool FindCover(out float coverX, int reach = CoverReach)
        {
            int cx = (int)(NPC.Center.X / 16f);
            int bottom = (int)((NPC.Bottom.Y - 2f) / 16f);
            for (int d = 0; d <= reach; d++)
            {
                for (int sign = -1; sign <= 1; sign += 2)
                {
                    int x = cx + d * sign;
                    if (IsCover(Framing.GetTileSafely(x, bottom)) || IsCover(Framing.GetTileSafely(x, bottom - 1)))
                    {
                        coverX = x * 16f + 8f;
                        return true;
                    }
                    if (d == 0)
                        break;
                }
            }
            coverX = 0f;
            return false;
        }

        private void CoverDust(int count, float speed)
        {
            int cx = (int)(NPC.Center.X / 16f);
            int y = (int)((NPC.Bottom.Y - 2f) / 16f);
            Tile tile = Framing.GetTileSafely(cx, y);
            if (!IsCover(tile))
                tile = Framing.GetTileSafely(cx, y - 1);
            int type = tile.TileType is TileID.SmallPiles or TileID.LargePiles or TileID.LargePiles2
                ? DustID.Stone : DustID.JungleGrass;

            for (int i = 0; i < count; i++)
            {
                Dust leaf = Dust.NewDustDirect(NPC.position - new Vector2(4f, 6f), NPC.width + 8, NPC.height, type);
                leaf.velocity = new Vector2(Main.rand.NextFloat(-speed, speed), -Main.rand.NextFloat(0.5f, speed + 0.5f));
                leaf.noGravity = false;
            }
        }

        // Рывок владельца: клиент знает о нём сам, сервер — из пакета
        public static void ShakeOff(int player)
        {
            if (Main.netMode == NetmodeID.MultiplayerClient)
            {
                ModPacket packet = ModContent.GetInstance<SoADev>().GetPacket();
                packet.Write((byte)SoAPacketType.LeechShake);
                packet.Send();
                return;
            }

            foreach (NPC npc in Main.ActiveNPCs)
            {
                if (npc.ModNPC is MireLeech leech && leech.State == Phase.Latch && npc.target == player)
                    leech.Release(fling: true);
            }
        }

        private void ApplySize()
        {
            float scale = GrowScale;
            int width = (int)(BaseWidth * scale);
            int height = (int)(BaseHeight * scale);
            if (width != NPC.width || height != NPC.height)
            {
                Vector2 center = NPC.Center;
                Vector2 bottom = NPC.Bottom;
                NPC.width = width;
                NPC.height = height;
                if (State == Phase.Latch)
                    NPC.Center = center;
                else
                    NPC.Bottom = bottom;
            }
            NPC.scale = scale * (1f + GulpSwell * _pulse);
            DrawOffsetY = -4f / NPC.scale;      // ваниль умножает его на масштаб, а свои 4px — нет
        }

        private void GulpEffects()
        {
            if (Main.netMode == NetmodeID.Server)
                return;

            SoundEngine.PlaySound(GulpSound, _bitePoint);
            for (int i = 0; i < 3; i++)
            {
                Dust blood = Dust.NewDustDirect(_bitePoint - new Vector2(4f), 8, 8, DustID.Blood);
                blood.velocity = new Vector2(_side * Main.rand.NextFloat(0.5f, 1.5f), Main.rand.NextFloat(-1f, 0.5f));
            }
        }

        // Присосалась / отвалилась — на всех клиентах, как только сменилась фаза
        private void StateChangeEffects()
        {
            if (Main.netMode == NetmodeID.Server || State == _lastState)
                return;

            if (State == Phase.Latch)
            {
                SoundEngine.PlaySound(LatchSound, NPC.Center);
                for (int i = 0; i < 6; i++)
                    Dust.NewDust(_bitePoint - new Vector2(6f), 12, 12, DustID.Blood, _side * 1.5f, -1.5f);
            }
            else if (State == Phase.Leap)
            {
                SoundEngine.PlaySound(SoundID.Item1 with { Volume = 0.4f, Pitch = 0.45f, PitchVariance = 0.1f, MaxInstances = 3 }, NPC.Center);
            }
            else if (_lastState == Phase.Latch)
            {
                // Leave — напилась и ушла сама; Fall — сбили или стряхнули
                SoundEngine.PlaySound(State == Phase.Leave ? DetachSound : KnockOffSound, NPC.Center);
                for (int i = 0; i < 8; i++)
                    Dust.NewDust(_bitePoint - new Vector2(6f), 12, 12, DustID.Blood, _side * 2.5f, -2f);
            }
        }

        // Добыча в воде, а не в лаве/мёде/мерцании
        private static bool PreyInWater(Player player) =>
            player.wet && !player.lavaWet && !player.honeyWet && !player.shimmerWet;

        private void Swim(Vector2 goal, float speed, float response)
        {
            Vector2 desired = goal - NPC.Center;
            if (desired.Length() > speed)
                desired = desired.SafeNormalize(Vector2.Zero) * speed;
            NPC.velocity += (desired - NPC.velocity) * response;
        }

        private void FaceX(float x)
        {
            if (Math.Abs(x - NPC.Center.X) > 8f)
                NPC.direction = x >= NPC.Center.X ? 1 : -1;
        }

        private void TiltWithSwim()
        {
            float tilt = MathHelper.Clamp(NPC.velocity.Y * NPC.direction * 0.2f, -0.25f, 0.25f);
            NPC.rotation = MathHelper.Lerp(MathHelper.WrapAngle(NPC.rotation), tilt, 0.08f);
        }

        private static bool InWater(Vector2 point)
        {
            Tile tile = Framing.GetTileSafely(point.ToTileCoordinates());
            return tile.LiquidAmount > 0 && tile.LiquidType == LiquidID.Water
                && point.Y % 16f >= 16f * (1f - tile.LiquidAmount / 255f);
        }

        private float SurfaceY()
        {
            Point tile = NPC.Center.ToTileCoordinates();
            int y = tile.Y;
            for (int i = 0; i < 80 && Framing.GetTileSafely(tile.X, y - 1).LiquidAmount > 0; i++)
                y--;
            return y * 16f + 16f * (1f - Framing.GetTileSafely(tile.X, y).LiquidAmount / 255f);
        }

        public override void FindFrame(int frameHeight)
        {
            if (NPC.IsABestiaryIconDummy)
            {
                Loop(frameHeight, 1.0, SwimFrameTicks);
                return;
            }

            switch (State)
            {
                case Phase.Latch:
                    SetFrame(frameHeight, _pulse > 0.35f ? OpenFrame : BiteFrame);
                    break;
                case Phase.Crouch:
                    SetFrame(frameHeight, BiteFrame);
                    break;
                case Phase.Leap:
                    SetFrame(frameHeight, OpenFrame);
                    break;
                case Phase.Chase when NPC.HasValidTarget && NPC.Distance(Main.player[NPC.target].Center) < BiteRange:
                    Chomp(frameHeight);
                    break;
                case Phase.Fall:
                    Loop(frameHeight, 1.0, 3.0);    // бьётся в воздухе
                    break;
                case Phase.Crawl or Phase.Leave when !NPC.wet:
                    Loop(frameHeight, Math.Abs(NPC.velocity.X) * 1.2, CrawlFrameTicks);
                    break;
                default:
                    Loop(frameHeight, 1.0 + NPC.velocity.Length() * 0.3, SwimFrameTicks);
                    break;
            }
        }

        private void SetFrame(int frameHeight, int frame)
        {
            NPC.frameCounter = 0.0;
            NPC.frame.Y = frame * frameHeight;
        }

        // Плавание и ползание — кадры 0–3 по кругу
        private void Loop(int frameHeight, double advance, double frameTicks)
        {
            int frame = NPC.frame.Y / frameHeight;
            if (frame >= SwimFrames)
            {
                frame = 0;
                NPC.frameCounter = 0.0;
            }

            NPC.frameCounter += advance;
            if (NPC.frameCounter >= frameTicks)
            {
                NPC.frameCounter = 0.0;
                frame = (frame + 1) % SwimFrames;
            }
            NPC.frame.Y = frame * frameHeight;
        }

        // Добыча у самой пасти — щёлкает: 4 и 5 по очереди
        private void Chomp(int frameHeight)
        {
            int frame = NPC.frame.Y / frameHeight;
            if (frame < BiteFrame)
            {
                SetFrame(frameHeight, BiteFrame);
                return;
            }

            if (++NPC.frameCounter < BiteFrameTicks)
                return;
            NPC.frameCounter = 0.0;
            NPC.frame.Y = (frame == BiteFrame ? OpenFrame : BiteFrame) * frameHeight;
        }

        public override void HitEffect(NPC.HitInfo hit)
        {
            if (State == Phase.Latch && NPC.life > 0)
                Release(fling: true);
            else if (Hidden && NPC.life > 0)
            {
                Enter(Phase.Fall);
                NPC.velocity = new Vector2(hit.HitDirection * 2f, -3f);
            }

            if (Main.netMode == NetmodeID.Server)
                return;

            // Сытая полна чужой крови: лопается красным
            int dust = Fed > 0f ? DustID.Blood : DustID.GreenBlood;
            int count = NPC.life <= 0 ? 10 + (int)(Fed * 0.5f) : 3;
            for (int i = 0; i < count; i++)
            {
                Dust.NewDust(NPC.position, NPC.width, NPC.height, dust,
                    hit.HitDirection, -1f, 0, default, 0.9f);
            }
        }
    }
}
