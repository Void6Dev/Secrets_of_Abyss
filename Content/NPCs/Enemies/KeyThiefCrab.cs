using System;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.DataStructures;
using Terraria.GameContent;
using Terraria.GameContent.Bestiary;
using Terraria.GameContent.ItemDropRules;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Common.Systems;
using SoADev.Content.Biomes;
using SoADev.Content.Buffs;
using SoADev.Content.Items.Consumables.Keys;
using SoADev.Content.NPCs.Bosses.KingCrab;

namespace SoADev.Content.NPCs.Enemies
{
    // Краб-воришка: мелкий краб утащил ключ от каюты капитана и носит его в клешне — ключ блестит,
    // видно издалека. Живёт у затонувшего корабля, пока каюта заперта (KeyThiefSpawner).
    // Не дерётся: заметив игрока, удирает перебежками, а на мягком грунте (песок, ил) зарывается
    // и уходит под землёй — над ним бежит след песка. Вылезает уставшим и сидит, это окно догнать.
    // Зарывается не больше BurrowCount раз, дальше только бегает. Далеко от дома не уходит:
    // если бегство уводит за поводок, ныряет под игрока на другую сторону.
    // Убит — роняет ключ. Позже источник ключа может стать мини-боссом (боцман), тогда этот
    // файл и спавнер просто убираются: ключ и замок живут отдельно (SunkenShipSystem).
    // Спрайт — лист приливного краба (TideCrab), ключ дорисовывается поверх клешни
    internal class KeyThiefCrab : ModNPC, IDrawsOwnBody, IHidesBody
    {
        private enum ThiefState
        {
            Idle,     // копошится у дома
            Flee,     // удирает перебежками
            Cower,    // зажат или устал: сидит, ключ блестит
            Sink,     // зарывается
            Tunnel,   // идёт под грунтом
            Emerge    // выскакивает
        }

        // Кадры листа TideCrab: 0 стоит, 1–4 ход, 9 оглушён
        private const int FrameCount = TideCrab.FrameCount;
        private const int FrameIdle = 0;
        private const int FrameWalkFirst = 1;
        private const int WalkFrames = 4;
        private const int FrameDazed = 9;
        private const float BodyCenterFrameX = TideCrab.BodyCenterFrameX;
        // Выемка между пальцами клешни в кадре (px от левого верхнего угла кадра, вид вправо); в ней кольцо ключа
        private static readonly Vector2 ClawTip = new(64f, 54f);
        // Кольцо ключа на его спрайте 32x32 (арт 16x16 ×2)
        private static readonly Vector2 KeyBow = new(8f, 22f);

        private const float NoticeRange = 20f * 16f;
        private const float CalmRange = 50f * 16f;     // игрок дальше — успокаивается
        private const float PanicRange = 5f * 16f;     // игрок вплотную — зарывается сразу
        private const float LeashTiles = 55f;          // дальше от дома не убегает
        private const float IdleSpeed = 0.8f;
        private const float FleeSpeed = 3.6f;          // в воде вдвое медленнее (как и игрок)
        private const float Accel = 0.25f;
        private const int DartTicks = 40;              // перебежка: бег, потом замер
        private const int DartPause = 16;
        private const float HopVelocity = -6f;
        private const int StuckTicks = 24;
        // Короткие лапы: в воде медленнее игрока без снаряжения (у того 0.5), и выдыхается —
        // после DartsBeforeRest перебежек сидит, отдуваясь. Иначе в воде его не догнать
        private const float WaterSpeed = 0.42f;
        private const int DartsBeforeRest = 3;
        private const int RestTicks = 45;

        private const int BurrowCount = 3;
        private const int SinkTicks = 22;
        private const float TunnelSpeed = 5f;
        private const int TunnelMinTicks = 50;
        private const int TunnelMaxTicks = 90;
        private const float EmergeVelocity = -6.5f;
        private const int RiseTicks = 5;               // на вылете тело ещё выходит из грунта
        private const int TiredTicks = 80;             // после выхода из-под земли
        private const int CowerTicks = 60;             // зажат без грунта для норы

        private const int GlintPeriod = 150;
        private const int GlintTicks = 20;
        private static readonly Vector3 KeyLight = new(0.55f, 0.45f, 0.18f);

        private ThiefState State
        {
            get => (ThiefState)NPC.ai[0];
            set => NPC.ai[0] = (float)value;
        }

        private ref float Timer => ref NPC.ai[1];
        private ref float Param => ref NPC.ai[2];       // Tunnel: направление; Cower: длительность
        private ref float BurrowsUsed => ref NPC.ai[3];

        // Дом (место появления) и застревание — только сервер
        private Vector2 _home;
        private int _stuck;
        private float _groundY;      // поверхность, из-под которой вылезает

        public override string Texture => "SoADev/Content/NPCs/Enemies/TideCrab";

        public override void SetStaticDefaults()
        {
            Main.npcFrameCount[Type] = FrameCount;
        }

        public override void SetDefaults()
        {
            NPC.width = 44;
            NPC.height = 26;
            NPC.damage = 0;
            NPC.defense = 2;
            NPC.lifeMax = 30;
            NPC.HitSound = CrabSounds.KingHit with { Pitch = 0.8f, Volume = 0.35f };
            NPC.DeathSound = SoundID.NPCDeath1;
            NPC.value = 0f;
            NPC.knockBackResist = 0.7f;
            NPC.aiStyle = -1;
            NPC.npcSlots = 0f;
            NPC.rarity = 2;   // анализатор форм жизни показывает его
            NPC.waterMovementSpeed = WaterSpeed;
            SpawnModBiomes = [ModContent.GetInstance<NobodysShoreBiome>().Type];
        }

        public override void SetBestiary(BestiaryDatabase database, BestiaryEntry bestiaryEntry)
        {
            bestiaryEntry.Info.AddRange(
            [
                BestiaryDatabaseNPCsPopulator.CommonTags.SpawnConditions.Biomes.Ocean,
                new FlavorTextBestiaryInfoElement("Mods.SoADev.NPCs.KeyThiefCrab.Bestiary")
            ]);
        }

        // Ключ — только пока каюта заперта: открыли раньше — краб пустой
        public override void ModifyNPCLoot(NPCLoot npcLoot)
            => npcLoot.Add(ItemDropRule.ByCondition(new CaptainsKey.DropCondition(), ModContent.ItemType<CaptainsKey>()));

        public override void OnSpawn(IEntitySource source)
        {
            _home = NPC.Center;
            _groundY = NPC.Bottom.Y;
            SetState(ThiefState.Emerge, 1f);   // только что появился: после выхода не устаёт
            NPC.velocity = new Vector2(0f, EmergeVelocity);
            // Без стороны ключ висел бы посреди тела, а не в клешне, до первого шага
            NPC.direction = NPC.spriteDirection = Main.rand.NextBool() ? 1 : -1;
        }

        private bool Server => Main.netMode != NetmodeID.MultiplayerClient;

        private bool Grounded => NPC.velocity.Y == 0f || NPC.collideY && NPC.oldVelocity.Y > 0f;

        private bool Underground => State == ThiefState.Tunnel || State == ThiefState.Sink && Timer > SinkTicks / 2;

        private ThiefState _heardState;
        private bool _entered;       // первый тик состояния на этой машине: удар ставит его до ИИ, и Timer == 1 клиент не видит
        // Ключ в клешне позвякивает на бегу — вора слышно, даже когда он за краем экрана
        private static readonly SoundStyle KeyJingle = SoundID.CoinPickup with { Pitch = -0.4f, Volume = 0.18f, PitchVariance = 0.15f, MaxInstances = 2 };

        private void SetState(ThiefState state, float param = 0f)
        {
            State = state;
            Timer = 0f;
            Param = param;
            NPC.netUpdate = true;
        }

        public override void AI()
        {
            if (_home == Vector2.Zero)
            {
                _home = NPC.Center;   // клиент или загрузка без OnSpawn
                FindSurface(NPC.Center.X, NPC.Bottom.Y, out _groundY, out _);
            }
            NPC.TargetClosest(faceTarget: false);
            Player target = Main.player[NPC.target];
            bool targetValid = target.active && !target.dead;
            float distance = targetValid ? NPC.Distance(target.Center) : float.MaxValue;

            // Не пропадает, пока рядом с кораблём кто-то есть; ушли все — уходит и он
            if (targetValid && distance < 150f * 16f)
                NPC.timeLeft = NPC.activeTime;
            else
                NPC.EncourageDespawn(120);

            bool hidden = Underground;
            NPC.noGravity = hidden;
            NPC.noTileCollide = hidden;
            NPC.dontTakeDamage = hidden;
            Timer++;
            _entered = _heardState != State;
            if (_heardState != State)
            {
                // Загнан и сел — ключ звякнул громче, как и блестит
                if (State == ThiefState.Cower)
                    SoundEngine.PlaySound(KeyJingle with { Pitch = -0.2f, Volume = 0.35f }, NPC.Center);
                _heardState = State;
            }

            switch (State)
            {
                case ThiefState.Idle:
                    UpdateIdle(targetValid, distance);
                    break;
                case ThiefState.Flee:
                    UpdateFlee(target, targetValid, distance);
                    break;
                case ThiefState.Cower:
                    NPC.velocity.X *= 0.85f;
                    if (Server && Timer >= Param)
                        SetState(targetValid && distance < CalmRange ? ThiefState.Flee : ThiefState.Idle);
                    break;
                case ThiefState.Sink:
                    UpdateSink();
                    break;
                case ThiefState.Tunnel:
                    UpdateTunnel();
                    break;
                case ThiefState.Emerge:
                    UpdateEmerge();
                    break;
            }

            if (!hidden)
                Collision.StepUp(ref NPC.position, ref NPC.velocity, NPC.width, NPC.height, ref NPC.stepSpeed, ref NPC.gfxOffY);
            NPC.spriteDirection = NPC.direction;

            if (!hidden)
                KeyEffects();
        }

        private void Run(float speed)
        {
            NPC.velocity.X = MathHelper.Clamp(NPC.velocity.X + Math.Sign(speed - NPC.velocity.X) * Accel,
                -Math.Abs(speed), Math.Abs(speed));
            if (Math.Abs(NPC.velocity.X - speed) < Accel)
                NPC.velocity.X = speed;
        }

        // Копошится у дома: короткие ходки туда-сюда
        private void UpdateIdle(bool targetValid, float distance)
        {
            if (Server && targetValid && distance < NoticeRange)
            {
                SetState(ThiefState.Flee);
                return;
            }

            if (Server && Timer >= 90f)
            {
                float fromHome = NPC.Center.X - _home.X;
                NPC.direction = Math.Abs(fromHome) > 6f * 16f ? -Math.Sign(fromHome) : Main.rand.NextBool() ? 1 : -1;
                Timer = 0f;
                Param = Main.rand.Next(30, 70);
                NPC.netUpdate = true;
            }
            Run(Timer < Param ? NPC.direction * IdleSpeed : 0f);
            if (Grounded && NPC.collideX)
                NPC.direction *= -1;
        }

        // Удирает от игрока перебежками; упёрся, загнан или игрок вплотную — в нору
        private void UpdateFlee(Player target, bool targetValid, float distance)
        {
            if (!targetValid || distance > CalmRange)
            {
                if (Server)
                    SetState(ThiefState.Idle);
                return;
            }

            if (_entered && Main.netMode != NetmodeID.Server)
            {
                SoundEngine.PlaySound(SoundID.Item10 with { Volume = 0.5f, Pitch = 0.8f }, NPC.Center);
                SoundEngine.PlaySound(CrabSounds.KingClawSnap with { Volume = 0.3f, Pitch = 0.9f }, NPC.Center);
            }

            int away = target.Center.X > NPC.Center.X ? -1 : 1;
            NPC.direction = away;
            if (Server && Timer >= DartsBeforeRest * (DartTicks + DartPause))
            {
                SetState(ThiefState.Cower, RestTicks);
                return;
            }
            bool darting = Timer % (DartTicks + DartPause) < DartTicks;
            Run(darting ? away * FleeSpeed : 0f);
            if (darting && Grounded && Timer % 14 == 2)
                SoundEngine.PlaySound(KeyJingle, NPC.Center);

            if (Grounded && NPC.collideX)
                NPC.velocity.Y = HopVelocity;

            if (!Server)
                return;

            _stuck = darting && Math.Abs(NPC.velocity.X) < 0.4f ? _stuck + 1 : 0;
            bool leashed = Math.Abs(NPC.Center.X + away * 4f * 16f - _home.X) > LeashTiles * 16f
                           && Math.Sign(NPC.Center.X - _home.X) == away;
            bool stuck = _stuck > StuckTicks;
            if (distance < PanicRange || stuck || leashed)
                Escape(target, cornered: stuck || leashed);
        }

        // Уйти от игрока: в нору, если есть мягкий грунт и норы не кончились. Иначе загнанный
        // (стена, край поводка) сжимается — это и есть «поймал», а просто догнанный бежит дальше
        private void Escape(Player target, bool cornered)
        {
            if (cornered)
                _stuck = 0;
            if (BurrowsUsed < BurrowCount && Grounded && SoftGroundUnder())
            {
                BurrowsUsed++;
                // Под землёй — прочь от игрока, а у края поводка — под ним, на другую сторону
                int away = target.Center.X > NPC.Center.X ? -1 : 1;
                float fromHome = NPC.Center.X - _home.X;
                bool pastLeash = Math.Abs(fromHome) > (LeashTiles - 20f) * 16f && Math.Sign(fromHome) == away;
                SetState(ThiefState.Sink, pastLeash ? -away : away);
                return;
            }
            if (cornered)
                SetState(ThiefState.Cower, CowerTicks);
        }

        private void UpdateSink()
        {
            NPC.velocity = Vector2.Zero;
            _groundY = NPC.Bottom.Y;
            if (Main.netMode != NetmodeID.Server)
            {
                if (_entered)
                    SoundEngine.PlaySound(SoundID.Dig, NPC.Center);
                SpawnGroundDust(NPC.Bottom, 2, 2f);
            }
            if (Server && Timer >= SinkTicks)
            {
                int dir = Param >= 0f ? 1 : -1;
                SetState(ThiefState.Tunnel, dir);
            }
        }

        // Под грунтом: держит низ хитбокса на поверхности, след песка выдаёт, куда он идёт
        private void UpdateTunnel()
        {
            int dir = Param >= 0f ? 1 : -1;
            NPC.direction = dir;
            // Стена выше двух тайлов: дальше не идёт, иначе вылезет внутри блоков
            int wallX = (int)((NPC.Center.X + dir * (NPC.width / 2f + TunnelSpeed)) / 16f);
            int floorY = (int)(NPC.Bottom.Y / 16f);
            bool walled = true;
            for (int up = 1; up <= 3 && walled; up++)
                walled = WorldGen.SolidOrSlopedTile(Framing.GetTileSafely(wallX, floorY - up));
            NPC.velocity = new Vector2(walled ? 0f : dir * TunnelSpeed, 0f);

            float nextX = NPC.Center.X + NPC.velocity.X;
            bool soft = FindSurface(nextX, NPC.Bottom.Y, out float surfaceY, out bool isSoft) && isSoft;
            if (soft)
                NPC.Bottom = new Vector2(NPC.Bottom.X, _groundY = surfaceY);

            if (Main.netMode != NetmodeID.Server && Timer % 2 == 0)
                SpawnGroundDust(NPC.Bottom, 1, 1.5f);
            if (Main.netMode != NetmodeID.Server && Timer % 24 == 12) // скрежет хода под песком: по нему слышно, куда он уходит
                SoundEngine.PlaySound(CrabSounds.UndergroundGrind with { Volume = 0.22f, Pitch = -0.1f }, NPC.Bottom);
            if (Server && Timer % 10 == 0)
                NPC.netUpdate = true;

            // Кончился мягкий грунт — вылезает там, где есть
            if (Server && ((!soft || walled) && Timer > 8 || Timer >= TunnelMaxTicks || Timer >= TunnelMinTicks && Main.rand.NextBool(20)))
            {
                NPC.velocity = new Vector2(0f, EmergeVelocity);
                SetState(ThiefState.Emerge, 0f);
            }
        }

        private void UpdateEmerge()
        {
            if (Main.netMode != NetmodeID.Server && _entered)
            {
                SoundEngine.PlaySound(SoundID.Dig with { Pitch = -0.2f }, NPC.Center);
                SpawnGroundDust(NPC.Bottom, 16, 4.5f);
            }
            NPC.velocity.X *= 0.9f;
            if (Server && Timer >= 20 && Grounded)
            {
                if (Param > 0f)
                    SetState(ThiefState.Idle);
                else
                    SetState(ThiefState.Cower, TiredTicks);
            }
        }

        // Удар — тоже повод нырнуть в песок
        public override void HitEffect(NPC.HitInfo hit)
        {
            if (Main.netMode != NetmodeID.Server)
            {
                int count = NPC.life <= 0 ? 12 : 3;
                for (int i = 0; i < count; i++)
                    Dust.NewDust(NPC.position, NPC.width, NPC.height, DustID.PurpleTorch, hit.HitDirection, -1f, 0, default, 0.9f);
                if (NPC.life <= 0)
                {
                    TideCrab.SpawnGores(NPC, hit, BodyCenterFrameX);
                    SoundEngine.PlaySound(CrabSounds.KingHit with { Pitch = 0.4f, Volume = 0.5f }, NPC.Center);
                }
            }
            if (Server && NPC.life > 0 && State is ThiefState.Idle or ThiefState.Flee or ThiefState.Cower)
            {
                Player target = Main.player[NPC.target];
                if (target.active)
                    Escape(target, cornered: false);
                if (State is ThiefState.Idle or ThiefState.Cower)
                    SetState(ThiefState.Flee);
            }
        }

        private bool SoftGroundUnder()
        {
            int y = (int)((NPC.Bottom.Y + 4f) / 16f);
            for (int dx = -1; dx <= 1; dx++)
            {
                Tile tile = Framing.GetTileSafely((int)(NPC.Center.X / 16f) + dx, y);
                if (tile.HasTile && IsSoft(tile.TileType))
                    return true;
            }
            return false;
        }

        // Мягкий грунт — песчаные (сыплются) и илистые блоки
        private static bool IsSoft(int type)
            => TileID.Sets.Falling[type] || type is TileID.Dirt or TileID.Mud or TileID.ClayBlock or TileID.Ash;

        // Верх грунта под точкой x рядом с fromY и мягкий ли он
        private static bool FindSurface(float x, float fromY, out float surfaceY, out bool soft)
        {
            // Вверх не больше двух тайлов за шаг: иначе нора «выпрыгивает» на уступы и палубы
            int tx = (int)(x / 16f);
            int start = (int)(fromY / 16f) - 2;
            for (int ty = start; ty < start + 10; ty++)
            {
                Tile tile = Framing.GetTileSafely(tx, ty);
                Tile above = Framing.GetTileSafely(tx, ty - 1);
                bool solid = tile.HasTile && Main.tileSolid[tile.TileType] && !Main.tileSolidTop[tile.TileType];
                bool openAbove = !(above.HasTile && Main.tileSolid[above.TileType]);
                if (solid && openAbove)
                {
                    surfaceY = ty * 16f;
                    soft = IsSoft(tile.TileType);
                    return true;
                }
            }
            surfaceY = fromY;
            soft = false;
            return false;
        }

        private static void SpawnGroundDust(Vector2 at, int count, float speed) => TideCrab.SpawnGroundDust(at, count, speed);

        // Ключ светит тёплым светом и изредка искрит — видно в тёмной воде
        private void KeyEffects()
        {
            Vector2 tip = KeyWorld();
            float pulse = 0.8f + 0.2f * (float)Math.Sin(Main.GlobalTimeWrappedHourly * 3f + NPC.whoAmI);
            Lighting.AddLight(tip, KeyLight * pulse);
            if (!Main.dedServ && Main.rand.NextBool(14))
            {
                Dust d = Dust.NewDustPerfect(tip + Main.rand.NextVector2Circular(8f, 8f), DustID.GoldCoin,
                    new Vector2(0f, -Main.rand.NextFloat(0.3f, 0.8f)));
                d.noGravity = true;
                d.scale = Main.rand.NextFloat(0.5f, 0.8f);
            }
        }

        // Кольцо ключа в мире
        private Vector2 KeyWorld()
        {
            float dx = ClawTip.X - BodyCenterFrameX;
            // в кадрах шага и в оглушении клешня ниже — ключ опускается вместе с ней
            int frame = Math.Clamp(NPC.frame.Y / (int)FrameHeight, 0, TideCrab.ClawDropPx.Length - 1);
            float dy = ClawTip.Y - FrameHeight + TideCrab.ClawDropPx[frame];
            return NPC.Bottom + new Vector2(dx * NPC.spriteDirection, dy + NPC.gfxOffY);
        }

        private const float FrameHeight = TideCrab.SheetHeight;

        public override void FindFrame(int frameHeight)
        {
            float speed = Math.Abs(NPC.velocity.X);
            int frame;
            if (State == ThiefState.Cower)
                frame = FrameDazed;
            else if (!Grounded || speed < 0.1f)
            {
                frame = FrameIdle;
                NPC.frameCounter = 0.0;
            }
            else
            {
                NPC.frameCounter += 1.0 + speed * 0.7;
                frame = FrameWalkFirst + (int)(NPC.frameCounter / 5.0) % WalkFrames;
            }
            NPC.frame.Y = frame * frameHeight;
        }

        // Под землёй видно только след
        public bool BodyHidden => State == ThiefState.Tunnel;

        public override bool PreDraw(SpriteBatch spriteBatch, Vector2 screenPos, Color drawColor)
        {
            Texture2D texture = TextureAssets.Npc[Type].Value;
            float originX = NPC.spriteDirection == -1 ? NPC.frame.Width - BodyCenterFrameX : BodyCenterFrameX;
            Vector2 origin = new(originX, NPC.frame.Height);
            Vector2 at = NPC.Bottom + new Vector2(0f, NPC.gfxOffY) - screenPos;
            SpriteEffects flip = NPC.spriteDirection == -1 ? SpriteEffects.FlipHorizontally : SpriteEffects.None;

            if (NPC.IsABestiaryIconDummy)
            {
                Vector2 middle = TideCrab.PortraitAnchor(NPC);
                spriteBatch.Draw(texture, NPC.Center - screenPos, NPC.frame, drawColor, 0f, middle, NPC.scale, flip, 0f);
                TideCrab.DrawGlow(spriteBatch, NPC, NPC.Center - screenPos, 0f, middle, new Vector2(NPC.scale), flip);
                DrawKey(spriteBatch, NPC.Center - screenPos + new Vector2((ClawTip.X - TideCrab.PortraitOrigin.X) * NPC.spriteDirection,
                    ClawTip.Y - TideCrab.PortraitOrigin.Y), drawColor, flip);
                return false;
            }

            if (BodyHidden)
                return false;

            Color color = NPC.GetAlpha(NPC.GetNPCColorTintedByBuffs(drawColor));
            Vector2 keyAt = KeyWorld() - screenPos;

            bool rising = State == ThiefState.Emerge && Timer < RiseTicks && _groundY > 0f;
            if (State == ThiefState.Sink || rising)
            {
                // Оседает в грунт вместе с ключом или вылетает из него: всё ниже поверхности обрезано
                float sink = (rising ? 1f - (Timer + 1f) / (RiseTicks + 1f) : Math.Min(1f, Timer / SinkTicks)) * TideCrab.BodyHeight;
                SoAVfx.BeginClippedAbove(spriteBatch, (rising ? _groundY : NPC.Bottom.Y) + 2f);
                BuffedBody.Draw(spriteBatch, NPC, texture, at + new Vector2(0f, sink), NPC.frame, color, 0f, origin,
                    new Vector2(NPC.scale), flip);
                TideCrab.DrawGlow(spriteBatch, NPC, at + new Vector2(0f, sink), 0f, origin, new Vector2(NPC.scale), flip);
                DrawKey(spriteBatch, keyAt + new Vector2(0f, sink), color, flip);
                SoAVfx.EndClipped(spriteBatch);
                return false;
            }

            // Сжался — дрожит
            if (State == ThiefState.Cower)
            {
                Vector2 shake = new((float)Math.Sin(Timer * 1.3f), 0f);
                at += shake;
                keyAt += shake;
            }

            BuffedBody.Draw(spriteBatch, NPC, texture, at, NPC.frame, color, 0f, origin, new Vector2(NPC.scale), flip);
            TideCrab.DrawGlow(spriteBatch, NPC, at, 0f, origin, new Vector2(NPC.scale), flip, NPC.Opacity);
            DrawKey(spriteBatch, keyAt, color, flip);
            return false;
        }

        // Ключ: кольцо в клешне, бородка вперёд-вверх; раз в GlintPeriod тиков — блик на бородке
        private void DrawKey(SpriteBatch spriteBatch, Vector2 bowOnScreen, Color light, SpriteEffects flip)
        {
            Texture2D key = TextureAssets.Item[ModContent.ItemType<CaptainsKey>()].Value;
            Vector2 origin = flip == SpriteEffects.FlipHorizontally ? new Vector2(key.Width - KeyBow.X, KeyBow.Y) : KeyBow;
            // Ключ сам слабо светится: свет мира в тёмной воде его бы погасил
            Color keyColor = Color.Lerp(light, Color.White, 0.35f);
            keyColor.A = 255;
            spriteBatch.Draw(key, bowOnScreen, null, keyColor, 0f, origin, 1f, flip, 0f);

            int phase = (int)(Main.GameUpdateCount + NPC.whoAmI * 37) % GlintPeriod;
            if (phase < GlintTicks)
            {
                float g = (float)Math.Sin(MathHelper.Pi * phase / GlintTicks);
                // Бородка — правый верх спрайта ключа (арт 13,3)
                Vector2 bit = bowOnScreen + new Vector2((26f - KeyBow.X) * (flip == SpriteEffects.FlipHorizontally ? -1 : 1), 6f - KeyBow.Y);
                Color glint = SoAVfx.Additive(Color.White * (0.9f * g));
                Vector2 worldBit = bit + Main.screenPosition;
                SoAVfx.DrawTintedQuad(spriteBatch, worldBit, new Vector2(24f * g, 3f), 0f, glint);
                SoAVfx.DrawTintedQuad(spriteBatch, worldBit, new Vector2(24f * g, 3f), MathHelper.PiOver2, glint);
            }
        }
    }

    // Появление воришки: на песчаном дне у затонувшего корабля, пока каюта заперта, рядом есть игрок без ключа
    // и ключ нигде не лежит. Один на мир; вылезает из песка в стороне от игрока — уже подсказка.
    // Ушёл (игроки уплыли) или убит без ключа (каюту открыли) — через RespawnDelay новый
    public class KeyThiefSpawner : ModSystem
    {
        private const int CheckEvery = 120;
        private const int RespawnDelay = 60 * 30;
        private const float PlayerNearShipTiles = 70f;
        private const int SpotTries = 60;
        private const float MinFromPlayer = 16f * 16f;
        private const float MaxFromPlayer = 60f * 16f;

        private static int _cooldown;

        public override void ClearWorld() => _cooldown = 0;

        public override void PostUpdateWorld()
        {
            if (Main.netMode == NetmodeID.MultiplayerClient)
                return;
            if (_cooldown > 0)
            {
                _cooldown--;
                return;
            }
            if (Main.GameUpdateCount % CheckEvery != 0)
                return;
            if (!SunkenShipSystem.Placed || SunkenShipSystem.CabinUnlocked)
                return;

            int thief = ModContent.NPCType<KeyThiefCrab>();
            if (NPC.AnyNPCs(thief))
            {
                _cooldown = RespawnDelay;   // жив: следующий не раньше, чем через задержку после него
                return;
            }

            int key = ModContent.ItemType<CaptainsKey>();
            if (Main.item.Any(i => i.active && i.type == key))
                return;

            Player near = Main.player.FirstOrDefault(p => p.active && !p.dead && !p.HasItem(key)
                && SunkenShipSystem.Near(p.Center, PlayerNearShipTiles));
            if (near == null)
                return;

            if (FindSpot(near, out Vector2 bottom))
            {
                int idx = NPC.NewNPC(new EntitySource_WorldEvent(), (int)bottom.X, (int)bottom.Y, thief);
                if (idx < Main.maxNPCs)
                    _cooldown = RespawnDelay;
            }
        }

        // Песок под водой у корабля или в его трюме (любая поверхность в колонке, не только верхняя:
        // над дном почти везде корпус), с местом над ним, не вплотную к игроку и не слишком далеко
        private static bool FindSpot(Player player, out Vector2 bottom)
        {
            bottom = Vector2.Zero;
            Rectangle area = SunkenShipSystem.Area;
            for (int i = 0; i < SpotTries; i++)
            {
                int x = Main.rand.Next(area.Left - 30, area.Right + 30);
                for (int y = area.Top - 10; y < area.Bottom + 25; y++)
                {
                    Tile tile = Framing.GetTileSafely(x, y);
                    if (!tile.HasTile || !TileID.Sets.Falling[tile.TileType] || !Clear(x, y - 3, 3, 3)
                        || Framing.GetTileSafely(x, y - 1).LiquidAmount < 128 || NobodysShoreWorldData.BelowPort(x, y))
                        continue;
                    Vector2 at = new(x * 16f + 8f, y * 16f);
                    float d = Vector2.Distance(at, player.Center);
                    if (d >= MinFromPlayer && d <= MaxFromPlayer)
                    {
                        bottom = at;
                        return true;
                    }
                }
            }
            return false;
        }

        private static bool Clear(int x, int y, int w, int h)
        {
            for (int i = x - w / 2; i <= x + w / 2; i++)
                for (int j = y; j < y + h; j++)
                {
                    Tile t = Framing.GetTileSafely(i, j);
                    if (t.HasTile && Main.tileSolid[t.TileType])
                        return false;
                }
            return true;
        }
    }
}
