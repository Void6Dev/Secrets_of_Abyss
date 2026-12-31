using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using SoADev.Common.Graphics;

namespace SoADev.Content.NPCs.Bosses
{
    // Решает игрок. Он на коленях, без лица, и на ощупь ползёт к своей звезде; полосы кадра разошлись, все свободны.
    //   Добить: ударить его. Он не защищается. Каждый удар гасит часть его звёзд, третий — последний.
    //   Пощадить: поднять звезду и постоять с ней рядом с ним, не нападая.
    //   Не делать ничего: дополз сам — тоже пощадили.
    // Текста нет: звезда мигает и звенит, от его руки к ней тянется нить и не достаёт.
    //
    // Случайно не добить: бьют только начатым здесь же новым взмахом (_swung), сперва опустив оружие (_meant), по одному удару
    // на взмах; миньоны, турели и всё, что летело с боя, не в счёт. Удары, звезду и приговор считает сервер.
    public partial class VoidWanderer
    {
        private const int LurchFrom = 96, LurchEvery = 220, LurchTicks = 18, Lurches = 12;      // рывок ползком
        private const int PleaTicks = LurchFrom + LurchEvery * Lurches;
        private const float StarReach = 62f;            // дополз: дотягивается рукой

        private const int StrikesToKill = 3, StrikeRest = 62, StrikeSlack = 14;     // сервер прощает опоздание пакета
        private const int StareTicks = 74;              // после удара столько смотрит на того, кто ударил
        private const int CalmTicks = 20;               // столько не бить, чтобы следующий удар был уже решением

        private const byte Nobody = 255;
        private const int StarWait = 30;                // раньше звезду не взять: сцена ещё показывает её
        private const float GiveRange = 104f, NearRange = 300f;
        private const int GiveTicks = 46;

        private int _struck;
        private float _struckAt = -999f;
        private byte _carrier = Nobody;                 // у кого в руках звезда
        private float _crawled;                         // сколько прополз к приговору, 0..1
        private int _give;                              // сколько уже протягивают
        private int _stung = 1;                         // с какой стороны ударили

        // Только у бьющего
        private int _calm, _swing;
        private bool _meant, _swung;

        private bool Resting => Timer < StarWait || Timer - _struckAt < (Main.netMode == NetmodeID.Server ? StrikeRest - StrikeSlack : StrikeRest);

        private Vector2 StarRest => _starAt - new Vector2(0f, StarHover);

        private Player Carrier => _carrier == Nobody ? null : Main.player[_carrier];

        // Где стоит на коленях, прополз crawl из всего пути
        private Vector2 KneelAt(float crawl)
            => Vector2.Lerp(_anchor, Vector2.Lerp(_starAt, _anchor, StarReach / StarAside), crawl) - new Vector2(0f, FeetBelow);

        private float Crawled
        {
            get
            {
                if (State != EState.Plea)
                    return _crawled;
                float t = Timer - LurchFrom;
                if (t < 0f)
                    return 0f;
                float done = MathF.Floor(t / LurchEvery);
                return MathF.Min(1f, (done + Ease(Ramp(t % LurchEvery, 0f, LurchTicks))) / Lurches);
            }
        }

        private float LurchPhase => Timer < LurchFrom ? Timer - LurchFrom + LurchEvery : (Timer - LurchFrom) % LurchEvery;

        private void Plea(Player target)
        {
            StandAt(KneelAt(Crawled));
            Player carrier = Carrier;
            NPC.direction = Timer - _struckAt < StareTicks ? _stung : carrier != null && Aside(carrier) < NearRange ? SideOf(carrier.Center.X - NPC.Center.X) : ToStar;
            _give = carrier != null && Gives(carrier) ? _give + 1 : Math.Max(0, _give - 2);
            if (!Server)
                return;
            TendStar(carrier);
            if (_give >= GiveTicks || Timer >= PleaTicks)
                Judge(EState.Spared);
        }

        // Как далеко сбоку: он втрое выше игрока, до середины фигуры мерить нельзя. Над головой — не рядом
        private float Aside(Player player)
            => MathF.Abs(player.Center.Y - NPC.Center.Y) > 220f ? float.MaxValue : MathF.Abs(player.Center.X - NPC.Center.X);

        // Стоит рядом с ним со звездой и не замахивается
        private bool Gives(Player player)
            => Timer - _struckAt > StareTicks && player.itemAnimation == 0 && !player.controlUseItem && Aside(player) < GiveRange;

        // Только сервер: кто подобрал и не пропал ли он
        private void TendStar(Player carrier)
        {
            if (carrier != null)
            {
                if (carrier.active && !carrier.dead && !carrier.ghost && carrier.Distance(NPC.Center) < LoseRange / 2f)
                    return;
                _carrier = Nobody;              // потерял — она снова лежит, где лежала
                NPC.netUpdate = true;
                return;
            }
            if (Timer < StarWait)
                return;
            Rectangle star = Utils.CenteredRectangle(StarRest, new Vector2(44f));
            foreach (Player player in Main.ActivePlayers)
            {
                if (player.dead || player.ghost || !player.Hitbox.Intersects(star))
                    continue;
                _carrier = (byte)player.whoAmI;
                NPC.netUpdate = true;
                return;
            }
        }

        // Только сервер
        private void Judge(EState verdict)
        {
            _crawled = Crawled;
            Enter(verdict);
        }

        // ---------- УДАР ----------

        // Зовётся на всех машинах, где прошёл удар; считает сервер, клиент лишь не бьёт дважды
        private void TakeStrike()
        {
            if (Resting)
                return;
            _struckAt = Timer;
            if (!Server)
                return;
            _struck++;
            _give = 0;
            if (_struck >= StrikesToKill)
                Judge(EState.Slain);
            NPC.netUpdate = true;
        }

        public override bool? CanBeHitByItem(Player player, Item item)
            => State == EState.Plea && !_swung ? false : null;

        // Снаряд, который приговором не считается
        private bool Stray(Projectile projectile)
            => !_swung || projectile.minion || projectile.sentry || projectile.npcProj || projectile.trap
                || ProjectileID.Sets.MinionShot[projectile.type] || ProjectileID.Sets.SentryShot[projectile.type];

        public override void OnHitByItem(Player player, Item item, NPC.HitInfo hit, int damageDone) => _swung = false;

        public override void OnHitByProjectile(Projectile projectile, NPC.HitInfo hit, int damageDone) => _swung = false;

        // Каждый тик у своего игрока: опустил ли оружие и начал ли новый взмах
        private void WatchHands()
        {
            Player me = Main.LocalPlayer;
            _calm = me.itemAnimation == 0 ? _calm + 1 : 0;
            _meant |= _calm >= CalmTicks;
            if (_meant && me.itemAnimation > _swing)
                _swung = true;
            _swing = me.itemAnimation;
        }

        // Удар виден и слышен: звёзды брызжут, музыка обрывается на полуслове
        private void StrikeFx(int way)
        {
            _stung = -way;
            if (Main.dedServ)
                return;
            WandererMusic.Hush();
            SoundEngine.PlaySound(SoundID.Item27 with { Pitch = -0.75f, Volume = 1f }, NPC.Center);
            Shake(NPC.Center, 6f);
            for (int i = 0; i < 34; i++)
                Spark(NPC.Center + Main.rand.NextVector2Circular(30f, 66f), new Vector2(way * Main.rand.NextFloat(1f, 9f), Main.rand.NextFloat(-3.5f, 1.5f)), Main.rand.NextFloat(0.9f, 1.6f));
        }

        // ---------- КАК ГАСНЕТ ----------

        // Какой по счёту гаснет: сломан посох, ноги, пояс, шляпа, дальняя рука, плечи; последней — ладонь, что тянется к лицу
        private static readonly byte[] DarkOrder = { 17, 14, 13, 15, 16, 11, 12, 6, 5, 3, 4, 2, 7, 8, 9, 10, 1, 0 };
        private static readonly byte[] DarkAfter = { 0, 6, 11, 11 };        // сколько погасло после стольких ударов
        private const int DarkBlink = 14;               // перед концом мигает

        // Тик этого состояния, на котором звезда гаснет; MaxValue — не гаснет
        private float DarkAt(int star)
        {
            int order = DarkOrder[star];
            switch (State)
            {
                case EState.Plea when order < DarkAfter[_struck]:
                    return order >= DarkAfter[Math.Max(0, _struck - 1)] ? _struckAt + DarkBlink : -99f;
                case EState.Slain:
                    return order < DarkAfter[2] ? -99f : SlainFade + (SlainAlone - SlainFade) * MathF.Pow((order - DarkAfter[2]) / 5f, 1.2f);
                default:
                    return float.MaxValue;
            }
        }

        private bool WasDark(int star) => DarkOrder[star] < DarkAfter[Math.Min(_struck, 2)];

        // Горит ли ещё
        private float StarLeft(int star)
        {
            if (!Finale)
                return 1f;
            if (star == (int)Star.Face)
                return State == EState.End && Timer < EndLand || State == EState.Spared && Timer >= SparedMeet ? 1f : 0f;
            if (State == EState.Spared)
                return WasDark(star) ? Ramp(Timer, RelitAt(star), RelitAt(star) + 4f) : 1f;
            float left = DarkAt(star) - Timer;
            return left <= 0f ? 0f : left > DarkBlink ? 1f : (int)left / 3 % 2 == 0 ? 0.45f : 1f;
        }

        // Нить между звёздами: гаснет одна — втягивается, загорелись обе — вырастает снова
        private float LinkLeft(int a, int b)
        {
            if (State == EState.Spared)
                return WasDark(a) || WasDark(b) ? Ramp(Timer, MathF.Max(RelitAt(a), RelitAt(b)) + 2f, MathF.Max(RelitAt(a), RelitAt(b)) + 12f) : 1f;
            return Ramp(MathF.Min(DarkAt(a), DarkAt(b)) - Timer, 0f, DarkBlink);
        }

        private const float FleshPerStrike = 0.17f;

        private float EndFlesh => State switch
        {
            EState.Plea => 1f - FleshPerStrike * (_struck - 1 + Ramp(Timer - _struckAt, 0f, 24f)) * (_struck > 0 ? 1f : 0f),
            EState.Slain => (1f - FleshPerStrike * 2f) * (1f - Ramp(Timer, SlainFade + 10, SlainAlone)),
            EState.Spared => MathHelper.Lerp(1f - FleshPerStrike * _struck, 1f, Ramp(Timer, SparedMeet, SparedMeet + 40)),
            _ => 1f,
        };

        // ---------- ПОЗА, ЗВУК, СВЕТ ----------

        private const int Kneel = BowFirst + 1;

        private int PleaAct
        {
            get
            {
                if (Timer - _struckAt < StareTicks)
                    return PlantFirst;                                      // выпрямился от удара и смотрит — пустой шляпой
                if (Carrier is { } carrier && Aside(carrier) < NearRange)
                    return _give > 0 ? BraceFirst : PlantFirst;             // чует её рядом, протягивает руку
                float t = LurchPhase;
                if (Timer >= LurchFrom && t < LurchTicks + 4)
                    return LaunchFrame;
                return t is > 104f and < 196f ? BraceFirst + 1 : Kneel;     // шарит перед собой
            }
        }

        private Vector2 HeldStar(Player carrier) => carrier.MountedCenter + new Vector2(carrier.direction * 20f, -14f + 3f * MathF.Sin(Main.GlobalTimeWrappedHourly * 2.6f));

        private void PleaFx()
        {
            WandererDusk.Hold();
            WatchHands();
            Vector2 star = StarRest + new Vector2(0f, 2f * MathF.Sin(Main.GlobalTimeWrappedHourly * 2.2f));
            if (Carrier is { } carrier)
                star = Vector2.Lerp(HeldStar(carrier), StarWorld(Star.HandNear), 0.45f * Ease(_give / (float)GiveTicks));
            ShowStar(star, 1f);
            if (Watching)
                CameraFocusFx.Frame((NPC.Center + _starSeen) / 2f - new Vector2(0f, 40f), 0.3f);
        }

        private byte _wasCarrier = Nobody;

        private void PleaSounds()
        {
            if (_carrier != _wasCarrier)
            {
                if (_carrier != Nobody)
                {
                    SoundEngine.PlaySound(SoundID.Item29 with { Pitch = 0.35f, Volume = 0.6f }, _starSeen);
                    for (int i = 0; i < 16; i++)
                        Spark(_starSeen, Main.rand.NextVector2Circular(3f, 3f), 1.2f);
                }
                _wasCarrier = _carrier;
            }
            // Она зовёт: два тихих звона
            if (_carrier == Nobody && ((int)Timer % 130 == 60 || (int)Timer % 130 == 74))
                Chime(_starSeen, (int)Timer % 130 == 60 ? 0.35f : 0.55f, 0.32f);
            if (Timer >= LurchFrom && (int)LurchPhase == 1 && Timer - _struckAt >= StareTicks)
            {
                SoundEngine.PlaySound(SoundID.Dig with { Pitch = -0.85f, Volume = 0.45f }, NPC.Center);
                for (int i = 0; i < 8; i++)
                    Spark(NPC.Center + new Vector2(Main.rand.NextFloat(-46f, 46f), FeetBelow - 4f), new Vector2(-ToStar * Main.rand.NextFloat(0.5f, 2.5f), -0.5f), 0.9f);
            }
            if (_give > 0 && _give % 12 == 1)
                Chime(_starSeen, -0.1f + 0.6f * _give / GiveTicks, 0.4f);
        }

        // Нить от руки к звезде: на земле — не достаёт и гаснет, в чужих руках — тем длиннее, чем ближе они
        private void DrawPlea(SpriteBatch sb)
        {
            float grown, bright;
            if (Carrier is { } carrier)
            {
                grown = 1f - Ramp(Aside(carrier), GiveRange, GiveRange + 420f);
                bright = 0.35f + 0.65f * _give / GiveTicks;
            }
            else
            {
                float t = LurchPhase;
                grown = 0.72f * Ease(Ramp(t, 104f, 168f)) * (Timer < 40f ? 0f : 1f);
                bright = 0.6f * (1f - Ramp(t, 172f, 196f));
            }
            if (grown > 0f && bright > 0f && Timer - _struckAt >= StareTicks)
                DrawLink(sb, StarWorld(Star.HandNear), _starSeen, grown, LineColor * bright, 0);
            DrawLostStar(sb);
        }
    }
}
