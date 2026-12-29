using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ModLoader;
using ReLogic.Content;
using SoADev.Common.Graphics;
using SoADev.Content.NPCs.Bosses;

namespace SoADev.Content.Projectiles.VoidWandererFight
{
    // Добро из мешка. Мешок перевернули — падает к своду, как и все, и о блок разбивается: стены каюты и
    // хижины от него закрывают. На вознесении (ai[1] = 1) летит дугой на звёздный круг, и что будет дальше, видно по вещи:
    //   сундук и книги  — бьются, вверх летят осколки;
    //   часы и глобус   — катятся по кругу к игроку, пока не свалятся с края;
    //   фонарь и чайник — разбиваются и горят на месте FireTicks.
    // ai[0] — что это, ai[2] — босс. За собой тянет след, а пока оно за краем экрана, на краю мигает звезда: оттуда и прилетит
    public class TossedLuggage : ModProjectile
    {
        // Лист: сундук, часы на полуночи, фонарь, звёздный глобус, чайник, книги. Кайма — уже в спрайте
        private const int Cell = 34, BigCell = 72;       // на вознесении вещи вдвое крупнее — AscentLuggage.png
        internal const int Kinds = 6;
        private static readonly int[] Order = { 0, 1, 2, 5, 3, 4 };       // по кругу: бьётся, катится, горит

        private enum Fate { Break, Roll, Burn }
        private enum Phase { Flies, Rolls, Burns, Falls }

        private const float Pull = 0.22f, MaxSpeed = 10.5f;
        internal const float DropPull = 0.34f;
        internal const float FloorGap = 52f;            // середина лежащей вещи выше круга на столько, px
        private const int SafeTicks = 6;
        private const int Tail = 8;

        private const float RollSpeed = 8.5f, RollSpeedUp = 0.22f;
        private const int FireTicks = 104, FireLit = 10, FireGone = 18;
        private const float FireWide = 132f, FireHigh = 150f;

        private const float BigRadius = 54f;
        private const int BigHit = 66;
        private static Asset<Texture2D> _big;

        private static readonly Color Rim = new(159, 226, 255), Warm = new(255, 170, 84);

        private int Kind => (int)Projectile.ai[0] % Kinds;
        private Fate End => Kind switch { 0 or 5 => Fate.Break, 1 or 3 => Fate.Roll, _ => Fate.Burn };
        private bool Dropped => Projectile.ai[1] == 1f;
        private ref float Age => ref Projectile.localAI[0];
        private ref float Landed => ref Projectile.localAI[2];      // тики с удара о круг
        private Phase Now
        {
            get => (Phase)Projectile.localAI[1];
            set => Projectile.localAI[1] = (float)value;
        }

        // Вещи одного броска кончают по-разному
        internal static int Mix(int pick, int i) => Order[(pick + i) % Kinds];

        public override string Texture => "SoADev/Content/Projectiles/VoidWanderer/WandererLuggage";     // 1 арт-пиксель = 1 пиксель файла

        public override void SetStaticDefaults()
        {
            if (!Main.dedServ)
                _big = ModContent.Request<Texture2D>("SoADev/Content/Projectiles/VoidWanderer/AscentLuggage");
            ProjectileID.Sets.TrailCacheLength[Type] = Tail;
            ProjectileID.Sets.TrailingMode[Type] = 0;
        }

        public override void SetDefaults()
        {
            Projectile.width = 30;
            Projectile.height = 30;
            Projectile.hostile = true;
            Projectile.tileCollide = false;
            Projectile.timeLeft = 320;
        }

        public override void AI()
        {
            Age++;
            if (Dropped)
            {
                if (VoidWanderer.Of(Projectile.ai[2]) is not { OnAscent: true } boss)
                {
                    Projectile.Kill();
                    return;
                }
                if (Age == 1f)
                    Projectile.Resize(BigHit, BigHit);
                Drop(boss);
            }
            else
            {
                Projectile.tileCollide = Age > SafeTicks;
                Projectile.velocity.Y = MathHelper.Max(Projectile.velocity.Y - Pull, -MaxSpeed);
                Projectile.rotation += 0.03f + Projectile.velocity.X * 0.06f;
            }
            Lighting.AddLight(Projectile.Center, Dropped ? new Vector3(0.5f, 0.32f, 0.16f) : new Vector3(0.2f, 0.28f, 0.36f));
            if (Main.rand.NextBool(3) && !Main.dedServ && Now != Phase.Burns)
                VoidWanderer.Spark(Projectile.Center, -Projectile.velocity * 0.1f, 0.9f);
        }

        // --- На звёздном круге ---

        private static float FloorOf(VoidWanderer boss) => boss.SceneAt.Y - FloorGap;
        private static bool OverDisc(VoidWanderer boss, float x) => MathF.Abs(x - boss.SceneAt.X) < VoidWanderer.DiscHalf - 8f;

        private void Drop(VoidWanderer boss)
        {
            if (Now is Phase.Flies or Phase.Falls)
            {
                Projectile.velocity.Y += DropPull;
                Projectile.position.Y -= boss.SceneSpeed;       // летит вместе с кругом
                Projectile.rotation += 0.02f + Projectile.velocity.X * 0.014f;
                if (Now == Phase.Falls)
                    Projectile.hostile = false;
                else if (Projectile.velocity.Y > 0f && Projectile.Center.Y + Projectile.velocity.Y >= FloorOf(boss))
                    Land(boss);
                return;
            }
            Landed++;
            float x = Projectile.Center.X;
            if (Now == Phase.Rolls)
            {
                Player target = boss.Target;
                if (Landed == 1f)
                    Projectile.direction = target.Center.X < x ? -1 : 1;
                Projectile.velocity = new Vector2(MathHelper.Clamp(Projectile.velocity.X + Projectile.direction * RollSpeedUp, -RollSpeed, RollSpeed), 0f);
                Projectile.Center = new Vector2(x, FloorOf(boss) - 14f * MathF.Abs(MathF.Sin(Landed * 0.2f)) * MathF.Exp(-Landed * 0.04f));
                Projectile.rotation += Projectile.velocity.X / BigRadius;
                if (!Main.dedServ && Landed % 3f == 0f)
                    VoidWanderer.Spark(Projectile.Center + new Vector2(0f, FloorGap - 4f), new Vector2(-Projectile.velocity.X * 0.4f, -1.5f), 1.1f);
                if (!OverDisc(boss, x))
                {
                    Now = Phase.Falls;
                    Projectile.timeLeft = Math.Min(Projectile.timeLeft, 60);
                }
                return;
            }
            Projectile.velocity = Vector2.Zero;
            Projectile.Center = new Vector2(x, FloorOf(boss));
            Projectile.hostile = Landed > FireLit && Landed < FireTicks - FireGone;
            if (!Main.dedServ && Landed < FireTicks - FireGone && Main.rand.NextBool(2))
                Dust.NewDustPerfect(Projectile.Center + new Vector2(Main.rand.NextFloat(-FireWide, FireWide) / 2f, FloorGap - 6f), DustID.GoldCoin, new Vector2(0f, -Main.rand.NextFloat(2f, 7f)), 0, default, 1.2f).noGravity = true;
            if (Landed >= FireTicks)
                Projectile.active = false;
        }

        private void Land(VoidWanderer boss)
        {
            float x = Projectile.Center.X + Projectile.velocity.X;
            if (!OverDisc(boss, x))
            {
                Now = Phase.Falls;
                return;
            }
            if (!Main.dedServ)
            {
                SoundEngine.PlaySound(SoundID.Dig with { Volume = 0.8f, Pitch = 0.1f, MaxInstances = 4 }, Projectile.Center);
                for (int i = 0; i < 12; i++)
                    VoidWanderer.Spark(new Vector2(x, boss.SceneAt.Y - 4f), new Vector2(Main.rand.NextFloat(-6f, 6f), -Main.rand.NextFloat(1f, 6f)), 1.3f);
            }
            boss.Hit(x - boss.SceneAt.X, End == Fate.Break ? 5 : 0, crest: false, End == Fate.Burn ? 130f : End == Fate.Break ? 120f : 84f);
            switch (End)
            {
                case Fate.Break:
                    if (!Main.dedServ)
                        SoundEngine.PlaySound(SoundID.Item27 with { Volume = 0.8f, Pitch = -0.1f, MaxInstances = 4 }, Projectile.Center);
                    Projectile.Kill();
                    break;
                case Fate.Roll:
                    Now = Phase.Rolls;
                    Projectile.velocity.X *= 0.3f;
                    break;
                default:
                    Now = Phase.Burns;
                    Projectile.Center = new Vector2(x, FloorOf(boss));
                    Projectile.timeLeft = FireTicks + 4;
                    if (!Main.dedServ)
                        SoundEngine.PlaySound(SoundID.DD2_BetsyFireballImpact with { Volume = 0.7f, Pitch = 0.2f, MaxInstances = 4 }, Projectile.Center);
                    break;
            }
        }

        // Огонь шире самой вещи
        public override bool? Colliding(Rectangle projHitbox, Rectangle targetHitbox)
            => Dropped && Now == Phase.Burns
                ? targetHitbox.Intersects(new Rectangle((int)(Projectile.Center.X - FireWide * 0.42f), (int)(Projectile.Center.Y + FloorGap - FireHigh * 0.72f), (int)(FireWide * 0.84f), (int)(FireHigh * 0.72f)))
                : null;

        public override void OnKill(int timeLeft)
        {
            if (Main.dedServ)
                return;
            SoundEngine.PlaySound(SoundID.Dig with { Volume = 0.5f, MaxInstances = 4 }, Projectile.Center);
            for (int i = 0; i < 9; i++)
                Dust.NewDustPerfect(Projectile.Center, Kind switch { 0 => DustID.WoodFurniture, 5 => DustID.Cloud, 3 => DustID.Glass, _ => DustID.GoldCoin }, Main.rand.NextVector2Circular(3f, 3f), 0, default, 1.1f);
        }

        // --- Рисунок ---

        public override bool PreDraw(ref Color lightColor)
        {
            Vector2 at = Projectile.Center - Main.screenPosition;
            SpriteBatch sb = Main.spriteBatch;
            VoidWanderer boss = Dropped ? VoidWanderer.Of(Projectile.ai[2]) : null;

            SoAVfx.BeginPixelDeferred(sb);
            if (boss != null && Now == Phase.Burns)
            {
                DrawFire(sb, boss);
                SoAVfx.EndPixelBatch(sb);
                return false;
            }
            if (boss != null)
                DrawHeat(sb);
            for (int i = Tail - 1; i > 0 && boss == null; i--)
            {
                if (Projectile.oldPos[i] == Vector2.Zero)
                    continue;
                float left = 1f - i / (float)Tail;
                Vector2 a = Projectile.oldPos[i] + Projectile.Size / 2f, b = Projectile.oldPos[i - 1] + Projectile.Size / 2f;
                int size = 2 + (int)(left * 5f) * 2;
                Color tint = VoidWanderer.IrisColor(Kind * 0.2f + i * 0.04f);
                for (int k = 0; k < 2; k++)
                    VoidWanderer.Pixels(sb, VoidWanderer.Snap(Vector2.Lerp(a, b, k / 2f)) - new Vector2(size / 2 / 2 * 2), size, size, tint * (left * 0.5f));
            }
            DrawWarning(sb);
            if (boss != null)
                DrawLanding(sb, boss);
            SoAVfx.EndPixelBatch(sb);

            float turn = Projectile.rotation;
            Texture2D sheet = TextureAssets.Projectile[Type].Value;
            int cell = Cell;
            if (Dropped && _big is { IsLoaded: true })
                (sheet, cell) = (_big.Value, BigCell);
            var source = new Rectangle(Kind * cell, 0, cell, cell);
            sb.Draw(sheet, at, source, Color.Lerp(lightColor, Color.White, Dropped ? 0.9f : 0.6f), turn, new Vector2(cell) / 2f, 2f, SpriteEffects.None, 0f);
            // блик раз в полсекунды
            float glint = (Age + Projectile.whoAmI * 7f) % 32f;
            if (glint < 8f)
            {
                SoAVfx.BeginPixelDeferred(sb);
                VoidWanderer.DrawStar(sb, VoidWanderer.Snap(Projectile.Center + new Vector2(-12f, -12f)), 2, false, 1f, 0.5f * MathF.Sin(glint / 8f * MathHelper.Pi), 1f);
                SoAVfx.EndPixelBatch(sb);
            }
            return false;
        }

        private void DrawFire(SpriteBatch sb, VoidWanderer boss)
        {
            float heat = MathHelper.Min(Landed / FireLit, MathHelper.Clamp((FireTicks - Landed) / FireGone, 0f, 1f));
            AscentBlaze.Fire(sb, () => AscentBlaze.Hearth(sb, new Vector2(Projectile.Center.X, boss.SceneAt.Y), FireWide / 2f, FireHigh, heat, Projectile.identity * 0.37f % 1f));
        }

        // Раскалена полётом: хвост тем длиннее, чем быстрее летит; у катящейся он стелется по кругу
        private void DrawHeat(SpriteBatch sb)
        {
            float fast = Projectile.velocity.Length();
            if (fast < 0.5f || Now == Phase.Falls)
                return;
            bool rolls = Now == Phase.Rolls;
            Vector2 way = Projectile.velocity / fast, head = Projectile.Center + (rolls ? new Vector2(way.X * 26f, 24f) : way * 26f);
            AscentBlaze.Fire(sb, () => AscentBlaze.Tail(sb, head, way, rolls ? 50f + fast * 13f : 60f + fast * 10f, rolls ? 34f : 52f, MathHelper.Clamp(Age / 6f, 0f, 1f), Projectile.identity * 0.37f % 1f));
        }

        // Метка на круге: где упадёт по нынешней скорости
        private void DrawLanding(SpriteBatch sb, VoidWanderer boss)
        {
            if (Now != Phase.Flies)
                return;
            float down = FloorOf(boss) - Projectile.Center.Y, start = Projectile.velocity.Y + DropPull / 2f, under = start * start + 2f * DropPull * down;
            if (under < 0f)
                return;
            float left = (MathF.Sqrt(under) - start) / DropPull, x = Projectile.Center.X + Projectile.velocity.X * left;
            if (left > 0f && OverDisc(boss, x))
                VoidWanderer.DrawMark(sb, new Vector2(x, boss.SceneAt.Y), End == Fate.Burn ? FireWide / 2f : 62f, Age / (Age + left), MathHelper.Clamp(Age / 8f, 0f, 1f));
        }

        // Ещё за краем экрана: звезда на этом краю, ровно там, где вылетит
        private void DrawWarning(SpriteBatch sb)
        {
            Vector2 size = new Vector2(Main.screenWidth, Main.screenHeight) / Main.GameViewMatrix.Zoom;
            Vector2 corner = Main.screenPosition + (new Vector2(Main.screenWidth, Main.screenHeight) - size) / 2f;
            float bottom = corner.Y + size.Y;
            bool below = Projectile.Center.Y > bottom + 6f, above = Projectile.Center.Y < corner.Y - 6f;
            if (!below && !above || Now == Phase.Falls)
                return;
            float blink = 0.5f + 0.5f * MathF.Sin(Age * 0.6f);
            Vector2 at = VoidWanderer.Snap(new Vector2(Projectile.Center.X, below ? bottom - 16f : corner.Y + 16f));
            VoidWanderer.DrawStar(sb, at, 4, true, blink, 0.5f * blink, 1f);
            for (int i = 1; i <= 3; i++)
                VoidWanderer.Pixels(sb, at + new Vector2(-i * 4f, (below ? -14f : 14f) + (below ? i : -i) * 4f), i * 8 + 2, 2, Rim * (0.5f * blink));
        }
    }
}
