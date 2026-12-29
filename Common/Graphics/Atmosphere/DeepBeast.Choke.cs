using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Config;
using SoADev.Common.Players;
using SoADev.Content.Items.Weapons;

namespace SoADev.Common.Graphics.Atmosphere
{
    // Взрыв в раскрытой пасти, пока зверь увидел игрока и бросается: челюсти захлопываются на вспышке,
    // голову отбрасывает, он давится дымом и уходит. После Мунлорда при этом вылетает глаз — оружие (EvilEye).
    // Взрывчатка, влетевшая в пасть, взрывается сразу (DeepBeastLure): ждать фитиль некогда
    public sealed partial class DeepBeast
    {
        private const float GulpPx = 120f;          // от середины пасти
        private const float GulpDepth = 250f;       // пока голова дальше вглубь — до пасти не долететь
        private const float GulpJaw = 0.5f;

        private const int ChokeTicks = 92;
        private const int TearAt = 44;              // глаз вылетает
        private const int SnapTicks = 7;            // захлопывает пасть на взрыве
        private const float RecoilSpeed = 17f, RecoilFade = 0.90f;
        private const float HeaveJaw = 0.42f, HeaveTilt = 0.30f, HeavePx = 5f;
        private const int SmokeEvery = 2;
        private const float ChokeDepth = 70f, ChokeRise = 0.07f;    // взрыв застаёт в глубине — выносит ближе, к самому игроку
        private const int BlastTicks = 16, TearTicks = 22;          // вспышки: в пасти и в глазнице
        private const float BlastPx = 620f, TearPx = 380f;
        private static readonly Vector3 BlastColor = new(1f, 0.55f, 0.20f);
        private const float BlindGlow = 0.12f;      // пустая глазница и погасшие пятна на голове
        private const float EyeFling = 3.4f;

        private static bool _blind;                 // глаз вырван

        internal static bool Gulps(Vector2 at)
        {
            if (!_active || _stage is not (Stage.Notice or Stage.Lunge) || _jaw < GulpJaw)
                return false;
            Vector3 mouth = _head + _heading * (HeadLength * MouthAhead);
            return Math.Abs(mouth.Z) < GulpDepth && Vector2.DistanceSquared(Apparent(mouth), at) < GulpPx * GulpPx;
        }

        internal static void Choke()
        {
            Vector2 at = MouthWorld();
            Enter(Stage.Choke);
            _exposure = 0f;
            _noise = 0f;
            SoundEngine.PlaySound(SoundID.Item14 with { Volume = 1f, Pitch = -0.45f }, at);
            SoundEngine.PlaySound(HuntRoar with { Volume = 0.9f, Pitch = 0.22f }, at);
            ScreenShake.Punch(at, new Vector2(-_dir, -0.4f), 16f, 8f, 34, uniqueIdentity: "SoADeepBeast");
            RoarShockwaveFx.Trigger(at, 28f, 0.6f);
            for (int i = 0; i < 46; i++)
            {
                Vector2 burst = Main.rand.NextVector2Circular(9f, 6f);
                Dust.NewDustPerfect(at, i % 3 == 0 ? DustID.Torch : DustID.Smoke, burst, 70, default, Main.rand.NextFloat(1.3f, 2.4f))
                    .noGravity = i % 3 == 0;
            }
        }

        private static void UpdateChoke(Player player)
        {
            _reaching = true;       // бросался и сквозь пробоину: борт посреди сцены его не выталкивает
            _emerge = 1f;
            _speed *= 0.86f;

            float t = _stageAge / (float)ChokeTicks;
            float heave = MathF.Pow(MathF.Abs(MathF.Sin(_stageAge * 0.17f)), 3f);
            _jaw = _stageAge < SnapTicks ? MathHelper.Lerp(_jaw, 0.04f, 0.5f)
                : MathHelper.Lerp(_jaw, 0.10f + HeaveJaw * heave, 0.35f);
            _headTilt = -_dir * HeaveTilt * heave;

            Vector3 back = new Vector3(-_heading.X, -_heading.Y, 0f) * (RecoilSpeed * MathF.Pow(RecoilFade, _stageAge));
            Vector2 shudder = Main.rand.NextVector2Circular(HeavePx, HeavePx) * (1f - t);
            Shift(back + new Vector3(shudder, (ChokeDepth - _head.Z) * ChokeRise));

            Vector2 mouth = MouthWorld();
            Lighting.AddLight(mouth, new Vector3(1.0f, 0.45f, 0.15f) * MathF.Pow(1f - t, 2f) * 1.4f);
            if (_stageAge % SmokeEvery == 0)
                Dust.NewDustPerfect(mouth + Main.rand.NextVector2Circular(20f, 10f), DustID.Smoke,
                    new Vector2(_dir * Main.rand.NextFloat(1f, 4f), Main.rand.NextFloat(-2.4f, -0.4f)), 90, default,
                    Main.rand.NextFloat(1.2f, 2.1f));
            if (_stageAge is 20 or 34 or 62)
                SoundEngine.PlaySound(SoundID.NPCDeath13 with { Volume = 0.7f, Pitch = -0.8f }, mouth);

            if (_stageAge == TearAt && DeepBeastPlayer.EyeLoose)
                TearEye(player);
            if (_stageAge < ChokeTicks)
                return;

            Enter(Stage.Leave);
            _dir = Apparent(_head).X >= player.Center.X ? 1f : -1f;
            _spat = true;           // разворачивается круто и уходит сразу
        }

        // Огонь между зубов и свет, бьющий из глазницы. Батч открыт, поверх мира
        private static void DrawChoke(SpriteBatch sb)
        {
            if (_stage != Stage.Choke)
                return;
            void Flash(Vector2 at, int age, int ticks, float size, Vector3 tone)
            {
                if (age < 0 || age >= ticks)
                    return;
                float fade = 1f - age / (float)ticks;
                Texture2D glow = SoAVfx.SoftGlow;
                Color color = new Color(tone) { A = 0 };
                Vector2 screen = at - Main.screenPosition;
                sb.Draw(glow, screen, null, color * (fade * fade), 0f, glow.Size() / 2f, size * (1.3f - 0.3f * fade) / glow.Width, SpriteEffects.None, 0f);
                sb.Draw(glow, screen, null, new Color(255, 255, 255, 0) * (fade * fade * fade), 0f, glow.Size() / 2f, size * 0.35f / glow.Width, SpriteEffects.None, 0f);
            }
            float flash = SoAClientConfig.FlashScale;
            Flash(MouthWorld(), _stageAge, BlastTicks, BlastPx, BlastColor * flash);
            if (_blind)
                Flash(_eye, _stageAge - TearAt, TearTicks, TearPx, SeekColor * flash);
        }

        private static void TearEye(Player player)
        {
            _blind = true;
            Vector2 at = _eye;
            SoundEngine.PlaySound(SoundID.NPCDeath1 with { Volume = 1f, Pitch = -0.5f }, at);
            SoundEngine.PlaySound(HuntRoar with { Volume = 1f, Pitch = 0.1f }, at);
            ScreenShake.Punch(at, new Vector2(0f, -1f), 10f, 8f, 26, uniqueIdentity: "SoADeepBeastEye");
            Vector2 toPlayer = (player.Center - at).SafeNormalize(-Vector2.UnitY);
            for (int i = 0; i < 40; i++)
                Dust.NewDustPerfect(at, DustID.Blood, toPlayer.RotatedByRandom(0.7f) * Main.rand.NextFloat(2f, 9f), 40, default,
                    Main.rand.NextFloat(1.2f, 2.2f));

            // Голова проходит сквозь блоки, а глазу там не место: ближайшая свободная точка на пути к игроку
            Vector2 half = new(12f);
            for (int i = 0; i < 40 && Collision.SolidCollision(at - half, 24, 24); i++)
                at += toPlayer * 16f;

            int index = Item.NewItem(player.GetSource_Misc("DeepBeastEye"), at, ModContent.ItemType<EvilEye>());
            Main.item[index].velocity = toPlayer * EyeFling;
            if (Main.netMode == NetmodeID.MultiplayerClient)
                NetMessage.SendData(MessageID.SyncItem, number: index, number2: 1f);
            player.GetModPlayer<DeepBeastPlayer>().TookEye = true;
        }
    }
}
