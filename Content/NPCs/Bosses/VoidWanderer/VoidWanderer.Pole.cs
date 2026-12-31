using System;
using System.IO;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using SoADev.Common.Graphics;

namespace SoADev.Content.NPCs.Bosses
{
    // Полярная звезда: самый конец боя. Он сорвался от врат и летит вниз вместе с игроком; на лету поднимает посох, тело
    // рассеивается, остаётся одно созвездие, и бить нечего: надо продержаться, пока он догорает. Здоровье уходит само,
    // вместе с танцем. Узоры — PoleDance, небо — PoleSky, рисунок и звук — .PoleVisuals.cs.
    //   Начинается на сильной доле (_poleLead) и кончается на границе фразы (_poleLong): с её первой долей ночь уже
    //   отмотана, звёзды снова собрали его тело — и он падает на землю (.End.cs).
    //   Середина (Hub) всё это время опускается: сначала падение, потом почти незаметно, к концу до земли уже рукой подать.
    //   Вокруг — граница: стянулась — наружу не выйти. Внутри нет веса: все летают одинаково, во все стороны, с крыльями
    //   и без (WandererHoldPlayer.Glide). Звёзды задевают только сердце — точку в груди игрока, она светится
    //   (WandererHeartLayer).
    public partial class VoidWanderer
    {
        private const int PoleRise = 54, PoleLeast = 84;    // посох поднят; раньше танец не начнётся
        private const int FallLeast = 200, FallGather = 130;    // после срыва: падать не меньше; за столько до начала ловит себя и поднимает посох
        private const int PoleClose = 70, PoleShut = 14;    // за столько до начала граница пошла внутрь и сомкнулась
        private const int PoleSlack = 420;                  // песня потерялась: ждать фразу дольше незачем
        private const float PoleWide = 1200f;
        private const float PoleCallBeats = 9f;             // за столько до конца спрашивает у песни фразу
        private const float HubAbove = 260f;                // середина круга выше разбитого звёздного круга на столько
        private const float DropShare = 0.62f;              // такая часть высоты уходит на само падение
        private const float HeartRadius = 2f, GrazeNear = 20f;

        private int _poleLead = PoleLeast, _poleLong = 4457;    // тики: до начала, сам танец
        private float _poleTop;         // откуда падает середина, y; куда — _anchor
        private int _poleLife = 1;      // здоровье, с которым он сюда пришёл: догорает до единицы
        private int _poleSkip;          // команда разработчика: с какой части начать
        private PoleDance _dance;
        private int _danceSeed;
        private float _poleHit;         // граница вспыхивает, когда о неё ударились
        private float _poleHitAt;       // где, радианы
        private int _graze;

        private void SendPole(BinaryWriter writer)
        {
            writer.Write((short)_poleLead);
            writer.Write((short)_poleLong);
            writer.Write(_poleTop);
            writer.Write(_poleLife);
            writer.Write((byte)_poleSkip);
        }

        private void ReceivePole(BinaryReader reader)
        {
            _poleLead = reader.ReadInt16();
            _poleLong = reader.ReadInt16();
            _poleTop = reader.ReadSingle();
            _poleLife = reader.ReadInt32();
            _poleSkip = reader.ReadByte();
        }

        private PoleDance Dance
        {
            get
            {
                float ticks = _poleLong + PoleSkipped;
                if (_dance == null || _danceSeed != _seed || _dance.Long != ticks)
                {
                    _dance = new PoleDance(_seed, ticks, Main.expertMode);
                    _danceSeed = _seed;
                }
                return _dance;
            }
        }

        private float PoleSkipped => PoleDance.StartOf((PoleDance.Part)_poleSkip);

        // Тики танца; меньше нуля — ещё не начался
        private float PoleClock => Running - _poleLead is var s && s < 0f ? s : s + PoleSkipped;
        private float PoleLeft => _poleLong + _poleLead - Running;

        private bool Fell => _poleTop < _anchor.Y - 1f;

        // Середина круга. Падение стихает как раз к началу танца
        private Vector2 HubOf(float t)
        {
            float drop = 1f - Ramp(t, 0f, _poleLead);
            float way = DropShare * (1f - drop * drop) + (1f - DropShare) * Ease(Ramp(t, _poleLead, _poleLead + _poleLong));
            return new Vector2(_anchor.X, MathHelper.Lerp(_poleTop, _anchor.Y, way));
        }

        private Vector2 Hub => HubOf(Running);
        private Vector2 HubStep => Hub - HubOf(MathF.Max(0f, Running - 1f));

        // Телом он здесь: рассеялся к началу, собрался к концу
        private float PoleFlesh => MathF.Max(1f - Ramp(Running - _poleLead, -34f, -8f), Ramp(PoleLeft, PoleDance.Beat * 2.4f, PoleDance.Beat * 0.6f));

        // Тики с тех пор, как взялся за посох; меньше нуля — ещё падает
        private float PoleStance => Fell ? Running - _poleLead + FallGather : Running;

        private int PoleAct
        {
            get
            {
                if (PoleStance >= 0f)
                    return PoleStance < 6f && !Fell ? -1 : Clip(PoleStance - 6f, PlantFirst, [PoleRise - 18, 8, 10]);
                return ((int)Timer / 28 % 4) switch { 0 => DiveFirst + 1, 2 => LeapFirst + 1, _ => PuppetFirst + 3 };     // кувыркается
            }
        }

        // Сколько блоков окажется в круге
        private static float PoleCrowd(Vector2 at)
        {
            float cost = 0f;
            for (float x = -480f; x <= 480f; x += 48f)
            {
                for (float y = -480f; y <= 480f; y += 48f)
                {
                    if (x * x + y * y > 500f * 500f)
                        continue;
                    Point tile = (at + new Vector2(x, y)).ToTileCoordinates();
                    cost += tile.Y < 50 ? 4f : WorldGen.InWorld(tile.X, tile.Y, 5) && WorldGen.SolidTile(tile.X, tile.Y) ? 1f : 0f;
                }
            }
            return cost;
        }

        // Зовётся из PlaceAttack, только сервер: где полюс и сколько длится танец. was — где стоял звёздный круг, пока не поехал
        private void FindPole(Player target, Vector2 was)
        {
            float best = float.MaxValue;
            bool fell = _slip >= SlipDisc;
            Vector2 spot = target.Center;
            if (fell)
            {
                // Сорвались: круг останавливается над тем же местом, откуда поднялись
                for (float up = 580f; up <= 1100f; up += 40f)
                {
                    Vector2 at = was - new Vector2(0f, up);
                    float cost = PoleCrowd(at) + up / 200f;
                    if (cost >= best)
                        continue;
                    best = cost;
                    spot = at;
                }
                _poleTop = was.Y - _rise - HubAbove;
                spot.Y = MathF.Max(spot.Y, _poleTop + 2f);
            }
            else
            {
                // Круг помещается в небо целиком: игрок у нижнего его края, а поднимает его туда сама граница
                for (float up = 240f; up <= 800f; up += 80f)
                {
                    for (int side = -2; side <= 2; side++)
                    {
                        Vector2 at = target.Center + new Vector2(side * 120f, -up);
                        float cost = PoleCrowd(at) + MathF.Abs(side) * 1.5f + MathF.Max(0f, up - 400f) / 40f;
                        if (cost >= best)
                            continue;
                        best = cost;
                        spot = at;
                    }
                }
            }
            _anchor = Snap(spot);
            if (!fell)
                _poleTop = _anchor.Y;
            _slip = 0;
            _poleLife = Math.Max(1, NPC.life);
            _poleLead = WandererMusic.ToPhrase(PhraseBars, fell ? FallLeast : PoleLeast);
            // На полфразы раньше конца: ровно в конце округление увело бы на фразу дальше
            _poleLong = WandererMusic.ToPhrase(PhraseBars, _poleLead + (int)(PoleDance.Length * PoleDance.Beat - PoleSkipped - 8f * PoleDance.Beat)) - _poleLead;
        }

        private void Pole(Player target)
        {
            FaceTarget(target);
            Vector2 step;
            if (PoleStance < 0f)
            {
                // Падает рядом с игроком, чуть ниже
                Vector2 tumble = Hub + new Vector2(70f * MathF.Sin(Timer * 0.045f), 330f + 26f * MathF.Sin(Timer * 0.08f));
                step = (tumble - HubStep - NPC.Center) * 0.12f;
            }
            else
                // Держит звезду на конце посоха: она и есть полюс
                step = (Hub - HubStep - StarWorld(Star.StaffTop)) * (PoleStance < PoleRise ? 0.09f : 0.4f);
            NPC.velocity = HubStep + (step.Length() > 16f ? Vector2.Normalize(step) * 16f : step);
            _poleHit *= 0.92f;

            float s = PoleClock;
            NPC.life = Math.Max(1, (int)(_poleLife * MathF.Min(1f, PoleLeft / _poleLong)));
            if (s >= 0f && PoleLeft > PoleDance.Beat && MeAlive)
                PoleBurns(s);
            if (!Server)
                return;
            if (_turnIn == 0 && !_turnCalled && PoleLeft <= PoleCallBeats * PoleDance.Beat)
                PlanTurn();
            if (PoleLeft <= 10f && TurnDue || PoleLeft < -PoleSlack)
                Enter(EState.End);
        }

        private void PoleBurns(float s)
        {
            Player me = Main.LocalPlayer;
            Vector2 hub = Hub, heart = me.Center - hub;
            if (heart.Length() > PoleDance.Edge + 60f)
                return;
            float near = Dance.Clearance(s, heart), far = PoleDance.Mirrored(s) >= 1f ? Dance.Clearance(s, -heart) : float.MaxValue;
            Vector2 at = far < near ? hub - heart : me.Center;     // какое из двух сердец ближе к беде
            near = MathF.Min(near, far) - HeartRadius;
            if (_graze > 0)
                _graze--;
            if (near <= 0f)
            {
                if (!me.immune)
                {
                    for (int i = 0; i < 16; i++)
                        Spark(at, Main.rand.NextVector2CircularEdge(1f, 1f) * Main.rand.NextFloat(2f, 6f), 1.3f);
                }
                Strike(ArcDamage, hub.X);
            }
            else if (near < GrazeNear && _graze == 0 && !me.immune)
            {
                // Прошла впритирку: искра и тихий звон
                _graze = 9;
                SoundEngine.PlaySound(SoundID.Item25 with { Pitch = 0.7f, Volume = 0.22f, MaxInstances = 3 }, me.Center);
                for (int i = 0; i < 3; i++)
                    Spark(at + Main.rand.NextVector2CircularEdge(12f, 12f), Main.rand.NextVector2Circular(2f, 2f), 0.9f);
            }
        }

        // --- Граница ---

        // Стягивается снаружи и по дороге заносит внутрь всех
        private float PoleEdge => PoleClock < 0f ? MathHelper.Lerp(PoleWide, PoleDance.EdgeAt(PoleSkipped), Ease(Ramp(PoleClock, -PoleClose, -PoleShut))) : PoleDance.EdgeAt(PoleClock);

        // Внутри круга веса нет; сорвался от врат — веса нет с первого тика
        internal bool Weightless(Player player) => State == EState.Pole && (Fell || PoleClock > -PoleClose) && Vector2.Distance(player.Center, Hub) < LoseRange / 2f;

        // Второе сердце игрока, пока оно есть: по ту сторону полюса
        internal bool Reflects(Player player, out Vector2 offset, out float power)
        {
            offset = Vector2.Zero;
            power = Weightless(player) && PoleClock > 0f ? PoleDance.Mirrored(PoleClock) : 0f;
            if (power <= 0f)
                return false;
            offset = (Hub - player.Center) * 2f;
            return true;
        }

        private void PoleHolds(Player me, WandererHoldPlayer hold)
        {
            if (!Weightless(me))
                return;
            // Клавиш игрок мог и не менять, а место меняется
            if (Main.netMode == NetmodeID.MultiplayerClient && (int)Timer % 6 == 0)
                NetMessage.SendData(MessageID.PlayerControls, -1, -1, null, me.whoAmI);
            hold.Glide();
            // Круг опускается — и все в нём. Зовётся до хода босса, поэтому сдвиг — наступающего тика
            Vector2 hub = HubOf(Running + 1f), carried = me.position + hub - Hub;
            if (!Collision.SolidCollision(carried, me.width, me.height))
                me.position = carried;
            float edge = PoleEdge - 14f;
            Vector2 from = me.Center + me.velocity - hub;
            float far = from.Length();
            if (far <= edge)
                return;
            Vector2 outward = from / far;
            if (PoleClock > 0f && PoleDance.Portal(PoleClock) && far < edge + 60f)
            {
                PassEdge(me, hub, outward, edge);
                return;
            }
            if (far > edge + 60f && PoleClock > 0f)
                WandererHoldPlayer.Return(me, hub + outward * (edge - 20f), hub);
            WandererHoldPlayer.Bounce(me, -outward, MathF.Min(3f + (far - edge) * 0.12f, 17f));
            hold.Pushed();
            if (_poleHit < 0.3f && PoleClock > -PoleShut)
                SoundEngine.PlaySound(SoundID.Item25 with { Pitch = -0.5f, Volume = 0.6f, MaxInstances = 3 }, me.Center);
            _poleHit = 1f;
            _poleHitAt = outward.ToRotation();
        }

        // Граница раскрыта: вылетел с одного края — влетел с другого, с той же скоростью
        private static void PassEdge(Player me, Vector2 hub, Vector2 outward, float edge)
        {
            Vector2 to = hub - outward * (edge - 4f);
            if (Collision.SolidCollision(to - me.Size / 2f, me.width, me.height))
                return;
            for (int i = 0; i < 14; i++)
            {
                Spark(me.Center, outward * Main.rand.NextFloat(1f, 7f) + Main.rand.NextVector2Circular(2f, 2f), 1.2f);
                Spark(to, outward * Main.rand.NextFloat(1f, 7f) + Main.rand.NextVector2Circular(2f, 2f), 1.2f);
            }
            me.Center = to;
            SoundEngine.PlaySound(SoundID.Item8 with { Pitch = 0.4f, Volume = 0.7f, MaxInstances = 2 }, to);
            if (Main.netMode == NetmodeID.MultiplayerClient)
                NetMessage.SendData(MessageID.PlayerControls, -1, -1, null, me.whoAmI);
        }
    }
}
