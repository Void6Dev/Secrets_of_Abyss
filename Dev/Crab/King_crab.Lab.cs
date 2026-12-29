using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using SoADev.Common.Graphics.Animation;
using SoADev.Dev;

namespace SoADev.Content.NPCs.Bosses.KingCrab
{
    // ЛАБОРАТОРИЯ РИГА, сторона короля (окно — Dev/Crab/RigLab.cs). Только dev-сборка:
    // здесь реализации хуков из King_crab.DevHooks.cs.
    public partial class King_crab
    {
        private const int LabRepeatPause = 30; // тиков на последнем кадре перед повтором неповторяющегося клипа

        internal static bool LabSpawnPending; // следующий King_crab появится для лаборатории

        private float? _labSeek;
        private int _labHold;

        internal AnimPlayer LabAnim => _anim ??= BuildAnimPlayer();
        internal string LabClip => _debugPose;
        internal void LabSeek(float time) => _labSeek = time;
        internal void LabPlayOnce(string clip) => LabAnim.PlayOnce(clip);

        internal void LabRelease()
        {
            _debugPose = null;
            _labSeek = null;
        }

        internal Vector2 LabBodyCenter => AnimatedBodyCenter();

        // Появление из лаборатории: сразу на грунте, в позе idle, без кат-сцены
        partial void DevSpawn(ref bool handled)
        {
            if (!LabSpawnPending)
                return;
            LabSpawnPending = false;
            handled = true;

            CrabSummonSystem.TakeSpawnPlan(); // чужой план этому появлению не нужен
            _introShort = true;
            _introToss = false;
            _openingAttack = true;
            NPC.velocity = Vector2.Zero;
            NPC.noTileCollide = false;
            NPC.Bottom = new Vector2(NPC.Center.X, SurfaceAbove(NPC.Center.X, NPC.Bottom.Y));
            EnterState(CrabState.Scuttle, PauseBetweenAttacks());
            _debugPose = "idle";
            _labSeek = 0f;
        }

        // Из AI: в позе король стоит, смотрит на игрока (или куда велели), не бьёт и не выбирает атак
        partial void DevHoldPose(Player target, ref bool held)
        {
            if (_debugPose == null)
                return;
            held = true;
            ApplyGravity();
            Brake();
            if (RigLab.IsOpen && RigLab.Facing != 0)
            {
                NPC.direction = RigLab.Facing;
                NPC.spriteDirection = RigLab.Facing;
            }
            else
            {
                FaceTarget(target);
            }
            NPC.damage = 0;
            Timer = Math.Max(Timer, 2f);
        }

        // Стоп-кадр и перемотка. На паузе не обновляется ничего — ни клип, ни пружины туши:
        // кадр стоит ровно таким, каким его выбрали
        partial void DevAnimFreeze(ref bool frozen)
        {
            if (_debugPose == null)
            {
                _labSeek = null;
                return;
            }

            bool paused = RigLab.IsOpen && RigLab.Paused;
            if (_labSeek is float time)
            {
                _labSeek = null;
                _labHold = 0;
                _anim.Play(_debugPose, restart: _anim.CurrentClip != _debugPose, fade: 1f);
                _anim.Seek(time);
                if (paused)
                    _anim.Update(0f);
            }
            frozen = paused;
        }

        partial void DevAnimOverride(ref string clip, ref bool restart, ref float rate)
        {
            if (_debugPose == null)
                return;
            clip = _debugPose;
            restart = false; // подстадии боевого стейта к позе отношения не имеют
            if (RigLab.IsOpen)
                rate = RigLab.Speed;

            AnimClip current = _anim.Current;
            if (current == null || current.Name != clip || current.Loop || _anim.Time < current.Duration)
            {
                _labHold = 0;
                return;
            }
            if (RigLab.IsOpen && !RigLab.Repeat)
                return; // стоит на последнем кадре
            if (++_labHold < LabRepeatPause)
                return;
            _labHold = 0;
            restart = true;
        }

        partial void DevDrawOverlay(SpriteBatch spriteBatch) => DrawDebugHitboxes(spriteBatch);
    }
}
