using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using SoADev.Common.Graphics.Animation;
using SoADev.Common.Graphics.Particles;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;

namespace SoADev.Content.NPCs.Bosses.KingCrab
{
    // Показ мага, на бой не влияет: вода и смазы идут за шаром посоха, события — от смены кадра
    public partial class CrabMage
    {
        private static readonly Color WaterPale = new(196, 240, 255);
        private static readonly Color WaterMid = new(120, 196, 246);
        private static readonly Color WaterDeep = new(58, 112, 190);
        private const int ChargePulseTicks = 6;

        private static Asset<Texture2D> _smear;

        private Beat _beat = NoPose;
        private int _shownFrame = -1;
        private int _shownTicks;                 // сколько стоит стадия вместе с подстадией
        private MageState _shownState;
        private float _shownSub;
        private MageState _cameFrom;
        private bool _reeling;                   // каст сорвали ударом, а не отдал силу сам

        public override void Unload()
        {
            _glow = null;
            _smear = null;
        }

        public override void FindFrame(int frameHeight)
        {
            _shownTicks++;
            if (State != _shownState || SubState != _shownSub)
            {
                if (State != _shownState)
                    _cameFrom = _shownState;
                _shownState = State;
                _shownSub = SubState;
                _shownTicks = 0;
                _reeling = State == MageState.Dazed && Timer > BlessDrainTicks;
            }

            _beat = PoseNow();
            int frame = _beat.Frame >= 0 ? _beat.Frame : DriftFrame();
            bool hidden = State == MageState.Entrance && EntranceElapsed < EntranceGeyserTick;
            if (frame != _shownFrame && !Main.dedServ && !hidden)
                OnFrameShown(frame);
            _shownFrame = frame;
            NPC.frame.Y = frame * frameHeight;
        }

        private Vector2 OrbPoint(int frame) => CourtSprite.Point(NPC, OrbPoints[Math.Clamp(frame - FrameGather, 0, OrbPoints.Length - 1)]);

        // Шар сейчас: на прежних кадрах он стоит чуть выше точки вылета пузыря
        private Vector2 OrbNow() => _shownFrame >= FrameGather ? OrbPoint(_shownFrame) : Muzzle() - new Vector2(0f, 4f);

        private void OnFrameShown(int frame)
        {
            int dir = -NPC.spriteDirection;
            switch (frame)
            {
                case FrameSweep:
                    SoundEngine.PlaySound(SoundID.DD2_MonkStaffSwing with { Volume = 0.35f, Pitch = 0.45f }, NPC.Center);
                    SwingWater(FrameGather, frame, 5);
                    break;
                case FrameOver:
                    SwingWater(FrameSweep, frame, 7);
                    SoAParticles.SpawnGlint(OrbPoint(frame), WaterPale, 34f, 9, OrbNow);
                    break;
                case FrameCast:
                    SwingWater(FrameCock, frame, 6);
                    CastFx(dir);
                    break;
                case FrameHoist:
                    SoundEngine.PlaySound(SoundID.DD2_MonkStaffSwing with { Volume = 0.35f, Pitch = 0.25f }, NPC.Center);
                    SwingWater(FrameGather, frame, 6);
                    break;
                case FrameHang:
                    SoAParticles.SpawnGlint(OrbPoint(frame), WaterPale, 40f, 9, OrbNow);
                    break;
                case FrameTug:
                    GroundKick.Grains(StaffFoot(), new Vector2(-dir * 0.6f, -1.2f), 4);
                    break;
                case FramePop:
                    SwingWater(FrameTug, frame, 5);
                    StaffSand(StaffFoot(), 6);
                    GroundKick.Clods(StaffFoot(), new Vector2(-dir * 1.2f, -2f), 3, 4f);
                    break;
                case FrameReel:
                    SwingWater(FrameCock, frame, 4);
                    break;
            }
        }

        private Vector2 StaffFoot() => NPC.Bottom + new Vector2(NPC.direction * 24f, -4f);

        // Вода срывается с шара туда, куда он летел: разница его мест на двух позах
        private void SwingWater(int from, int to, int count)
        {
            Vector2 start = OrbPoint(from), end = OrbPoint(to), swing = end - start;
            Vector2 push = swing.SafeNormalize(Vector2.UnitY) * Math.Min(swing.Length() * 0.06f, 3.4f);
            for (int i = 0; i < count; i++)
            {
                SoAParticles.SpawnDroplet(Vector2.Lerp(end, start, Main.rand.NextFloat(0.45f)) + Main.rand.NextVector2Circular(4f, 4f),
                    push * Main.rand.NextFloat(0.5f, 1.3f) + Main.rand.NextVector2Circular(0.7f, 0.7f),
                    i % 3 == 0 ? WaterPale : i % 3 == 1 ? WaterMid : WaterDeep, i % 4 == 0 ? 4f : 2f, Main.rand.Next(16, 28));
            }
        }

        // Щелчок посоха: брызги узким веером вперёд
        private void CastFx(int dir)
        {
            Vector2 orb = OrbPoint(FrameCast);
            SoAParticles.SpawnGlint(orb, WaterPale, 30f, 7);
            for (int i = 0; i < 6; i++)
            {
                float spread = MathHelper.Lerp(-0.7f, 0.5f, i / 5f) + Main.rand.NextFloat(-0.12f, 0.12f);
                SoAParticles.SpawnStreak(orb, new Vector2(dir, 0f).RotatedBy(spread * dir) * Main.rand.NextFloat(2.5f, 5.5f),
                    i % 2 == 0 ? WaterPale : WaterMid, 2f, 0.06f, Main.rand.Next(8, 14), 2.6f);
            }
        }

        // Посох набирает воду толчками: капли стекаются к шару, и каждый толчок вспыхивает на нём
        private void ChargeFx()
        {
            Vector2 orb = OrbNow();
            if ((int)Timer % ChargePulseTicks != 0)
                return;
            for (int i = 0; i < 4; i++)
            {
                Vector2 from = Main.rand.NextVector2CircularEdge(34f, 28f) * Main.rand.NextFloat(0.8f, 1.1f);
                SoAParticles.SpawnStreak(orb + from, -from * 0.12f, i % 2 == 0 ? WaterMid : WaterPale, 2f, 0f, 8, 2.2f);
            }
            SoAParticles.AddLight(orb, WaterMid, 0.8f, 9);
        }

        // Посох вошёл в песок: вода выбита языками вокруг древка
        private void StaffHitFx(Vector2 foot)
        {
            SoundEngine.PlaySound(CrabSounds.GroundCrack, foot);
            Vector2 ground = foot + new Vector2(0f, 4f);
            SoAImpactFx.Plume(ground, 58f, 46f, WaterMid, WaterDeep, 24, lit: false);
            SoAImpactFx.Dust(ground, 96f, 16f, GroundKick.Tone(ground), GroundKick.Shade(ground), 24);
            GroundKick.Clods(ground, new Vector2(0f, -3f), 6, 4f);
            StaffSand(foot, 6);
            for (int i = 0; i < 10; i++)
            {
                SoAParticles.SpawnDroplet(foot, new Vector2(Main.rand.NextFloatDirection() * 2.8f, -Main.rand.NextFloat(2f, 5.5f)),
                    i % 2 == 0 ? WaterPale : WaterMid, i % 4 == 0 ? 4f : 2f, Main.rand.Next(18, 32));
            }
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
