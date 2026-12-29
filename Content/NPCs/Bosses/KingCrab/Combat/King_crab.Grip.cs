using System;
using System.IO;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Common.Graphics.Particles;

namespace SoADev.Content.NPCs.Bosses.KingCrab
{
    // ==========================================================================================
    //  ЗАХВАТ (Т8, Docs/KingCrab_BattlePlan.md). Захлоп больше не просто щёлкает:
    //
    //    изготовка → ФИКСАЦИЯ: перламутровая вспышка на пинцере + свой звук (ни у одного другого
    //    телеграфа такого цвета нет) → выпад →
    //      промах — щелчок в пустоту и оглушение, как раньше;
    //      попал  — ХВАТ: игрок зажат в пинцере, король поднимает его над собой, трясёт и бьёт
    //               об землю (урон, вал пыли, трещины, отброс).
    //    Пока держит — жми влево/вправо/прыжок (подсказка с клавишами над игроком, KingCrabGripPlayer).
    //    Вырвался — пинцер щёлкает впустую, король отшатывается; урон тем меньше, чем раньше вырвался.
    //
    //  Сеть. Попадание пинцером и вырывание ловит клиент самого игрока (как и ванильное касание),
    //  решение о хвате и смене стадии — сервер (пакеты CrabGripCatch / CrabGripEscape). Клиент
    //  не ждёт ответа: стадию у себя он меняет сразу, сервер её подтверждает netUpdate'ом.
    //  Кого держат — StateData (индекс игрока), он едет в ai[3]. Положение игрока в пинцере
    //  ставит только его собственный клиент, в визуальном тике (после рига клешни): игрок
    //  стоит ровно в пинцере в каждом кадре, а не на кадр позади.
    //  Удар об землю: урон наносит клиент игрока на конце стадии удержания, эффекты — метка клипа.
    //  Клип удержания догоняет Timer (ClipRate), поэтому стоп-кадр хвата не сдвигает удар.
    //  В воде хвата нет: бить об землю там нечем — выпад ранит, как раньше.
    // ==========================================================================================
    public partial class King_crab
    {
        // Подстадии CrushingGrip сверх 0 (изготовка), 1 (выпад), 2 (отход после промаха)
        private const float GripSubHold = 3f;    // держит: поднимает, трясёт, бьёт об землю
        private const float GripSubSmash = 4f;   // ударил, клешня застряла в грунте и вырывается
        private const float GripSubEscape = 5f;  // игрок вырвался, пинцер щёлкнул впустую
        // Повторные удары (фаза 2 — два удара, агония — три): после удара не отпускает, а снова
        // вскидывает и бьёт. Две разные подстадии, а не одна: иначе клип третьего удара не перезапустится
        private const float GripSubReslam = 6f;    // второй удар
        private const float GripSubReslamLast = 6.5f; // третий

        internal const int GripHoldTicks = 120;   // = клип grip_hold, удар об землю — на его конце
        internal const int GripReslamTicks = 56; // = клип grip_reslam: снова вскинул и ударил
        private const int GripSmashTicks = 40;   // = клип grip_smash
        private const int GripEscapeTicks = 34;  // = клип grip_escape
        private const int GripPullTicks = 5;     // игрок втягивается в пинцер, а не телепортируется
        // Хват ловит машина игрока, и её пакет идёт до сервера, а картинка до неё — столько же: на обычных
        // 100–150 мс он приходит уже в отход или в оглушение. С прежними 8 тиками сервер его отбрасывал:
        // игрока хватало на экране и тут же отпускало
        private const int GripCatchLateTicks = 36;
        private int _gripSnapAge = GripCatchLateTicks; // только сервер: тиков с конца выпада

        // Сколько раз бьёт об землю: фаза 1 — раз, фаза 2 — два, агония — три. Чем больше ударов,
        // тем каждый слабее (за всю атаку выходит больнее, но и вырваться между ударами успеваешь)
        private int GripSlamCount => Desperate ? 3 : Phase2 ? 2 : 1;
        private int GripSlamDamage => GripSlamCount switch { 1 => 52, 2 => 44, _ => 38 };
        private int GripSlamsDone => SubState == GripSubReslamLast ? 2 : SubState == GripSubReslam ? 1 : 0;
        private const float GripEscapeShareMin = 0.15f; // доля удара, если вырвался сразу
        private const float GripEscapeShareMax = 0.55f; // и если в последний миг
        private static readonly Vector2 GripSlamKnock = new(7f, -8.5f);   // от короля, вверх
        private static readonly Vector2 GripEscapeKnock = new(7.5f, -6.5f);
        // Игрок висит в пинцере, как груз: качается маятником от рывков клешни и лишь отчасти
        // поворачивается с ней. Жёстко с клешнёй он лежал доской — и терялся в ней
        private const float GripPlayerTilt = 0.25f;  // доля поворота клешни
        private const float GripSwingDrive = 0.05f;  // как сильно ускорение пинцера раскачивает игрока
        private const float GripSwingStiffness = 0.13f;
        private const float GripSwingDamping = 0.86f;
        private const float GripSwingMax = 1.5f;

        // Зазор пинцера в текстуре основания клешни, ближе к раскрытию: талия игрока — в пинцере,
        // голова и ноги наружу, силуэт читается
        private static readonly Vector2 ClawBiteTex = new(114f, 76f);

        // ---------- СИГНАЛ ----------
        internal static readonly Color PearlCore = new(255, 250, 244);
        internal static readonly Color PearlPink = new(255, 120, 205);
        internal static readonly Color PearlBlue = new(120, 200, 255);
        private const int GripSignalTicks = 28;

        private int _gripSignalAge = -1;   // косметика: тиков с фиксации захлопа, -1 — вспышки нет
        private int _gripHeldTicks;        // косметика: тиков в пинцере у локального игрока
        private Vector2 _gripPullFrom;     // откуда игрока втянуло в пинцер
        private float _gripRot0;           // поворот клешни в миг хвата: от него наклоняется игрок
        private bool _gripPlayerLocked;    // локальный игрок сейчас в пинцере
        private Vector2 _gripPrevBite, _gripPrevBiteVel;
        private float _gripSwing, _gripSwingVel;

        // Игрок в пинцере: до первого удара и между повторными
        private bool InGripHold => State == CrabState.CrushingGrip
            && (SubState == GripSubHold || SubState == GripSubReslam || SubState == GripSubReslamLast);
        private float GripStageTicks => SubState == GripSubHold ? GripHoldTicks : GripReslamTicks;
        private bool InGripCatchStage => State == CrabState.CrushingGrip && SubState >= GripSubHold;
        private int GripHolder => InGripHold ? (int)StateData : -1;

        // Удержание и удар об землю идут в реальном времени: от темпа зависит только чтение
        // телеграфа, а окно на вырывание обязано быть одинаковым весь бой
        private bool IsGripRealtime => State == CrabState.CrushingGrip && SubState >= GripSubHold;

        private const int GripClaimTicks = 60; // столько ждём, пока сервер подтвердит хват или вырывание

        #region Хват

        // Из ClawStrikeTick: пинцер достал игрока этой машины. true — хват (урона здесь нет)
        private bool TryGripCatch(Player me)
        {
            if (_swimming)
                return false;
            KingCrabGripPlayer grip = me.GetModPlayer<KingCrabGripPlayer>();
            if (!grip.CanBeCaught)
                return false;

            if (me.mount.Active)
                me.mount.Dismount(me);
            me.RemoveAllGrapplingHooks();

            if (Main.netMode == NetmodeID.MultiplayerClient)
            {
                ModPacket packet = ModContent.GetInstance<SoADev>().GetPacket();
                packet.Write((byte)SoAPacketType.CrabGripCatch);
                packet.Write((byte)NPC.whoAmI);
                packet.Write(Sync.NextClaim());
                packet.Send();
            }
            BeginGripHold(me.whoAmI); // клиент — предсказание, сервер подтвердит
            return true;
        }

        // Сервер: клиент сообщил, что пинцер его достал
        internal static void ReceiveGripCatch(BinaryReader reader, int player)
        {
            int npcIndex = reader.ReadByte();
            byte claim = reader.ReadByte();
            if (npcIndex >= Main.maxNPCs || Main.npc[npcIndex].ModNPC is not King_crab king)
                return;
            king.Sync.Answer(player, claim); // и при отказе: иначе игрок висел бы в пинцере, которого уже нет
            bool lunging = king.State == CrabState.CrushingGrip && king.SubState == 1f;
            bool justSnapped = king._gripSnapAge < GripCatchLateTicks
                && (king.State == CrabState.CrushingGrip && king.SubState == 2f || king.State is CrabState.Stagger or CrabState.Scuttle);
            if ((!lunging && !justSnapped) || king._swimming)
                return;
            // Уже решил, что промахнулся: возвращается в хват, окно удара снимаем вместе с оглушением
            if (king.State != CrabState.CrushingGrip)
            {
                king.State = CrabState.CrushingGrip;
                king._vulnerableTimer = 0;
            }
            king.BeginGripHold(player);
        }

        private void TickGripSnapAge()
        {
            if (State == CrabState.CrushingGrip && SubState == 1f)
                _gripSnapAge = 0;
            else if (_gripSnapAge < GripCatchLateTicks)
                _gripSnapAge++;
        }

        private void BeginGripHold(int player)
        {
            _attackConnected = true; // достал: оглушения не будет
            NPC.velocity.X = 0f;
            StateData = player;
            Sync.Claim(GripClaimTicks); // хват уже случился на экране игрока — до ответа сервера верим ему
            EnterSubState(GripSubHold, GripHoldTicks);
        }

        #endregion

        #region AI удержания

        private void AIGripCatch()
        {
            Brake();
            NPC.velocity.X = 0f;

            if (InGripHold)
            {
                Player held = Main.player[(int)StateData];
                // Держать некого (умер, вышел, телепортировался далеко) — клешня разжимается
                bool lost = !held.active || held.dead || held.Distance(NPC.Center) > 900f;
                if (lost && Main.netMode != NetmodeID.MultiplayerClient)
                {
                    EnterSubState(GripSubEscape, GripEscapeTicks);
                    return;
                }
                if (Timer > 0f)
                    return;

                // Удар об землю. Урон и отброс — на машине самого игрока. Последний — отпускает
                int done = GripSlamsDone;
                bool last = done + 1 >= GripSlamCount;
                if (held.whoAmI == Main.myPlayer && !lost)
                    GripSlamLocal(held, last);
                if (last)
                    EnterSubState(GripSubSmash, GripSmashTicks);
                else
                    EnterSubState(done == 0 ? GripSubReslam : GripSubReslamLast, GripReslamTicks);
                return;
            }

            if (Timer <= 0f)
            {
                // Вырвался — король раздосадован: окно ShellCrack и «недовольство», без оглушения
                // и без связки — вырывание обязано окупаться передышкой
                if (SubState == GripSubEscape)
                {
                    _sulkTimer = SulkTicks;
                    _vulnerableTimer = Math.Max(_vulnerableTimer, ShellCrackTicks);
                    EnterState(CrabState.Scuttle, PauseBetweenAttacks());
                    return;
                }
                ReturnToScuttle(heavyAttack: true);
            }
        }

        private void GripSlamLocal(Player me, bool last)
        {
            KingCrabGripPlayer grip = me.GetModPlayer<KingCrabGripPlayer>();
            if (grip.EscapedRecently)
                return; // вырвался у себя раньше, чем сюда дошло подтверждение сервера
            int dir = NPC.spriteDirection == 0 ? 1 : NPC.spriteDirection;
            // Кулдаун «удара босса» после прошлого удара ещё тикает — следующий иначе прошёл бы мимо
            me.hurtCooldowns[ImmunityCooldownID.Bosses] = 0;
            if (!last)
            {
                // Не последний: больно, но пинцер держит — ни отброса, ни неуязвимости
                me.Hurt(PlayerDeathReason.ByNPC(NPC.whoAmI), NPC.GetAttackDamage_ScaledByStrength(GripSlamDamage), dir,
                    cooldownCounter: ImmunityCooldownID.Bosses, dodgeable: false, knockback: 0f);
                me.hurtCooldowns[ImmunityCooldownID.Bosses] = 0;
                return;
            }
            UnstickPlayer(me);
            me.Hurt(PlayerDeathReason.ByNPC(NPC.whoAmI), NPC.GetAttackDamage_ScaledByStrength(GripSlamDamage), dir,
                cooldownCounter: ImmunityCooldownID.Bosses, dodgeable: false, knockback: 0f);
            me.velocity = new Vector2(dir * GripSlamKnock.X, GripSlamKnock.Y);
            me.SetImmuneTimeForAllTypes(Math.Max(me.immuneTime, 40));
            grip.Release();
        }

        // Локальный игрок набрал нажатия (KingCrabGripPlayer). Вырывается сразу, сервер — пакетом
        internal void BreakFreeLocal(Player me)
        {
            if (!InGripHold || (int)StateData != me.whoAmI)
                return;
            // Доля удара: чем ближе к очередному удару об землю, тем больнее рвать пинцер
            float elapsed = MathHelper.Clamp(1f - Timer / GripStageTicks, 0f, 1f);
            int damage = (int)(NPC.GetAttackDamage_ScaledByStrength(GripSlamDamage)
                               * MathHelper.Lerp(GripEscapeShareMin, GripEscapeShareMax, elapsed));
            int away = Math.Sign(me.Center.X - NPC.Center.X);
            if (away == 0)
                away = NPC.spriteDirection;

            UnstickPlayer(me);
            if (damage > 0)
                me.Hurt(PlayerDeathReason.ByNPC(NPC.whoAmI), damage, away,
                    cooldownCounter: ImmunityCooldownID.Bosses, dodgeable: false, knockback: 0f);
            me.velocity = new Vector2(away * GripEscapeKnock.X, GripEscapeKnock.Y);
            me.SetImmuneTimeForAllTypes(Math.Max(me.immuneTime, 30));

            if (Main.netMode == NetmodeID.MultiplayerClient)
            {
                ModPacket packet = ModContent.GetInstance<SoADev>().GetPacket();
                packet.Write((byte)SoAPacketType.CrabGripEscape);
                packet.Write((byte)NPC.whoAmI);
                packet.Write(Sync.NextClaim());
                packet.Send();
            }
            Sync.Claim(GripClaimTicks);
            EnterSubState(GripSubEscape, GripEscapeTicks);
        }

        internal static void ReceiveGripEscape(BinaryReader reader, int player)
        {
            int npcIndex = reader.ReadByte();
            byte claim = reader.ReadByte();
            if (npcIndex >= Main.maxNPCs || Main.npc[npcIndex].ModNPC is not King_crab king)
                return;
            // Вырвался в последний миг, а здесь уже ударили об землю: у него пинцер щёлкнул впустую, и
            // показывать ему вдобавок удар незачем — доиграет отход и встретится с сервером в конце атаки
            if (king.State != CrabState.CrushingGrip || king.SubState != GripSubSmash)
                king.Sync.Answer(player, claim);
            if (king.InGripHold && (int)king.StateData == player)
                king.EnterSubState(GripSubEscape, GripEscapeTicks);
        }

        // Игрок не должен остаться в блоке: пинцер у стены или у самого грунта заходит в тайлы.
        // Выталкиваем к туше короля — там гарантированно воздух
        private void UnstickPlayer(Player me)
        {
            Vector2 toward = (NPC.Center - me.Center).SafeNormalize(-Vector2.UnitY);
            for (int i = 0; i < 16 && Collision.SolidCollision(me.position, me.width, me.height); i++)
                me.position += i < 6 ? new Vector2(0f, -4f) : toward * 4f;
        }

        #endregion

        #region Игрок в пинцере (визуальный тик)

        // Точка хвата в мире: зазор пинцера, по текущей позе клешни
        private Vector2 GripBitePoint()
        {
            ref ClawFrame frame = ref _clawFrame[0];
            return frame.Wrist + ClawTexOffset(ClawBiteTex - ClawBaseShoulder, frame.Flip, frame.Scale, frame.BaseRot);
        }

        // Из TickVisuals, после рига клешни: держим локального игрока ровно в пинцере
        private void UpdateGripHold()
        {
            if (_gripSignalAge >= 0 && ++_gripSignalAge > GripSignalTicks)
                _gripSignalAge = -1;

            Player me = Main.LocalPlayer;
            bool holdingMe = InGripHold && (int)StateData == Main.myPlayer && me.active && !me.dead;
            KingCrabGripPlayer grip = holdingMe ? me.GetModPlayer<KingCrabGripPlayer>() : null;
            if (holdingMe && grip.EscapedRecently)
                holdingMe = false;

            if (!holdingMe)
            {
                _gripPlayerLocked = false;
                _gripHeldTicks = 0;
                return;
            }

            ref ClawFrame frame = ref _clawFrame[0];
            if (!_gripPlayerLocked)
            {
                _gripPlayerLocked = true;
                _gripPullFrom = me.Center;
                _gripRot0 = frame.BaseRot;
                _gripPrevBite = GripBitePoint();
                _gripPrevBiteVel = Vector2.Zero;
                _gripSwing = _gripSwingVel = 0f;
            }
            _gripHeldTicks++;

            float pull = MathHelper.Clamp(_gripHeldTicks / (float)GripPullTicks, 0f, 1f);
            pull = pull * pull * (3f - 2f * pull);
            Vector2 bite = GripBitePoint();

            // Маятник: пинцер дёрнулся вправо — ноги отстают влево (поворот по часовой)
            Vector2 biteVel = bite - _gripPrevBite;
            Vector2 biteAcc = biteVel - _gripPrevBiteVel;
            _gripPrevBite = bite;
            _gripPrevBiteVel = biteVel;
            if (biteAcc.LengthSquared() < 60f * 60f) // скачок позы (телепорт, сеть) не раскачивает
                _gripSwingVel += biteAcc.X * GripSwingDrive;
            _gripSwingVel = (_gripSwingVel - _gripSwing * GripSwingStiffness) * GripSwingDamping;
            _gripSwing = MathHelper.Clamp(_gripSwing + _gripSwingVel, -GripSwingMax, GripSwingMax);

            bite += grip.StruggleOffset;
            me.Center = Vector2.Lerp(_gripPullFrom, bite, pull);
            me.velocity = Vector2.Zero;
            me.fallStart = (int)(me.position.Y / 16f); // после удара об землю не добивать падением
            me.gfxOffY = 0f;

            // Игрок поворачивается с клешнёй: над головой короля он лежит, на ударе летит вниз
            float tilt = (MathHelper.WrapAngle(frame.BaseRot - _gripRot0) * GripPlayerTilt + _gripSwing) * pull;
            me.fullRotation = tilt + grip.StruggleTilt;
            me.fullRotationOrigin = me.Size / 2f;
            grip.MarkHeld(NPC.whoAmI);
        }

        // Для слоя игрока: подвижный коготь рисуется ПОВЕРХ зажатого игрока — тогда он внутри пинцера
        internal bool TryGetGripOverlay(int player, out Texture2D tex, out Vector2 world, out float rotation,
            out Vector2 origin, out Vector2 scale, out SpriteEffects effects)
        {
            tex = _clawTip?.Value;
            ref ClawFrame frame = ref _clawFrame[0];
            world = frame.Hinge;
            rotation = frame.TipRot;
            scale = frame.Scale;
            effects = frame.Flip ? SpriteEffects.FlipHorizontally : SpriteEffects.None;
            origin = tex == null ? Vector2.Zero
                : frame.Flip ? new Vector2(tex.Width - ClawTipHinge.X, ClawTipHinge.Y) : ClawTipHinge;
            return tex != null && GripHolder == player && !BurrowBuried;
        }

        internal static King_crab FindHolder(int player)
        {
            foreach (NPC npc in Main.ActiveNPCs)
            {
                if (npc.ModNPC is King_crab king && king.GripHolder == player)
                    return king;
            }
            return null;
        }

        internal float GripHoldProgress => InGripHold ? MathHelper.Clamp(1f - Timer / GripStageTicks, 0f, 1f) : 0f;

        #endregion

        #region Сигнал на фиксации

        // Из StrikeWindupFacing на фиксации захлопа: сигнал «сейчас схватит», ни на что не похожий
        private void StartGripSignal()
        {
            if (Main.dedServ)
                return;
            _gripSignalAge = 0;
            Vector2 at = GripSignalPoint();
            SoundEngine.PlaySound(CrabSounds.GripSignal, at);
            SoundEngine.PlaySound(CrabSounds.GripSignalBody, at);
            HitStop(3);
            ScreenPunch(2f, 8, new Vector2(-NPC.spriteDirection, 0f));
            SoAImpactFx.Shock(at, 230f, PearlCore, PearlPink, 16, reverse: true);
            ScheduleFx(4, () => SoAImpactFx.Shock(GripSignalPoint(), 150f, PearlCore, PearlBlue, 12, reverse: true));
            SoAParticles.AddLight(at, new Color(255, 200, 235), 1.6f, 18);
            // Перламутровая пыльца срывается с пинцера и тянется прочь
            for (int i = 0; i < 12; i++)
            {
                Vector2 v = Main.rand.NextVector2Unit() * Main.rand.NextFloat(1.5f, 4.5f);
                Color c = Color.Lerp(PearlPink, PearlBlue, Main.rand.NextFloat());
                SoAParticles.SpawnStreak(at, v, c, 2f, gravity: 0f, life: Main.rand.Next(12, 20), lengthPerSpeed: 2.4f);
            }
        }

        // Блик — у острия подвижного когтя, чуть внутрь пинцера: туда смотрит игрок, туда и щёлкнет
        private Vector2 GripSignalPoint() => Vector2.Lerp(_clawFrame[0].Tip, GripBitePoint(), 0.35f);

        // Рисовать внутри BeginAdditive, ПОВЕРХ клешни. Анаморфный блик: длинный горизонтальный
        // штрих, вертикальный покороче, вращающиеся диагонали и ядро. Перелив розовый ↔ голубой
        // («перламутр») — ни у одного другого телеграфа таких цветов нет
        private void DrawGripSignal(SpriteBatch sb)
        {
            if (_gripSignalAge < 0 || BurrowBuried)
                return;
            // Раскрылся за 2 тика с перелётом, держится полную яркость до 8-го, дальше тает
            float age = _gripSignalAge;
            float pop = age < 2f ? 0.4f + 0.85f * age / 2f : age < 5f ? MathHelper.Lerp(1.25f, 1f, (age - 2f) / 3f) : 1f;
            float fade = age < 8f ? 1f : 1f - (age - 8f) / (GripSignalTicks - 8f);
            fade = MathHelper.Clamp(fade, 0f, 1f);
            fade *= fade;
            float iris = (float)Math.Sin(_gripSignalAge * 0.45f) * 0.5f + 0.5f;
            Color tint = Color.Lerp(PearlPink, PearlBlue, iris);
            Color rim = SoAVfx.Additive(tint * fade);
            Color core = SoAVfx.Additive(PearlCore * fade);
            Vector2 at = GripSignalPoint();
            float size = NPC.scale * pop;

            Color other = SoAVfx.Additive(Color.Lerp(PearlBlue, PearlPink, iris) * fade);
            SoAVfx.DrawTintedGlow(sb, at, new Vector2(320f * size), SoAVfx.Additive(tint * (0.7f * fade)));
            SoAVfx.DrawTintedGlow(sb, at, new Vector2(150f * size), SoAVfx.Additive(PearlCore * (0.6f * fade)));
            SoAVfx.DrawTintedQuad(sb, at, new Vector2(760f * size, 22f), 0f, rim);
            SoAVfx.DrawTintedQuad(sb, at, new Vector2(560f * size, 8f), 0f, core);
            SoAVfx.DrawTintedQuad(sb, at, new Vector2(320f * size, 16f), MathHelper.PiOver2, other);
            SoAVfx.DrawTintedQuad(sb, at, new Vector2(240f * size, 6f), MathHelper.PiOver2, core);
            float spin = MathHelper.PiOver4 + _gripSignalAge * 0.06f * NPC.spriteDirection;
            SoAVfx.DrawTintedQuad(sb, at, new Vector2(170f * size, 9f), spin, other);
            SoAVfx.DrawTintedQuad(sb, at, new Vector2(170f * size, 9f), spin + MathHelper.PiOver2, rim);
            SoAVfx.DrawTintedGlow(sb, at, new Vector2(70f * size), core);
            SoAVfx.DrawTintedGlow(sb, at, new Vector2(70f * size), core);
        }

        #endregion

        #region Эффекты захвата (метки клипов)

        // Хват: пинцер смыкается на игроке — хруст, стоп-кадр, искры хитина
        private void OnGripCatch()
        {
            Vector2 bite = GripBitePoint();
            Vector2 forward = new(NPC.spriteDirection, 0f);
            Feel(Tier.Medium, forward);
            HitStop(7);
            _clawShake = ClawShakeTicks;
            ChitinImpact(bite, Tier.Heavy);
            SoAParticles.SpawnGlint(bite, Color.White, 190f, 10);
            SpawnFlash(bite, 170f, Color.Lerp(ChitinCore, Color.White, 0.5f), 3);
            ScheduleFx(2, () => SoAImpactFx.Shock(GripBitePoint(), 260f, ChitinCore, ChitinRim, 14));
            ImpactLight(bite, SparkColor, 1.8f, 12);
            ShockBody(new Vector2(NPC.spriteDirection * 3f, 1f), 1.4f);
            // С игрока сбивает песок и брызги — его встряхнуло
            Color pale = Color.Lerp(DustTone(NPC.Bottom), Color.White, 0.35f);
            for (int i = 0; i < 16; i++)
            {
                Vector2 v = new(Main.rand.NextFloatDirection() * 4.5f, -Main.rand.NextFloat(1f, 5f));
                SoAParticles.SpawnGrain(bite + Main.rand.NextVector2Circular(12f, 18f), v, pale, Main.rand.Next(20, 34));
            }
            SoundEngine.PlaySound(CrabSounds.KingClawSnap with { Pitch = -0.35f, Volume = 1f }, bite);
            SoundEngine.PlaySound(CrabSounds.KingHit with { Pitch = -0.4f, Volume = 0.6f }, bite);
        }

        // Пинцер сдавливает: хитин скрипит, игрока встряхивает
        private void OnGripSqueeze()
        {
            Vector2 bite = GripBitePoint();
            ScreenPunch(1.8f, 7, new Vector2(NPC.spriteDirection, 0f));
            ChitinImpact(bite, Tier.Tap);
            _clawShake = Math.Max(_clawShake, 3);
            for (int i = 0; i < 4; i++)
            {
                Vector2 v = Main.rand.NextVector2Unit() * Main.rand.NextFloat(2f, 4f);
                SoAParticles.SpawnStreak(bite + Main.rand.NextVector2Circular(8f, 8f), v, ChitinCore, 2f, gravity: 0.1f, life: 12, lengthPerSpeed: 2f);
            }
            Color pale = Color.Lerp(DustTone(NPC.Bottom), Color.White, 0.3f);
            for (int i = 0; i < 5; i++)
                SoAParticles.SpawnGrain(bite + Main.rand.NextVector2Circular(10f, 16f),
                    new Vector2(Main.rand.NextFloatDirection() * 1.2f, Main.rand.NextFloat(0.2f, 1.5f)), pale, Main.rand.Next(24, 36));
            SoundEngine.PlaySound(CrabSounds.KingClawSnap with { Pitch = -0.8f, Volume = 0.4f }, bite);
            SoundEngine.PlaySound(SoundID.Item50 with { Pitch = -0.7f, Volume = 0.35f }, bite); // хитин скрипит
        }

        // Рывок вверх: лапы упираются в грунт, король кряхтит
        private void OnGripHeave()
        {
            Feel(Tier.Light, Vector2.UnitY);
            ShockBody(new Vector2(0f, 3f), 1f);
            if (_legs != null)
            {
                foreach (Leg leg in _legs)
                {
                    Color dust = DustTone(leg.Foot);
                    SoAParticles.SpawnCloud(leg.Foot - new Vector2(0f, 10f), new Vector2(Main.rand.NextFloatDirection() * 1.2f, -0.4f), dust, 2, 0.8f, 26);
                    for (int i = 0; i < 3; i++)
                        SoAParticles.SpawnGrain(leg.Foot - new Vector2(0f, 2f),
                            new Vector2(Main.rand.NextFloatDirection() * 2.5f, -Main.rand.NextFloat(0.5f, 2.5f)), dust, Main.rand.Next(16, 26));
                }
            }
            SoundEngine.PlaySound(CrabSounds.KingBark with { Pitch = -0.35f, Volume = 0.55f }, NPC.Center);
            SoundEngine.PlaySound(CrabSounds.KingClawSwing with { Pitch = -0.6f, Volume = 0.5f }, NPC.Center);
        }

        // Трясёт жертву над головой: песок сыплется с игрока, камера гудит
        private void OnGripShake()
        {
            Vector2 bite = GripBitePoint();
            ScreenRumble(2.2f);
            Color pale = Color.Lerp(DustTone(NPC.Bottom), Color.White, 0.3f);
            for (int i = 0; i < 6; i++)
                SoAParticles.SpawnGrain(bite + Main.rand.NextVector2Circular(14f, 20f),
                    new Vector2(Main.rand.NextFloatDirection() * 2f, Main.rand.NextFloat(-1f, 1f)), pale, Main.rand.Next(26, 40));
            SoundEngine.PlaySound(CrabSounds.KingClawSwing with { Pitch = 0.1f, Volume = 0.3f }, bite);
        }

        // Высшая точка: замах для удара. Блик на клешне, вдох, глаза вспыхивают
        private void OnGripRaise()
        {
            Vector2 bite = GripBitePoint();
            SoAParticles.SpawnGlint(_clawFrame[0].Spike, new Color(255, 226, 170), 170f, 12);
            SoAImpactFx.Shock(bite, 200f, ChitinCore, HotCore, 14, reverse: true);
            ScreenPunch(2f, 10, -Vector2.UnitY);
            SoundEngine.PlaySound(CrabSounds.KingInhale with { Pitch = -0.2f, Volume = 0.6f }, NPC.Center);
            // Грунт под точкой удара отзывается заранее
            Vector2 ground = GripSlamGround();
            HopStones(ground, 4, 3.6f);
        }

        // Клешня пошла вниз
        private void OnGripSwing()
        {
            SoundEngine.PlaySound(CrabSounds.KingClawSwing with { Pitch = -0.45f, Volume = 1f }, NPC.Center);
            ScreenPunch(2.5f, 8, Vector2.UnitY);
        }

        // Куда придётся удар: под пинцером, на настоящей поверхности
        private Vector2 GripSlamGround()
        {
            float x = NPC.Center.X + NPC.spriteDirection * 230f * NPC.scale;
            float ground = FindGroundY(x, NPC.Bottom.Y - 60f, 260f, true);
            return new Vector2(x, float.IsNaN(ground) ? NPC.Bottom.Y : ground);
        }

        // УДАР ОБ ЗЕМЛЮ: кульминация атаки. Белый кадр, разлом с трещинами, вал пыли в обе стороны
        private void OnGripSlam()
        {
            Vector2 bite = GripBitePoint();
            Vector2 impact = ClawGroundPoint(0);
            if (Math.Abs(impact.Y - NPC.Bottom.Y) > 120f)
                impact = GripSlamGround();
            Vector2 down = Vector2.UnitY;

            Feel(Tier.Climax, down);
            HitStop(InGripHold ? 5 : 9); // повторный удар короче: следом новый замах
            ShockBody(new Vector2(NPC.spriteDirection * 4f, 3f), 2f);
            SandImpact(impact, Tier.Climax, NPC.spriteDirection * 0.4f);
            ImpactLight(impact, ImpactLightColor, 2.6f, 18);
            ScreenWave(impact, 0.45f, 30f);
            SpawnFlash(bite, 320f, Color.White, 3);
            ScheduleFx(6, () => SoAImpactFx.Dust(impact, 520f, 34f, DustTone(impact), DustShade(impact), 80));

            // Трещины по настоящим блокам под ударом: в центре глубже
            for (int i = -3; i <= 3; i++)
            {
                Vector2 at = impact + new Vector2(i * 16f, 4f);
                CrackSurface(at, Math.Max(0, 3 - Math.Abs(i)), 200, heat: Math.Abs(i) <= 1 ? 40 : 0);
            }
            HopStones(impact, 8, 6f);
            ScheduleFx(4, () => HopStones(impact + new Vector2(-90f, 0f), 3, 4f));
            ScheduleFx(4, () => HopStones(impact + new Vector2(90f, 0f), 3, 4f));

            // Вал пыли катится в обе стороны от удара
            for (int side = -1; side <= 1; side += 2)
            {
                int s = side;
                for (int k = 0; k < 4; k++)
                {
                    int step = k;
                    ScheduleFx(2 + step * 3, () =>
                    {
                        Vector2 at = impact + new Vector2(s * (50f + step * 55f), 0f);
                        SoAParticles.SpawnCloud(at - new Vector2(0f, 12f), new Vector2(s * (2.2f - step * 0.3f), -0.6f),
                            DustTone(at), 2, 1.1f - step * 0.12f, 40 - step * 4, drag: 0.94f);
                    });
                }
            }

            SoundEngine.PlaySound(CrabSounds.GripSlam, impact);
            SoundEngine.PlaySound(CrabSounds.KingSlam with { Pitch = -0.25f, Volume = 1f }, impact);
            ScheduleFx(3, () => SoundEngine.PlaySound(SoundID.Dig with { Pitch = -0.8f, Volume = 0.8f }, impact));
            ScheduleFx(9, () => SoundEngine.PlaySound(SoundID.Item13 with { Pitch = -0.4f, Volume = 0.45f }, impact));
        }

        // Клешня застряла в грунте и рывком выдирается: комья, песок
        private void OnGripWrench()
        {
            Vector2 at = ClawGroundPoint(0);
            Feel(Tier.Light, -Vector2.UnitY);
            SandImpact(at, Tier.Light, -NPC.spriteDirection * 0.5f, hot: false);
            HopStones(at, 5, 4.4f);
            SoundEngine.PlaySound(SoundID.Dig with { Pitch = -0.4f, Volume = 0.7f }, at);
        }

        // Вырвался: пинцер щёлкает по пустому месту, игрока выбрасывает, король отшатывается
        private void OnGripEscape()
        {
            Vector2 bite = GripBitePoint();
            HitStop(3);
            _clawShake = ClawShakeTicks;
            ScreenPunch(3f, 10, new Vector2(-NPC.spriteDirection, -0.3f));
            SoAParticles.SpawnGlint(bite, Color.White, 140f, 9);
            SoAImpactFx.Burst(bite, 180f, ChitinCore, ChitinRim, 9);
            // Разрыв: штрихи веером от точки, где был игрок
            for (int i = 0; i < 12; i++)
            {
                Vector2 v = Main.rand.NextVector2Unit() * Main.rand.NextFloat(4f, 8f);
                SoAParticles.SpawnStreak(bite, v, Color.Lerp(ChitinCore, Color.White, 0.4f), 2f, gravity: 0.05f, life: Main.rand.Next(10, 16), lengthPerSpeed: 2.6f);
            }
            Color pale = Color.Lerp(DustTone(NPC.Bottom), Color.White, 0.35f);
            for (int i = 0; i < 6; i++)
                SoAParticles.SpawnCloud(bite + Main.rand.NextVector2Circular(10f, 10f), Main.rand.NextVector2Unit() * 1.4f, pale, 2, 0.6f, 22, drag: 0.92f);
            ShockBody(new Vector2(-NPC.spriteDirection * 5f, 0f), 1.6f);
            SoundEngine.PlaySound(CrabSounds.GripEscape, bite);
            ScheduleFx(8, () => SoundEngine.PlaySound(CrabSounds.KingClawSnap with { Pitch = 0.1f, Volume = 0.5f }, GripBitePoint()));
            ScheduleFx(14, () => SoundEngine.PlaySound(CrabSounds.KingBark with { Pitch = 0.15f, Volume = 0.6f }, NPC.Center));
        }

        #endregion
    }
}
