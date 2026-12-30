using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.DataStructures;
using Terraria.GameContent;
using Terraria.GameContent.Bestiary;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Systems.Tide;
using SoADev.Content.Biomes;
using SoADev.Content.Buffs;
using SoADev.Content.Tiles.Nature;

namespace SoADev.Content.NPCs.Critters
{
    // Рак-отшельник с Ничьего берега: ковыляет по песку, от шагов прячется в раковину и потом
    // осторожно выглядывает. Раковин три — круглая «луна», «волчок» с острой верхушкой и колючая,
    // а изредка вместо раковины бутылка.
    // Лист 152x160, кадр 38x32: колонки — дома (луна, волчок, колючая, бутылка), строки — стоит, шаг, шаг, выглядывает, спрятан
    public class HermitCrab : ModNPC, IDrawsOwnBody
    {
        private enum Mood { Rest, Walk, Hide }

        private const int ShellCount = 4, FrameCount = 5;
        private const int BottleShell = 3, BottleChance = 15;  // бутылка — 1 из 15
        private const int FrameWidth = 38, FrameHeight = 32;
        private const int MaxNearby = 4;
        private const float WalkSpeed = 0.45f;
        private const float ScareRadius = 120f;        // шагающий игрок ближе — прячется
        private const float ScareRadiusStill = 44f;    // стоящего подпускает почти вплотную
        private const float StillSpeed = 0.6f;
        private const int HideTicks = 150, PeekTicks = 55;
        private const int ShellDefense = 30;
        private const float NearBeachTiles = 60f;       // игрок по высоте у пляжа, а не в глубине
        private const float ScreenTiles = 64f, MaxSpawnTiles = 110f, DigOutTiles = 14f;
        private const int RiseTicks = 48;               // выкапывается из песка

        private Mood State { get => (Mood)NPC.ai[0]; set => NPC.ai[0] = (float)value; }
        private ref float Timer => ref NPC.ai[1];
        private ref float Rise => ref NPC.ai[3];        // ещё в песке: тиков до поверхности
        private int Shell => (int)NPC.ai[2] % ShellCount;

        public override void SetStaticDefaults()
        {
            Main.npcFrameCount[Type] = FrameCount;
            Main.npcCatchable[Type] = true;
            NPCID.Sets.CountsAsCritter[Type] = true;
        }

        public override void SetDefaults()
        {
            NPC.width = 22;
            NPC.height = 18;
            NPC.damage = 0;
            NPC.lifeMax = 5;
            NPC.aiStyle = -1;
            NPC.knockBackResist = 0.6f;
            NPC.HitSound = SoundID.NPCHit38;
            NPC.DeathSound = SoundID.NPCDeath1;
            NPC.npcSlots = 0.25f;
            NPC.catchItem = ModContent.ItemType<HermitCrabItem>();
            SpawnModBiomes = [ModContent.GetInstance<NobodysShoreBiome>().Type];
        }

        public override void SetBestiary(BestiaryDatabase database, BestiaryEntry bestiaryEntry)
        {
            bestiaryEntry.Info.AddRange(
            [
                BestiaryDatabaseNPCsPopulator.CommonTags.SpawnConditions.Biomes.Ocean,
                new FlavorTextBestiaryInfoElement("Mods.SoADev.NPCs.HermitCrab.Bestiary")
            ]);
        }

        public override float SpawnChance(NPCSpawnInfo spawnInfo)
        {
            if (spawnInfo.Water || !spawnInfo.Player.InModBiome<NobodysShoreBiome>() || NPC.CountNPCS(Type) >= MaxNearby)
                return 0f;
            // Без обмеров биома (берег, построенный руками) — только прямо на приливном песке
            if (!NobodysShoreWorldData.HasBounds)
                return spawnInfo.SpawnTileType == ModContent.TileType<Tidesand_tile>() ? 0.3f : 0f;
            return Math.Abs(spawnInfo.Player.Center.Y / 16f - NobodysShoreWorldData.WaterTopY) < NearBeachTiles ? 0.3f : 0f;
        }

        // Движок ставит зверей за краем кадра, а пляж узкий: там уже море или джунгли. Поэтому место
        // ищем сами — сухой песок вне кадра, а если весь пляж на виду, рак выкапывается из песка
        public override int SpawnNPC(int tileX, int tileY)
        {
            if (!NobodysShoreWorldData.HasBounds)
                return NPC.NewNPC(null, tileX * 16 + 8, tileY * 16, Type);

            var hidden = new List<(int X, int Y)>();
            var inView = new List<(int X, int Y)>();
            foreach ((int X, int Y) place in TideFlotsam.DrySand(out _))
            {
                float distance = NearestPlayerTiles(place.X, place.Y);
                if (distance is > ScreenTiles and < MaxSpawnTiles)
                    hidden.Add(place);
                else if (distance is > DigOutTiles and <= ScreenTiles)
                    inView.Add(place);
            }

            bool digOut = hidden.Count == 0;
            List<(int X, int Y)> places = digOut ? inView : hidden;
            if (places.Count == 0)
                return Main.maxNPCs;
            (int x, int y) = Main.rand.Next(places);
            return NPC.NewNPC(null, x * 16 + 8, y * 16, Type, ai3: digOut ? RiseTicks : 0f);
        }

        private static float NearestPlayerTiles(int tileX, int tileY)
        {
            float nearest = float.MaxValue;
            foreach (Player player in Main.ActivePlayers)
                nearest = Math.Min(nearest, Math.Abs(player.Center.X / 16f - tileX) + Math.Max(0f, Math.Abs(player.Center.Y / 16f - tileY) - ScreenTiles / 2f));
            return nearest;
        }

        public override void OnSpawn(IEntitySource source)
        {
            NPC.ai[2] = Main.rand.NextBool(BottleChance) ? BottleShell : Main.rand.Next(BottleShell);
            NPC.direction = Main.rand.NextBool() ? 1 : -1;
            if (Rise > 0f)
                Enter(Mood.Hide, PeekTicks + 30);       // выкопался — посидел, выглянул и пошёл
            else
                Enter(Mood.Rest, 60);
        }

        private void Enter(Mood mood, int ticks)
        {
            State = mood;
            Timer = ticks;
            NPC.netUpdate = true;
        }

        public override void AI()
        {
            if (Rise > 0f)
            {
                Rise--;
                NPC.velocity.X = 0f;
                NPC.spriteDirection = NPC.direction;
                if (!Main.dedServ && Rise % 5 == 0)
                {
                    Dust dust = Dust.NewDustDirect(new Vector2(NPC.position.X, NPC.Bottom.Y - 4f), NPC.width, 4, ModContent.GetInstance<Tidesand_tile>().DustType);
                    dust.velocity = new Vector2(Main.rand.NextFloat(-1f, 1f), Main.rand.NextFloat(-1.8f, -0.6f));
                }
                return;
            }

            if (Frightened())
            {
                if (State != Mood.Hide)
                {
                    Enter(Mood.Hide, HideTicks);
                    // Щёлк раковиной о песок: тихо, как ванильные криттеры
                    SoundEngine.PlaySound(SoundID.Tink with { Volume = 0.25f, Pitch = Shell == BottleShell ? 0.6f : -0.3f, PitchVariance = 0.15f, MaxInstances = 3 }, NPC.Bottom);
                }
                else if (Timer < HideTicks - 1)
                    Timer = HideTicks;      // пока топчутся рядом — не вылезает
            }

            NPC.defense = State == Mood.Hide ? ShellDefense : 0;
            float want = State == Mood.Walk ? NPC.direction * WalkSpeed : 0f;
            NPC.velocity.X = MathHelper.Lerp(NPC.velocity.X, want, 0.2f);

            if (State == Mood.Walk)
            {
                Collision.StepUp(ref NPC.position, ref NPC.velocity, NPC.width, NPC.height, ref NPC.stepSpeed, ref NPC.gfxOffY);
                if (NPC.collideX)
                {
                    NPC.direction = -NPC.direction;
                    NPC.velocity.X = NPC.direction * WalkSpeed;
                }
            }
            NPC.spriteDirection = NPC.direction;

            if (--Timer > 0 || Main.netMode == NetmodeID.MultiplayerClient)
                return;

            if (State == Mood.Rest)
            {
                if (Main.rand.NextBool(3))
                    NPC.direction = -NPC.direction;
                Enter(Mood.Walk, Main.rand.Next(70, 220));
            }
            else
                Enter(Mood.Rest, Main.rand.Next(40, 160));
        }

        private bool Frightened()
        {
            foreach (Player player in Main.ActivePlayers)
            {
                if (player.dead)
                    continue;
                float reach = player.velocity.Length() > StillSpeed ? ScareRadius : ScareRadiusStill;
                if (Vector2.DistanceSquared(player.Center, NPC.Center) < reach * reach)
                    return true;
            }
            return false;
        }

        public override void FindFrame(int frameHeight)
        {
            int frame = 0;
            if (State == Mood.Hide && !NPC.IsABestiaryIconDummy)
                frame = Timer < PeekTicks ? 3 : 4;
            else if (State == Mood.Walk || NPC.IsABestiaryIconDummy)
            {
                NPC.frameCounter++;
                frame = 1 + (int)(NPC.frameCounter / 9) % 2;
            }
            NPC.frame = new Rectangle(Shell * FrameWidth, frame * FrameHeight, FrameWidth, FrameHeight);
        }

        public override bool PreDraw(SpriteBatch spriteBatch, Vector2 screenPos, Color drawColor)
        {
            // Ванильная отрисовка центрирует по ширине всего листа, а у нас в нём колонки
            Vector2 feet = new(NPC.Center.X, NPC.Bottom.Y + NPC.gfxOffY + 2f);
            // Пока выкапывается, низ кадра срезан песком — шагом в 2 px
            Rectangle source = NPC.frame;
            source.Height -= (int)(FrameHeight * Rise / RiseTicks / 2f) * 2;
            BuffedBody.Draw(spriteBatch, NPC, TextureAssets.Npc[Type].Value, feet - screenPos, source, NPC.GetAlpha(drawColor), NPC.rotation,
                new Vector2(FrameWidth / 2f, source.Height), new Vector2(NPC.scale),
                NPC.spriteDirection == 1 ? SpriteEffects.FlipHorizontally : SpriteEffects.None);
            return false;
        }

        public override void HitEffect(NPC.HitInfo hit)
        {
            if (Main.dedServ || NPC.life > 0)
                return;
            for (int i = 0; i < 10; i++)
                Dust.NewDust(NPC.position, NPC.width, NPC.height, i < 5 ? DustID.Pearlsand : DustID.Blood, hit.HitDirection, -1f);
        }
    }
}
