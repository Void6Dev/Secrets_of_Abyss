using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using SoADev.Common.Graphics.Animation;
using SoADev.Common.Graphics.Particles;
using Terraria;
using Terraria.Audio;
using Terraria.ModLoader;

namespace SoADev.Content.NPCs.Bosses.KingCrab
{
    // Показ рыцаря, на бой не влияет: песок, искры и смазы идут от смены кадра и от точек щита и клешни на нём
    public partial class CrabKnight
    {
        private static readonly Color HotGold = new(255, 205, 110);
        private static readonly Color HotOrange = new(247, 130, 62);
        private static readonly Color ShellPale = new(255, 226, 200);
        private static readonly Color CryCore = new(255, 214, 150);
        private static readonly Color CryRim = new(196, 74, 46);

        private static Asset<Texture2D> _smear;

        private Beat _beat = NoPose;
        private int _shownFrame = -1;
        private PaladinState _cameFrom;          // из какой стадии вошёл в эту
        private bool _fromAir;                   // только что приземлился из прыжка

        public override void Unload()
        {
            _glow = null;
            _smear = null;
        }

        // Кадр выбирается стадией, а не скоростью: именно по нему игрок читает,
        // что паладин собрался делать, ещё до того как начал двигаться
        public override void FindFrame(int frameHeight)
        {
            _beat = PoseNow();
            int frame = _beat.Frame >= 0 ? _beat.Frame : MarchFrame();
            bool buried = State == PaladinState.Entrance && EntranceElapsed < EntranceEruptTick;
            if (frame != _shownFrame && !Main.dedServ && !buried)
                OnFrameShown(frame);
            _shownFrame = frame;
            NPC.frame.Y = frame * frameHeight;
        }

        private Vector2 ShieldPoint(int frame) => CourtSprite.Point(NPC, ShieldPoints[Math.Clamp(frame - FrameGather, 0, ShieldPoints.Length - 1)]);
        private Vector2 ClawPoint(int frame) => CourtSprite.Point(NPC, ClawPoints[Math.Clamp(frame - FrameGather, 0, ClawPoints.Length - 1)]);

        private void OnFrameShown(int frame)
        {
            int dir = -NPC.spriteDirection;
            Vector2 foot = NPC.Bottom;
            switch (frame)
            {
                case FrameHeave:
                    // Щит вырван из песка
                    GroundKick.Grains(foot - new Vector2(dir * 30f, 0f), new Vector2(-dir * 0.8f, -3.4f), 8);
                    SoundEngine.PlaySound(CrabSounds.KingClawSwing with { Volume = 0.35f, Pitch = 0.25f }, NPC.Center);
                    break;
                case FrameOver:
                    ShieldGlint(frame, 40f);
                    break;
                case FrameStrike:
                    SoundEngine.PlaySound(CrabSounds.KingClawSwing with { Volume = 0.55f, Pitch = 0.05f }, NPC.Center);
                    GroundKick.Clods(foot - new Vector2(dir * 26f, 0f), new Vector2(-dir * 2.6f, -2.4f), 5);
                    GroundKick.Puff(foot - new Vector2(dir * 26f, 8f), new Vector2(-dir * 1.8f, -0.2f));
                    break;
                case FrameHit:
                    ShieldHitFx(dir);
                    break;
                case FramePull:
                    GroundKick.Grains(ShieldPoint(frame) + new Vector2(0f, 12f), new Vector2(-dir * 1.6f, -1f), 5);
                    break;
                case FrameRake:
                    RakeFx(dir);
                    break;
                case FrameCoil when _shownFrame != FrameCoilShake:
                    GroundKick.Puff(foot - new Vector2(dir * 22f, 6f), new Vector2(-dir * 0.8f, -0.1f));
                    break;
                case FrameLaunch:
                    LaunchFx(dir);
                    break;
                case FrameSkid:
                    SkidFx(dir);
                    break;
                case FrameJump when _shownFrame != FrameApex:
                    GroundKick.Clods(foot, new Vector2(0f, -4f), 7, 7f);
                    for (int side = -1; side <= 1; side += 2)
                        GroundKick.Puff(foot + new Vector2(side * 22f, -7f), new Vector2(side * 1.9f, -0.1f), 26);
                    break;
                case FrameApex:
                    ShieldGlint(frame, 46f);
                    break;
                case FrameLand:
                    SoAImpactFx.Dust(foot, 220f, 34f, GroundKick.Tone(foot), GroundKick.Shade(foot), 40);
                    break;
                case FrameInhale:
                    GroundKick.Grains(foot - new Vector2(dir * 12f, 0f), new Vector2(-dir * 0.4f, -1.4f), 5, 24f);
                    break;
                case FrameRoar when _shownFrame != FrameRoar + 1:
                    RoarFx(dir, 210f, 0);
                    RoarFx(dir, 150f, 7);
                    break;
            }
        }

        private void ShieldGlint(int frame, float size)
            => SoAParticles.SpawnGlint(ShieldPoint(frame), ShellPale, size, 9, () => ShieldPoint(_shownFrame >= FrameGather ? _shownFrame : frame));

        // Щит впечатался: искры веером вперёд, снизу гонит песок
        private void ShieldHitFx(int dir)
        {
            Vector2 at = ShieldPoint(FrameHit) + new Vector2(dir * 12f, 0f);
            Vector2 ground = new(at.X, NPC.Bottom.Y);
            SoAParticles.SpawnGlint(at, HotGold, 56f, 8);
            for (int i = 0; i < 10; i++)
            {
                float spread = MathHelper.Lerp(-1.1f, 0.7f, i / 9f) + Main.rand.NextFloat(-0.12f, 0.12f);
                SoAParticles.SpawnStreak(at, new Vector2(dir, 0f).RotatedBy(spread * dir) * Main.rand.NextFloat(3.5f, 8f),
                    i % 3 == 0 ? ShellPale : i % 3 == 1 ? HotGold : HotOrange, 2f, 0.1f, Main.rand.Next(9, 17), 2.6f);
            }
            GroundKick.Clods(ground, new Vector2(dir * 3.4f, -2.8f), 6);
            GroundKick.Grains(ground, new Vector2(dir * 3.6f, -1.8f), 10);
            for (int i = 0; i < 2; i++)
                GroundKick.Puff(ground + new Vector2(dir * i * 14f, -8f), new Vector2(dir * (1.6f + i), -0.2f), 24);
        }

        // Скребёт песок клешнёй: борозда летит назад
        private void RakeFx(int dir)
        {
            bool second = Timer <= ChargeWindupTicks / 2f;
            SoundEngine.PlaySound(CrabSounds.KnightDrag with { Volume = second ? 0.5f : 0.4f, Pitch = second ? 0.08f : -0.1f }, NPC.Bottom);
            Vector2 claw = ClawPoint(FrameRake);
            Vector2 at = new(claw.X, NPC.Bottom.Y);
            GroundKick.Clods(at, new Vector2(-dir * 3.4f, -2.6f), 6);
            GroundKick.Grains(at, new Vector2(-dir * 4.4f, -2f), 12);
            GroundKick.Puff(at - new Vector2(dir * 10f, 6f), new Vector2(-dir * 1.6f, -0.3f));
        }

        // Рывок с места: песок бьёт из-под задних ног
        private void LaunchFx(int dir)
        {
            Vector2 heel = NPC.Bottom - new Vector2(dir * 24f, 0f);
            GroundKick.Clods(heel, new Vector2(-dir * 4.6f, -3.4f), 9, 8f);
            GroundKick.Grains(heel, new Vector2(-dir * 5f, -2.4f), 14);
            for (int i = 0; i < 3; i++)
                GroundKick.Puff(heel - new Vector2(dir * i * 12f, 8f + i * 3f), new Vector2(-dir * (2.6f - i * 0.6f), -0.3f), 28);
            Vector2 claw = ClawPoint(FrameLaunch);
            for (int i = 0; i < 6; i++)
                SoAParticles.SpawnEmber(claw, new Vector2(-dir * Main.rand.NextFloat(1f, 4f), Main.rand.NextFloat(-2f, 1f)), i % 2 == 0 ? HotGold : HotOrange, 2f, Main.rand.Next(14, 26));
        }

        // Тормозит щитом: песок уходит вперёд волной
        private void SkidFx(int dir)
        {
            Vector2 at = NPC.Bottom + new Vector2(dir * 22f, 0f);
            GroundKick.Clods(at, new Vector2(dir * 3.6f, -3f), 6);
            GroundKick.Grains(at, new Vector2(dir * 4.6f, -2.2f), 12);
            for (int i = 0; i < 2; i++)
                GroundKick.Puff(at + new Vector2(dir * i * 12f, -8f), new Vector2(dir * (2.2f - i * 0.7f), -0.3f), 26);
        }

        // Рёв идёт из-под шлема вперёд и вверх, песок подскакивает
        private void RoarFx(int dir, float size, int delay)
        {
            Vector2 mouth = CourtSprite.Point(NPC, new Vector2(62f, 46f));
            SoAImpactFx.Roar(mouth, size, new Vector2(dir, -0.35f).SafeNormalize(Vector2.UnitX), 1f, CryCore, CryRim, 18, delay);
            GroundKick.Grains(NPC.Bottom, new Vector2(dir * 0.5f, -2.4f), 6, 34f);
        }

        // Клешня накаляется перед броском: искры стекаются к ней толчками, а не ровным потоком
        private void CoilFx()
        {
            if (_shownFrame is not (FrameCoil or FrameCoilShake) || (int)Timer % 4 != 0)
                return;
            Vector2 claw = ClawPoint(_shownFrame);
            for (int i = 0; i < 3; i++)
            {
                Vector2 from = Main.rand.NextVector2CircularEdge(26f, 22f);
                SoAParticles.SpawnStreak(claw + from, -from * 0.13f, i == 0 ? HotOrange : HotGold, 2f, 0f, 7, 2f);
            }
            SoAParticles.AddLight(claw, HotOrange, 0.7f, 8);
        }

        private void DrawSmear(SpriteBatch spriteBatch, Vector2 screenPos, Color drawColor)
        {
            if (_beat.Smear < 0)
                return;
            _smear ??= ModContent.Request<Texture2D>(Texture + "_Smear", AssetRequestMode.ImmediateLoad);
            CourtSprite.DrawSmear(spriteBatch, NPC, _smear.Value, _beat.Smear, screenPos, drawColor);
        }
    }
}
