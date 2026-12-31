using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.ModLoader;
using SoADev.Common.Graphics.Atmosphere;
using SoADev.Common.Graphics.Particles;
using SoADev.Common.Weapons;
using SoADev.Content.Items.Armor;

namespace SoADev.Common.Players
{
    // Костюм ныряльщика (DiverHelmet, DiverSuit, DiverFins). Полный комплект держит давление глубины
    // (TidePressurePlayer) и меняет плавание: в воде игрок ничего не весит и плывёт, куда жмут, — вверх, вниз
    // и наискось, с мягким разгоном и долгим скольжением. Всплыл — держится у поверхности, голова над водой;
    // выпрыгивает только по новому нажатию или когда упёрся в берег. Тело ложится по ходу, головой вперёд, ноги работают
    // ластами (DiverLegsLayer); взялся за предмет или встал на дно — выпрямляется. Считают все клиенты: движение
    // и поворот выводятся из одних и тех же нажатий и скорости, и чужой ныряльщик не дёргается
    public class DivingSuitPlayer : ModPlayer
    {
        private const float SwimSpeed = 5.4f;          // ванильный бег под водой — полтора пикселя за тик
        private const float SwimAcceleration = 0.17f;
        private const float TurnBoost = 1.8f;          // разворот резче разгона
        private const float SideGlide = 0.09f;
        private const float RiseGlide = 0.965f;        // без нажатий вертикальный ход тает
        private const float DiagonalPull = 0.2f;
        private const float BreachSpeed = 7.5f;        // хватает, чтобы выскочить на берег в четыре блока

        // ---------- У поверхности ----------
        private const float FloatDepth = 4f;           // середина тела на столько ниже зеркала: голова уже дышит
        private const float SurfaceEase = 0.2f;        // доля оставшегося пути за тик: подходит плавно, а не вылетает
        private const float BreachReach = 16f;         // с такой глубины нажатие — уже прыжок из воды
        private const float FeetInWater = 10f;         // до этой точки ниже середины тела игра ищет воду
        private const float ShoreReach = 4f;
        private const int ShoreTiles = 5;              // на берег такой высоты над ступнями хватает прыжка

        private const int SwimFrameTicks = 25;         // ванильный кадр плывущего: туловище прямо, руки ставим сами

        // ---------- Поворот по ходу ----------
        private const float LeanFrom = 0.7f, LeanFull = 3f;    // скорость: ещё стоит — уже лёг
        private const int LeaveFloorTicks = 6;                 // кочка на дне не роняет идущего плашмя
        private const float TurnShare = 0.16f, MaxTurn = 0.2f;
        private const float BusyTurnShare = 0.4f, BusyMaxTurn = 0.7f;  // за предмет берётся быстро: он рисуется в руке
        private const float SomersaultSlack = 0.6f;
        private const float HeadLift = 0.55f;                  // лежит, а смотрит вперёд

        // ---------- Руки и ноги ----------
        private const float KickDrift = 0.09f, KickPerSpeed = 0.045f;  // рад за тик: висит на месте и прибавка от хода
        private const float ArmRaise = 0.1f;

        // ---------- Фонарь ----------
        private static readonly Vector2 Neck = new(0f, -9f), LampOnHelmet = new(3f, -18f), LampOnBrow = new(9f, -7f);     // от середины тела; от шеи
        private const int BeamTiles = 11;
        private const float BeamTurn = 0.18f;
        private const int BrightBeamTiles = 21;                // с налобником (Headlamp)
        private const float BrightGain = 1.3f;
        private const float LitDamage = 1.12f;                 // по тем, кто в луче налобника
        private const int LitGlintTicks = 26;
        private const float BeamHalf = 0.42f, LampReach = 20f; // во что луч бьёт: половина угла, рад; вплотную угол не в счёт
        private const float MothShade = 0.14f, MothMost = 0.68f;
        private static readonly Vector3 LampLight = new(0.72f, 0.66f, 0.5f);
        private static readonly Vector3 BeamLight = new(0.78f, 0.72f, 0.52f);
        private static readonly Vector3 BerryLampLight = new(0.50f, 0.68f, 0.62f), BerryBeamLight = new(0.56f, 0.78f, 0.70f);     // налобник светит синеглазкой
        private static readonly Color BerryMote = new(190, 242, 255);

        private static readonly Color BubbleColor = new(170, 205, 220);

        public bool Worn { get; private set; }
        public bool Lamp { get; private set; }
        private bool _bright;
        public bool Bright => _bright;
        public bool ShowsHeadlamp { get; private set; }
        private int _moths, _mothsNow;
        private bool _swimming;
        private bool _wasRising;
        private bool _breaching;
        private float _riseSpeed;
        private float _wingTime;
        private int _offFloor;

        private float _angle;
        private int _side = 1;
        private bool _turned;
        private float _kick;
        private float _armWeight;
        private float _beamAngle;

        public void WearSet() => Worn = true;

        public void WearLamp() => Lamp = true;

        // Налобник с плодами: луч дальше и ярче, мотыльки к нему равнодушны
        public void WearBrightLamp(bool hideVisual)
        {
            Lamp = _bright = true;
            ShowsHeadlamp = !hideVisual;
        }

        // В луче налобника видно, куда бить
        public override void ModifyHitNPC(NPC target, ref NPC.HitModifiers modifiers)
        {
            if (_bright && LampLights(target.Center))
                modifiers.FinalDamage *= LitDamage;
        }

        // Мотылёк сел на стекло. Зовёт он сам, каждый тик
        public void CoverLamp() => _mothsNow++;

        public bool LampLures => Lamp && !_bright && !Hidden;

        // Сколько света осталось от лампы под мотыльками
        public float LampShare => _bright ? 1f : 1f - Math.Min(_moths * MothShade, MothMost);

        private int BeamReach => (int)((_bright ? BrightBeamTiles : BeamTiles) * MathHelper.Lerp(0.3f, 1f, LampShare));

        private bool Hidden => Player.GetModPlayer<RagCloakPlayer>().Hidden;

        private Vector2 BeamWay => Player.velocity.LengthSquared() > 1f && Player.velocity.X * Player.direction >= 0f
            ? Player.velocity : new Vector2(Player.direction, 0f);

        // Бьёт ли луч в эту точку. Круг света вокруг лампы не в счёт: иначе Горгона не схватила бы и того, кто проплыл боком. Считается по ходу героя, а не по карте света, поэтому ответ знает и сервер.
        // Залепленный мотыльками фонарь никого не пугает
        public bool LampLights(Vector2 at)
        {
            if (!Lamp || Hidden || LampShare < 0.5f)
                return false;
            Vector2 to = at - Player.Center;
            float away = to.Length();
            if (away > LampReach && (away > BeamReach * 16f
                || Math.Abs(MathHelper.WrapAngle(to.ToRotation() - BeamWay.ToRotation())) > BeamHalf))
                return false;
            return Collision.CanHitLine(Player.Center, 1, 1, at, 1, 1);
        }

        // Костюм сейчас ведёт игрока сам
        public bool Swims => Worn && Player.wet && !Player.lavaWet && !Player.honeyWet && !Player.shimmerWet
            && Player.mount?.Active != true && Player.grappling[0] < 0 && !Player.pulley;

        // Не стоит на дне: ноги свободны и гребут
        public bool Afloat => _swimming && _offFloor > LeaveFloorTicks;

        // Фаза гребка ногами, 0..1
        public float Kick => _kick / MathHelper.TwoPi;

        // Луч фонаря: куда светит и сколько пикселей до стены
        public float BeamAngle => _beamAngle;
        public float BeamLength { get; private set; }
        public float BeamReachPx => BeamReach * 16f;       // то же без стен

        // Лампа ходит вместе с наклоном шлема
        public Vector2 LampPoint => BodyPoint(Neck + new Vector2(LampSpot.X * Player.direction, LampSpot.Y).RotatedBy(HeadTilt * Player.gravDir));

        // Налобник без шлема сидит на лбу
        private Vector2 LampSpot => _bright && !DiverParts.Wears<DiverHelmet>(Player, EquipType.Head) ? LampOnBrow : LampOnHelmet;

        private float HeadTilt => _turned ? -HeadLift * MathF.Sin(_angle) : 0f;

        // Точка на теле с учётом поворота. offset — от середины стоящего героя
        public Vector2 BodyPoint(Vector2 offset)
            => Player.Center + new Vector2(offset.X, offset.Y * Player.gravDir).RotatedBy(_turned ? _angle : 0f);

        public override void ResetEffects()
        {
            Worn = Lamp = _bright = ShowsHeadlamp = false;
            _moths = _mothsNow;
            _mothsNow = 0;
        }

        public override void UpdateDead()
        {
            // Иначе возродится и будет ходить в том же наклоне
            if (_turned)
                Player.fullRotation = 0f;
            _swimming = _breaching = _turned = false;
            _angle = _armWeight = 0f;
            _offFloor = 0;
        }

        #region Плавание

        public override void PostUpdateRunSpeeds()
        {
            if (!Swims)
                return;

            Player.ignoreWater = true;
            Player.gravity = 0f;
            Player.maxFallSpeed = Math.Max(Player.maxFallSpeed, SwimSpeed);
            Player.maxRunSpeed = Player.accRunSpeed = SwimSpeed;
            Player.runAcceleration = SwimAcceleration;
            Player.runSlowdown = SideGlide;
            // Дальше в этом тике игра разберёт прыжок и крылья — под водой они ни к чему
            _riseSpeed = Player.velocity.Y;
            _wingTime = Player.wingTime;
        }

        public override void PreUpdateMovement()
        {
            bool rising = GoesUp;
            bool pressed = rising && !_wasRising;
            _wasRising = rising;
            if (!Swims)
            {
                if (_breaching && !Player.wet && Player.velocity.Y < 0f)
                    Player.velocity.Y = Math.Min(Player.velocity.Y, -BreachSpeed);
                _swimming = _breaching = false;
                return;
            }

            _swimming = true;
            Player.fallStart = (int)(Player.position.Y / 16f);
            Player.jump = 0;
            Player.wingTime = _wingTime;

            float wish = (Player.controlDown ? 1f : 0f) - (rising ? 1f : 0f);
            bool onFloor = wish >= 0f && Collision.SolidCollision(Player.BottomLeft, Player.width, 4, true);
            _offFloor = onFloor ? 0 : _offFloor + 1;
            Player.swimTime = onFloor ? 0 : SwimFrameTicks;
            // Струя сапог Кунки сильнее ласт
            if (Player.GetModPlayer<KunkasBootsPlayer>().Drives)
            {
                _breaching = false;
                return;
            }

            Player.velocity.Y = wish == 0f ? _riseSpeed * RiseGlide : Approach(_riseSpeed, wish * SwimSpeed);
            bool sideways = Player.controlLeft != Player.controlRight;
            // Наискось не быстрее, чем прямо
            float speed = Player.velocity.Length();
            if (wish != 0f && sideways && speed > SwimSpeed)
                Player.velocity *= MathHelper.Lerp(1f, SwimSpeed / speed, DiagonalPull);
            StayAtSurface(rising, pressed);
        }

        // Зажатое «вверх» подводит к поверхности и держит у неё. Раньше каждый выход из воды подбрасывал, и герой
        // скакал по воде, пока не отпустят кнопку
        private void StayAtSurface(bool rising, bool pressed)
        {
            // Уже выпрыгивает: дно и вода не держат, останавливает только потолок
            _breaching &= _riseSpeed < 0f;
            if (_breaching)
            {
                Player.velocity.Y = _riseSpeed;
                return;
            }
            if (!rising && Player.velocity.Y >= 0f
                || !TideWaterFx.TryFindSurface(Player.Center + new Vector2(0f, FeetInWater), out Vector2 surface))
                return;

            float left = Player.Center.Y - surface.Y - FloatDepth;
            _breaching = rising && left < BreachReach && (pressed || ShoreAhead());
            Player.velocity.Y = _breaching ? -BreachSpeed : Math.Max(Player.velocity.Y, -left * SurfaceEase);
        }

        // Плывёт в берег, на который можно выскочить. У отвесной скалы не скачет
        private bool ShoreAhead()
        {
            if (Player.controlLeft == Player.controlRight)
                return false;
            Vector2 ahead = Player.position + new Vector2(Player.controlRight ? ShoreReach : -ShoreReach, 0f);
            if (!Collision.SolidCollision(ahead, Player.width, Player.height))
                return false;
            for (int i = 1; i <= ShoreTiles; i++)
            {
                var up = new Vector2(0f, -16f * i);
                if (Collision.SolidCollision(Player.position + up, Player.width, Player.height))
                    return false;
                if (!Collision.SolidCollision(ahead + up, Player.width, Player.height))
                    return true;
            }
            return false;
        }

        // С сапогами Кунки прыжок копит струю, вверх плывут кнопкой «вверх»
        private bool GoesUp => Player.controlUp || Player.controlJump && !Player.GetModPlayer<KunkasBootsPlayer>().Equipped;

        private static float Approach(float speed, float target)
        {
            float step = SwimAcceleration * (speed * target < 0f ? TurnBoost : 1f);
            return speed < target ? Math.Min(speed + step, target) : Math.Max(speed - step, target);
        }

        #endregion

        #region Поза

        // Руки заняты предметом: он рисуется и бьёт из стоящего тела
        private bool Busy => Player.itemAnimation > 0 || Player.channel || Player.GetModPlayer<WeaponPosePlayer>().Active;

        public override void PostUpdate()
        {
            if (Main.dedServ || Player.dead)
                return;

            UpdateTurn();
            UpdateLimbs();
            UpdateLamp();
            // След из-под ласт
            if (Afloat && Player.velocity.LengthSquared() > 12f && Main.rand.NextBool(6))
                SoAParticles.SpawnBubble(BodyPoint(new Vector2(0f, 30f)) + Main.rand.NextVector2Circular(6f, 6f), -Player.velocity * 0.08f,
                    Main.rand.NextFloat(2.5f, 5f), BubbleColor, 60);
        }

        private void UpdateTurn()
        {
            // Развернулся — голова сразу с другой стороны, живот по-прежнему внизу
            if (Player.direction != _side)
                _angle = -_angle;
            _side = Player.direction;

            bool busy = Busy;
            float target = 0f;
            if (Afloat && !busy)
            {
                // Пока несёт спиной вперёд, тормозит стоя
                Vector2 way = new Vector2(Math.Max(0f, Player.velocity.X * _side) * _side, Player.velocity.Y) * Player.gravDir;
                float lean = MathHelper.Clamp((way.Length() - LeanFrom) / (LeanFull - LeanFrom), 0f, 1f);
                target = MathF.Atan2(way.X, -way.Y) * MathHelper.SmoothStep(0f, 1f, lean);
            }

            // Из нырка в подъём — через прямую стойку, если это не намного дальше
            float turn = target - _angle;
            if (Math.Abs(turn) > MathHelper.Pi + SomersaultSlack)
                turn = MathHelper.WrapAngle(turn);
            float most = busy ? BusyMaxTurn : MaxTurn;
            _angle = MathHelper.WrapAngle(_angle + MathHelper.Clamp(turn * (busy ? BusyTurnShare : TurnShare), -most, most));
            if (target == 0f && Math.Abs(_angle) < 0.02f)
                _angle = 0f;

            if (_angle == 0f)
            {
                // Чужой поворот (вагонетка, хватка босса) не трогаем
                if (_turned)
                    Player.fullRotation = 0f;
                _turned = false;
                return;
            }
            _turned = true;
            Player.fullRotation = _angle;
            Player.fullRotationOrigin = Player.Size / 2f;
        }

        private void UpdateLimbs()
        {
            float speed = Player.velocity.Length();
            _kick = (_kick + KickDrift + KickPerSpeed * speed) % MathHelper.TwoPi;

            bool free = Afloat && !Busy && Player.HeldItem.holdStyle == 0 && !Player.compositeFrontArm.enabled && !Player.compositeBackArm.enabled;
            _armWeight = free ? Math.Min(1f, _armWeight + ArmRaise) : 0f;
            if (!free)
                return;

            // Плывёт — руки вдоль тела, висит — разводит ими воду перед собой
            float glide = MathHelper.Clamp((speed - LeanFrom) / (LeanFull - LeanFrom), 0f, 1f);
            float swing = MathF.Sin(_kick);
            float front = MathHelper.Lerp(-0.75f + 0.35f * swing, 0.22f + 0.1f * swing, glide);
            float back = MathHelper.Lerp(-1.05f - 0.35f * swing, 0.42f - 0.1f * swing, glide);
            WeaponPose.Set(Player, ArmPose.Both(front * _armWeight, back * _armWeight));
        }

        public override void ModifyDrawInfo(ref PlayerDrawSet drawInfo)
        {
            if (_turned && !Player.dead)
                Player.headRotation = HeadTilt;
        }

        // Поверх ласт никакой обуви не видно: ни надетой, ни из косметики. Слой обуви не прячем — на нём держится
        // струя сапог Кунки, а лягушачья лапа прячет сами ноги, пока числится надетой
        public override void FrameEffects()
        {
            if (DiverParts.Wears<DiverFins>(Player, EquipType.Legs))
                Player.shoe = 0;
        }

        // Ноги плывущего в ластах рисует DiverLegsLayer
        public override void HideDrawLayers(PlayerDrawSet drawInfo)
        {
            if (DiverLegsLayer.Draws(drawInfo.drawPlayer))
                PlayerDrawLayers.Leggings.Hide();
        }

        #endregion

        // Фонарь на шлеме: свет вокруг головы и луч по ходу. Луч упирается в стену
        private void UpdateLamp()
        {
            BeamLength = 0f;
            if (!Lamp || Hidden)
                return;

            Vector2 way = _turned && Player.velocity.X * _side >= 0f && Player.velocity != Vector2.Zero ? Player.velocity : new Vector2(_side, 0f);
            _beamAngle = MathHelper.WrapAngle(_beamAngle + MathHelper.WrapAngle(way.ToRotation() - _beamAngle) * BeamTurn);
            Vector2 lamp = LampPoint, along = _beamAngle.ToRotationVector2();
            float gain = LampShare * (_bright ? BrightGain : 1f);
            int reach = BeamReach;
            Lighting.AddLight(lamp, (_bright ? BerryLampLight : LampLight) * gain);
            for (int i = 1; i <= reach; i++)
            {
                Vector2 at = lamp + along * 16f * i;
                if (WorldGen.SolidTile(at.ToTileCoordinates()))
                    break;
                BeamLength = 16f * i;
                Lighting.AddLight(at, (_bright ? BerryBeamLight : BeamLight) * (gain * (1f - i / (reach + 2f))));
            }
            if (_bright)
                BerryBeam(lamp, along);
        }

        // Живой свет: в луче кружит искрящаяся взвесь, а на тех, кого он достал, вспыхивают блики
        private void BerryBeam(Vector2 lamp, Vector2 along)
        {
            if (Player.wet && BeamLength > 40f && Main.rand.NextBool(5))
            {
                float far = Main.rand.NextFloat(24f, BeamLength);
                Vector2 across = along.RotatedBy(MathHelper.PiOver2) * Main.rand.NextFloatDirection() * (3f + far * 0.09f);
                SoAParticles.SpawnDroplet(lamp + along * far + across, along * 0.35f + Main.rand.NextVector2Circular(0.25f, 0.25f), BerryMote, 2f, Main.rand.Next(18, 40), 0f, 0.98f);
            }
            if (Player.whoAmI != Main.myPlayer || Main.GameUpdateCount % LitGlintTicks != 0)
                return;
            foreach (NPC npc in Main.ActiveNPCs)
            {
                if (!npc.CanBeChasedBy() || !LampLights(npc.Center))
                    continue;
                NPC lit = npc;
                Vector2 on = Main.rand.NextVector2Circular(npc.width * 0.4f, npc.height * 0.4f);
                SoAParticles.SpawnGlint(npc.Center + on, BerryMote, 12f, 14, () => lit.Center + on);
            }
        }
    }
}
