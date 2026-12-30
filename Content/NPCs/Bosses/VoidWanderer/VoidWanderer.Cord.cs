using System;
using System.IO;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;

namespace SoADev.Content.NPCs.Bosses
{
    // Шнурок: развязывает мешок, раскручивает золотой шнурок над головой и бросает петлёй. Петля летит за
    // игроком, пока не поймает или пока не кончится бросок; пойманного подтягивает и душит.
    // Вырваться — распустить узлы: нажать клавиши в том порядке, в каком они висят на шнурке
    // (WandererHoldPlayer, подсказка — WandererCordHint). Успел — шнурок лопнул, скиталец отлетел оглушённый.
    // Не успел — рвёт на себя и сразу бежит навстречу.
    public partial class VoidWanderer
    {
        private const int CordGrab = 10, CordPull = 20, CordStretch = 30, CordThrow = 60;
        private const int CordSeek = 100;               // столько летит петля
        internal const int CordHold = 270;              // столько держит
        private const int CordChokeEvery = 60;
        private const int CordChoke = 16, CordYank = 74;
        private const int CordFreeDaze = 70;
        private const float CordCatch = 34f;

        private Vector2 _loop, _loopSpeed;
        private int _caught = -1;       // кого держит петля
        private float _caughtAt;
        private bool _yanked;           // рывок уже ударил: клиент ещё несколько тиков ждёт пакет сервера

        private void SendCord(BinaryWriter writer)
        {
            writer.WriteVector2(_loop);
            writer.WriteVector2(_loopSpeed);
            writer.Write((short)_caught);
            writer.Write(_caughtAt);
        }

        private void ReceiveCord(BinaryReader reader)
        {
            _loop = reader.ReadVector2();
            _loopSpeed = reader.ReadVector2();
            _caught = reader.ReadInt16();
            _caughtAt = reader.ReadSingle();
        }

        internal bool Holds(Player player) => State == EState.Cord && _caught == player.whoAmI;

        // Сколько уже держит, 0..1
        internal float HeldShare => MathHelper.Clamp((Timer - _caughtAt) / CordHold, 0f, 1f);

        // Где висит пойманный: перед скитальцем, ноги над землёй
        private Vector2 NoosePoint => NPC.Center + new Vector2(NPC.direction * 210f, -46f + MathF.Sin(Timer * 0.07f) * 6f);

        private int CordAct
        {
            get
            {
                if (Timer < CordGrab)
                    return UntieFirst;
                if (Timer < CordPull)
                    return UntieFirst + 1;
                if (Timer < CordStretch)
                    return UntieFirst + 2;
                if (Timer < CordThrow - 4)
                    return UntieFirst + 3;
                if (_caught < 0)
                    return UntieFirst + 4;
                // тянет рывками: дёрнул — перехватил
                float t = (Timer - _caughtAt) % CordChokeEvery;
                return UntieFirst + (t > CordChokeEvery - 14 || t < 8f ? 5 : 4);
            }
        }

        private void Cord(Player target)
        {
            if (_caught >= 0)
            {
                Strangle();
                return;
            }
            _yanked = false;
            FaceTarget(target);
            StepTo(target.Center + new Vector2(Side * 330f, -WalkHeight));
            if (Timer < CordThrow)
                return;
            if (Timer == CordThrow)
            {
                _loop = WhirlPoint;
                _loopSpeed = (target.Center - _loop).SafeNormalize(Vector2.UnitX) * 15f;
                NPC.velocity += new Vector2(NPC.direction * 4f, 0f);
            }

            // Петля разгоняется и доворачивает всё круче: от первого броска можно увернуться, убежать — нет
            float t = Timer - CordThrow;
            Vector2 way = (target.Center - _loop).SafeNormalize(Vector2.UnitX);
            _loopSpeed = Vector2.Lerp(_loopSpeed, way * MathF.Min(15f + t * 0.2f, 27f), MathF.Min(0.06f + t * 0.0016f, 0.2f));
            _loop += _loopSpeed;
            if (!Server)
                return;
            if (!target.dead && Vector2.Distance(_loop, target.Center) < CordCatch)
            {
                _caught = target.whoAmI;
                _caughtAt = Timer;
                NPC.netUpdate = true;
            }
            else if (t > CordSeek)
                Finish(target);
        }

        private void Strangle()
        {
            Player prey = Main.player[_caught];
            NPC.velocity *= 0.85f;
            float t = Timer - _caughtAt;
            if (!prey.active || prey.dead)
            {
                if (Server)
                    Finish(Target);
                return;
            }
            if (t <= 1f)
                NPC.direction = SideOf(prey.Center.X - NPC.Center.X);
            Side = -NPC.direction;
            if (t < CordHold)
                return;
            // Узлы не распустил: рывок на себя и бег навстречу
            if (!_yanked && _caught == Main.myPlayer && MeAlive)
            {
                _yanked = true;
                Main.LocalPlayer.immune = false;
                Strike(CordYank, NPC.Center.X);
                Main.LocalPlayer.velocity = new Vector2(-NPC.direction * 6f, -7f);
            }
            Enter(EState.Dash, DashShortStart);
        }

        // Игрок этой машины в петле: висит, душат. Узлы распускает WandererHoldPlayer
        private void NooseHolds(Player me, WandererHoldPlayer hold)
        {
            if (_yanked)
                return;                     // уже дёрнул: петля не гасит бросок, пока едет пакет
            Vector2 way = NoosePoint + hold.Jerk - me.Center;
            me.velocity = way * 0.16f;
            if (me.velocity.Length() > 17f)
                me.velocity = Vector2.Normalize(me.velocity) * 17f;
            me.velocity.Y -= me.gravity * me.gravDir;
            me.fallStart = me.fallStart2 = (int)(me.position.Y / 16f);
            me.direction = -NPC.direction;
            me.RemoveAllGrapplingHooks();
            float t = Timer - _caughtAt;
            if (t > 20f && t < CordHold - 10 && t % CordChokeEvery == 0f)
            {
                me.immune = false;
                me.immuneTime = 0;
                Strike(CordChoke, NPC.Center.X);
            }
        }

        // Распустил последний узел: зовёт игрок со своей машины
        internal void Unravel(Player player)
        {
            if (Main.netMode == NetmodeID.MultiplayerClient)
            {
                ModPacket packet = Mod.GetPacket();
                packet.Write((byte)SoAPacketType.WandererFreed);
                packet.Write((byte)NPC.whoAmI);
                packet.Send();
            }
            else
                Freed(player.whoAmI);
        }

        internal static void ReceiveFreed(BinaryReader reader, int whoAmI)
        {
            VoidWanderer boss = Of(reader.ReadByte());
            if (Main.netMode == NetmodeID.Server)
                boss?.Freed(whoAmI);
        }

        private void Freed(int player)
        {
            if (State != EState.Cord || _caught != player)
                return;
            NPC.velocity = new Vector2(-NPC.direction * 9f, -2f);
            Daze(CordFreeDaze);
        }

        // --- Рисунок и звук ---

        private void CordSounds()
        {
            if (Timer == CordGrab)
                SoundEngine.PlaySound(SoundID.Item32 with { Pitch = -0.4f, Volume = 0.8f }, NPC.Center);
            else if (Timer == CordPull)
                SoundEngine.PlaySound(SoundID.Item37 with { Pitch = 0.6f, Volume = 0.6f }, NPC.Center);
            else if (Timer > CordStretch && Timer < CordThrow && (Timer - CordStretch) % 10f == 0f)
                SoundEngine.PlaySound(SoundID.Item7 with { Pitch = -0.2f + Ramp(Timer, CordStretch, CordThrow) * 0.5f, Volume = 0.9f, MaxInstances = 3 }, NPC.Center);
            else if (Timer == CordThrow)
                SoundEngine.PlaySound(SoundID.Item152 with { Pitch = 0.1f, Volume = 1f }, NPC.Center);
            if (_caught < 0)
                return;
            float t = Timer - _caughtAt;
            Vector2 at = Main.player[_caught].Center;
            if (t == 1f)
            {
                SoundEngine.PlaySound(SoundID.Item153 with { Pitch = -0.3f, Volume = 1f }, at);
                Shake(at, 6f);
            }
            else if (t % CordChokeEvery == CordChokeEvery - 10)
                SoundEngine.PlaySound(SoundID.Item32 with { Pitch = -0.6f + HeldShare * 0.8f, Volume = 0.9f }, at);
        }

        private void CordDust()
        {
            // развязанный узел искрит золотом
            if (Timer > CordGrab && Timer < CordThrow)
            {
                Vector2 at = Timer < CordStretch ? (StarWorld(Star.HandNear) + StarWorld(Star.HandFar)) / 2f : WhirlPoint + WhirlOffset(Timer);
                Dust.NewDustPerfect(at + Main.rand.NextVector2Circular(10f, 8f), DustID.GoldCoin, Main.rand.NextVector2Circular(1.4f, 1.4f), 0, default, 1f).noGravity = true;
            }
            else if (_caught < 0 && Timer > CordThrow)
                Dust.NewDustPerfect(_loop + Main.rand.NextVector2CircularEdge(22f, 12f), DustID.GoldCoin, _loopSpeed * 0.1f, 0, default, 1f).noGravity = true;
        }

        // Середина круга над шляпой, по которому ходит петля
        private Vector2 WhirlPoint => (StarWorld(Star.CrownBack) + StarWorld(Star.CrownFront)) / 2f - new Vector2(0f, 56f);

        private static Vector2 WhirlOffset(float t) => new(MathF.Cos(t * 0.42f) * 78f, MathF.Sin(t * 0.42f) * 22f);

        private void DrawCord(SpriteBatch sb)
        {
            Vector2 near = StarWorld(Star.HandNear), far = StarWorld(Star.HandFar);
            Vector2 clasp = PointIn(CornerAt(NPC.Center, _facing), _facing, StarAt(_frame, (int)Star.Clasp));
            if (Timer < CordPull)
            {
                Rope(sb, clasp, near, 10f, Ramp(Timer, 4f, CordGrab));
                return;
            }
            if (Timer < CordStretch)
            {
                // вытянул и натянул между рук
                Rope(sb, near, far, 14f * (1f - Ramp(Timer, CordPull, CordStretch)), 1f);
                Rope(sb, far, far + new Vector2(8f, 34f), 4f, 1f);
                return;
            }
            if (Timer < CordThrow)
            {
                Vector2 at = WhirlPoint + WhirlOffset(Timer);
                // за петлёй по кругу тянется золотой след
                for (int i = 10; i > 0; i--)
                {
                    Vector2 a = WhirlPoint + WhirlOffset(Timer - i * 0.6f), b = WhirlPoint + WhirlOffset(Timer - (i - 1) * 0.6f);
                    Rope(sb, a, b, 0f, 0.55f * (1f - i / 11f));
                }
                Rope(sb, near, at, -18f, 1f);
                DrawLoop(sb, at, 24f, 12f, 1f);
                return;
            }
            if (_caught >= 0)
            {
                // сама петля — на шее игрока, поверх него (WandererNooseLayer)
                Player prey = Main.player[_caught];
                float tug = (Timer - _caughtAt) % CordChokeEvery;
                Rope(sb, near, prey.Center - new Vector2(0f, 8f), tug > CordChokeEvery - 14 ? 0f : 16f, 1f);
                return;
            }
            float left = 1f - Ramp(Timer, CordThrow + CordSeek - 10, CordThrow + CordSeek);
            Rope(sb, near, _loop, 26f, left);
            for (int i = 3; i > 0; i--)
                DrawLoop(sb, _loop - _loopSpeed * i * 0.7f, 26f, 14f, 0.22f * (4 - i) * left);
            DrawLoop(sb, _loop, 26f + 3f * MathF.Sin(Timer * 0.5f), 14f, left);
        }

        private static void DrawLoop(SpriteBatch sb, Vector2 center, float width, float height, float alpha)
        {
            for (int pass = 0; pass < 2; pass++)
            {
                var pen = new Pen(sb, (pass == 0 ? GoldEdge : Gold) * alpha, pass == 0 ? 4 : 2);
                for (float a = 0f; a <= MathHelper.TwoPi + 0.05f; a += 0.05f)
                {
                    Vector2 p = center + new Vector2(MathF.Cos(a) * width, MathF.Sin(a) * height);
                    pen.Put((int)MathF.Floor(p.X / 2f), (int)MathF.Floor(p.Y / 2f));
                }
                pen.Lift();
            }
            DrawStar(sb, Snap(center + new Vector2(0f, height)), 3, true, 1f, 0.3f, alpha);
        }

        // Шнурок между двумя точками, провисает на sag
        private static void Rope(SpriteBatch sb, Vector2 a, Vector2 b, float sag, float alpha)
        {
            if (alpha <= 0f)
                return;
            for (int pass = 0; pass < 2; pass++)
            {
                var pen = new Pen(sb, (pass == 0 ? GoldEdge : Gold) * alpha, pass == 0 ? 2 : 0);
                int steps = (int)(Vector2.Distance(a, b) / 1.6f) + 1;
                for (int i = 0; i <= steps; i++)
                {
                    float t = i / (float)steps;
                    Vector2 p = Vector2.Lerp(a, b, t) + new Vector2(0f, MathF.Sin(t * MathHelper.Pi) * sag);
                    pen.Put((int)MathF.Floor(p.X / 2f), (int)MathF.Floor(p.Y / 2f));
                }
                pen.Lift();
            }
        }

        // Петли на шее пойманного, loops штук: рисуются поверх него
        internal static void DrawNoose(Action<Rectangle, Color> put, Vector2 neck, int loops, float shake)
        {
            for (int i = 0; i < loops; i++)
            {
                Vector2 at = Snap(neck + new Vector2(MathF.Sin(shake + i * 2f) * 2f, i * 6f - (loops - 1) * 2f));
                int half = 9 + i % 2 * 2;
                for (int x = -half; x <= half; x++)
                {
                    // передняя половина витка, чуть провисает
                    int y = (int)MathF.Round(MathF.Cos(x / (float)half * MathHelper.PiOver2) * 2f);
                    var cell = new Rectangle((int)at.X + x * 2, (int)at.Y + y * 2, 2, 2);
                    put(new Rectangle(cell.X - 2, cell.Y - 2, 6, 6), GoldEdge);
                }
                for (int x = -half; x <= half; x++)
                {
                    int y = (int)MathF.Round(MathF.Cos(x / (float)half * MathHelper.PiOver2) * 2f);
                    put(new Rectangle((int)at.X + x * 2, (int)at.Y + y * 2, 2, 4), (x + i) % 4 == 0 ? Color.White : x % 2 == 0 ? Gold : GoldDark);
                }
            }
        }
    }
}
