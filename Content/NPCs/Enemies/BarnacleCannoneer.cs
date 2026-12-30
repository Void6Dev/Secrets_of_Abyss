using System;
using System.IO;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using SoADev.Common.Utils;
using Terraria;
using Terraria.Audio;
using Terraria.DataStructures;
using Terraria.GameContent;
using Terraria.GameContent.Bestiary;
using Terraria.GameContent.ItemDropRules;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Content.Biomes;
using SoADev.Content.Buffs;
using SoADev.Content.Items.Ammo;
using SoADev.Content.Items.Weapons;
using SoADev.Content.Projectiles;

namespace SoADev.Content.NPCs.Enemies
{
    // Балянус-пушкарь (рабочее имя): колония морских желудей на дне и обломках Ничьего берега.
    // Сидит на тайле — на полу, стене или потолке — и поворачивается по нормали поверхности.
    // Ритм «закрыт — приоткрыт — замах — выстрел — перезарядка»:
    //   закрыт: створки сомкнуты, урон проходит на ClosedDamage; так сидит, пока игрок далеко;
    //   приоткрыт: игрок рядом и на виду — усики прочёсывают воду, вблизи жалят;
    //   замах: раздувается, в щели белеет пробка, из щели пузыри — это телеграф;
    //   выстрел: известковая пробка по дуге (BarnaclePlug), в воде медленнее;
    //   перезарядка: раскрыт, урон полный — окно.
    // Колония 2–4 на одной поверхности стреляет по очереди: пока сосед замахивается, остальные ждут.
    // «Поддеть»: удар ближним оружием вплотную, пока он раскрыт (замах, выстрел, перезарядка), —
    // его оглушает, и закрывается он криво: створка не сходится (урон проходит наполовину),
    // следующая перезарядка дольше. Поддеть видит только клиент того, кто бил, — пакет BarnaclePry.
    // Спрайт — заглушка Docs/art_refs/barnacle/make_barnacle.py, нарисован отверстием вверх
    internal class BarnacleCannoneer : ModNPC, IStunReactive, IDrawsOwnBody
    {
        internal enum BState
        {
            Closed,
            Peek,
            Windup,
            Fire,
            Reload,
            Pried,
            Loose      // поверхность пропала — падает, на земле снова прирастает
        }

        // Поверхность, на которой сидит. Нормаль — куда смотрит отверстие
        private enum Surface
        {
            None = -1,
            Floor,
            Ceiling,
            LeftWall,    // стена слева, смотрит вправо
            RightWall
        }

        // Кадры листа (28x32): 0 закрыт, 1–2 приоткрыт (две фазы усиков), 3–4 замах,
        // 5 выстрел, 6 перезарядка, 7 поддели, 8 закрыт криво
        private const int FrameCount = 9;
        private const int FrameClosed = 0;
        private const int FramePeek = 1;
        private const int FrameWindup = 3;
        private const int FrameFire = 5;
        private const int FrameReload = 6;
        private const int FramePried = 7;
        private const int FrameCrooked = 8;
        private const float BaseInset = 4f;        // нижний ряд кадра (контур) уходит в тайл

        private const float CenterOffset = 11f;    // от поверхности до центра хитбокса
        private const float MouthOffset = 8f;      // от центра до щели

        // Ритм
        private const float NoticeRange = 400f;
        private const int LoseTicks = 90;
        private const int PeekMinTicks = 30;
        private const int PeekRandomTicks = 40;
        private const int WindupTicks = 40;
        private const int FireTicks = 10;
        private const int ReloadTicks = 60;
        private const int CrookedReloadTicks = 110;
        private const int PriedTicks = 100;

        // Колония
        private const float ColonyRadius = 220f;
        private const int ColonyGapTicks = 20;     // после чужого выстрела — пауза перед своим замахом
        private const int ColonyExtraMin = 1;
        private const int ColonyExtraMax = 3;

        // Урон
        private const int ContactDamage = 14;
        private const int PlugDamage = 8;          // ваниль удваивает урон вражеских снарядов
        private const int PlugDamageExpert = 7;
        private const float ClosedDamage = 0.2f;
        private const float CrookedDamage = 0.5f;
        private const float PeekDamage = 0.5f;
        private const float PryRange = 96f;

        internal BState State
        {
            get => (BState)NPC.ai[0];
            private set => NPC.ai[0] = (float)value;
        }

        private ref float Timer => ref NPC.ai[1];
        private ref float Param => ref NPC.ai[2];     // приоткрыт — сколько ждать до замаха; поддели — длительность

        private Surface Side
        {
            get => (Surface)(int)NPC.ai[3];
            set => NPC.ai[3] = (float)value;
        }

        private Point _anchor;       // тайл, на котором сидит
        private bool _crooked;       // створка не сходится после «поддеть»
        private bool _member;        // только сервер: появился в чужой колонии, свою не заводит
        private bool _attachTried;   // только сервер
        private int _lostTicks;
        private BState _shownState;  // состояние прошлого тика на этой машине

        public override void SetStaticDefaults()
        {
            Main.npcFrameCount[Type] = FrameCount;
        }

        public override void SetDefaults()
        {
            NPC.width = 22;
            NPC.height = 22;
            NPC.damage = ContactDamage;
            NPC.defense = 6;
            NPC.lifeMax = 60;
            NPC.HitSound = null;           // звенит или чавкает — решает HitEffect
            NPC.DeathSound = SoundID.NPCDeath1;
            NPC.value = 60f;
            NPC.knockBackResist = 0f;
            NPC.aiStyle = -1;
            NPC.ai[3] = (float)Surface.None;

            SpawnModBiomes = [ModContent.GetInstance<NobodysShoreBiome>().Type];
        }

        public override void SetBestiary(BestiaryDatabase database, BestiaryEntry bestiaryEntry)
        {
            bestiaryEntry.Info.AddRange(
            [
                BestiaryDatabaseNPCsPopulator.CommonTags.SpawnConditions.Biomes.Ocean,
                new FlavorTextBestiaryInfoElement("Mods.SoADev.NPCs.BarnacleCannoneer.Bestiary")
            ]);
        }

        private const int MortarDropChance = 25;
        private const int ShellDropChance = 2;
        private const int ShellDropMin = 5;
        private const int ShellDropMax = 12;

        public override void ModifyNPCLoot(NPCLoot npcLoot)
        {
            npcLoot.Add(ItemDropRule.Common(ModContent.ItemType<LobbingMortar>(), MortarDropChance));
            npcLoot.Add(ItemDropRule.Common(ModContent.ItemType<LimeShell>(), ShellDropChance, ShellDropMin, ShellDropMax));
        }

        public override float SpawnChance(NPCSpawnInfo spawnInfo)
        {
            // Только в воде Ничьего берега; колония растёт сама, поэтому шанс скромный и с потолком числа
            if (!spawnInfo.Player.InModBiome<NobodysShoreBiome>() || !spawnInfo.Water)
                return 0f;
            if (NPC.CountNPCS(Type) >= 8)
                return 0f;
            return 0.12f;
        }

        public override void OnSpawn(IEntitySource source)
        {
            if (source is EntitySource_Parent { Entity: NPC parent } && parent.type == Type)
                _member = true;
        }

        public override void SendExtraAI(BinaryWriter writer)
        {
            writer.Write((short)_anchor.X);
            writer.Write((short)_anchor.Y);
            writer.Write(_crooked);
        }

        public override void ReceiveExtraAI(BinaryReader reader)
        {
            _anchor = new Point(reader.ReadInt16(), reader.ReadInt16());
            _crooked = reader.ReadBoolean();
        }

        private bool Server => Main.netMode != NetmodeID.MultiplayerClient;

        private static Vector2 NormalOf(Surface side) => side switch
        {
            Surface.Ceiling => new Vector2(0f, 1f),
            Surface.LeftWall => new Vector2(1f, 0f),
            Surface.RightWall => new Vector2(-1f, 0f),
            _ => new Vector2(0f, -1f)
        };

        private static Point TileNormal(Surface side) => side switch
        {
            Surface.Ceiling => new Point(0, 1),
            Surface.LeftWall => new Point(1, 0),
            Surface.RightWall => new Point(-1, 0),
            _ => new Point(0, -1)
        };

        private Vector2 Normal => NormalOf(Side == Surface.None ? Surface.Floor : Side);

        internal Vector2 Mouth => NPC.Center + Normal * MouthOffset;

        internal bool Open => State is BState.Windup or BState.Fire or BState.Reload;

        private void SetState(BState state, float param = 0f)
        {
            State = state;
            Timer = 0f;
            Param = param;
            NPC.netUpdate = true;
        }

        // ---------- поверхность ----------

        // Целый (не скошенный, не половинка) твёрдый блок, перед которым два свободных тайла
        private static bool Fits(int x, int y, Surface side)
        {
            if (!WorldGen.InWorld(x, y, 10) || !WorldGen.SolidTile(x, y))
                return false;
            Tile tile = Main.tile[x, y];
            if (tile.IsHalfBlock || tile.Slope != SlopeType.Solid)
                return false;
            Point n = TileNormal(side);
            for (int k = 1; k <= 2; k++)
            {
                if (WorldGen.SolidTile(x + n.X * k, y + n.Y * k))
                    return false;
            }
            return true;
        }

        private static Vector2 CenterOn(int x, int y, Surface side)
        {
            Vector2 n = NormalOf(side);
            return new Vector2(x * 16f + 8f, y * 16f + 8f) + n * (8f + CenterOffset);
        }

        private void SetAnchor(int x, int y, Surface side)
        {
            _anchor = new Point(x, y);
            _attachTried = true;
            Side = side;
            NPC.Center = CenterOn(x, y, side);
            NPC.velocity = Vector2.Zero;
            NPC.netUpdate = true;
        }

        // Ищет ближайшую подходящую поверхность вокруг; среди почти равных — случайную,
        // так колонии садятся и на стены, и на потолки обломков
        private bool Attach(int radius)
        {
            Point c = NPC.Center.ToTileCoordinates();
            float best = float.MaxValue;
            for (int x = c.X - radius; x <= c.X + radius; x++)
            {
                for (int y = c.Y - radius; y <= c.Y + radius; y++)
                {
                    for (int s = 0; s < 4; s++)
                    {
                        if (Fits(x, y, (Surface)s))
                            best = Math.Min(best, Vector2.Distance(CenterOn(x, y, (Surface)s), NPC.Center));
                    }
                }
            }
            if (best == float.MaxValue)
                return false;

            int picks = 0;
            Point pick = default;
            Surface pickSide = Surface.Floor;
            for (int x = c.X - radius; x <= c.X + radius; x++)
            {
                for (int y = c.Y - radius; y <= c.Y + radius; y++)
                {
                    for (int s = 0; s < 4; s++)
                    {
                        if (!Fits(x, y, (Surface)s) || Vector2.Distance(CenterOn(x, y, (Surface)s), NPC.Center) > best + 24f)
                            continue;
                        if (Main.rand.Next(++picks) == 0)
                        {
                            pick = new Point(x, y);
                            pickSide = (Surface)s;
                        }
                    }
                }
            }
            SetAnchor(pick.X, pick.Y, pickSide);
            return true;
        }

        // Соседи по той же поверхности: шаг 2 тайла вдоль, допускаем ступеньку на тайл
        private void SpawnColony()
        {
            int extra = Main.rand.Next(ColonyExtraMin, ColonyExtraMax + 1);
            Point n = TileNormal(Side);
            Point t = new(-n.Y, n.X);
            int dir = Main.rand.NextBool() ? 1 : -1;
            int spawned = 0;
            for (int k = 1; k <= 4 && spawned < extra; k++)
            {
                for (int pass = 0; pass < 2 && spawned < extra; pass++)
                {
                    int along = (pass == 0 ? dir : -dir) * k * 2;
                    for (int step = 0; step <= 2; step++)
                    {
                        int j = step == 0 ? 0 : step == 1 ? -1 : 1;
                        int x = _anchor.X + t.X * along + n.X * j;
                        int y = _anchor.Y + t.Y * along + n.Y * j;
                        if (!Fits(x, y, Side) || Occupied(CenterOn(x, y, Side)) || NobodysShoreWorldData.BelowPort(x, y))
                            continue;
                        Vector2 at = CenterOn(x, y, Side);
                        int index = NPC.NewNPC(NPC.GetSource_FromAI(), (int)at.X, (int)at.Y + NPC.height / 2, Type);
                        if (index < Main.maxNPCs && Main.npc[index].ModNPC is BarnacleCannoneer member)
                        {
                            member._member = true;
                            member.SetAnchor(x, y, Side);
                            member.SetState(BState.Closed);
                            spawned++;
                        }
                        break;
                    }
                }
            }
        }

        private bool Occupied(Vector2 center)
        {
            foreach (NPC other in Main.ActiveNPCs)
            {
                if (other.whoAmI != NPC.whoAmI && other.type == Type && Vector2.Distance(other.Center, center) < 26f)
                    return true;
            }
            return false;
        }

        private void Detach()
        {
            Side = Surface.None;
            NPC.noGravity = false;
            NPC.noTileCollide = false;
            SetState(BState.Loose);
        }

        // ---------- ИИ ----------

        public override void AI()
        {
            if (Server && !_attachTried)
            {
                _attachTried = true;
                if (Attach(4))
                {
                    if (!_member)
                        SpawnColony();
                }
                else
                {
                    Detach();
                }
            }

            NPC.TargetClosest(faceTarget: false);
            Player target = Main.player[NPC.target];
            bool sees = target.active && !target.dead && Vector2.Distance(target.Center, NPC.Center) < NoticeRange
                && Collision.CanHitLine(Mouth - new Vector2(2f), 4, 4, target.position, target.width, target.height);

            Timer++;
            bool entered = State != _shownState;
            _shownState = State;
            NPC.damage = State is BState.Peek or BState.Windup or BState.Fire or BState.Reload ? NPC.defDamage : 0;

            if (State == BState.Loose || Side == Surface.None)
            {
                UpdateLoose();
                return;
            }

            NPC.noGravity = true;
            NPC.noTileCollide = true;
            NPC.wet = Collision.WetCollision(NPC.position, NPC.width, NPC.height);   // без столкновений ваниль её не считает
            NPC.velocity = Vector2.Zero;
            if (Server && Timer % 20 == 0 && !WorldGen.SolidTile(_anchor.X, _anchor.Y))
            {
                Detach();
                return;
            }

            switch (State)
            {
                case BState.Closed:
                    if (Server && sees)
                        SetState(BState.Peek, PeekMinTicks + Main.rand.Next(PeekRandomTicks));
                    break;
                case BState.Peek:
                    UpdatePeek(target, sees);
                    break;
                case BState.Windup:
                    UpdateWindup(target);
                    break;
                case BState.Fire:
                    if (Timer == 1 && Main.netMode != NetmodeID.Server)
                        FireEffects();
                    if (Server && Timer >= FireTicks)
                        SetState(BState.Reload);
                    break;
                case BState.Reload:
                    if (Server && Timer >= (_crooked ? CrookedReloadTicks : ReloadTicks))
                    {
                        _crooked = false;
                        if (sees)
                            SetState(BState.Peek, PeekMinTicks + Main.rand.Next(PeekRandomTicks));
                        else
                            SetState(BState.Closed);
                    }
                    break;
                case BState.Pried:
                    // «Поддеть» приходит от сервера уже со вторым тиком: одного Timer == 1 клиенту мало
                    if ((entered || Timer == 1) && Main.netMode != NetmodeID.Server)
                        PryEffects();
                    if (Server && Timer >= Param)
                        SetState(BState.Closed);
                    break;
            }
        }

        private void UpdatePeek(Player target, bool sees)
        {
            _lostTicks = sees ? 0 : _lostTicks + 1;
            if (!Server)
                return;
            if (_lostTicks > LoseTicks)
            {
                SetState(BState.Closed);
                return;
            }
            if (sees && Timer >= Param && ColonyLetsFire())
                SetState(BState.Windup);
        }

        // Очередь в колонии: пока сосед замахивается или только что выстрелил — ждём
        private bool ColonyLetsFire()
        {
            foreach (NPC other in Main.ActiveNPCs)
            {
                if (other.whoAmI == NPC.whoAmI || other.type != Type || other.ModNPC is not BarnacleCannoneer b)
                    continue;
                if (Vector2.Distance(other.Center, NPC.Center) > ColonyRadius)
                    continue;
                if (b.State is BState.Windup or BState.Fire)
                    return false;
                if (b.State == BState.Reload && other.ai[1] < ColonyGapTicks)
                    return false;
            }
            return true;
        }

        private void UpdateWindup(Player target)
        {
            // Пузыри из щели — телеграф выстрела
            if (Main.netMode != NetmodeID.Server)
            {
                if (Timer == 1)
                    SoundEngine.PlaySound(SoundID.Item85 with { Pitch = -0.4f, Volume = 0.6f }, NPC.Center);
                if (Main.rand.NextBool(NPC.wet ? 2 : 4))
                {
                    Dust d = Dust.NewDustPerfect(Mouth, NPC.wet ? DustID.BreatheBubble : DustID.Water,
                        Normal.RotatedByRandom(0.6f) * Main.rand.NextFloat(0.6f, 1.6f), 0, default, Main.rand.NextFloat(0.8f, 1.1f));
                    d.noGravity = NPC.wet;
                }
            }

            if (!Server || Timer < WindupTicks)
                return;

            if (target.active && !target.dead)
            {
                Vector2 velocity = BarnaclePlug.Aim(Mouth, target.Center, Normal);
                int damage = NPC.GetAttackDamage_ForProjectiles(PlugDamage, PlugDamageExpert);
                Projectile.NewProjectile(NPC.GetSource_FromAI(), Mouth, velocity, ModContent.ProjectileType<BarnaclePlug>(),
                    damage, 1f, Main.myPlayer);
            }
            SetState(BState.Fire);
        }

        private void FireEffects()
        {
            SoundEngine.PlaySound(SoundID.Item17 with { Pitch = -0.5f }, NPC.Center);
            for (int i = 0; i < 6; i++)
            {
                Dust d = Dust.NewDustPerfect(Mouth, NPC.wet ? DustID.BreatheBubble : DustID.Smoke,
                    Normal.RotatedByRandom(0.7f) * Main.rand.NextFloat(1f, 2.5f), 80, default, Main.rand.NextFloat(0.8f, 1.2f));
                d.noGravity = true;
            }
        }

        private void PryEffects()
        {
            SoundEngine.PlaySound(SoundID.Shatter with { Pitch = 0.5f, Volume = 0.6f }, NPC.Center);
            for (int i = 0; i < 6; i++)
                Dust.NewDust(Mouth - new Vector2(6f), 12, 12, DustID.Pearlsand, Normal.X * 2f, Normal.Y * 2f);
        }

        private void UpdateLoose()
        {
            NPC.noGravity = false;
            NPC.noTileCollide = false;
            NPC.velocity.X *= 0.95f;
            if (Server && NPC.velocity.Y == 0f && NPC.collideY && Timer > 10)
            {
                if (Attach(2))
                    SetState(BState.Closed);
            }
        }

        // ---------- «поддеть» ----------

        public override void OnHitByItem(Player player, Item item, NPC.HitInfo hit, int damageDone)
        {
            if (item.CountsAsClass(DamageClass.Melee))
                TryPryFrom(player);
        }

        public override void OnHitByProjectile(Projectile projectile, NPC.HitInfo hit, int damageDone)
        {
            if (projectile.CountsAsClass(DamageClass.Melee) && projectile.owner >= 0 && projectile.owner < Main.maxPlayers)
                TryPryFrom(Main.player[projectile.owner]);
        }

        // Удар видит клиент того, кто бил: он и решает, вплотную ли, а сервер проверяет, раскрыт ли
        private void TryPryFrom(Player player)
        {
            if (player.whoAmI != Main.myPlayer || !Open || Vector2.Distance(player.Center, NPC.Center) > PryRange)
                return;
            if (Main.netMode == NetmodeID.MultiplayerClient)
            {
                ModPacket packet = Mod.GetPacket();
                packet.Write((byte)SoAPacketType.BarnaclePry);
                packet.Write((byte)NPC.whoAmI);
                packet.Send();
            }
            else
            {
                Pry();
            }
        }

        public static void ReceivePry(BinaryReader reader)
        {
            int index = reader.ReadByte();
            if (Main.netMode == NetmodeID.Server && index < Main.maxNPCs && Main.npc[index].active
                && Main.npc[index].ModNPC is BarnacleCannoneer barnacle)
            {
                barnacle.Pry();
            }
        }

        internal void Pry()
        {
            if (!Open)
                return;
            _crooked = true;
            SetState(BState.Pried, PriedTicks);
        }

        // Оглушение молотом — та же поза, что «поддеть»
        public bool TryEnterStun(int ticks)
        {
            if (Side == Surface.None)
                return false;
            _crooked = true;
            SetState(BState.Pried, ticks);
            return true;
        }

        public override void ModifyIncomingHit(ref NPC.HitModifiers modifiers)
        {
            float mult = State switch
            {
                BState.Closed or BState.Loose => _crooked ? CrookedDamage : ClosedDamage,
                BState.Peek => PeekDamage,
                _ => 1f
            };
            modifiers.FinalDamage *= mult;
            modifiers.Knockback *= 0f;
        }

        public override void HitEffect(NPC.HitInfo hit)
        {
            if (Main.netMode == NetmodeID.Server)
                return;

            bool shut = State is BState.Closed or BState.Loose or BState.Peek;
            if (NPC.life > 0)
            {
                if (shut)
                    SoundEngine.PlaySound(SoundID.Tink with { Pitch = _crooked ? -0.2f : 0.2f }, NPC.Center);
                else
                    SoundEngine.PlaySound(SoundID.NPCHit1 with { Pitch = 0.3f }, NPC.Center);
            }

            int count = NPC.life <= 0 ? 14 : 3;
            for (int i = 0; i < count; i++)
                Dust.NewDust(NPC.position, NPC.width, NPC.height, DustID.Pearlsand, hit.HitDirection, -1f);
            if (!shut || NPC.life <= 0)
            {
                for (int i = 0; i < (NPC.life <= 0 ? 6 : 2); i++)
                    Dust.NewDust(NPC.position, NPC.width, NPC.height, DustID.Blood, hit.HitDirection, -1f);
            }

            // Раковина раскалывается надвое, крышка отлетает — от той же точки и под тем же углом, что в PreDraw
            if (NPC.life <= 0)
            {
                bool onWall = Side != Surface.None;
                Vector2 at = onWall ? NPC.Center - Normal * CenterOffset : NPC.Bottom + new Vector2(0f, BaseInset);
                float rotation = onWall ? Normal.ToRotation() + MathHelper.PiOver2 : 0f;
                BodyGores.Burst(NPC, "BarnacleCannoneer", BodyGores.BarnacleCannoneer, at, new Vector2(14f, 32f - BaseInset), 28,
                    NPC.whoAmI % 2 != 0, hit, rotation);
            }
        }

        // ---------- отрисовка ----------

        public override void FindFrame(int frameHeight)
        {
            if (NPC.IsABestiaryIconDummy)
            {
                NPC.frameCounter++;
                NPC.frame.Y = (FramePeek + (int)(NPC.frameCounter / 12) % 2) * frameHeight;
                return;
            }
            int frame = State switch
            {
                BState.Peek => FramePeek + (int)(Timer / 12) % 2,
                BState.Windup => FrameWindup + (Timer > WindupTicks / 2 ? 1 : 0),
                BState.Fire => FrameFire,
                BState.Reload => FrameReload,
                BState.Pried => FramePried,
                _ => _crooked ? FrameCrooked : FrameClosed
            };
            NPC.frame.Y = frame * frameHeight;
        }

        public override bool PreDraw(SpriteBatch spriteBatch, Vector2 screenPos, Color drawColor)
        {
            Texture2D texture = TextureAssets.Npc[Type].Value;
            SpriteEffects flip = NPC.whoAmI % 2 == 0 ? SpriteEffects.None : SpriteEffects.FlipHorizontally;
            Vector2 origin = new(NPC.frame.Width / 2f, NPC.frame.Height - BaseInset);

            if (NPC.IsABestiaryIconDummy)
            {
                spriteBatch.Draw(texture, NPC.Center - screenPos + new Vector2(0f, 8f), NPC.frame, drawColor, 0f, origin, 1f, flip, 0f);
                return false;
            }

            Color color = NPC.GetAlpha(NPC.GetNPCColorTintedByBuffs(drawColor));
            Vector2 at;
            float rotation;
            if (Side == Surface.None)
            {
                at = NPC.Bottom + new Vector2(0f, BaseInset);
                rotation = 0f;
            }
            else
            {
                at = NPC.Center - Normal * CenterOffset;
                rotation = Normal.ToRotation() + MathHelper.PiOver2;
            }

            // Замах: раздувается толчками; поддели — дрожит
            Vector2 scale = Vector2.One;
            if (State == BState.Windup)
            {
                float t = Timer / WindupTicks;
                float pulse = 1f + t * 0.1f + (float)Math.Sin(Timer * 0.7f) * 0.03f * t;
                scale = new Vector2(pulse, 1f + (pulse - 1f) * 0.4f);   // пухнет вширь
            }
            if (State == BState.Pried)
                rotation += (float)Math.Sin(Timer * 0.9f) * 0.06f * Math.Max(0f, 1f - Timer / Math.Max(1f, Param));

            BuffedBody.Draw(spriteBatch, NPC, texture, (at - screenPos).Floor(), NPC.frame, color, rotation, origin, scale, flip);
            return false;
        }
    }
}
