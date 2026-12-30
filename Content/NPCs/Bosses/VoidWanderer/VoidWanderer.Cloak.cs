using System;
using System.IO;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Common.Graphics.Particles;
using SoADev.Common.Systems.CloakArena;
using SoADev.Content.Projectiles.VoidWandererFight;

namespace SoADev.Content.NPCs.Bosses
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
        private const int CannonPull = 34;
        internal const int CannonLock = 26;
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
            public Vector2 FiredAt, FiredWay;       // где и куда выстрелила: вспышка остаётся там, а пушка уезжает
            public int Since;                       // тиков после выстрела
        }

        private const float GunMuzzle = 48f;        // от середины пушки до среза дула, px
        private const float GunSpawn = 44f;         // откуда вылетает ядро
        private const int FlashTicks = 28;
        private const float FlashLong = 116f;
        private static readonly Vector2 GunFuse = new(-20f, -26f);      // запал в спрайте, от середины

        private readonly Gun[] _guns = new Gun[CannonCount];
        private static Asset<Texture2D> _gunSprite, _gunHeat;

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
                if ((CannonVolleys[volley].Who & 1 << i) != 0 && CannonVolleys[volley].At >= Moment)
                    return CannonVolleys[volley].At - Moment;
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
                    gun = new Gun { At = NPC.Center, Aim = Roll(i, 0f, MathHelper.TwoPi), Since = FlashTicks };
                gun.Kick *= 0.86f;
                gun.Since++;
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
                gun.Since = 0;
                Vector2 shot = gun.Mark - gun.At;
                gun.FiredWay = shot.SafeNormalize(Vector2.UnitY);
                gun.FiredAt = gun.At + gun.FiredWay * GunMuzzle;
                ShotFx(gun);
                if (Server)
                {
                    float flight = BallFlight(shot);
                    Throw(ModContent.ProjectileType<StolenCannonball>(), gun.At + gun.FiredWay * GunSpawn, shot / flight, BallDamage, NPC.whoAmI, gun.Mark.X, gun.Mark.Y);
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

        // Сколько тиков ядро летело бы от середины пушки
        private static float BallFlight(Vector2 way) => MathF.Max(way.Length() / StolenCannonball.Speed, 8f);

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
                if (Heard(at - CannonLock))
                    SoundEngine.PlaySound(WandererSounds.CannonLock with { Pitch = at == CannonAll ? -0.35f : 0.1f, Volume = at == CannonAll ? 1f : 0.7f }, NPC.Center);
                else if (Timer == at)
                    Shake(Main.LocalPlayer.Center, who == 63 ? 9f : 3f);
            }
        }

        // Перед выстрелом к дулу стягиваются искры
        private void CannonsDust()
        {
            for (int i = 0; i < CannonCount; i++)
            {
                if (CannonWait(i, out _) is not (< CannonLock and > 4f) || !Main.rand.NextBool(2))
                    continue;
                Vector2 muzzle = _guns[i].At + _guns[i].Aim.ToRotationVector2() * GunMuzzle;
                Vector2 off = Main.rand.NextVector2CircularEdge(34f, 34f) * Main.rand.NextFloat(0.7f, 1.2f);
                Dust.NewDustPerfect(muzzle + off, DustID.Torch, -off * 0.09f, 60, default, 1.2f).noGravity = true;
            }
        }

        private static void ShotFx(in Gun gun)
        {
            if (Main.dedServ)
                return;
            SoAParticles.AddLight(gun.FiredAt, new Color(255, 170, 90), 2.2f, 10);
            for (int i = 0; i < 7; i++)
                SoAParticles.SpawnEmber(gun.FiredAt, gun.FiredWay.RotatedByRandom(0.55f) * Main.rand.NextFloat(3f, 11f), new Color(255, 118, 44), i < 3 ? 4f : 2f, Main.rand.Next(26, 46));
        }

        private void DrawCannons(SpriteBatch sb)
        {
            _gunSprite ??= ModContent.Request<Texture2D>("SoADev/Content/Projectiles/VoidWanderer/WandererCannon");
            _gunHeat ??= ModContent.Request<Texture2D>("SoADev/Content/Projectiles/VoidWanderer/WandererCannon_Glow");
            float grown = Ease(Ramp(Moment, 12f, CannonPull)) * (1f - Ramp(Moment, CannonAll + 30, CannonAll + 46)) * Melt(0f, 16f);
            float fade = (1f - Ramp(Moment, CannonAll + 34, CannonEnd - 8)) * Melt(4f, 24f);
            if (Timer < CannonPull)
            {
                Shaded(sb, () =>
                {
                    if (AscentBlaze.WarmUp(sb))
                        WandererGunFx.WarmUp(sb);
                });
            }
            if (Moment < 2f || fade <= 0f)
                return;

            WandererGunFx.Fire(sb, () =>
            {
                for (int i = 0; i < CannonCount; i++)
                {
                    float wait = CannonWait(i, out _);
                    if (wait is < 0f or > CannonLock)
                        continue;
                    // Кольцо сходится весь прицел и весь полёт; дальше его ведёт само ядро
                    Vector2 way = _guns[i].Mark - _guns[i].At;
                    float flight = BallFlight(way) * MathF.Max(0f, 1f - GunSpawn / MathF.Max(way.Length(), 1f)), locked = CannonLock - wait;
                    WandererGunFx.Mark(sb, _guns[i].Mark, StolenCannonball.Blast, locked / (CannonLock + flight), MathF.Min(locked / 6f, 1f) * Melt(0f, 10f));
                }
            });

            Vector2 corner = CornerAt(NPC.Center, _facing);
            for (int i = 0; i < CannonCount; i++)
            {
                Gun gun = _guns[i];
                float wait = CannonWait(i, out _);
                float hot = wait is >= 0f and <= CannonLock ? 1f - wait / CannonLock : 0f;
                Vector2 hand = Snap(PointIn(corner, _facing, StarAt(_frame, (int)(i % 2 == 0 ? Star.HandNear : Star.HandFar))));
                Vector2 way = gun.Aim.ToRotationVector2();
                Vector2 at = gun.At - way * gun.Kick * 22f;
                if (State == EState.Leave)
                {
                    gun.Since += (int)Timer;        // без него пушки падают, как после последнего залпа
                    at.Y += Timer * Timer * 0.08f;
                }
                if (hot > 0.55f)
                    at += new Vector2((int)Timer % 4 < 2 ? 2f : -2f, 0f).RotatedBy(gun.Aim + MathHelper.PiOver2) * (hot - 0.55f) * 2f;      // дрожит
                at = Snap(at);
                if (grown > 0f)
                    DrawCannonThread(sb, gun, hand, at, wait, hot, grown);
                DrawGun(sb, gun, at, way, hot, fade);
            }

            WandererGunFx.Fire(sb, () =>
            {
                foreach (Gun gun in _guns)
                    WandererGunFx.Muzzle(sb, gun.FiredAt, gun.FiredWay, (gun.Since + (State == EState.Leave ? (int)Timer : 0)) / (float)FlashTicks, FlashLong);
            });
        }

        private void DrawGun(SpriteBatch sb, in Gun gun, Vector2 at, Vector2 way, float hot, float fade)
        {
            if (!_gunSprite.IsLoaded || !_gunHeat.IsLoaded)
                return;
            Texture2D sprite = _gunSprite.Value;
            bool left = way.X < 0f;
            SpriteEffects flip = left ? SpriteEffects.FlipVertically : SpriteEffects.None;
            Vector2 scale = new Vector2(1f - 0.16f * gun.Kick, 1f + 0.12f * gun.Kick) * Ramp(Moment, 6f, CannonPull);      // отдача сплющивает
            sb.Draw(sprite, at - Main.screenPosition, null, Color.White * fade, gun.Aim, sprite.Size() / 2f, scale, flip, 0f);
            // дуло калится к выстрелу и остывает после него
            float heat = MathF.Max(hot * hot, 1f - gun.Since / 20f);
            if (heat > 0f)
                sb.Draw(_gunHeat.Value, at - Main.screenPosition, null, Color.White * (MathF.Min(heat, 1f) * fade), gun.Aim, sprite.Size() / 2f, scale, flip, 0f);
            if (hot <= 0f)
                return;
            // фитиль: огонёк догорает к выстрелу
            Vector2 fuse = at + new Vector2(GunFuse.X, left ? -GunFuse.Y : GunFuse.Y).RotatedBy(gun.Aim);
            DrawStar(sb, Snap(fuse), (int)Timer % 6 < 3 ? 2 : 1, true, 1f, 0f, fade);
            DrawStar(sb, Snap(at + way * (GunMuzzle + 2f)), 2, true, 1f, hot * 0.8f, fade);
        }

        // Звёздная нить от руки к пушке: перед выстрелом накаляется, по ней бежит рывок; после — дрожит, как струна
        private void DrawCannonThread(SpriteBatch sb, in Gun gun, Vector2 hand, Vector2 at, float wait, float hot, float grown)
        {
            const int yank = 10;
            float swing = MathF.Max(0f, 1f - gun.Since / 16f) * 9f;
            if (hot > 0f)
                DrawString(sb, hand, at, grown, RayTip * (0.6f * hot), 2, swing);
            DrawString(sb, hand, at, grown, Color.Lerp(LineColor * 0.45f, Color.White, hot), 0, swing);
            for (int k = 0; k < 4 && swing < 1f; k++)
            {
                float t = (k / 4f + Timer * (hot > 0f ? 0.05f : 0.018f)) % 1f;
                if (t < grown)
                    Cross(sb, Snap(Vector2.Lerp(hand, at, t)), 1, RayColor);
            }
            if (wait is >= 0f and <= yank)
                DrawStar(sb, Snap(Vector2.Lerp(at, hand, wait / yank)), 3, false, 1f, 0.4f, 1f);
        }

        private void DrawString(SpriteBatch sb, Vector2 a, Vector2 b, float grown, Color color, int edge, float swing)
        {
            if (swing < 1f)
            {
                DrawLink(sb, a, b, grown, color, edge);
                return;
            }
            Vector2 along = b - a, side = along.SafeNormalize(Vector2.UnitX).RotatedBy(MathHelper.PiOver2);
            int steps = (int)(along.Length() / 1.5f);
            var pen = new Pen(sb, color, edge);
            for (int i = 0; i <= steps * grown; i++)
            {
                float t = i / (float)steps;
                Vector2 p = a + along * t + side * (MathF.Sin(t * MathHelper.Pi) * MathF.Sin(t * 19f - Timer * 1.3f) * swing);
                pen.Put((int)MathF.Floor(p.X / 2f), (int)MathF.Floor(p.Y / 2f));
            }
            pen.Lift();
        }
    }
}
