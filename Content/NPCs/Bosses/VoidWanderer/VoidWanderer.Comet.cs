using System;
using System.IO;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Content.Projectiles.VoidWandererFight;

namespace SoADev.Content.NPCs.Bosses
{
    // Комета: снимает шляпу, припадает к земле — и нет его. Дальше он росчерк: CometCount раз пролетает через весь
    // экран сквозь то место, где игрок будет, каждый раз под новым углом. Путь показывает линия: сперва она едет вместе с
    // игроком, чуть впереди него, потом вспыхивает и стоит — отсюда и надо уйти.
    // След от него ещё горит, потом рассыпается пылью, и пыль летит за игроком (StarMote).
    public partial class VoidWanderer
    {
        private const int CometFirst = 32, CometCount = 5;
        private const int CometAim = 27, CometLock = 14, CometFly = 6, CometRest = 5, CometStep = CometAim + CometFly + CometRest;
        private const int CometLand = CometFirst + CometStep * CometCount, CometEnd = CometLand + 32;
        private const float CometReach = 1060f;         // от середины росчерка до его конца: за край экрана
        private const float CometWidth = 30f;
        private const float CometAhead = 15f;           // на столько тиков бега линия впереди игрока
        private const float CometTurn = 0.6f;           // угол от прошлого росчерка не меньше
        private const int CometRibbon = 46, CometCrumble = 12;      // сколько живёт след и когда сыплется пыль
        private const int CometMotes = 8;
        private const float CometMoteSpan = 620f;       // пыль — с той части следа, что возле игрока

        private readonly Vector2[] _cometFrom = new Vector2[CometCount], _cometTo = new Vector2[CometCount];

        private void SendComet(BinaryWriter writer)
        {
            for (int i = 0; i < CometCount; i++)
            {
                writer.WriteVector2(_cometFrom[i]);
                writer.WriteVector2(_cometTo[i]);
            }
        }

        private void ReceiveComet(BinaryReader reader)
        {
            for (int i = 0; i < CometCount; i++)
            {
                _cometFrom[i] = reader.ReadVector2();
                _cometTo[i] = reader.ReadVector2();
            }
        }

        private int CometNow => Timer < CometFirst ? -1 : Math.Min((int)(Timer - CometFirst) / CometStep, CometCount);

        // Тики росчерка i: до CometAim — луч, потом полёт, потом след
        private float CometClock(int i) => Timer - CometFirst - i * CometStep;

        private bool CometFlying => CometNow is >= 0 and < CometCount && CometClock(CometNow) is >= CometAim and <= CometAim + CometFly;

        private bool CometGone => Timer >= CometFirst && Timer < CometLand && !CometFlying;

        private int CometAct
        {
            get
            {
                if (Timer < CometFirst)
                    return Clip(Timer - 2f, BowFirst, [18, 30]);
                if (Timer >= CometLand)
                    return Timer < CometLand + 26 ? BowFirst + 2 : -1;
                if (!CometFlying)
                    return -1;
                Vector2 way = _cometTo[CometNow] - _cometFrom[CometNow];
                return FlyFrame(way, Timer);
            }
        }

        private void Comet(Player target)
        {
            if (Timer < CometFirst)
            {
                FaceTarget(target);
                NPC.velocity *= 0.86f;
                return;
            }
            if (Timer >= CometLand)
            {
                if (Timer == CometLand)
                {
                    // вышел из последнего росчерка и тормозит пятками
                    float side = MathF.Sign(_cometTo[CometCount - 1].X - _cometFrom[CometCount - 1].X);
                    NPC.Center = target.Center + new Vector2(side * 250f, -50f);
                    NPC.velocity = new Vector2(side * 13f, 0f);
                    NPC.direction = (int)side;
                    NPC.netOffset = Vector2.Zero;
                }
                NPC.velocity *= 0.88f;
                if (Timer >= CometEnd)
                    Finish(target);
                return;
            }

            NPC.velocity = Vector2.Zero;
            NPC.netOffset = Vector2.Zero;
            int k = CometNow;
            float t = CometClock(k);
            if (t == 0f && Server)
                AimComet(target, k);
            if (_cometFrom[k] == Vector2.Zero)
                return;             // точки ещё не доехали
            if (t is > 0f and <= CometLock)
            {
                // Линия едет за игроком, угол прежний; последнее слово — за сервером
                Vector2 half = (_cometTo[k] - _cometFrom[k]) / 2f, middle = Ahead(target, CometAhead);
                _cometFrom[k] = middle - half;
                _cometTo[k] = middle + half;
                if (t == CometLock && Server)
                    NPC.netUpdate = true;
            }
            NPC.Center = _cometFrom[k];
            if (t < CometAim)
                return;

            float p = MathHelper.Clamp((t - CometAim + 1f) / CometFly, 0f, 1f), was = MathHelper.Clamp((t - CometAim) / CometFly, 0f, 1f);
            Vector2 now = Vector2.Lerp(_cometFrom[k], _cometTo[k], p), before = Vector2.Lerp(_cometFrom[k], _cometTo[k], was);
            NPC.Center = now;
            NPC.direction = SideOf(_cometTo[k].X - _cometFrom[k].X);
            float at = 0f;
            if (MeAlive && t <= CometAim + CometFly
                && Collision.CheckAABBvLineCollision(Main.LocalPlayer.position, Main.LocalPlayer.Size, before, now, CometWidth * 2f, ref at))
                Strike(FigureDamage, before.X);
            if (t == CometAim + CometFly && Server)
                CrumbleComet(target, k);
        }

        // Угол — любой, но заметно другой, чем прошлый; середина — чуть впереди игрока
        private void AimComet(Player target, int k)
        {
            float last = k > 0 ? (_cometTo[k - 1] - _cometFrom[k - 1]).ToRotation() : 10f, angle;
            int tries = 0;
            do
                angle = Main.rand.NextFloat(MathHelper.TwoPi);
            while (k > 0 && MathF.Abs(MathF.Sin(angle - last)) < MathF.Sin(CometTurn) && ++tries < 20);
            Vector2 way = angle.ToRotationVector2(), middle = Ahead(target, CometAhead);
            _cometFrom[k] = middle - way * CometReach;
            _cometTo[k] = middle + way * CometReach;
            NPC.netUpdate = true;
        }

        private void CrumbleComet(Player target, int k)
        {
            Vector2 from = _cometFrom[k], way = Vector2.Normalize(_cometTo[k] - from), side = new(-way.Y, way.X);
            float near = Vector2.Dot(target.Center - from, way);
            for (int i = 0; i < CometMotes; i++)
            {
                Vector2 at = from + way * (near + (i - (CometMotes - 1) / 2f + Main.rand.NextFloat(-0.3f, 0.3f)) / CometMotes * CometMoteSpan * 2f);
                // у самого игрока пыль не рождается
                if (Vector2.Distance(at, target.Center) < 130f)
                    at += side * (Main.rand.NextBool() ? 130f : -130f);
                Throw(ModContent.ProjectileType<StarMote>(), at, side * Main.rand.NextFloat(-2.6f, 2.6f) + way * Main.rand.NextFloat(0f, 3f), MoteDamage,
                    CometCrumble + Main.rand.Next(10), Main.rand.NextFloat());
            }
        }

        // --- Рисунок и звук ---

        private Vector2 _cometStood;        // где стоял до первого росчерка

        private void CometSounds()
        {
            if (Timer < CometFirst)
                _cometStood = NPC.Center;
            if (Timer == 4f)
                SoundEngine.PlaySound(SoundID.Item25 with { Pitch = 0.2f, Volume = 0.7f }, NPC.Center);
            else if (Timer == CometFirst - 10)
                SoundEngine.PlaySound(SoundID.Item29 with { Pitch = 0.5f, Volume = 0.9f }, NPC.Center);
            else if (Heard(CometFirst))
            {
                SoundEngine.PlaySound(SoundID.Item8 with { Pitch = 0.3f, Volume = 1f }, NPC.Center);
                Burst(_frame, _facing, CornerAt(_cometStood, _facing), 4, 5f);
            }
            else if (Timer == CometLand + 1)
                SoundEngine.PlaySound(SoundID.DD2_MonkStaffGroundImpact with { Pitch = 0.2f, Volume = 0.8f }, NPC.Center);

            int k = CometNow;
            if (k is < 0 or >= CometCount)
                return;
            Vector2 middle = (_cometFrom[k] + _cometTo[k]) / 2f;
            if (CometClock(k) == 2f)
                SoundEngine.PlaySound(SoundID.Item25 with { Pitch = 0.1f + k * 0.12f, Volume = 0.6f, MaxInstances = 3 }, middle);
            else if (CometClock(k) == CometLock)
                SoundEngine.PlaySound(SoundID.Item29 with { Pitch = 0.45f + k * 0.08f, Volume = 0.6f, MaxInstances = 3 }, middle);
            else if (CometClock(k) == CometAim)
            {
                SoundEngine.PlaySound(SoundID.DD2_BetsyWindAttack with { Pitch = 0.35f + k * 0.06f, Volume = 1f, MaxInstances = 3 }, middle);
                SoundEngine.PlaySound(SoundID.Item9 with { Pitch = -0.4f, Volume = 0.7f, MaxInstances = 3 }, middle);
                ScreenShake.Punch(middle, Vector2.Normalize(_cometTo[k] - _cometFrom[k]), 9f, 10f, 14, 2200f, "SoADev:WandererComet");
                CameraFocusFx.ZoomPunch(0.025f);
                WandererNight.Pulse(middle, 0.7f);
                SowAlong(_cometFrom[k], _cometTo[k]);
            }
        }

        // Где росчерк вошёл в землю возле игрока, вспыхивает трава
        private static void SowAlong(Vector2 from, Vector2 to)
        {
            if (MathF.Abs(to.Y - from.Y) < 40f)
                return;
            int row = WandererNight.SurfaceAt((int)(Main.LocalPlayer.Center.X / 16f), (int)(Main.LocalPlayer.Center.Y / 16f) - 6, 40);
            float t = (row * 16f - from.Y) / (to.Y - from.Y);
            if (row > 0 && t is > 0f and < 1f)
                WandererSteps.Sow(new Vector2(MathHelper.Lerp(from.X, to.X, t), row * 16f - 20f), 90f, 7);
        }

        // Тело и след рисует шейдер (WandererNight.DrawComet), голову — звезда. Без шейдера остаются полосы света
        private void DrawComet(SpriteBatch sb)
        {
            for (int i = 0; i < CometCount; i++)
            {
                float t = CometClock(i);
                if (t < 0f || t > CometAim + CometFly + CometRibbon || _cometFrom[i] == Vector2.Zero)
                    continue;
                if (t < CometAim)
                {
                    // линия вытягивается с той стороны, откуда он выйдет
                    DrawAim(sb, _cometFrom[i], _cometTo[i], Ease(Ramp(t, 0f, 9f)), Ramp(t, CometLock, CometAim), Pulse(Ramp(t, CometLock - 1, CometLock + 9)), t, false, 1f, i);
                    continue;
                }
                float head = MathHelper.Clamp((t - CometAim + 1f) / CometFly, 0f, 1f), age = MathF.Max(0f, t - CometAim - CometFly) / CometRibbon;
                if (WandererNight.DrawComet(sb, _cometFrom[i], _cometTo[i], head < 1f ? head : 1.2f, age, CometWidth, i * 0.37f + 0.11f))
                {
                    if (head < 1f)
                        DrawStar(sb, Snap(Vector2.Lerp(_cometFrom[i], _cometTo[i], head)), 9, false, 1f, 1f, 1f);
                    continue;
                }
                float thin = 1f - age;
                DrawBeam(sb, _cometFrom[i], _cometTo[i], 0f, head, (int)(30f * thin * thin) + 2, IrisColor(i * 0.21f + age) * (0.42f * thin), age, i);
                DrawBeam(sb, _cometFrom[i], _cometTo[i], 0f, head, (int)(17f * thin * thin) + 1, RayColor * (0.8f * thin), age, i + 7);
                DrawBeam(sb, _cometFrom[i], _cometTo[i], 0f, head, (int)(8f * thin * thin) + 1, Color.White * thin, age, i + 13);
            }
        }

        // Полоса света в арт-пикселях от a до b, толщиной thick; из неё видно только то, что на экране.
        // age 0..1 — осыпается: клетки выпадают по одной и расходятся от линии
        private static void DrawBeam(SpriteBatch sb, Vector2 a, Vector2 b, float from, float to, int thick, Color color, float age, int salt)
        {
            Vector2 way = (b - a) / 2f;
            bool wide = MathF.Abs(way.X) > MathF.Abs(way.Y);
            int steps = (int)MathF.Max(MathF.Abs(way.X), MathF.Abs(way.Y));
            if (steps < 1 || color.PackedValue == 0)
                return;
            // поперечник считается по перпендикуляру, а клетки ставятся столбиком или строкой
            int cell = thick > 2 ? 2 : 1;
            int across = Math.Max(1, (int)(thick * way.Length() / steps));
            Rectangle seen = new((int)Eye.X - 60, (int)Eye.Y - 60, Main.screenWidth + 120, Main.screenHeight + 120);
            Vector2 normal = Vector2.Normalize(new Vector2(-way.Y, way.X));
            for (int i = (int)(steps * from); i < steps * to; i += cell)
            {
                Vector2 p = a + way * (2f * i / steps);
                if (!seen.Contains((int)p.X, (int)p.Y))
                    continue;
                int size = across;
                if (age > 0f)
                {
                    float luck = Hash(i + salt * 131);
                    if (luck < age * 1.15f)
                        continue;
                    p += normal * ((Hash(i * 3 + salt) - 0.5f) * age * age * 90f);
                    size = Math.Max(1, (int)(across * (0.5f + luck * 0.5f)));
                }
                p = Snap(p);
                if (wide)
                    Pixels(sb, p - new Vector2(0f, size / 2 * 2), cell * 2, size * 2, color);
                else
                    Pixels(sb, p - new Vector2(size / 2 * 2, 0f), size * 2, cell * 2, color);
            }
        }
    }
}
