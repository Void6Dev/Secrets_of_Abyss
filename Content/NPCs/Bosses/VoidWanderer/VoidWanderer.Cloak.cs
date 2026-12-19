using System;
using System.IO;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;
using SoA.Common.Systems.CloakArena;
using SoA.Content.Projectiles.VoidWandererFight;

namespace SoA.Content.NPCs.Bosses
{
    // Внутри мешка: переворот и краденые пушки
    public partial class VoidWanderer
    {
        // --- Мешок переворачивают: несколько секунд все падают к своду, мимо летит его добро ---

        private const int FlipWarn = 66, FlipTicks = 165, FlipEnd = FlipWarn + FlipTicks + 40;
        private const int FlipLuggageGap = 6;
        private const float FlipLuggageLead = 620f;     // откуда падает: столько до игрока, за краем экрана
        private const int FlipSoftLanding = 150;

        private bool Flipped => State == EState.Flip && Timer >= FlipWarn && Timer < FlipWarn + FlipTicks;

        // Ухватился за край мира — и рванул вниз; в конце так же ставит всё на место
        private int FlipAct
        {
            get
            {
                if (Timer >= 14f && Timer < FlipWarn + 18)
                    return HeaveFirst + (Timer < FlipWarn - 3 ? 0 : 1);
                float back = Timer - FlipWarn - FlipTicks;
                return back is >= -20f and < 18f ? HeaveFirst + (back < -2f ? 0 : 1) : -1;
            }
        }

        private void Flip(Player target)
        {
            FaceTarget(target);
            StepTo(target.Center + new Vector2(Side * (WalkDistance + 90f), 0f));
            NPC.velocity *= 0.95f;
            if (Flipped)
            {
                foreach (Player player in Main.ActivePlayers)
                {
                    if (CloakArenaSystem.InRect(player.Center))
                        player.forcedGravity = 3;
                }
                if (MeAlive && CloakArenaSystem.InRect(Main.LocalPlayer.Center))
                    Main.LocalPlayer.GetModPlayer<CloakArenaPlayer>().LandSoftly(FlipSoftLanding);
                if (Server && Timer % FlipLuggageGap == 0f && Timer < FlipWarn + FlipTicks - 20)
                    TossLuggage(target);
            }
            if (Timer >= FlipEnd)
                Finish(target);
        }

        // Со стороны пола, но не дальше края экрана: иначе всё разбивается о причал, не долетев
        private void TossLuggage(Player target)
        {
            float floor = (CloakArenaSystem.Area.Bottom - 7) * 16f;
            for (int tries = 0; tries < 6; tries++)
            {
                Vector2 at = new(target.Center.X + Main.rand.NextFloat(-520f, 520f), MathF.Min(floor, target.Center.Y + FlipLuggageLead + Main.rand.NextFloat(-60f, 60f)));
                if (!CloakArenaSystem.Inside(at) || Collision.SolidCollision(at - new Vector2(12f), 24, 24))
                    continue;
                Throw(ModContent.ProjectileType<TossedLuggage>(), at, new Vector2(Main.rand.NextFloat(-0.6f, 0.6f), -4f), LuggageDamage, Main.rand.Next(TossedLuggage.Kinds));
                return;
            }
        }

        // Мимо несутся звёзды: видно, куда теперь падать
        private void DrawFlip(SpriteBatch sb)
        {
            float power = Flipped ? Ramp(Timer, FlipWarn, FlipWarn + 12) : 0.45f * Ramp(Timer, 10f, FlipWarn);
            if (Timer >= FlipWarn + FlipTicks)
                power = 1f - Ramp(Timer, FlipWarn + FlipTicks, FlipWarn + FlipTicks + 14);
            if (power <= 0f)
                return;
            Vector2 corner = Main.screenPosition;
            int wide = Main.screenWidth, high = Main.screenHeight + 400;
            for (int i = 0; i < 90; i++)
            {
                float speed = (6f + 16f * Hash(i + 300)) * (Flipped ? 1f : 0.25f);
                // привязаны к миру, а не к экрану: с игроком не едут
                float x = corner.X + Wrap(Hash(i) * wide * 1.7f - corner.X * 0.7f, wide);
                float y = corner.Y - 200f + Wrap(Hash(i + 77) * high - Timer * speed - corner.Y, high);
                if (!CloakArenaSystem.Inside(new Vector2(x, y)))
                    continue;
                int length = (int)(speed * 3.2f * power);
                Color tone = IrisColor(Hash(i + 9));
                Pixels(sb, Snap(new Vector2(x, y)), 2, length / 2 * 2 + 2, tone * (0.35f * power));
                Pixels(sb, Snap(new Vector2(x, y)), 2, 4, Color.White * (0.6f * power));
            }

            static float Wrap(float v, float size) => v - MathF.Floor(v / size) * size;
        }

        private void FlipSounds()
        {
            if (Timer == 4f)
                SoundEngine.PlaySound(SoundID.DD2_EtherianPortalDryadTouch with { Pitch = -0.5f, Volume = 1f });
            else if (Timer == FlipWarn)
            {
                SoundEngine.PlaySound(SoundID.DD2_BetsyWindAttack with { Pitch = -0.2f, Volume = 0.9f });
                Shake(Main.LocalPlayer.Center, 8f);
            }
            else if (Timer == FlipWarn + FlipTicks)
            {
                SoundEngine.PlaySound(SoundID.DD2_BetsyWindAttack with { Pitch = 0.2f, Volume = 0.7f });
                Shake(Main.LocalPlayer.Center, 5f);
            }
            else if (Timer < FlipWarn && Timer % 16f == 0f)
                Shake(Main.LocalPlayer.Center, 1f + 3f * Timer / FlipWarn);
        }

        // --- Краденые пушки: висят вокруг игрока на звёздных нитях, он дёргает за нить — пушка стреляет ---
        // Пушки едут за игроком; за CannonLock тиков до выстрела встают, а звезда отмечает, куда
        // упадёт ядро. Ядра летят сквозь всё и рвутся ровно на отметке. Ритм: поодиночке, парами, все разом —
        // в последнем залпе в кольце взрывов остаётся одна дыра.

        private const int CannonCount = 6;
        private const int CannonPull = 34, CannonLock = 26;
        // Когда стреляют и кто (биты)
        private static readonly (int At, int Who)[] CannonVolleys =
        {
            (76, 1), (94, 8), (112, 4), (130, 32), (158, 18), (186, 9), (214, 36), (262, 63)
        };
        private const int CannonAll = 262, CannonEnd = CannonAll + 62;
        private const float CannonNear = 330f, CannonFar = 410f, CannonTight = 170f;
        private const float CannonRing = 138f;          // взрывы последнего залпа: кольцо вокруг игрока
        private const int CannonDaze = 80;

        private struct Gun
        {
            public Vector2 At, Mark;
            public float Aim, Kick;
        }

        private readonly Gun[] _guns = new Gun[CannonCount];
        private static Asset<Texture2D> _gunSprite;

        private void SendGuns(BinaryWriter writer)
        {
            foreach (Gun gun in _guns)
            {
                writer.WriteVector2(gun.At);
                writer.WriteVector2(gun.Mark);
            }
        }

        private void ReceiveGuns(BinaryReader reader)
        {
            for (int i = 0; i < CannonCount; i++)
            {
                _guns[i].At = reader.ReadVector2();
                _guns[i].Mark = reader.ReadVector2();
            }
        }

        // Тики до её ближайшего выстрела; volley — какой он. После последнего — минус
        private float CannonWait(int i, out int volley)
        {
            for (volley = 0; volley < CannonVolleys.Length; volley++)
            {
                if ((CannonVolleys[volley].Who & 1 << i) != 0 && CannonVolleys[volley].At >= Timer)
                    return CannonVolleys[volley].At - Timer;
            }
            return -1f;
        }

        // Дёргает за нить рукой: упала ближняя, дальняя или обе
        private int CannonsAct
        {
            get
            {
                if (Timer < 12f || Timer > CannonEnd - 24)
                    return -1;
                for (int v = 0; v < CannonVolleys.Length; v++)
                {
                    float since = Timer - CannonVolleys[v].At;
                    if (since is >= -2f and < 11f)
                        return PuppetFirst + (v == CannonVolleys.Length - 1 || v >= 4 ? 3 : 1 + v % 2);
                }
                return PuppetFirst;
            }
        }

        private void Cannons(Player target)
        {
            FaceTarget(target);
            StepTo(target.Center + new Vector2(Side * (WalkDistance + 190f), -WalkHeight - 60f));     // за кольцом пушек
            for (int i = 0; i < CannonCount; i++)
            {
                ref Gun gun = ref _guns[i];
                if (Timer == 1f)
                    gun = new Gun { At = NPC.Center, Aim = Roll(i, 0f, MathHelper.TwoPi) };
                gun.Kick *= 0.86f;
                float wait = CannonWait(i, out int volley);
                if (wait < 0f)
                {
                    gun.At += new Vector2(0f, Ramp(Timer, CannonAll + 20, CannonEnd) * 3f);
                    continue;
                }
                if (wait > CannonLock)
                {
                    // Новый выстрел — новое место; пока не встала, держится у игрока
                    float angle = (i + Roll(i * 9 + volley, -0.32f, 0.32f)) / CannonCount * MathHelper.TwoPi + Roll(60 + volley, 0f, MathHelper.TwoPi);
                    Vector2 way = angle.ToRotationVector2();
                    float far = Roll(i + volley * 11 + 20, CannonNear, CannonFar);
                    while (far > CannonTight && !CloakArenaSystem.Inside(target.Center + way * (far + 60f)))
                        far -= 10f;         // за подкладкой её не видно
                    Vector2 spot = target.Center + way * far;
                    gun.At = Vector2.Lerp(gun.At, spot, Timer < CannonPull ? 0.1f : 0.16f) + target.velocity * Ramp(Timer, 10f, CannonPull);
                    gun.Mark = CannonMark(target, i, volley);
                }
                else if (wait == CannonLock && Server)
                    NPC.netUpdate = true;
                gun.Aim = gun.Aim.AngleLerp((gun.Mark - gun.At).ToRotation(), wait > CannonLock ? 0.2f : 0.5f);
                if (wait != 0f)
                    continue;
                gun.Kick = 1f;
                if (Server)
                {
                    Vector2 way = gun.Mark - gun.At;
                    float flight = MathF.Max(way.Length() / StolenCannonball.Speed, 8f);
                    Throw(ModContent.ProjectileType<StolenCannonball>(), gun.At + way.SafeNormalize(Vector2.UnitY) * 44f, way / flight, BallDamage, NPC.whoAmI, gun.Mark.X, gun.Mark.Y);
                }
            }
            if (Timer >= CannonEnd)
                Finish(target);
        }

        // Куда целит: туда, где игрок будет к прилёту. В общем залпе — одно в середину, остальные кольцом, одного не хватает
        private Vector2 CannonMark(Player target, int i, int volley)
        {
            Vector2 ahead = target.Center + target.velocity * (CannonLock + 18f) * (CannonVolleys[volley].Who is 18 or 9 or 36 && i < 3 ? 0.3f : 0.85f);
            if (volley != CannonVolleys.Length - 1)
                return ahead;
            if (i == 0)
                return target.Center + target.velocity * 14f;
            return target.Center + target.velocity * 14f + ((i + Roll(95, 0f, 1f)) / CannonCount * MathHelper.TwoPi + Roll(96, 0f, 6f)).ToRotationVector2() * CannonRing;
        }

        // Своё же ядро: больно и обидно
        internal void HitByBall(int direction)
        {
            if (!Server || State != EState.Cannons || NPC.dontTakeDamage)
                return;
            NPC.SimpleStrikeNPC((int)(NPC.lifeMax * 0.025f), direction);
            if (NPC.active && State == EState.Cannons)
                Daze(CannonDaze);
        }

        private void CannonsSounds()
        {
            if (Timer == 6f)
                SoundEngine.PlaySound(SoundID.Item29 with { Pitch = -0.2f, Volume = 0.8f }, NPC.Center);
            foreach ((int at, int who) in CannonVolleys)
            {
                if (Timer == at - CannonLock)
                    SoundEngine.PlaySound(SoundID.Item37 with { Pitch = at == CannonAll ? -0.3f : 0.3f, Volume = at == CannonAll ? 1f : 0.6f, MaxInstances = 4 }, NPC.Center);
                else if (Timer == at)
                    Shake(Main.LocalPlayer.Center, who == 63 ? 9f : 3f);
            }
        }

        private void CannonsDust()
        {
            for (int i = 0; i < CannonCount; i++)
            {
                if (CannonWait(i, out _) is < CannonLock and >= 0f && Main.rand.NextBool(2))
                    Dust.NewDustPerfect(_guns[i].At + _guns[i].Aim.ToRotationVector2() * 46f, DustID.Torch, _guns[i].Aim.ToRotationVector2() * 1.5f, 60, default, 1.2f).noGravity = true;
            }
        }

        private void DrawCannons(SpriteBatch sb)
        {
            _gunSprite ??= ModContent.Request<Texture2D>("SoA/Content/Projectiles/VoidWanderer/WandererCannon");
            float grown = Ease(Ramp(Timer, 12f, CannonPull)) * (1f - Ramp(Timer, CannonAll + 30, CannonAll + 46));
            float fade = 1f - Ramp(Timer, CannonAll + 34, CannonEnd - 8);
            if (Timer < 2f || fade <= 0f)
                return;
            Vector2 corner = CornerAt(NPC.Center, _facing);
            for (int i = 0; i < CannonCount; i++)
            {
                Gun gun = _guns[i];
                float wait = CannonWait(i, out _);
                float hot = wait is >= 0f and <= CannonLock ? 1f - wait / CannonLock : 0f;
                Vector2 hand = Snap(PointIn(corner, _facing, StarAt(_frame, (int)(i % 2 == 0 ? Star.HandNear : Star.HandFar))));
                Vector2 at = Snap(gun.At - gun.Aim.ToRotationVector2() * gun.Kick * 22f);
                if (grown > 0f)
                {
                    if (hot > 0f)
                        DrawLink(sb, hand, at, grown, RayTip * (0.6f * hot), 2);
                    DrawLink(sb, hand, at, grown, Color.Lerp(LineColor * 0.45f, Color.White, hot), 0);
                    // бусины-звёзды бегут от руки к пушке, перед выстрелом — быстрее
                    for (int k = 0; k < 4; k++)
                    {
                        float t = (k / 4f + Timer * (hot > 0f ? 0.05f : 0.018f)) % 1f;
                        if (t < grown)
                            Cross(sb, Snap(Vector2.Lerp(hand, at, t)), 1, RayColor);
                    }
                }
                if (hot > 0f)
                    DrawMark(sb, gun.Mark, hot);
                if (_gunSprite.IsLoaded)
                {
                    Texture2D sprite = _gunSprite.Value;
                    bool left = MathF.Cos(gun.Aim) < 0f;
                    float scale = Ramp(Timer, 6f, CannonPull);
                    sb.Draw(sprite, at - Main.screenPosition, null, Color.White * fade, gun.Aim, sprite.Size() / 2f, scale, left ? SpriteEffects.FlipVertically : SpriteEffects.None, 0f);
                }
                if (hot > 0f)
                    DrawStar(sb, Snap(at + gun.Aim.ToRotationVector2() * 50f), 3, true, 1f, hot, fade);
            }
        }

        // Куда упадёт ядро: звезда, к которой сходится круг
        internal static void DrawMark(SpriteBatch sb, Vector2 at, float close)
        {
            Color hot = new(255, 138, 60);
            float radius = MathHelper.Lerp(StolenCannonball.Blast * 1.5f, StolenCannonball.Blast, Ease(MathF.Min(1f, close * 1.4f)));
            DrawArc(sb, at, radius, 0f, MathHelper.TwoPi, hot * (0.25f + 0.55f * close), 0);
            DrawStar(sb, Snap(at), 3, true, 0.5f + 0.5f * MathF.Sin(close * 22f), close * 0.6f, 1f);
        }
    }
}
