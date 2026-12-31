using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Content.Projectiles.VoidWandererFight;

namespace SoADev.Content.NPCs.Bosses
{
    // Ненасытный мешок: всасывает всё, чем в него стреляют, и выплёвывает обратно. Что съел,
    // то и летит назад: ихор — ихором, проклятое пламя — пламенем, ракета — взрывом (SpatFlavor).
    // Тянет и самого игрока; у горловины кусает. Перекормить — шов лопнет, и скиталец оглушён.
    public partial class VoidWanderer
    {
        private const int SackOpen = 16, SackShut = 176;     // почти три секунды: есть время и выстрелить, и накормить
        private const int SackSpit = 194, SackVolleys = 3, SackVolleyGap = 14;
        private const int SackEnd = SackSpit + SackVolleys * SackVolleyGap + 22;
        private const float SackRange = 600f, SackThroat = 50f, SackDistance = 265f;
        private const float SackLimit = 0.05f;          // доля здоровья: столько урона проглотит — лопнет
        private const int SackPlain = 5, SackFan = 9;   // звёзд в залпе: натощак и под завязку
        private const int MealLimit = SackVolleys * SackFan;

        // Игрока тянет слабее, чем он бежит: уйти можно, но стоять и стрелять в упор — нет
        private const float SuckRange = 640f, SuckAccel = 0.3f, SuckSpeed = 5.5f;
        // Снаряд в потоке, px за тик: быстрый тормозит, медленный разгоняется — видно, как он кружит и падает в мешок
        private const float DraughtMin = 8f, DraughtMax = 13f;
        private const float BiteRange = 62f;
        private const int BiteDamage = 46;

        private readonly record struct Morsel(SpatFlavor Flavor, short Type);

        private readonly List<Morsel> _meal = new();
        private float _fed;             // сколько урона проглотил мешок
        private float _fedShown;        // для позы глотка: столько было в прошлый тик
        private int _gulp;

        private bool Eating => State == EState.Sack && Timer >= SackOpen && Timer < SackShut;

        private float Fullness => State == EState.Sack ? MathHelper.Clamp(_fed / (NPC.lifeMax * SackLimit), 0f, 1f) : 0f;

        private float SpitClock => (Timer - SackSpit) % SackVolleyGap;
        private bool Spitting => State == EState.Sack && Timer >= SackSpit && Timer < SackSpit + SackVolleys * SackVolleyGap;

        private int SackAct
        {
            get
            {
                if (Timer < SackShut)
                    return Eating && _gulp > 0 ? GulpFirst + (_gulp > 6 ? 0 : 1) : -1;
                if (Spitting)
                    return SpitFirst + (SpitClock < 8f ? 1 : 0);
                return Timer < SackSpit ? SpitFirst : -1;
            }
        }

        private void Sack(Player target)
        {
            FaceTarget(target);
            StepTo(target.Center + new Vector2(Side * SackDistance, -30f));
            NPC.velocity *= Timer < SackShut ? 0.95f : 0.85f;

            if (_gulp > 0)
                _gulp--;
            if (_fed > _fedShown && _gulp == 0)
                _gulp = 12;
            _fedShown = _fed;

            if (Eating)
            {
                SwallowShots();
                SuckPlayer();
                if (Server && Fullness >= 1f)
                    Daze(DazedTicks);
                return;
            }
            if (Server && Spitting && SpitClock == 0f)
                Spit(target, (int)(Timer - SackSpit) / SackVolleyGap);
            if (Spitting && SpitClock == 0f)
                NPC.velocity -= new Vector2(NPC.direction * 4f, 0f);        // отдача
            if (Timer >= SackEnd)
                Finish(target);
        }

        // Съеденное делится на три залпа; не хватило — добавляет простых звёзд. Средний залп бьёт с упреждением
        private void Spit(Player target, int volley)
        {
            int eaten = Math.Max(0, (_meal.Count - volley + SackVolleys - 1) / SackVolleys);
            int count = Math.Max(SackPlain, eaten);
            float step = MathHelper.Lerp(0.25f, 0.17f, (count - SackPlain) / (float)(SackFan - SackPlain));
            Vector2 at = target.Center + target.velocity * (volley == 1 ? 16f : 5f);
            float aim = (at - Mouth).ToRotation() + (volley == 1 ? step / 2f : 0f) + Main.rand.NextFloat(-0.07f, 0.07f);
            for (int i = 0; i < count; i++)
            {
                // от середины веера к краям: то, что съел, летит ближе к игроку
                int place = i % 2 == 0 ? i / 2 : -(i + 1) / 2;
                Morsel m = i < eaten ? _meal[volley + i * SackVolleys] : default;
                Throw(ModContent.ProjectileType<SpatShot>(), Mouth, (aim + place * step).ToRotationVector2() * 7f, StarDamage, (float)m.Flavor, m.Type);
            }
        }

        // --- Глотает ---

        // Каждый клиент тянет и глотает свои снаряды, серверу сообщает, что съедено
        private void SwallowShots()
        {
            if (Main.dedServ)
                return;
            Vector2 mouth = Mouth;
            List<(Morsel What, float Damage)> eaten = null;
            foreach (Projectile shot in Main.ActiveProjectiles)
            {
                if (shot.owner != Main.myPlayer || !Edible(shot))
                    continue;
                Vector2 way = mouth - shot.Center;
                float distance = way.Length();
                if (distance > SackRange)
                    continue;
                int steps = shot.extraUpdates + 1;
                float near = 1f - distance / SackRange;
                float speed = shot.velocity.Length() * steps;
                speed = MathHelper.Lerp(speed, MathHelper.Clamp(speed, DraughtMin, DraughtMax), 0.12f + 0.2f * near) / steps;
                if (distance < SackThroat + speed * steps * 0.6f)
                {
                    SpatFlavor flavor = SpatFlavors.Of(shot);
                    (eaten ??= new()).Add((new Morsel(flavor, (short)shot.type), shot.damage));
                    for (int i = 0; i < 5; i++)
                        Spark(shot.Center, way * 0.06f + Main.rand.NextVector2Circular(2f, 2f), 1.2f).color = SpatFlavors.Tone(flavor);
                    shot.active = false;
                    if (Main.netMode == NetmodeID.MultiplayerClient)
                        NetMessage.SendData(MessageID.KillProjectile, -1, -1, null, shot.identity, shot.owner);
                    continue;
                }
                // ведёт по спирали, в ту же сторону, куда кружат штрихи
                Vector2 want = (way / distance).RotatedBy(-0.5f * _facing * (1f - near));
                shot.velocity = Vector2.Lerp(shot.velocity, want * speed, 0.12f + 0.4f * near).SafeNormalize(want) * speed;
                if (Timer % 5f == 0f)
                {
                    shot.netUpdate = true;
                    Spark(shot.Center, way / distance * 3f, 0.8f);
                }
            }
            if (eaten == null)
                return;
            if (Main.netMode == NetmodeID.SinglePlayer)
            {
                foreach ((Morsel what, float damage) in eaten)
                    Feed(what, damage);
                return;
            }
            ModPacket packet = Mod.GetPacket();
            packet.Write((byte)SoAPacketType.WandererFed);
            packet.Write((byte)NPC.whoAmI);
            packet.Write((byte)Math.Min(eaten.Count, MealLimit));
            for (int i = 0; i < Math.Min(eaten.Count, MealLimit); i++)
            {
                packet.Write((byte)eaten[i].What.Flavor);
                packet.Write(eaten[i].What.Type);
                packet.Write(eaten[i].Damage);
            }
            packet.Send();
        }

        private void Feed(Morsel what, float damage)
        {
            _fed += damage;
            if (_meal.Count < MealLimit)
                _meal.Add(what);
            NPC.netUpdate = true;
        }

        internal static void ReceiveFed(BinaryReader reader)
        {
            VoidWanderer boss = Of(reader.ReadByte());
            int count = reader.ReadByte();
            for (int i = 0; i < count; i++)
            {
                var what = new Morsel((SpatFlavor)reader.ReadByte(), reader.ReadInt16());
                float damage = reader.ReadSingle();
                if (Main.netMode == NetmodeID.Server && boss is { Eating: true } && damage > 0f)
                    boss.Feed(what, MathF.Min(damage, boss.NPC.lifeMax * SackLimit * 0.34f));
            }
        }

        private void SendMeal(BinaryWriter writer)
        {
            writer.Write(_fed);
            writer.Write((byte)_meal.Count);
            foreach (Morsel m in _meal)
            {
                writer.Write((byte)m.Flavor);
                writer.Write(m.Type);
            }
        }

        private void ReceiveMeal(BinaryReader reader)
        {
            _fed = reader.ReadSingle();
            _meal.Clear();
            for (int left = reader.ReadByte(); left > 0; left--)
                _meal.Add(new Morsel((SpatFlavor)reader.ReadByte(), reader.ReadInt16()));
        }

        // Летящее само по себе. То, что игрок держит в руках или на привязи, мешок не отберёт
        private static bool Edible(Projectile shot)
        {
            if (!shot.friendly || shot.hostile || shot.damage <= 0 || shot.minion || shot.sentry || shot.ownerHitCheck
                || ProjectileID.Sets.IsAWhip[shot.type] || Main.player[shot.owner].heldProj == shot.whoAmI)
                return false;
            return shot.aiStyle is not (ProjAIStyleID.Spear or ProjAIStyleID.Flail or ProjAIStyleID.Yoyo or ProjAIStyleID.Whip
                or ProjAIStyleID.ShortSword or ProjAIStyleID.Drill or ProjAIStyleID.Hook or ProjAIStyleID.HeldProjectile
                or ProjAIStyleID.NightsEdge);
        }

        public override bool? CanBeHitByProjectile(Projectile projectile)
            => State == EState.Plea ? Stray(projectile) ? false : null : Eating && Edible(projectile) ? false : null;

        // Игрок этой машины: тянет к горловине, у самой горловины кусает и отбрасывает
        private void SuckPlayer()
        {
            Player me = Main.LocalPlayer;
            if (!MeAlive)
                return;
            Vector2 way = Mouth - me.Center;
            float distance = way.Length();
            if (distance > SuckRange || distance < 1f)
                return;
            way /= distance;
            if (distance < BiteRange)
            {
                Strike(BiteDamage, NPC.Center.X);
                me.velocity = -way * 11f - new Vector2(0f, 3f);
                return;
            }
            if (Vector2.Dot(me.velocity, way) < SuckSpeed)
                me.velocity += way * (SuckAccel * Ramp(Timer, SackOpen, SackOpen + 16f));
            me.fallStart = (int)(me.position.Y / 16f);
        }

        // --- Рисунок и звук ---

        private void SackSounds()
        {
            if (Timer == 4f)
                SoundEngine.PlaySound(SoundID.DD2_EtherianPortalOpen with { Pitch = 0.25f, Volume = 0.9f }, NPC.Center);
            else if (_gulp == 12)
                SoundEngine.PlaySound(SoundID.Item2 with { Pitch = -0.6f + Fullness * 0.8f, Volume = 0.7f, MaxInstances = 3 }, NPC.Center);
            else if (Timer == SackShut + 2)
                SoundEngine.PlaySound(SoundID.Item29 with { Pitch = 0.2f, Volume = 0.6f }, NPC.Center);
            else if (Spitting && SpitClock == 0f)
            {
                SoundEngine.PlaySound(SoundID.Item9 with { Pitch = -0.1f, Volume = 0.9f, MaxInstances = 3 }, NPC.Center);
                SoundEngine.PlaySound(SoundID.DD2_BetsyWindAttack with { Pitch = 0.5f, Volume = 0.5f, MaxInstances = 3 }, NPC.Center);
                Shake(NPC.Center, 2.5f);
            }
        }

        // Мешок тянет: штрихи сходятся к нему по спирали. Докуда они достают, там он и хватает
        private void DrawDraught(SpriteBatch sb)
        {
            float grip = Ramp(Timer, SackOpen - 6f, SackOpen + 8f) * (1f - Ramp(Timer, SackShut - 6f, SackShut + 6f));
            if (grip <= 0f)
                return;
            Vector2 mouth = Mouth;
            for (int i = 0; i < 38; i++)
            {
                float t = (Timer * (0.022f + 0.008f * Hash(i)) + Hash(i + 40)) % 1f;
                float far = MathHelper.Lerp(SackRange, 46f, t * t);
                float angle = Hash(i + 9) * MathHelper.TwoPi + t * 1.5f * _facing;
                float alpha = grip * MathF.Min(1f, t * 5f) * 0.85f;
                var pen = new Pen(sb, Color.Lerp(IrisColor(Hash(i) + t), RayColor, t) * alpha, t > 0.6f ? 1 : 0);
                int length = 8 + (int)(30f * t);
                for (int k = 0; k < length; k++)
                {
                    float back = k * 2.2f;
                    Vector2 p = mouth + (angle - back * 0.0032f * _facing).ToRotationVector2() * (far + back);
                    if (WorldGen.SolidTile((int)(p.X / 16f), (int)(p.Y / 16f)))
                        pen.Lift();
                    else
                        pen.Put((int)MathF.Floor(p.X / 2f), (int)MathF.Floor(p.Y / 2f));
                }
                pen.Lift();
            }
        }

        // Съеденное кружит в мешке, каждое своего цвета: видно, сколько внутри и чем ответит
        private void DrawSwallowed(SpriteBatch sb)
        {
            float left = 1f - Ramp(Timer, SackSpit, SackSpit + SackVolleys * SackVolleyGap);
            float squeeze = 1f - 0.55f * Ramp(Timer, SackShut, SackShut + 10f);
            int count = (int)MathF.Ceiling(_meal.Count * left);
            Vector2 mouth = Mouth;
            for (int i = 0; i < count; i++)
            {
                float angle = i * 2.4f + Timer * (0.07f + 0.12f * Fullness);
                float far = (18f + 58f * Hash(i + 3) * (0.8f + 0.2f * MathF.Sin(Timer * 0.1f + i))) * squeeze;
                Vector2 at = Snap(mouth + angle.ToRotationVector2() * new Vector2(far * 1.35f, far * 0.75f));
                Color tone = SpatFlavors.Tone(_meal[i].Flavor);
                Cross(sb, at, 3, tone * 0.8f);
                Pixels(sb, at - new Vector2(2f), 6, 6, tone);
                Pixels(sb, at, 2, 2, Color.White);
            }
        }
    }
}
