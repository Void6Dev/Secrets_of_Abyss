using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Common.Graphics.Particles;

namespace SoADev.Content.NPCs.Bosses.KingCrab
{
    // КЛЕШНЯ У АЛТАРЯ (фаза призыва Snatch, любой призыв с переносом). У алтаря король
    // целиком не помещается — тесно, вода, корпус галеона, — поэтому из-под пола под призвавшим
    // поднимается одна его рука: раскрытая клешня встаёт вокруг игрока, смыкается, поднимает, замахивается
    // и швыряет в сторону моря. Следом приходит волна (фаза Carry) — и игрок уже на суше.
    //
    // Клиент: всё — функция от PhaseTicks и точки, запомненной на входе в фазу, поэтому пакетов
    // сверх смены фазы не нужно. Положение схваченного игрока меняет только его собственный
    // клиент (CrabTransitPlayer); у остальных его позиция придёт по сети.
    internal static class CrabAltarClaw
    {
        internal const int TotalTicks = 106;
        private const int RiseEndTick = 26;    // клешня встала вокруг игрока, раскрыта
        private const int GrabTick = 36;       // клац
        private const int LiftEndTick = 72;    // подняла и отводит назад
        private const int WhipTick = 87;       // пошёл хлёст
        private const int ThrowTick = 92;      // бросок: клешня дошла до вертикали и раскрывается, игрок летит дальше сам
        private const int SinkTick = 98;       // довела мах и уходит под пол
        private const int CloseTicks = 3;

        // Рука стоит вертикально и идёт одной линией: локоть под полом → предплечье → запястье → ладонь →
        // пальцы. Замах и бросок гнут её дугой в одну сторону. Углы — от вертикали, + к морю, рад.
        private const float ForearmRest = 0.1f;
        private const float WristRest = -0.04f;    // запястье — сверх предплечья
        private const float ForearmWindup = -0.3f;
        private const float WristWindup = -0.42f;
        private const float BendAtThrow = 0.02f;   // в миг броска рука снова прямая
        private const float ForearmFollow = 0.3f;
        private const float WristFollow = 0.44f;
        private const float FollowTicks = 10f;
        private const float OpenAngle = 0.62f;     // раскрытие подвижного пальца
        private const float HoldAngle = -0.15f;    // дожат к игроку
        private const float ReleaseAngle = 0.6f;
        private const float RiseDepth = 260f;      // откуда поднимается: столько px под точкой выхода
        private const float LiftPx = 110f;
        private const float SinkDepth = 300f;
        private const float FloorSearchTiles = 8f;

        // Свои спрайты: у клешни короля запястье сбоку, под руку сверху, — снизу она на руку не садится.
        // Нарисованы вертикально, море справа; море слева — зеркало. Генератор: ~/.cache/soa-art/altarclaw
        private static readonly Vector2 ForearmElbow = new(24f, 110f);
        private static readonly Vector2 ForearmTop = new(24f, 14f);
        private static readonly Vector2 WristCenter = new(26f, 20f);
        private static readonly Vector2 PalmHeel = new(58f, 124f);   // садится на запястье
        private static readonly Vector2 PalmHinge = new(74f, 78f);
        private static readonly Vector2 PalmGrip = new(44f, 42f);    // между пальцами
        private static readonly Vector2 FingerHinge = new(24f, 74f);

        private const float ThrowSpeedX = 9f;
        private const float ThrowLift = 13f;

        private const string SpritePath = "SoADev/Content/NPCs/Bosses/KingCrab/Summon/KingCrabAltar";
        private static Asset<Texture2D> _forearm;
        private static Asset<Texture2D> _wrist;
        private static Asset<Texture2D> _palm;
        private static Asset<Texture2D> _finger;

        private static bool _active;
        private static int _grabbed = -1;
        private static Vector2 _anchor;   // центр игрока на входе в фазу
        private static float _emergeY;    // пол (или вода) под ним: ниже клешня не рисуется
        private static int _sea;          // куда бросает
        private static int _lastTick = -1;

        internal static bool Active => _active && CrabSummonSystem.CurrentPhase == SummonPhase.Snatch;
        private static int Tick => CrabSummonSystem.PhaseTicks;
        // Подвижный палец — со стороны моря: он раскрывается, и игрок вылетает мимо него, а не сквозь клешню
        private static bool Flip => _sea < 0;

        internal static void Begin(int grabbed)
        {
            _grabbed = grabbed;
            _active = grabbed >= 0 && grabbed < Main.maxPlayers && Main.player[grabbed].active;
            _lastTick = -1;
            if (!_active)
                return;
            Player p = Main.player[grabbed];
            _anchor = p.Center;
            _sea = KingCrabStorm.SeaDirection(p.Center.X);
            if (_sea == 0)
                _sea = 1;
            _emergeY = FloorBelow(p.Bottom);
        }

        internal static void End() => _active = false;

        private static float FloorBelow(Vector2 feet)
        {
            int x = (int)(feet.X / 16f);
            int y0 = (int)(feet.Y / 16f);
            for (int y = y0; y < y0 + FloorSearchTiles && y < Main.maxTilesY - 1; y++)
            {
                Tile t = Framing.GetTileSafely(x, y);
                if (t.HasUnactuatedTile && (Main.tileSolid[t.TileType] || Main.tileSolidTop[t.TileType]))
                    return y * 16f;
                if (t.LiquidAmount > 0)
                    return y * 16f + (255 - t.LiquidAmount) / 16f; // из воды
            }
            return feet.Y + 16f;
        }

        // ---------- Поза ----------

        private struct Pose
        {
            public Vector2 Elbow;
            public Vector2 Wrist;
            public Vector2 Hinge;
            public Vector2 Grip;
            public float ForearmRot;
            public float PalmRot;
            public float FingerRot;
        }

        private static float EaseOut(float t) => 1f - (1f - t) * (1f - t);

        private static float Smooth(float t)
        {
            t = MathHelper.Clamp(t, 0f, 1f);
            return t * t * (3f - 2f * t);
        }

        // Изгиб сустава: отвела от моря → хлёст с разгоном → довела мах
        private static float Bend(int tick, float windup, float follow)
        {
            if (tick < WhipTick)
                return windup * Smooth((tick - LiftEndTick) / (float)(WhipTick - LiftEndTick - 3));
            if (tick < ThrowTick)
                return MathHelper.Lerp(windup, BendAtThrow, MathF.Pow((tick - WhipTick) / (float)(ThrowTick - WhipTick), 1.4f));
            return MathHelper.Lerp(BendAtThrow, follow, Smooth((tick - ThrowTick) / FollowTicks));
        }

        private static float Open(int tick)
        {
            if (tick < GrabTick - CloseTicks)
                return OpenAngle * MathHelper.Lerp(0.55f, 1f, Smooth(tick / (float)RiseEndTick));
            if (tick < GrabTick)
                return MathHelper.Lerp(OpenAngle, HoldAngle, (tick - (GrabTick - CloseTicks)) / (float)CloseTicks);
            // Палец уходит с дороги чуть раньше броска
            return MathHelper.Lerp(HoldAngle, ReleaseAngle, MathHelper.Clamp((tick - (ThrowTick - 2)) / 4f, 0f, 1f));
        }

        private static Vector2 Offset(Vector2 tex, float rot)
            => new Vector2(Flip ? -tex.X : tex.X, tex.Y).RotatedBy(rot);

        // Вся рука от локтя: предплечье → запястье → ладонь → палец
        private static Pose Solve(Vector2 elbow, float forearmBend, float wristBend, float open)
        {
            Pose pose = default;
            pose.Elbow = elbow;
            pose.ForearmRot = (ForearmRest + forearmBend) * _sea;
            pose.Wrist = elbow + Offset(ForearmTop - ForearmElbow, pose.ForearmRot);
            pose.PalmRot = pose.ForearmRot + (WristRest + wristBend) * _sea;
            pose.Hinge = pose.Wrist + Offset(PalmHinge - PalmHeel, pose.PalmRot);
            pose.Grip = pose.Wrist + Offset(PalmGrip - PalmHeel, pose.PalmRot);
            pose.FingerRot = pose.PalmRot + open * _sea;
            return pose;
        }

        private static Pose PoseAt(int tick)
        {
            // В покое точка хвата — ровно на игроке: отсюда и место локтя
            Vector2 elbow = _anchor - Solve(Vector2.Zero, 0f, 0f, 0f).Grip;
            if (tick < RiseEndTick)
                elbow.Y += RiseDepth * (1f - EaseOut(tick / (float)RiseEndTick));
            else if (tick >= GrabTick)
            {
                elbow.Y -= LiftPx * Smooth((tick - GrabTick) / (float)(LiftEndTick - GrabTick));
                if (tick < LiftEndTick)
                    elbow.X += tick % 4 < 2 ? 2f : -2f;
                if (tick >= SinkTick)
                {
                    float sink = (tick - SinkTick) / (float)(TotalTicks - SinkTick);
                    elbow.Y += SinkDepth * sink * sink;
                }
            }
            return Solve(elbow, Bend(tick, ForearmWindup, ForearmFollow), Bend(tick, WristWindup, WristFollow), Open(tick));
        }

        // Где игрок висит в клешне (на тике tick)
        internal static Vector2 Grip(int tick) => PoseAt(tick).Grip;

        // ---------- Игрок (его собственный клиент) ----------

        internal static bool Holds(Player player) => Active && player.whoAmI == _grabbed;

        // Зовёт CrabTransitPlayer.PreUpdateMovement
        internal static void DrivePlayer(Player player)
        {
            int tick = Tick;
            if (tick >= GrabTick && tick < ThrowTick)
            {
                player.Center = Grip(tick);
                player.velocity = Vector2.Zero;
            }
            else if (tick == ThrowTick)
            {
                player.Center = Grip(tick); // с последней точки хлёста, иначе палец проходит сквозь него
                player.velocity = new Vector2(_sea * ThrowSpeedX, -ThrowLift);
            }
            else if (tick >= RiseEndTick && tick < GrabTick)
            {
                // Соскользнул или упал, пока клешня вставала: его подносит к точке хвата, без рывка
                Vector2 pull = (_anchor - player.Center) / (GrabTick - tick);
                player.position += Collision.TileCollision(player.position, pull, player.width, player.height, true, true);
                player.velocity = Vector2.Zero;
            }
            player.fallStart = (int)(player.position.Y / 16f);
            player.breath = player.breathMax;
        }

        // ---------- Эффекты и звук (клиент) ----------

        internal static void Update()
        {
            if (!Active || Main.dedServ)
                return;
            int tick = Tick;
            if (tick == _lastTick)
                return;
            _lastTick = tick;

            Vector2 at = new(_anchor.X, _emergeY);
            if (tick == 1)
            {
                SoundEngine.PlaySound(CrabSounds.GroundRupture with { Volume = 0.9f }, at);
                SoundEngine.PlaySound(SoundID.Splash with { Pitch = -0.6f }, at);
                ScreenShake.Punch(at, -Vector2.UnitY, 6f, 8f, 18, 2400f, "SoA_CrabAltarClaw");
                SpawnBurst(at, 34, 9f);
            }
            if (tick > 1 && tick < RiseEndTick && tick % 3 == 0)
                SpawnBurst(at, 6, 5f);
            if (tick == GrabTick)
            {
                SoundEngine.PlaySound(CrabSounds.KingClawSnap with { Pitch = -0.3f }, _anchor);
                ScreenShake.Punch(_anchor, Vector2.UnitY, 5f, 8f, 12, 2400f, "SoA_CrabAltarClaw");
            }
            if (tick == WhipTick)
                SoundEngine.PlaySound(CrabSounds.KingClawSwing with { Pitch = -0.4f }, Grip(tick));
            if (tick == ThrowTick)
            {
                Vector2 grip = Grip(tick);
                SoundEngine.PlaySound(SoundID.Splash with { Pitch = -0.3f }, grip);
                ScreenShake.Punch(grip, new Vector2(_sea, -0.4f), 7f, 8f, 18, 2400f, "SoA_CrabAltarClaw");
                SoAImpactFx.Arc(grip, 220f, new Color(220, 245, 255), new Color(110, 190, 255), 16);
                SpawnBurst(grip, 18, 8f);
            }
            if (tick > ThrowTick && tick % 3 == 0)
                SpawnBurst(at, 5, 4f);
        }

        private static void SpawnBurst(Vector2 at, int count, float power)
        {
            for (int i = 0; i < count; i++)
            {
                Vector2 velocity = new(Main.rand.NextFloatDirection() * power * 0.6f, -Main.rand.NextFloat(0.4f, 1f) * power);
                SoAParticles.SpawnDroplet(at - new Vector2(Main.rand.NextFloatDirection() * 40f, 6f), velocity,
                    new Color(195, 235, 255), Main.rand.NextFloat(1.5f, 3f));
            }
            for (int i = 0; i < count / 3; i++)
            {
                Dust d = Dust.NewDustPerfect(at + new Vector2(Main.rand.NextFloatDirection() * 50f, -4f),
                    Main.rand.NextBool() ? DustID.Water : DustID.Sand,
                    new Vector2(Main.rand.NextFloatDirection() * 3f, -Main.rand.NextFloat(2f, 6f)));
                d.scale = Main.rand.NextFloat(1f, 1.6f);
            }
        }

        // ---------- Отрисовка ----------

        // Батч не начат (CrabSummonFx.PostDrawTiles)
        internal static void Draw(SpriteBatch sb)
        {
            if (!Active)
                return;
            int tick = Tick;
            _forearm ??= ModContent.Request<Texture2D>(SpritePath + "Forearm", AssetRequestMode.ImmediateLoad);
            _wrist ??= ModContent.Request<Texture2D>(SpritePath + "Wrist", AssetRequestMode.ImmediateLoad);
            _palm ??= ModContent.Request<Texture2D>(SpritePath + "Palm", AssetRequestMode.ImmediateLoad);
            _finger ??= ModContent.Request<Texture2D>(SpritePath + "Finger", AssetRequestMode.ImmediateLoad);

            Pose pose = PoseAt(tick);
            // Свет — над полом: запястье и локоть большую часть сцены внутри тайлов, там темно
            Vector2 lit = new(pose.Grip.X, Math.Min(pose.Grip.Y, _emergeY - 16f));
            Color light = Lighting.GetColor(lit.ToTileCoordinates());
            Color color = Color.Lerp(light, Color.White, 0.35f);

            sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp,
                DepthStencilState.None, RasterizerState.CullNone, null, Main.GameViewMatrix.TransformationMatrix);
            // Под полом клешни не видно: она выходит из него, а не висит поверх тайлов
            SoAVfx.BeginClippedAbove(sb, _emergeY);
            // Ладонь накрывает и запястье, и шарнир пальца: суставы сидят в ней, а не висят рядом
            DrawPiece(sb, _forearm.Value, pose.Elbow, ForearmElbow, pose.ForearmRot, color);
            DrawPiece(sb, _wrist.Value, pose.Wrist, WristCenter, (pose.ForearmRot + pose.PalmRot) / 2f, color);
            DrawPiece(sb, _finger.Value, pose.Hinge, FingerHinge, pose.FingerRot, color);
            DrawPiece(sb, _palm.Value, pose.Wrist, PalmHeel, pose.PalmRot, color);
            SoAVfx.EndClipped(sb);
            sb.End();
        }

        // XNA при зеркалировании не отражает origin — отражаем сами, чтобы сустав остался на месте
        private static void DrawPiece(SpriteBatch sb, Texture2D tex, Vector2 joint, Vector2 origin, float rot, Color color)
        {
            if (Flip)
                origin.X = tex.Width - origin.X;
            sb.Draw(tex, joint - Main.screenPosition, null, color, rot, origin, 1f,
                Flip ? SpriteEffects.FlipHorizontally : SpriteEffects.None, 0f);
        }
    }
}
