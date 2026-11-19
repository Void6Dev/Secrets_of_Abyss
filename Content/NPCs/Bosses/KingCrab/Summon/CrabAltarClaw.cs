using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;
using SoA.Common.Graphics;
using SoA.Common.Graphics.Particles;

namespace SoA.Content.NPCs.Bosses.KingCrab
{
    // КЛЕШНЯ У АЛТАРЯ (фаза призыва Snatch, любой призыв с переносом). У алтаря король
    // целиком не помещается — тесно, вода, корпус галеона, — поэтому из-под пола под призвавшим
    // поднимается одна его клешня: раскрытая встаёт вокруг игрока, смыкается, поднимает, замахивается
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
        private const int LiftEndTick = 74;    // подняла
        private const int ThrowTick = 92;      // бросок
        private const int CloseTicks = 3;

        private const float Scale = 1.5f;      // как рука короля (ArmScale)
        private const float RiseDepth = 330f;  // откуда поднимается: столько px под точкой выхода
        private const float LiftPx = 110f;
        private const float WindupAngle = 0.45f;
        private const float ThrowAngle = 0.75f;
        private const float OpenAngle = 0.55f;
        private const float FloorSearchTiles = 8f;

        // Те же точки спрайтов, что в риге короля (King_crab.Rig.cs, King_crab.Feast.cs)
        private static readonly Vector2 BaseShoulder = new(57f, 15f);
        private static readonly Vector2 BaseHinge = new(66f, 53f);
        private static readonly Vector2 TipHinge = new(10f, 15f);
        private static readonly Vector2 BaseGrip = new(100f, 68f);

        private const float ThrowSpeedX = 9f;
        private const float ThrowLift = 13f;

        private static Asset<Texture2D> _base;
        private static Asset<Texture2D> _tip;

        private static bool _active;
        private static int _grabbed = -1;
        private static Vector2 _anchor;   // центр игрока на входе в фазу
        private static float _emergeY;    // пол (или вода) под ним: ниже клешня не рисуется
        private static int _sea;          // куда бросает
        private static int _lastTick = -1;

        internal static bool Active => _active && CrabSummonSystem.CurrentPhase == SummonPhase.Snatch;
        private static int Tick => CrabSummonSystem.PhaseTicks;
        private static bool Flip => _sea < 0; // клешня раскрыта к морю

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

        private static float Ease(float t) => 1f - (1f - t) * (1f - t);

        // Поворот основания: клешня смотрит вверх; на замахе отклоняется от моря, на броске — к нему
        private static float BaseRot(int tick)
        {
            float up = Flip ? MathHelper.PiOver2 : -MathHelper.PiOver2;
            float lean = 0f;
            if (tick >= LiftEndTick && tick < ThrowTick)
                lean = -WindupAngle * Ease((tick - LiftEndTick) / (float)(ThrowTick - LiftEndTick));
            else if (tick >= ThrowTick)
                lean = MathHelper.Lerp(-WindupAngle, ThrowAngle, Ease(Math.Min(1f, (tick - ThrowTick) / 5f)));
            // Наклон к морю: в мировых координатах + по часовой, если море справа
            return up + lean * _sea;
        }

        private static float Open(int tick)
        {
            if (tick < GrabTick - CloseTicks)
                return 1f;
            if (tick < GrabTick)
                return 1f - (tick - (GrabTick - CloseTicks)) / (float)CloseTicks;
            if (tick < ThrowTick)
                return 0f;
            return Math.Min(1f, (tick - ThrowTick) / 3f);
        }

        private static Vector2 Offset(Vector2 tex, float rot)
            => (new Vector2(Flip ? -tex.X : tex.X, tex.Y) * Scale).RotatedBy(rot);

        private static Vector2 Wrist(int tick)
        {
            // В конце подъёма точка хвата — ровно на игроке
            float restRot = Flip ? MathHelper.PiOver2 : -MathHelper.PiOver2;
            Vector2 rest = _anchor - Offset(BaseGrip - BaseShoulder, restRot);
            if (tick < RiseEndTick)
                return rest + new Vector2(0f, RiseDepth * (1f - Ease(tick / (float)RiseEndTick)));
            if (tick < GrabTick)
                return rest;
            if (tick < ThrowTick)
            {
                float lift = LiftPx * Ease(Math.Min(1f, (tick - GrabTick) / (float)(LiftEndTick - GrabTick)));
                Vector2 shake = tick < LiftEndTick ? new Vector2((tick % 4 < 2 ? 1f : -1f) * 2f, 0f) : Vector2.Zero;
                return rest - new Vector2(0f, lift) + shake;
            }
            float sink = RiseDepth * 1.2f * Ease((tick - ThrowTick) / (float)(TotalTicks - ThrowTick));
            return rest - new Vector2(0f, LiftPx) + new Vector2(0f, sink);
        }

        // Где игрок висит в клешне (на тике tick)
        internal static Vector2 Grip(int tick) => Wrist(tick) + Offset(BaseGrip - BaseShoulder, BaseRot(tick));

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
                player.velocity = new Vector2(_sea * ThrowSpeedX, -ThrowLift);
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
            if (tick == ThrowTick)
            {
                Vector2 grip = Grip(tick);
                SoundEngine.PlaySound(CrabSounds.KingClawSwing with { Pitch = -0.4f }, grip);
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
            _base ??= ModContent.Request<Texture2D>("SoA/Content/NPCs/Bosses/KingCrab/KingCrabClawBase", AssetRequestMode.ImmediateLoad);
            _tip ??= ModContent.Request<Texture2D>("SoA/Content/NPCs/Bosses/KingCrab/KingCrabClawTip", AssetRequestMode.ImmediateLoad);
            Texture2D baseTex = _base.Value;
            Texture2D tipTex = _tip.Value;

            Vector2 wrist = Wrist(tick);
            float rot = BaseRot(tick);
            float side = Flip ? 1f : -1f;
            float tipRot = rot + side * Open(tick) * OpenAngle;
            Vector2 hinge = wrist + Offset(BaseHinge - BaseShoulder, rot);
            SpriteEffects fx = Flip ? SpriteEffects.FlipHorizontally : SpriteEffects.None;
            Vector2 baseOrigin = Flip ? new Vector2(baseTex.Width - BaseShoulder.X, BaseShoulder.Y) : BaseShoulder;
            Vector2 tipOrigin = Flip ? new Vector2(tipTex.Width - TipHinge.X, TipHinge.Y) : TipHinge;
            Color light = Lighting.GetColor(wrist.ToTileCoordinates());
            Color color = Color.Lerp(light, Color.White, 0.35f);

            sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp,
                DepthStencilState.None, RasterizerState.CullNone, null, Main.GameViewMatrix.TransformationMatrix);
            // Под полом клешни не видно: она выходит из него, а не висит поверх тайлов
            SoAVfx.BeginClippedAbove(sb, _emergeY);
            sb.Draw(tipTex, hinge - Main.screenPosition, null, color, tipRot, tipOrigin, Scale, fx, 0f);
            sb.Draw(baseTex, wrist - Main.screenPosition, null, color, rot, baseOrigin, Scale, fx, 0f);
            SoAVfx.EndClipped(sb);
            sb.End();
        }
    }
}
