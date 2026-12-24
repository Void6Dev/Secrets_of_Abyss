using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using SoA.Common.Graphics;
using SoA.Common.Utils;

namespace SoA.Content.Items.Accessories
{
    // Всё, что вылетает из рулетки: монеты, карты, искры, осколки колеса и туз, который бьёт врага на крите.
    // Своя система, а не пыль: пыль вместе с миром стоит на паузе. Тикает из UpdateUI, рисуется слоем рулетки.
    // Положение — «мир на экране» плюс Main.screenPosition, поэтому камера частицы не тащит
    public static class GloveParticles
    {
        private enum Kind : byte { Coin, Card, Spark, Shard, Suit, CritCard }

        private struct Particle
        {
            public Kind Kind;
            public Vector2 Position;
            public Vector2 Velocity;
            public Vector2 Target;    // осколок: центр в колесе (арт-px); туз: откуда летит
            public int Age;
            public int Life;
            public int Variant;       // масть, номер осколка или палитра искры
            public int Spin;
            public float Turn;        // осколок: угол и его скорость
            public float TurnSpeed;
            public float Rotor;
            public int Npc;
        }

        private const int MaxParticles = 420;
        private const float CoinGravity = 0.26f;
        private const int CoinLife = 110;
        private const int ShardLife = 70;
        private const int ShardPieces = GloveRoulette.Sectors * 2;
        private const int CritFlight = 8;
        private const int SuitLife = 14;
        private static readonly int[] CardFlip = { 0, 1, 2, 3, 4, 3, 2, 1 };

        // Искры остывают: белая, жёлтая, рыжая, тёмная
        private static readonly Color[][] SparkRamps =
        {
            new Color[] { new(255, 250, 226), new(255, 217, 122), new(240, 150, 48), new(122, 51, 24) },   // золото
            new Color[] { new(255, 214, 190), new(247, 100, 84), new(189, 34, 52), new(80, 10, 30) },      // рубин
            new Color[] { new(214, 206, 226), new(140, 130, 160), new(90, 82, 110), new(44, 40, 62) },     // пепел
        };

        public const int Gold = 0;
        public const int Ruby = 1;
        public const int Ash = 2;

        private static readonly List<Particle> Active = new();

        public static bool Any => Active.Count > 0;
        internal static void Clear() => Active.Clear();

        private static void Add(Particle particle)
        {
            if (Active.Count < MaxParticles && !Main.dedServ)
                Active.Add(particle);
        }

        // Точка на колесе: угол и радиус в px колеса
        private static Vector2 OnWheel(Player player, float angle, float radius)
            => GloveView.WheelCenter(player) + Main.screenPosition + angle.ToRotationVector2() * radius * GloveView.Fit;

        // ---------- что откуда летит ----------

        public static void Coin(Vector2 at, Vector2 velocity)
            => Add(new Particle { Kind = Kind.Coin, Position = at, Velocity = velocity, Life = CoinLife, Spin = Main.rand.Next(64) });

        public static void Card(Vector2 at, Vector2 velocity, int suit)
            => Add(new Particle { Kind = Kind.Card, Position = at, Velocity = velocity, Life = CoinLife, Spin = Main.rand.Next(64), Variant = suit });

        public static void Sparks(Vector2 at, Vector2 direction, int count, float speed, int ramp, float spread = 0.5f)
        {
            for (int i = 0; i < count; i++)
            {
                Vector2 velocity = direction.RotatedByRandom(spread) * speed * Main.rand.NextFloat(0.35f, 1.15f);
                Add(new Particle { Kind = Kind.Spark, Position = at, Velocity = velocity, Life = Main.rand.Next(12, 26), Variant = ramp });
            }
        }

        // Шарик бьётся о ромб или о лунку: сноп назад и наружу
        public static void BallHit(Player player, GloveRoulette wheel, bool pocket)
        {
            Vector2 outward = wheel.BallAngle.ToRotationVector2();
            Vector2 along = outward.RotatedBy(MathHelper.PiOver2 * Math.Sign(wheel.BallSpeed));
            Vector2 at = OnWheel(player, wheel.BallAngle, wheel.BallRadius);
            Sparks(at, along * 0.6f + outward * (pocket ? 0.9f : 0.5f), pocket ? 9 : 5, pocket ? 4.2f : 3f, Gold, 0.9f);
        }

        // Обод сомкнулся внизу; фишка легла на цифру
        public static void RimClosed(Player player)
        {
            Vector2 at = OnWheel(player, MathHelper.PiOver2, GloveRoulette.LampRadius);
            Sparks(at, Vector2.UnitY, 12, 4f, Gold, 1.3f);
        }

        public static void ChipLanded(Player player, GloveRoulette wheel)
        {
            Vector2 at = OnWheel(player, wheel.SectorCenter(wheel.Bet), GloveRoulette.NumberRadius);
            Sparks(at, -Vector2.UnitY, 8, 2.6f, Ruby, 3.1f);
        }

        // Выигрыш сыплется из выпавшей лунки: чем ближе к ставке, тем больше
        public static void Payout(Player player, GloveRoulette wheel)
        {
            float angle = wheel.SectorCenter(wheel.Result);
            Vector2 from = OnWheel(player, angle, GloveRoulette.PocketRadius);
            int coins = wheel.Distance switch { 0 => 40, 1 => 20, 2 => 12, 3 => 6, _ => 0 };
            for (int i = 0; i < coins; i++)
                Coin(from, new Vector2(Main.rand.NextFloat(-4.5f, 4.5f), Main.rand.NextFloat(-8f, -2.5f)));

            if (wheel.Distance <= 3)
                Sparks(from, angle.ToRotationVector2(), 26 - wheel.Distance * 5, 7f, Gold, 0.7f);
            else
                Sparks(from, angle.ToRotationVector2(), wheel.Lost ? 26 : 10, wheel.Lost ? 6f : 2.5f, wheel.Lost ? Ruby : Ash, 2.6f);

            if (wheel.Distance != 0)
                return;
            // Джекпот: колода веером во все стороны
            for (int i = 0; i < 20; i++)
            {
                float away = MathHelper.TwoPi * i / 20f;
                Card(OnWheel(player, away, GloveRoulette.HubRadius), away.ToRotationVector2() * Main.rand.NextFloat(6f, 9f) - Vector2.UnitY * 2f, i % 4);
            }
        }

        // Пока идёт джекпот, монеты и карты бьют со всего колеса
        private static void Fountain(Player player, GloveRoulette wheel)
        {
            if (wheel.Stage != GloveStage.Reveal || wheel.Distance != 0 || wheel.SinceBurst <= 0f || wheel.Timer > wheel.RevealTicks - 24f)
                return;
            for (int i = 0; i < 2; i++)
            {
                float angle = Main.rand.NextFloat(MathHelper.TwoPi);
                Vector2 outward = angle.ToRotationVector2();
                Vector2 velocity = outward * Main.rand.NextFloat(2f, 5f) - Vector2.UnitY * Main.rand.NextFloat(2f, 5f);
                Vector2 from = OnWheel(player, angle, GloveRoulette.LampRadius);
                if (Main.rand.NextBool(5))
                    Card(from, velocity, Main.rand.Next(4));
                else
                    Coin(from, velocity);
            }
        }

        // Колесо разваливается по трещинам: внутренние куски медленнее, внешние летят дальше
        public static void Shatter(Player player, GloveRoulette wheel)
        {
            Vector2 center = GloveView.WheelCenter(player) + Main.screenPosition;
            for (int i = 0; i < ShardPieces; i++)
            {
                bool outer = i >= GloveRoulette.Sectors;
                float angle = wheel.SectorCenter(i % GloveRoulette.Sectors);
                float radius = outer ? 188f : 106f;
                Vector2 outward = angle.ToRotationVector2();
                Vector2 velocity = outward * Main.rand.NextFloat(2.2f, 4.2f) * (outer ? 1.25f : 0.8f) - Vector2.UnitY * Main.rand.NextFloat(1f, 3.4f);
                Add(new Particle
                {
                    Kind = Kind.Shard, Position = center + outward * radius * GloveView.Fit, Velocity = velocity, Target = outward * radius / 2f,
                    Life = ShardLife + Main.rand.Next(-8, 9), Variant = i, Rotor = wheel.Rotor,
                    TurnSpeed = Main.rand.NextFloat(0.02f, 0.075f) * Main.rand.NextBool().ToDirectionInt(),
                });
                Sparks(center + outward * radius * GloveView.Fit, outward, outer ? 2 : 3, 6f, Main.rand.NextBool(3) ? Gold : Ruby, 0.8f);
            }
        }

        // Выпавший сектор выгорел: пепел и тлеющие крошки
        public static void SectorBurned(Player player, GloveRoulette wheel)
        {
            float angle = wheel.SectorCenter(wheel.Result);
            Vector2 at = OnWheel(player, angle, (GloveRoulette.NumberRadius + GloveRoulette.PocketRadius) / 2f);
            Sparks(at, -Vector2.UnitY, 14, 2.6f, Ash, 1.6f);
            Sparks(at, angle.ToRotationVector2(), 8, 3f, Ruby, 1.2f);
        }

        // Сброшенный туз попал: масть на теле врага и сноп монет
        public static void AceLanded(Vector2 at, Vector2 flight, int suit)
        {
            Add(new Particle { Kind = Kind.Suit, Position = at, Life = SuitLife, Variant = suit });
            Sparks(at, flight.SafeNormalize(Vector2.UnitX), 14, 7f, GloveHand.IsRedSuit(suit) ? Ruby : Gold, 0.9f);
            for (int i = 0; i < 6; i++)
                Coin(at, new Vector2(Main.rand.NextFloat(-3.5f, 3.5f), Main.rand.NextFloat(-6.5f, -2f)));
            SoundEngine.PlaySound(GloveSounds.CritCard with { Volume = 0.8f, MaxInstances = 4 }, at);
        }

        // Крит: туз срывается с карусели и бьёт цель
        public static void Strike(Player player, NPC target, int suit)
        {
            Add(new Particle
            {
                Kind = Kind.CritCard, Position = player.Center, Target = player.Center + new Vector2(player.direction * -14f, -26f),
                Life = CritFlight, Variant = suit, Npc = target.whoAmI, Velocity = target.Center,
            });
        }

        // ---------- движение ----------

        internal static void Update()
        {
            if (Main.dedServ || Main.gameMenu)
                return;
            foreach (Player player in Main.ActivePlayers)
                Fountain(player, player.GetModPlayer<GamblingGlovePlayer>().Roulette);

            for (int i = Active.Count - 1; i >= 0; i--)
            {
                Particle particle = Active[i];
                if (++particle.Age > particle.Life)
                {
                    Active.RemoveAt(i);
                    if (particle.Kind == Kind.CritCard)
                        Land(particle);
                    continue;
                }
                Move(ref particle);
                Active[i] = particle;
            }
        }

        private static void Move(ref Particle particle)
        {
            switch (particle.Kind)
            {
                case Kind.Coin:
                    particle.Velocity.Y += CoinGravity;
                    break;
                case Kind.Card:
                    particle.Velocity.Y += CoinGravity * 0.45f;
                    particle.Velocity *= 0.975f;
                    break;
                case Kind.Spark:
                    particle.Velocity.Y += 0.09f;
                    particle.Velocity *= 0.94f;
                    break;
                case Kind.Shard:
                    particle.Velocity.Y += 0.30f;
                    particle.Turn += particle.TurnSpeed;
                    break;
                case Kind.CritCard:
                    NPC npc = Main.npc[particle.Npc];
                    if (npc.active)
                        particle.Velocity = npc.Center;
                    float t = particle.Age / (float)CritFlight;
                    particle.Position = Vector2.Lerp(particle.Target, particle.Velocity, t * t);
                    return;
                case Kind.Suit:
                    return;
            }
            particle.Position += particle.Velocity;
        }

        private static void Land(Particle card)
        {
            Vector2 flight = (card.Velocity - card.Target).SafeNormalize(Vector2.UnitX);
            Add(new Particle { Kind = Kind.Suit, Position = card.Velocity, Life = SuitLife, Variant = card.Variant });
            Sparks(card.Velocity, flight, 9, 5.5f, card.Variant is 1 or 2 ? Ruby : Gold, 0.7f);
        }

        // ---------- рисунок ----------

        internal static void Draw(SpriteBatch sb)
        {
            foreach (Particle particle in Active)
            {
                if (particle.Kind != Kind.Shard)
                    DrawSprite(sb, particle);
            }
        }

        // Осколки рисует шейдер колеса, поэтому отдельным проходом
        internal static bool AnyShards => Active.Exists(particle => particle.Kind == Kind.Shard);

        internal static void DrawShards(SpriteBatch sb)
        {
            foreach (Particle particle in Active)
            {
                if (particle.Kind != Kind.Shard || Blinks(particle, 20))
                    continue;
                GloveRouletteDraw.DrawShard(sb, particle.Position - Main.screenPosition, particle.Variant, particle.Target, particle.Turn, particle.Rotor);
            }
        }

        // Под конец мигает, а не тает
        private static bool Blinks(in Particle particle, int ticks) => particle.Age > particle.Life - ticks && particle.Age / 3 % 2 == 0;

        private static void DrawSprite(SpriteBatch sb, in Particle particle)
        {
            Vector2 at = GloveView.Snap(particle.Position - Main.screenPosition);
            switch (particle.Kind)
            {
                case Kind.Coin when !Blinks(particle, 24):
                    GloveRouletteDraw.DrawCoin(sb, at, (particle.Age + particle.Spin) / 4);
                    break;
                case Kind.Card when !Blinks(particle, 24):
                    DrawCard(sb, at, particle.Variant, CardFlip[(particle.Age + particle.Spin) / 5 % CardFlip.Length], Color.White);
                    break;
                case Kind.CritCard:
                    // За летящим тузом остаются два тающих отпечатка
                    for (int i = 2; i >= 0; i--)
                    {
                        float t = Math.Max(0f, (particle.Age - i) / (float)CritFlight);
                        Vector2 past = GloveView.Snap(Vector2.Lerp(particle.Target, particle.Velocity, t * t) - Main.screenPosition);
                        Color color = i == 0 ? Color.White : SoAVfx.Additive(new Color(255, 190, 80)) * (0.55f - 0.18f * i);
                        DrawCard(sb, past, particle.Variant, CardFlip[(particle.Age - i + 8) / 2 % CardFlip.Length], color);
                    }
                    break;
                case Kind.Suit:
                    DrawSuit(sb, at, particle);
                    break;
                case Kind.Spark:
                    DrawSpark(sb, particle);
                    break;
            }
        }

        private static void DrawCard(SpriteBatch sb, Vector2 at, int suit, int frame, Color color)
        {
            Rectangle source = GloveRouletteDraw.CardFrame(suit, frame);
            sb.Draw(GloveRouletteDraw.Cards, at - source.Size() / 2f, source, color);
        }

        // Масть на теле врага тремя ключевыми кадрами: мелкая светлая, крупная цветная в обводке, гаснущая
        private static void DrawSuit(SpriteBatch sb, Vector2 at, in Particle particle)
        {
            bool red = particle.Variant is 1 or 2;
            bool spark = particle.Age < 3;
            if (Blinks(particle, 5))
                return;
            Texture2D sheet = spark ? GloveTimeFx.Suits : GloveTimeFx.BigSuits;
            int size = sheet.Height;
            var source = new Rectangle(particle.Variant * size, 0, size, size);
            Color color = spark ? new Color(255, 226, 150) : particle.Age < 9 ? (red ? new Color(236, 66, 66) : new Color(252, 200, 84))
                : red ? new Color(150, 22, 42) : new Color(190, 112, 30);
            Vector2 corner = at - new Vector2(size);
            for (int i = 0; i < 4 && !spark; i++)
                sb.Draw(sheet, corner + (i * MathHelper.PiOver2).ToRotationVector2() * 2f, source, new Color(34, 8, 16), 0f, Vector2.Zero, 2f, SpriteEffects.None, 0f);
            sb.Draw(sheet, corner, source, color, 0f, Vector2.Zero, 2f, SpriteEffects.None, 0f);
        }

        // Искра — штрих по ходу движения: голова ярче, хвост холоднее
        private static void DrawSpark(SpriteBatch sb, in Particle particle)
        {
            Color[] ramp = SparkRamps[particle.Variant];
            float life = particle.Age / (float)particle.Life;
            int heat = Math.Min(3, (int)(life * 4f));
            int length = Math.Clamp((int)(particle.Velocity.Length() / 1.6f), 1, 4);
            Vector2 step = particle.Velocity.SafeNormalize(Vector2.Zero) * 2f;
            for (int i = length - 1; i >= 0; i--)
            {
                Vector2 at = GloveView.Snap(particle.Position - step * i - Main.screenPosition);
                sb.Draw(SoAVfx.Quad, new Rectangle((int)at.X, (int)at.Y, 2, 2), SoAVfx.Additive(ramp[Math.Min(3, heat + i)]));
            }
        }
    }
}
