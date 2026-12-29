using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Graphics.Shaders;
using Terraria.ID;
using Terraria.ModLoader;

namespace SoADev.Common.Graphics
{
    // Разрывы телепорта Портального камня (шейдер PortalRift.fx): щель → воронка → рукава наружу.
    // Уход играет то же самое в обратную сторону. Замах камнем раскрывает воронку за спиной игрока
    // и держит её, пока не придёт телепорт. Рисует PortalStoneView — позади игроков, поверх портала.
    // Чистая косметика на клиенте
    public class PortalRiftFx : ModSystem
    {
        public const float DiscHalfHeight = 34f;   // от земли до середины воронки (и диска StonePortal.png)
        public const int FullTicks = 20;           // за столько воронка раскрывается целиком

        private const int LifeTicks = 48;
        private const float Full = FullTicks / (float)LifeTicks;   // = Full в шейдере
        private const float CloseRate = 1.5f;      // уход быстрее прихода
        private const int HoldTicks = 45;          // телепорт с сервера может задержаться
        private const int SparkTicks = 14;
        private const int MaxRifts = 24;

        private static readonly Vector2 QuadSize = new(176f);
        private static readonly Vector3 LightRgb = new(0.6f, 0.26f, 1f);

        private enum Kind : byte { Open, Close, WindUp }

        private struct Rift
        {
            public Kind Kind;
            public Vector2 Center;
            public int Owner;        // WindUp: воронка едет за игроком
            public float Progress;   // 0..1, время шейдера
            public int Age;
            public float Seed;
        }

        private static readonly Rift[] rifts = new Rift[MaxRifts];
        private static int count;

        public override void Unload() => count = 0;
        public override void OnWorldUnload() => count = 0;

        // Середина воронки для игрока, стоящего здесь
        public static Vector2 CenterFor(Player player) => player.gravDir < 0f
            ? player.Top + new Vector2(0f, DiscHalfHeight)
            : player.Bottom - new Vector2(0f, DiscHalfHeight);

        // Разрыв раскрывается и срывается рукавами. fromFull — воронка тут уже есть (стоит портал)
        public static void Open(Vector2 center, bool fromFull = false)
        {
            Add(Kind.Open, center, fromFull ? Full : 0f);
            if (fromFull)
                Sparks(center, inward: false);
        }

        // Разрыв схлопывается. fromFull — начать с раскрытой воронки, иначе её сперва стянут рукава
        public static void Close(Vector2 center, bool fromFull = false)
        {
            Add(Kind.Close, center, fromFull ? Full : 1f);
            Sparks(center, inward: true);
        }

        public static void WindUp(Player player)
        {
            EndWindUp(player.whoAmI);
            Add(Kind.WindUp, CenterFor(player), 0f, player.whoAmI);
        }

        // Телепорт случился: воронка за спиной больше не нужна. true — она была
        public static bool EndWindUp(int owner)
        {
            for (int i = 0; i < count; i++)
            {
                if (rifts[i].Kind != Kind.WindUp || rifts[i].Owner != owner)
                    continue;
                rifts[i] = rifts[--count];
                return true;
            }
            return false;
        }

        private static void Add(Kind kind, Vector2 center, float progress, int owner = -1)
        {
            if (Main.dedServ || count >= MaxRifts)
                return;
            rifts[count++] = new Rift
            {
                Kind = kind,
                Center = center,
                Owner = owner,
                Progress = progress,
                Seed = Main.rand.NextFloat(100f),
            };
        }

        public override void PostUpdateDusts()
        {
            if (Main.dedServ)
                return;
            for (int i = count - 1; i >= 0; i--)
            {
                ref Rift rift = ref rifts[i];
                rift.Age++;
                bool done = false;
                switch (rift.Kind)
                {
                    case Kind.Open:
                        bool wasClosed = rift.Progress < Full;
                        rift.Progress += 1f / LifeTicks;
                        if (wasClosed && rift.Progress >= Full)
                            Sparks(rift.Center, inward: false);
                        done = rift.Progress >= 1f;
                        break;
                    case Kind.Close:
                        rift.Progress -= CloseRate / LifeTicks;
                        done = rift.Progress <= 0f;
                        break;
                    case Kind.WindUp:
                        rift.Progress = Math.Min(rift.Progress + 1f / LifeTicks, Full);
                        Player owner = Main.player[rift.Owner];
                        if (owner.active && !owner.dead)
                            rift.Center = CenterFor(owner);
                        if (!owner.active || owner.dead || rift.Age > FullTicks + HoldTicks)
                            rift.Kind = Kind.Close;   // переноса не случилось
                        break;
                }
                Lighting.AddLight(rift.Center, LightRgb * MathHelper.Clamp(rift.Progress < Full
                    ? rift.Progress / Full
                    : (1f - rift.Progress) / (1f - Full), 0f, 1f));
                if (done)
                    rifts[i] = rifts[--count];
            }
        }

        // Искры идут по спирали туда же, куда рукава шейдера
        private static void Sparks(Vector2 center, bool inward)
        {
            if (Main.dedServ)
                return;
            for (int i = 0; i < SparkTicks; i++)
            {
                Vector2 dir = Main.rand.NextVector2Unit();
                var around = new Vector2(dir.Y, -dir.X);   // против часовой, как воронка
                Vector2 rim = new Vector2(dir.X * 22f, dir.Y * 31f);
                Vector2 start = center + rim * (inward ? Main.rand.NextFloat(1.7f, 2.3f) : 1f);
                Vector2 velocity = (inward ? -dir * 2.6f : dir * Main.rand.NextFloat(1.4f, 3f)) + around * 1.8f;
                Dust spark = Dust.NewDustPerfect(start, DustID.Shadowflame, velocity, 0, default, Main.rand.NextFloat(0.9f, 1.3f));
                spark.noGravity = true;
            }
        }

        internal static void Draw(SpriteBatch sb)
        {
            if (count == 0)
                return;

            sb.Begin(SpriteSortMode.Immediate, BlendState.AlphaBlend, SamplerState.PointClamp,
                DepthStencilState.None, RasterizerState.CullNone, null, Main.GameViewMatrix.TransformationMatrix);
            MiscShaderData shader = GameShaders.Misc["SoADev:PortalRift"];
            EffectParameterCollection parameters = shader.Shader.Parameters;
            Texture2D quad = SoAVfx.Quad;
            for (int i = 0; i < count; i++)
            {
                ref Rift rift = ref rifts[i];
                Vector2 topLeft = rift.Center - QuadSize / 2f;
                topLeft = new Vector2(MathF.Floor(topLeft.X / 2f), MathF.Floor(topLeft.Y / 2f)) * 2f;
                parameters["uProgress"]?.SetValue(MathHelper.Clamp(rift.Progress, 0f, 1f));
                parameters["uSizePx"]?.SetValue(QuadSize);
                parameters["uSeed"]?.SetValue(rift.Seed);
                parameters["uSpin"]?.SetValue((float)rift.Age);
                parameters["uInward"]?.SetValue(rift.Kind == Kind.Close ? 1f : 0f);
                shader.UseOpacity(1f);
                shader.Apply();
                sb.Draw(quad, topLeft - Main.screenPosition, null, Color.White, 0f, Vector2.Zero,
                    QuadSize / quad.Size(), SpriteEffects.None, 0f);
            }
            sb.End();
        }
    }
}
