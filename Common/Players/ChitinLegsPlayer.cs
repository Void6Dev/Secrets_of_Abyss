using System;
using System.IO;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Audio;
using Terraria.GameInput;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics.Particles;
using SoADev.Common.Systems;
using SoADev.Content.Buffs;
using SoADev.Content.NPCs.Bosses;
using SoADev.Content.NPCs.Bosses.KingCrab;

namespace SoADev.Common.Players
{
    // Прыжок хитинового комплекта: пока держат клавишу способности, из-под брони выходят крабьи ноги
    // и поджимаются, отпустили — выталкивают персонажа к курсору. Чем дольше держали (до FullTicks), тем сильнее.
    // Ноги встают на пол, если он под ними есть; в воздухе поджаты и толкают от себя.
    //
    // Скорость и направление решает только владелец. Остальным приходит пакет ChitinLegs со стойкой,
    // сами ноги каждый клиент считает у себя. Рисует их ChitinLegsLayer
    public class ChitinLegsPlayer : ModPlayer
    {
        public const int LegCount = 6;
        public const int FullTicks = 36;               // от нажатия до полной силы

        private const int UnfoldTicks = 8;             // короткое нажатие всё равно ждёт, пока ноги выйдут
        private const int CooldownTicks = 90;
        private const float MinSpeed = 9f;             // px за тик
        private const float MaxSpeed = 14.5f;          // вверх — около 15 блоков
        private const float MinLift = 0.25f;           // с земли толчок всегда хоть немного вверх
        private const float GroundGrip = 0.85f;        // ноги упёрлись в пол: персонаж почти не едет

        private const int PushTicks = 7;               // ноги выпрямлены вслед толчку
        private const int KickTicks = 15;              // и убраны
        private const float FootReach = 22f;           // пол ищем на столько выше и ниже подошв
        private const float CrouchPull = 0.25f;         // к полной силе ноги подбираются под тело
        private const float FootFollow = 0.4f;

        private static readonly float[] FootSpread = { 52f, 36f, 20f };   // от внешней пары к внутренней, px
        private static readonly Color GlintColor = new(255, 215, 160, 0);
        private static readonly Color SandFallback = new(176, 150, 110);

        private enum Stance : byte { Folded, Braced, Kicking }

        private Stance _stance;
        private int _ticks;            // сколько длится стойка
        private int _cooldown;
        private bool _held;
        private Vector2 _push;         // куда вытолкнули
        private readonly Vector2[] _feet = new Vector2[LegCount];     // от центра персонажа
        private readonly bool[] _planted = new bool[LegCount];

        // 0..1: насколько ноги вышли из-под брони
        public float Out { get; private set; }

        public bool Shaking => _stance == Stance.Braced && _ticks >= FullTicks;

        private bool IsLocal => Player.whoAmI == Main.myPlayer;

        private float Charge => MathHelper.Clamp((_ticks - UnfoldTicks) / (float)(FullTicks - UnfoldTicks), 0f, 1f);

        public static float Side(int leg) => leg % 2 == 0 ? -1f : 1f;

        public Vector2 Hip(int leg) => new(Side(leg) * 4f, 4f * Player.gravDir);

        public Vector2 Foot(int leg) => _feet[leg];

        #region Стойка и толчок

        public override void ProcessTriggers(TriggersSet triggersSet) => _held = ArmorAbilitySystem.Key?.Current == true;

        public override void UpdateDead()
        {
            _stance = Stance.Folded;
            _held = false;
            _cooldown = 0;
            Out = 0f;
        }

        public override void PreUpdateMovement()
        {
            if (_cooldown > 0)
                _cooldown--;
            if (_stance != Stance.Folded)
                _ticks++;
            if (_stance == Stance.Kicking && _ticks >= KickTicks)
                _stance = Stance.Folded;

            if (IsLocal)
                Steer();
            else if (_stance == Stance.Braced && !Player.GetModPlayer<ChitinSetPlayer>().Worn)
                _stance = Stance.Folded;

            if (_stance == Stance.Braced && Grounded)
                Player.velocity.X *= GroundGrip;
        }

        private void Steer()
        {
            if (_stance == Stance.Braced)
            {
                if (!CanBrace)
                    Change(Stance.Folded);
                else if (!_held && _ticks >= UnfoldTicks)
                    Launch();
            }
            else if (_held && _cooldown <= 0 && CanBrace)
                Change(Stance.Braced);
        }

        private bool CanBrace => Player.GetModPlayer<ChitinSetPlayer>().Worn && !Player.CCed && !Player.tongued
            && !Player.shimmering && !Player.mount.Active && !Player.pulley && Player.grapCount == 0
            && !Player.GetModPlayer<ShellfishCrownPlayer>().Dashing
            && !Player.GetModPlayer<KingCrabGripPlayer>().Held && !Player.GetModPlayer<WandererHoldPlayer>().Carried
            && !Player.GetModPlayer<CrabTransitPlayer>().Held && !Player.HasBuff<NettedDebuff>()
            && Player.GetModPlayer<WarmShardPlayer>().Sink <= 0f;

        // Гравитация этого тика уже в скорости, поэтому стоящий на полу приходит не с нулём
        private bool Grounded => Player.velocity.Y * Player.gravDir >= 0f && Collision.SolidCollision(
            Player.gravDir > 0f ? Player.BottomLeft : Player.position - new Vector2(0f, 4f), Player.width, 4, Player.gravDir > 0f);

        private void Launch()
        {
            Vector2 direction = Player.DirectionTo(Main.MouseWorld);
            if (direction == Vector2.Zero || direction.HasNaNs())
                direction = new Vector2(0f, -Player.gravDir);
            // Курсор у земли или под ней: в пол не вытолкнуть, прыгаем низко и вбок
            if (Grounded && -direction.Y * Player.gravDir < MinLift)
            {
                float side = MathF.Abs(direction.X) > 0.1f ? MathF.Sign(direction.X) : Player.direction;
                direction = new Vector2(side * MathF.Sqrt(1f - MinLift * MinLift), -MinLift * Player.gravDir);
            }

            Player.velocity = direction * MathHelper.Lerp(MinSpeed, MaxSpeed, Charge);
            // Ровный ноль ваниль считает стоянием на полу и возвращает крылья и прыжки
            if (Player.velocity.Y == 0f)
                Player.velocity.Y = 0.001f;
            Player.jump = 0;
            Player.fallStart = (int)(Player.position.Y / 16f);
            _cooldown = CooldownTicks;
            _push = direction;
            Change(Stance.Kicking);
            if (Main.netMode == NetmodeID.MultiplayerClient)
                NetMessage.SendData(MessageID.PlayerControls, number: Player.whoAmI);
        }

        private void Change(Stance stance)
        {
            Enter(stance);
            if (Main.netMode == NetmodeID.MultiplayerClient)
                Send(-1);
        }

        private void Enter(Stance stance)
        {
            _stance = stance;
            _ticks = 0;
            if (Main.dedServ)
                return;
            if (stance == Stance.Braced)
            {
                for (int i = 0; i < LegCount; i++)
                    _feet[i] = Hip(i);
                SoundEngine.PlaySound(CrabSounds.KingClawSwing with { Pitch = 0.5f, Volume = 0.35f }, Player.Center);
            }
            else if (stance == Stance.Kicking)
                KickFx();
        }

        #endregion

        #region Сеть

        private void Send(int ignoreClient)
        {
            ModPacket packet = Mod.GetPacket();
            packet.Write((byte)SoAPacketType.ChitinLegs);
            packet.Write((byte)Player.whoAmI);
            packet.Write((byte)_stance);
            packet.WriteVector2(_push);
            packet.Send(-1, ignoreClient);
        }

        public static void Receive(BinaryReader reader, int sender)
        {
            int index = reader.ReadByte();
            var stance = (Stance)reader.ReadByte();
            Vector2 push = reader.ReadVector2();

            // Сервер не верит клиенту на слово, чьи это ноги
            if (Main.netMode == NetmodeID.Server)
                index = sender;
            if (index >= Main.maxPlayers)
                return;

            // Клиент ещё входит: игрок может быть не подготовлен
            if (!Main.player[index].TryGetModPlayer(out ChitinLegsPlayer legs))
                return;
            legs._push = push;
            legs.Enter(stance);
            if (Main.netMode == NetmodeID.Server)
                legs.Send(sender);
        }

        #endregion

        #region Ноги

        public override void PostUpdate()
        {
            if (Main.dedServ)
                return;

            bool shown = _stance == Stance.Braced || _stance == Stance.Kicking && _ticks < PushTicks;
            Out = MathHelper.Clamp(Out + (shown ? 1f : -1f) / UnfoldTicks, 0f, 1f);
            if (Out <= 0f)
                return;

            // Быстро — только сам толчок: дальше ноги убираются обычным ходом, а не за один тик
            float follow = _stance == Stance.Kicking && _ticks < PushTicks ? 0.7f : FootFollow;
            for (int i = 0; i < LegCount; i++)
                _feet[i] = Vector2.Lerp(_feet[i], FootTarget(i), follow);

            if (_stance == Stance.Braced && _ticks == FullTicks)
            {
                SoundEngine.PlaySound(CrabSounds.KingClawSnap with { Pitch = 0.6f, Volume = 0.3f }, Player.Center);
                SoAParticles.SpawnGlint(Player.Center + new Vector2(0f, 6f * Player.gravDir), GlintColor, 18f, 14);
            }
        }

        private Vector2 FootTarget(int leg)
        {
            _planted[leg] = false;
            if (_stance == Stance.Kicking && _ticks < PushTicks)
                return Hip(leg) - _push.RotatedBy(Side(leg) * (0.75f - 0.3f * (leg / 2)) * Player.gravDir) * 56f;
            if (_stance != Stance.Braced)
                return Hip(leg);

            float spread = FootSpread[leg / 2] * (1f - CrouchPull * Charge) * Side(leg);
            float sole = Player.height / 2f * Player.gravDir;
            if (FindFloor(Player.Center.X + spread, Player.Center.Y + sole, out float floor))
            {
                _planted[leg] = true;
                return new Vector2(spread, floor - Player.Center.Y);
            }
            return new Vector2(spread * 0.6f, sole * 0.9f);
        }

        // Поверхность под стопой: ближайший к подошвам переход из пустоты в пол
        private bool FindFloor(float x, float soleY, out float floor)
        {
            float gravity = Player.gravDir;
            int column = (int)(x / 16f);
            floor = 0f;
            bool wasOpen = !Solid(column, (int)((soleY - FootReach * gravity) / 16f));
            for (float d = -FootReach; d <= FootReach; d += 4f)
            {
                int row = (int)((soleY + d * gravity) / 16f);
                bool solid = Solid(column, row);
                if (solid && wasOpen)
                {
                    Tile tile = Main.tile[column, row];
                    floor = gravity > 0f ? row * 16f + (tile.IsHalfBlock ? 8f : 0f) : row * 16f + 16f;
                    return true;
                }
                wasOpen = !solid;
            }
            return false;
        }

        private bool Solid(int x, int y)
        {
            if (!WorldGen.InWorld(x, y))
                return false;
            Tile tile = Main.tile[x, y];
            return tile.HasUnactuatedTile && Main.tileSolid[tile.TileType]
                && (Player.gravDir > 0f || !Main.tileSolidTop[tile.TileType]);
        }

        private void KickFx()
        {
            SoundEngine.PlaySound(CrabSounds.KingClawSnap with { Pitch = -0.15f, Volume = 0.6f }, Player.Center);
            SoundEngine.PlaySound(CrabSounds.KingClawSwing with { Pitch = 0.2f, Volume = 0.6f }, Player.Center);
            for (int i = 0; i < LegCount; i++)
            {
                Vector2 foot = Player.Center + _feet[i];
                Vector2 back = -_push.RotatedByRandom(0.5f);
                if (!_planted[i])
                {
                    SoAParticles.SpawnSmoke(foot, back * 2f, Color.LightGray, 4f, 12f, 0.35f, 22);
                    continue;
                }
                Point tile = (foot + new Vector2(0f, 4f * Player.gravDir)).ToTileCoordinates();
                var burst = new Vector2(back.X * 2.5f, -Main.rand.NextFloat(1.5f, 3.5f) * Player.gravDir);
                SoAParticles.SpawnTileChunk(foot, burst, tile.X, tile.Y, SandFallback, 40);
                Collision.HitTiles(foot - new Vector2(8f, 4f), burst, 16, 8);
            }
        }

        #endregion
    }
}
