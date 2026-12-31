using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using SoADev.Common.Graphics;
using SoADev.Common.Systems.CloakArena;
using SoADev.Content.Projectiles.VoidWandererFight;

namespace SoADev.Content.NPCs.Bosses
{
    // Из мешка — прямо в вознесение, одним движением и под один удар музыки. Он хватает мешок над головой и рвёт его
    // вниз: в подкладке прореха, складки сворачиваются в неё, пустота смыкается от краёв к нему. Под ней все уже
    // снаружи, и лестница падает прямо сквозь пустоту: он, круг и ступени видны поверх неё (CloakArenaView). Расходится
    // она над звёздным кругом, и через мгновение он рвётся вверх. Дальше — обычное начало вознесения (.Ladder.cs):
    // тики одни и те же, что с мешком, что без него (NoArena).
    // Перенос делают как и вход: босса — сервер (Emerge), игрока — его машина (EmergeMe), все на один и тот же сдвиг,
    // поэтому на экране никто не сходит с места.
    public partial class VoidWanderer
    {
        private const int BreachGrab = 26;          // за столько до удара ухватился
        private const int BreachPull = 20;          // столько держит рывок
        private const int BreachCover = 8, BreachSwap = BreachCover + CoverTicks, BreachOpen = BreachSwap + HoldTicks, BreachEnd = BreachOpen + RevealTicks;
        private const float BreachLift = 90f;       // цель повисает на столько выше круга

        private Vector2 _carry;     // на сколько всё уехало из мешка в мир; ноль — ещё не уехало или мешка не было

        // Рвёт мешок: начало вознесения, если оно началось внутри
        private bool Breaching => State == EState.Ladder && (InCloak || _carry != Vector2.Zero) && Timer < BreachEnd;

        // Прореха — над его головой
        private Vector2 BreachAt => NPC.Center - new Vector2(0f, 236f);

        private void Breach(Player target)
        {
            NPC.dontTakeDamage = true;
            if (InCloak)
            {
                FaceTarget(target);
                StepTo(target.Center + new Vector2(Side * SwallowDistance, -60f));
                // Не «ровно в этот тик»: пакет сервера его перескакивает
                if (Server && Timer >= BreachSwap)
                    Emerge(target);
            }
            if (!InCloak)
                EmergeMe();
            if (Timer >= BreachCover)
                Cover(Timer - BreachCover, inward: true);
        }

        // Только сервер: клиент узнаёт о переносе по Stage и переносит себя сам
        private void Emerge(Player target)
        {
            const float room = DiscHalf * 0.5f;
            var spot = new Vector2(_anchor.X + MathHelper.Clamp(_outside.X - _anchor.X, -room, room), _anchor.Y - BreachLift);
            Vector2 shift = AirAt(spot, target) - target.Center;
            _carry = new Vector2(MathF.Round(shift.X / 2f), MathF.Round(shift.Y / 2f)) * 2f;     // чётный: рисунок стоит на сетке арт-пикселя
            Jump(_carry);
            Stage = EStage.Spent;
            NPC.netUpdate = true;
        }

        private void EmergeMe()
        {
            Player me = Main.LocalPlayer;
            if (!MeAlive || !CloakArenaSystem.InRect(me.Center))
                return;
            ForgetTrail();
            Vector2 at = me.Center + _carry;
            at.X = MathHelper.Clamp(at.X, _anchor.X - DiscHalf + 60f, _anchor.X + DiscHalf - 60f);
            at.Y = MathHelper.Clamp(at.Y, _anchor.Y - TopRoom + 100f, _anchor.Y - 40f);
            me.GetModPlayer<CloakArenaPlayer>().Leave(AirAt(at, me));
        }

        // Ближайшее свободное от блоков место не ниже spot
        private static Vector2 AirAt(Vector2 spot, Player player)
        {
            Vector2 half = player.Size / 2f, at = spot;
            for (int i = 0; i < 40; i++, at.Y -= 16f)
            {
                if (!Collision.SolidCollision(at - half, player.width, player.height))
                    return at;
            }
            return spot;
        }

        // Подкладку тянет в прореху, и чем дальше, тем сильнее
        private StolenSun.Mood BreachMood
        {
            get
            {
                float pull = Ramp(Timer, 0f, BreachSwap), jolt = MathF.Exp(-Timer / 9f);
                return new StolenSun.Mood
                {
                    At = BreachAt,
                    Light = new Vector3(0.50f, 0.72f, 1f) * (0.5f + 0.5f * pull + 0.9f * jolt),
                    Reach = 260f + 420f * pull,
                    Swirl = 1.6f * pull * pull,
                    Shade = 0.35f * pull,
                    Pull = 90f * jolt + 420f * pull * pull,
                };
            }
        }

        private void BreachFx()
        {
            if (!InCloak || !CloakArenaView.Watching)
                return;
            float grip = Ramp(Timer, 0f, 24f);
            Lighting.AddLight(BreachAt, new Vector3(0.9f, 1.1f, 1.5f) * grip);
            if (Timer == 1f)
            {
                CameraFocusFx.ZoomPunch(0.05f);
                for (int i = 0; i < 40; i++)
                    Spark(BreachAt, Main.rand.NextVector2CircularEdge(1f, 1f) * Main.rand.NextFloat(3f, 13f), Main.rand.NextFloat(1.1f, 1.8f));
            }
            for (int i = 0; i < 3; i++)
            {
                Vector2 from = Main.rand.NextVector2CircularEdge(1f, 1f) * Main.rand.NextFloat(220f, 620f);
                Spark(BreachAt + from, -from / 24f, Main.rand.NextFloat(0.9f, 1.4f));
            }
        }

        private void BreachSounds()
        {
            if (Heard(1f))
            {
                SoundEngine.PlaySound(SoundID.DD2_EtherianPortalOpen with { Pitch = -0.3f, Volume = 1f }, NPC.Center);
                SoundEngine.PlaySound(SoundID.Item122 with { Pitch = -0.4f, Volume = 0.8f }, NPC.Center);
                Shake(NPC.Center, 9f);
            }
            else if (Heard(BreachCover + 6f))
                SoundEngine.PlaySound(SoundID.DD2_BetsyWindAttack with { Pitch = -0.3f, Volume = 0.8f }, NPC.Center);
        }

        // Сама прореха: рваная звезда над ним, и звёздный свет льётся из неё к его ногам. Батч — пиксельный
        private void DrawBreach(SpriteBatch sb)
        {
            float t = Timer, open = Ease(Ramp(t, 0f, 14f)) * (1f - Ramp(t, BreachSwap - 8f, BreachSwap));
            Vector2 at = Snap(BreachAt);
            AscentBlaze.Fire(sb, () =>
            {
                AscentBlaze.Burst(sb, at, t / BurstLife, 230f, 0.37f, cool: 1f);
                if (open > 0f)
                {
                    AscentBlaze.Mark(sb, NPC.Center + new Vector2(0f, FeetBelow), 150f, 1f - open, open, 560f, cool: 1f);
                    AscentBlaze.Tail(sb, at + new Vector2(0f, 90f), Vector2.UnitY, 300f, 70f, 0.7f * open, 0.2f, cool: 1f);
                }
            });
            DrawStar(sb, at, 3 + (int)(5f * open), false, 1f, open, open);
        }
    }
}
