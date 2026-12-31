using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using SoADev.Common.Graphics.Animation;
using SoADev.Common.Graphics.Particles;
using SoADev.Content.NPCs.Bosses.KingCrab;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;

namespace SoADev.Content.NPCs.Enemies
{
    // Показ приливного краба, на бой не влияет. Вспышки и песок — от смены кадра, а не от «таймер равен X»:
    // в сети таймер приходит пакетом, и разовые события терялись бы
    internal partial class TideCrab
    {
        private static readonly Color ShellLight = new(226, 200, 238);
        private static readonly Color ShellMid = new(156, 114, 196);

        private static Asset<Texture2D> smearTexture;

        private CrabState _shownState;
        private CrabState _cameFrom;             // из чего вышел: после выпада и после прыжка он открыт по-разному
        private int _shownFrame = -1;
        private Beat _beat = NoPose;

        public override void FindFrame(int frameHeight)
        {
            if (State != _shownState)
            {
                _cameFrom = _shownState;
                _shownState = State;
            }

            _beat = PoseNow();
            int frame = _beat.Frame >= 0 ? _beat.Frame : WalkFrame();
            if (frame != _shownFrame && !Main.dedServ && !NPC.IsABestiaryIconDummy)
                OnFrameShown(frame);
            _shownFrame = frame;
            NPC.frame.Y = frame * frameHeight;
        }

        private int WalkFrame()
        {
            float speed = Math.Abs(NPC.velocity.X);
            if (!Grounded || speed < 0.1f)
            {
                NPC.frameCounter = 0.0;
                return (Main.GameUpdateCount + NPC.whoAmI * 53) % BlinkPeriod < BlinkTicks ? FrameBlink : FrameIdle;
            }

            NPC.frameCounter += 1.0 + speed * 0.6;
            int step = (int)(NPC.frameCounter / 6.0) % WalkFrames;
            // Пятится (развернулся к игроку, а скорость ещё старая) — шаги в обратном порядке
            if (NPC.velocity.X * NPC.spriteDirection < 0f)
                step = WalkFrames - 1 - step;
            return FrameWalkFirst + step;
        }

        // Точка кадра в мире. Лист смотрит вправо
        private Vector2 FramePoint(Vector2 point)
            => NPC.Bottom + new Vector2((point.X - BodyCenterFrameX) * NPC.spriteDirection, point.Y - SheetHeight + NPC.gfxOffY);

        private Vector2 ClawPoint(int frame) => FramePoint(ClawPoints[Math.Clamp(frame - FrameGather, 0, ClawPoints.Length - 1)]);

        private void OnFrameShown(int frame)
        {
            int dir = NPC.spriteDirection;
            switch (frame)
            {
                case FrameGather:
                    GroundKick.Grains(NPC.Bottom - new Vector2(dir * 18f, 0f), new Vector2(-dir * 1.2f, -1f), 3);
                    break;
                case FrameSwing when State == CrabState.Windup:
                    SoundEngine.PlaySound(CrabSounds.KingClawSwing with { Volume = 0.3f, Pitch = 0.6f }, NPC.Center);
                    break;
                case FrameOver:
                    // Клешня раскрылась над головой
                    SoundEngine.PlaySound(SoundID.Item10 with { Volume = 0.45f, Pitch = 0.9f }, NPC.Center);
                    SoAParticles.SpawnGlint(ClawPoint(frame), ShellLight, 24f, 9);
                    break;
                case FrameStrike:
                    // Оттолкнулся задними ногами
                    GroundKick.Grains(NPC.Bottom - new Vector2(dir * 24f, 0f), new Vector2(-dir * 3f, -2f), 9);
                    GroundKick.Puff(NPC.Bottom - new Vector2(dir * 22f, 6f), new Vector2(-dir * 1.4f, -0.2f));
                    break;
                case FrameSnap:
                    SnapFx(ClawPoint(frame), dir);
                    break;
                case FrameDrop:
                    GroundKick.Grains(ClawPoint(frame), new Vector2(dir * 0.6f, -1.8f), 5);
                    if (_cameFrom == CrabState.Lunge)
                        SoundEngine.PlaySound(SoundID.Dig with { Volume = 0.35f, Pitch = 0.2f }, NPC.Bottom);
                    break;
                case FrameLaunch:
                    GroundKick.Grains(NPC.Bottom, new Vector2(-dir * 1.5f, -3f), 10);
                    for (int side = -1; side <= 1; side += 2)
                        GroundKick.Puff(NPC.Bottom + new Vector2(side * 16f, -5f), new Vector2(side * 1.4f, -0.1f));
                    break;
                case FrameLand:
                    LandFx(dir);
                    break;
            }
        }

        // Щипцы сомкнулись: веер штрихов вперёд, неровный сверху и снизу
        private static void SnapFx(Vector2 tip, int dir)
        {
            SoAParticles.SpawnGlint(tip, ShellLight, 34f, 8);
            for (int i = 0; i < 6; i++)
            {
                float spread = MathHelper.Lerp(-0.75f, 0.6f, i / 5f) + Main.rand.NextFloat(-0.12f, 0.12f);
                SoAParticles.SpawnStreak(tip, new Vector2(dir, 0f).RotatedBy(spread) * Main.rand.NextFloat(2.5f, 5.5f),
                    i % 2 == 0 ? ShellLight : ShellMid, 2f, 0.05f, Main.rand.Next(8, 14), 2.6f);
            }
        }

        // Рухнул клешнёй вперёд: песок уходит в стороны, вперёд — дальше
        private void LandFx(int dir)
        {
            Vector2 at = NPC.Bottom + new Vector2(dir * 14f, 0f);
            SoAImpactFx.Dust(at, 110f, 20f, GroundKick.Tone(at), GroundKick.Shade(at), 26);
            for (int side = -1; side <= 1; side += 2)
                GroundKick.Clods(at + new Vector2(side * 22f, 0f), new Vector2(side * 2.4f, -2.2f), 3);
            GroundKick.Grains(ClawPoint(FrameLand), new Vector2(dir * 1.5f, -2.5f), 7);
        }

        public override void PostAI()
        {
            // Клешня чертит по песку, пока его несёт после выпада
            if (!Main.dedServ && _shownFrame == FrameDrop && Grounded && Math.Abs(NPC.velocity.X) > 1f && Main.GameUpdateCount % 2 == 0)
                GroundKick.Grains(ClawPoint(FrameDrop), new Vector2(-NPC.velocity.X * 0.25f, -1.2f), 1);
        }

        // Смаз лежит под телом тем же листом, что и кадр: место и поворот у них общие
        private void DrawSmear(SpriteBatch spriteBatch, Vector2 at, Color color, Vector2 origin, SpriteEffects flip)
        {
            if (_beat.Smear < 0)
                return;
            smearTexture ??= ModContent.Request<Texture2D>(Texture + "_Smear", AssetRequestMode.ImmediateLoad);
            Rectangle row = smearTexture.Value.Frame(1, SmearFrames, 0, _beat.Smear);
            spriteBatch.Draw(smearTexture.Value, at, row, color, 0f, origin, NPC.scale, flip, 0f);
        }
    }
}
