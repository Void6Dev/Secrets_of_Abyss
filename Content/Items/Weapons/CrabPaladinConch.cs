using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;
using ReLogic.Content;
using Terraria.GameContent;
using SoADev.Common.Graphics;
using SoADev.Common.Players;
using SoADev.Common.Utils;
using SoADev.Common.Weapons;
using SoADev.Content.Buffs;
using SoADev.Content.Projectiles;

namespace SoADev.Content.Items.Weapons
{
    // Раковина краба-паладина: дроп Короля-краба (1 из 3 вместе с Регалией и посохом краба-мага).
    // Призывает краба-паладина (CrabPaladinMinion), он вылезает из песка у ног игрока.
    // При использовании герой подносит раковину ко рту и трубит в неё: ванильный спрайт в руке
    // скрыт, раковину рисует CrabPaladinConchLayer, руки ставит UseItemFrame. Новый паладин
    // выскакивает из песка точно на ноте рога.
    // ПКМ — «Боевой рог»: долгий гудок, все паладины уходят в песок и по очереди выскакивают
    // под врагом у курсора ударом снизу. Перезарядка — CrabPaladinPlayer
    public class CrabPaladinConch : ModItem
    {
        // Звук рога. Пока файла нет — ванильная заглушка (см. BlowSound)
        private const string BlowSoundPath = "SoADev/Assets/Sounds/Weapons/ConchBlow";

        public override void SetStaticDefaults()
        {
            ItemID.Sets.GamepadWholeScreenUseRange[Type] = true;
            ItemID.Sets.LockOnIgnoresCollision[Type] = true;
            // В мерцании становится Поющей раковиной (магия) и обратно
            ItemID.Sets.ShimmerTransformToItem[Type] = ModContent.ItemType<SingingConch>();
        }

        public override void SetDefaults()
        {
            Item.damage = 20;
            Item.DamageType = DamageClass.Summon;
            Item.mana = 10;
            Item.knockBack = 4f;
            Item.width = 32;
            Item.height = 32;
            Item.useTime = Item.useAnimation = SummonUseTicks;   // поднести, протрубить, опустить
            Item.useStyle = ItemUseStyleID.HoldUp;
            Item.noUseGraphic = true;
            Item.noMelee = true;
            Item.value = Item.sellPrice(gold: 1, silver: 50);
            Item.rare = ItemRarityID.Green;
            Item.UseSound = null;                     // звук — в начале дутья, а не в момент взмаха
            Item.buffType = ModContent.BuffType<CrabPaladinBuff>();
            Item.shoot = ModContent.ProjectileType<CrabPaladinMinion>();
        }

        private const int SummonUseTicks = 40;
        protected const int HornUseTicks = 70;          // боевой рог: вдох и долгий гудок
        private const float HornTargetRange = 320f;     // от курсора: враг, на которого послать строй

        private static SoundStyle? _blowSound;
        public static SoundStyle BlowSound => _blowSound ??= ModContent.HasAsset(BlowSoundPath)
            ? new SoundStyle(BlowSoundPath) { PitchVariance = 0.08f, MaxInstances = 2 }
            : SoundID.Item44 with { Pitch = -0.3f };

        // Боевая волна Поющей раковины — плотнее и тяжелее сигнального гудка
        private const string RoarSoundPath = "SoADev/Assets/Sounds/Weapons/ConchRoar";
        private static SoundStyle? _roarSound;
        public static SoundStyle RoarSound => _roarSound ??= new SoundStyle(RoarSoundPath) { PitchVariance = 0.08f, MaxInstances = 3 };

        // Рог (ElevenLabs, horn_el1 дубль A): полный — сильный заряд и «Боевой рог»,
        // слабый — тот же рог тише, короче, без низа и верха, для ступени 1
        public static readonly SoundStyle HornFullSound = new("SoADev/Assets/Sounds/Weapons/HornFull") { PitchVariance = 0.05f, MaxInstances = 2 };
        public static readonly SoundStyle HornWeakSound = new("SoADev/Assets/Sounds/Weapons/HornWeak") { PitchVariance = 0.06f, MaxInstances = 2 };

        // Раковина на курсоре (слот 58) считается оружием в руке, а ПКМ в мире её выбрасывает —
        // тот же клик не должен трубить в рог
        public override bool AltFunctionUse(Player player) => player.selectedItem != 58;

        // ПКМ — только когда есть кого вести и рог готов
        public override bool CanUseItem(Player player)
        {
            // altFunctionUse по сети не ходит, а зажатая ПКМ ходит: у остальных рог узнаём по ней
            if (player.whoAmI != Main.myPlayer && player.controlUseTile)
                player.altFunctionUse = 2;
            bool horn = player.altFunctionUse == 2;
            Item.useTime = Item.useAnimation = horn ? HornUseTicks : SummonUseTicks;
            FaceCursor(player);
            if (horn)
                return player.GetModPlayer<CrabPaladinPlayer>().HornReady
                    && player.ownedProjectileCounts[ModContent.ProjectileType<CrabPaladinMinion>()] > 0;
            return true;
        }

        // Превращение в мерцании (обе раковины): вспышка — один раз на новый предмет
        private bool _shimmerFlash;

        public override void Update(ref float gravity, ref float maxFallSpeed) => CrabPaladinConchFx.ShimmerUpdate(Item, ref _shimmerFlash);

        // Трубит в сторону курсора: туда и уходит строй (и звуковая волна)
        protected static void FaceCursor(Player player)
        {
            if (player.whoAmI == Main.myPlayer)
                player.ChangeDir(Main.MouseWorld.X >= player.Center.X ? 1 : -1);
        }

        public override void ModifyManaCost(Player player, ref float reduce, ref float mult)
        {
            if (player.altFunctionUse == 2)
                mult = 0f;
        }

        // Через сколько тиков после начала использования раковина у рта и звучит рог
        protected static int BlowDelay(Player player) => RaiseTicks(player);

        public override bool Shoot(Player player, EntitySource_ItemUse_WithAmmo source, Vector2 position, Vector2 velocity, int type, int damage, float knockback)
        {
            // Боевой рог: приказ уходит на ноте (UseStyle), а не в миг нажатия
            if (player.altFunctionUse == 2)
                return false;

            player.AddBuff(Item.buffType, 2);
            // Паладин рождается под песком и вылезает у ног игрока на ноте рога, а не падает с курсора
            Projectile minion = Projectile.NewProjectileDirect(source, player.Center, Vector2.Zero, type, damage, knockback,
                player.whoAmI, CrabPaladinMinion.SpawnAi, BlowDelay(player));
            minion.originalDamage = Item.damage;
            return false;
        }

        // «Боевой рог»: враг у курсора — строй идёт на него под песком. Нет врага — гудок впустую,
        // без перезарядки
        private static void SoundHorn(Player player)
        {
            NPC target = null;
            float best = HornTargetRange;
            foreach (NPC npc in Main.ActiveNPCs)
            {
                if (!npc.CanBeChasedBy())
                    continue;
                float d = npc.Distance(Main.MouseWorld);
                if (d < best)
                {
                    best = d;
                    target = npc;
                }
            }
            if (target == null)
                return;

            player.MinionAttackTargetNPC = target.whoAmI;
            player.GetModPlayer<CrabPaladinPlayer>().StartHornCooldown();
            int type = ModContent.ProjectileType<CrabPaladinMinion>();
            int count = player.ownedProjectileCounts[type];
            int order = 0;
            foreach (Projectile p in Main.ActiveProjectiles)
            {
                if (p.type == type && p.owner == player.whoAmI && p.ModProjectile is CrabPaladinMinion paladin)
                {
                    paladin.Charge(target, order, order == count - 1);
                    order++;
                }
            }
        }

        // ---------- ДУТЬЁ ----------

        // Подъём и опускание — доля использования, но не короче стольких тиков: за 3–4 тика
        // поворот раковины и рук читается рывком
        private const float RaiseShare = 0.18f;
        private const float LowerShare = 0.15f;
        private const int MinRaiseTicks = 7;
        private const int MinLowerTicks = 10;

        public static int RaiseTicks(Player player) => WeaponPose.PhaseTicks(player.itemAnimationMax, RaiseShare, MinRaiseTicks);
        private static int LowerTicks(Player player) => WeaponPose.PhaseTicks(player.itemAnimationMax, LowerShare, MinLowerTicks);

        private static int Elapsed(Player player) => player.itemAnimationMax - player.itemAnimation;

        // Насколько раковина у рта: 0 — у груди, 1 — у губ. Плавно с обоих концов
        public static float Lift(Player player)
        {
            int elapsed = Elapsed(player);
            int raise = RaiseTicks(player);
            if (elapsed < raise)
                return SoAEasing.SmoothStep(WeaponPose.Phase(elapsed, 0, raise));
            int lower = LowerTicks(player);
            if (player.itemAnimation < lower)
                return SoAEasing.SmoothStep(WeaponPose.Phase(player.itemAnimation, 0, lower));
            return 1f;
        }

        // Фаза дутья 0..1 (вне неё — 0)
        public static float Blow(Player player)
        {
            int elapsed = Elapsed(player);
            int raise = RaiseTicks(player);
            int blowTicks = player.itemAnimationMax - raise - LowerTicks(player);
            if (elapsed < raise || blowTicks <= 0 || elapsed - raise > blowTicks)
                return 0f;
            return (elapsed - raise) / (float)blowTicks;
        }


        public override void UseItemFrame(Player player)
        {
            float lift = Lift(player);
            // Поворот руки для взгляда вправо: 0 — вниз, вперёд-вверх — отрицательный. Передняя рука
            // держит раковину снизу за тело, задняя — у самого рта
            float front = -MathHelper.Lerp(0.3f, 1.95f, lift);
            float back = -MathHelper.Lerp(0.2f, 2.55f, lift);
            WeaponPose.Apply(player, ArmPose.Both(front, back, MathHelper.Lerp(0.5f, 0.75f, lift), 0.5f));
        }

        public override void UseStyle(Player player, Rectangle heldItemFrame)
        {
            float blow = Blow(player);
            bool horn = BigBlow(player);
            // Нажатие ПКМ живёт один тик, и ванилла не успевает его разослать: у остальных рог бы не начался
            if (horn && player.ItemAnimationJustStarted && player.whoAmI == Main.myPlayer && Main.netMode == NetmodeID.MultiplayerClient)
                NetMessage.SendData(MessageID.PlayerControls, number: player.whoAmI);
            bool blowStart = player.itemAnimation == player.itemAnimationMax - BlowDelay(player);
            if (blowStart && player.whoAmI == Main.myPlayer)
                OnBlowStart(player, horn);
            if (Main.dedServ)
                return;

            // Боевой рог: вдох, пока раковину подносят ко рту
            if (horn && player.itemAnimation == player.itemAnimationMax - 1)
            {
                BellAt(player, 1f, out Vector2 futureBell, out _);
                CrabPaladinConchFx.Inhale(player, futureBell, BlowDelay(player));
            }

            BellAt(player, Lift(player), out Vector2 bell, out Vector2 axis);
            if (blowStart)
                CrabPaladinConchFx.Blast(player, bell, axis, horn, SignalWave);
            else if (blow > 0f)
                CrabPaladinConchFx.Sustain(player, bell, axis, horn, blow, SignalWave);
        }

        // Большой гудок: вдох, тяжёлый удар и долгое дутьё. У раковины паладина — боевой рог (ПКМ),
        // у Поющей — заряженная волна
        protected virtual bool BigBlow(Player player) => player.altFunctionUse == 2;

        public static bool IsBigBlow(Player player) => player.HeldItem.ModItem is CrabPaladinConch conch && conch.BigBlow(player);

        // Сигнальная (не бьющая) волна: у рога призывателя она скромнее боевой Поющей раковины
        protected virtual bool SignalWave => true;

        // Наклон раковины у рта (до ступеней): положительный опускает раструб
        public virtual float LiftedDown(Player player) => CrabPaladinConchLayer.LiftedTilt;

        // Первый тик дутья, только у владельца: здесь рог отдаёт приказ (или Поющая раковина — волну)
        protected virtual void OnBlowStart(Player player, bool horn)
        {
            if (horn)
                SoundHorn(player);
        }

        // Раструб и ось звука в мире, когда раковина поднята на lift (0 — у груди, 1 — у губ)
        public static void BellAt(Player player, float lift, out Vector2 bell, out Vector2 axis)
        {
            CrabPaladinConchLayer.Placement(player, lift, out Vector2 mouth, out float rotation, out _);
            Vector2 toBell = CrabPaladinConchLayer.TipToBell(player.direction, player.gravDir).RotatedBy(rotation);
            axis = Vector2.Normalize(toBell);
            bell = player.MountedCenter + mouth + toBell;
        }

        // Раструб сейчас, если герой трубит в раковину
        public static bool TryGetBell(Player player, out Vector2 bell, out Vector2 axis)
        {
            if (player.active && !player.dead && player.itemAnimation > 0 && player.HeldItem.ModItem is CrabPaladinConch)
            {
                BellAt(player, Lift(player), out bell, out axis);
                return true;
            }
            bell = axis = Vector2.Zero;
            return false;
        }
    }

    // Раковина в руках при дутье: верхушка у рта, раструб смотрит вперёд и чуть вверх.
    // Иконка 54x60 в руке втрое больше головы, поэтому в руке — свой маленький спрайт
    // CrabPaladinConch_Held, как у когтей (LavaClaw_Held): горизонтальный, масштаб 1,
    // на сетке арт-пикселей героя, поворот плавный. Слой между головой и передней рукой — кисть поверх раковины
    public class CrabPaladinConchLayer : PlayerDrawLayer
    {

        // Точки спрайта 30x22, раковина смотрит вправо, раструб — вправо-вверх. Верхушка (сюда дуют) —
        // угол арт-пикселя на чётных координатах: точка поворота и привязки к сетке героя. И центр устья
        private static readonly Vector2 Tip = new(0f, 10f);
        private static readonly Vector2 Bell = new(23f, 7f);

        // Рот героя относительно центра хитбокса (смотрит вправо); центр хитбокса + это — чётная точка
        private static readonly Vector2 MouthOffset = new(4f, -9f);
        // У груди, пока раковину поднимают и опускают
        private static readonly Vector2 ChestOffset = new(4f, -1f);

        // Наклон раструба: у груди опущен, у губ чуть задран
        private const float TiltStep = MathHelper.Pi / 8f;
        public const float LiftedTilt = -TiltStep;
        private const float LowTilt = 2f * TiltStep;

        // Угол оси «верхушка → устье» в самом спрайте (раструб нарисован чуть вверх)
        public static float SpriteAxis => MathF.Atan2(Bell.Y - Tip.Y, Bell.X - Tip.X);

        // Спрайт в руке у каждой раковины свой: <текстура предмета>_Held, одинаковой разметки 30x22
        public static Texture2D HeldTexture(Item item) => ModContent.Request<Texture2D>(item.ModItem.Texture + "_Held").Value;

        // Вектор «верхушка → устье» без поворота, с учётом зеркала
        public static Vector2 TipToBell(int dir, float gravDir) => (Bell - Tip) * new Vector2(dir, gravDir);

        // Точка рта (верхушки раковины) относительно центра героя, поворот спрайта и зеркало
        public static void Placement(Player player, float lift, out Vector2 mouth, out float rotation, out SpriteEffects effects)
        {
            int dir = player.direction;

            Vector2 offset = Vector2.Lerp(ChestOffset, MouthOffset, lift);
            offset.X *= dir;
            offset.Y *= player.gravDir;
            mouth = offset;

            // Положительный наклон опускает раструб; зеркало при dir = -1 переворачивает знак.
            // Раструб для эффектов (BellAt) считается здесь же, поэтому он там, где нарисован
            float lifted = player.HeldItem.ModItem is CrabPaladinConch conch ? conch.LiftedDown(player) : LiftedTilt;
            float down = lifted + MathHelper.Lerp(LowTilt, 0f, lift);
            rotation = dir * down * player.gravDir;
            effects = dir == 1 ? SpriteEffects.None : SpriteEffects.FlipHorizontally;
            if (player.gravDir == -1f)
                effects |= SpriteEffects.FlipVertically;
        }

        // Раковина дрожит от напора: у боевого рога сильно и весь гудок, у призыва — в начале.
        // Шаг 2 px, как пиксели спрайта
        private static Vector2 Tremble(Player player)
        {
            SingingConchPlayer song = player.GetModPlayer<SingingConchPlayer>();
            if (song.Charging)
                return HoldTremble(song);

            float blow = CrabPaladinConch.Blow(player);
            if (blow <= 0f || blow > 0.92f)
                return Vector2.Zero;
            bool horn = CrabPaladinConch.IsBigBlow(player);
            if (!horn && blow > 0.3f)
                return Vector2.Zero;
            uint tick = Main.GameUpdateCount / 2;
            float x = (tick % 3) switch { 0 => -2f, 1 => 0f, _ => 2f };
            float y = tick % 2 == 0 ? -2f : 0f;
            if (horn && CrabPaladinConchFx.MidHorn(player, true, false))
                return blow < 0.4f ? new Vector2(x, y) : blow < 0.7f ? new Vector2(0f, y) : Vector2.Zero;
            if (horn)
                return blow < 0.6f ? new Vector2(x, y) : new Vector2(0f, y);
            return new Vector2(0f, y);
        }

        // Вдох у губ: раковина вздрагивает тем чаще, чем больше набрано воздуха; задыхаясь —
        // рывками вбок. Шаг 2 px
        private static Vector2 HoldTremble(SingingConchPlayer song)
        {
            uint tick = Main.GameUpdateCount;
            if (song.Suffocating)
            {
                uint jerk = tick / 4;
                float x = (jerk * 7 % 5) switch { 0 => -2f, 1 => 2f, _ => 0f };
                return new Vector2(x, jerk % 3 == 0 ? -2f : 0f);
            }
            int period = song.Stage switch { 0 => 0, 1 => 14, 2 => 8, _ => 4 };
            if (period == 0)
                return Vector2.Zero;
            return tick / (uint)(period / 2) % 2 == 0 ? new Vector2(0f, -2f) : Vector2.Zero;
        }

        public override Position GetDefaultPosition() => new BeforeParent(PlayerDrawLayers.ArmOverItem);

        public override bool GetDefaultVisibility(PlayerDrawSet drawInfo)
        {
            Player player = drawInfo.drawPlayer;
            return !player.dead && !player.frozen && player.itemAnimation > 0
                && player.HeldItem.ModItem is CrabPaladinConch;
        }

        protected override void Draw(ref PlayerDrawSet drawInfo)
        {
            Player player = drawInfo.drawPlayer;
            Texture2D tex = HeldTexture(player.HeldItem);
            Placement(player, CrabPaladinConch.Lift(player), out Vector2 mouth, out float rotation, out SpriteEffects effects);

            // drawInfo.Position учитывает послеобразы, маунта и сдвиг по ступенькам (gfxOffY)
            Vector2 world = drawInfo.Position + player.Size / 2f + mouth + Tremble(player);
            Vector2 screen = SoAVfx.OnPlayerGrid(world - Main.screenPosition, drawInfo.Position);

            Vector2 origin = Tip;
            if ((effects & SpriteEffects.FlipHorizontally) != 0)
                origin.X = tex.Width - origin.X;
            if ((effects & SpriteEffects.FlipVertically) != 0)
                origin.Y = tex.Height - origin.Y;
            Color light = Lighting.GetColor((world / 16f).ToPoint());
            if (drawInfo.shadow > 0f)
                light *= 1f - drawInfo.shadow;
            SoAVfx.AddPlayerDraw(ref drawInfo, tex, screen, light, rotation, origin, Vector2.One, effects);
        }
    }
    // Рог снова готов: над головой всплывает раковина и гаснет. В первые тики — белая вспышка
    // поверх неё (аддитивно), дальше плавно поднимается на 2 пикселя спрайта и тает
    public class CrabPaladinHornReadyLayer : PlayerDrawLayer
    {
        public override Position GetDefaultPosition() => new AfterParent(PlayerDrawLayers.Head);

        public override bool GetDefaultVisibility(PlayerDrawSet drawInfo)
            => drawInfo.shadow == 0f && !drawInfo.drawPlayer.dead
                && drawInfo.drawPlayer.GetModPlayer<CrabPaladinPlayer>().ReadyFlash > 0;

        protected override void Draw(ref PlayerDrawSet drawInfo)
        {
            Player player = drawInfo.drawPlayer;
            int left = player.GetModPlayer<CrabPaladinPlayer>().ReadyFlash;
            float age = CrabPaladinPlayer.ReadyFlashTicks - left;
            float alpha = Math.Min(1f, age / 4f) * Math.Min(1f, left / 14f);
            float rise = MathF.Floor(Math.Min(age / 10f, 1f) * 2f) * 2f;   // шагом 2 px

            Texture2D tex = player.HeldItem.ModItem is CrabPaladinConch
                ? CrabPaladinConchLayer.HeldTexture(player.HeldItem)
                : ModContent.Request<Texture2D>("SoADev/Content/Items/Weapons/CrabPaladinConch_Held").Value;
            Vector2 above = drawInfo.Position + new Vector2(player.width / 2f, -16f - rise);
            Vector2 screen = SoAVfx.OnPlayerGrid(above - Main.screenPosition, drawInfo.Position);
            SpriteEffects effects = player.direction == 1 ? SpriteEffects.None : SpriteEffects.FlipHorizontally;
            Vector2 origin = new(14f, 10f);   // почти центр 30x22, но чётный — пиксели на сетке героя
            // Значок, а не часть героя: с его поворотом не крутится
            drawInfo.DrawDataCache.Add(new DrawData(tex, screen, null, Color.White * alpha, 0f, origin, 1f, effects) { ignorePlayerRotation = true });
            float white = 1f - Math.Min(1f, age / 8f);
            if (white > 0f)
                drawInfo.DrawDataCache.Add(new DrawData(tex, screen, null, SoAVfx.Additive(Color.White) * white, 0f, origin, 1f, effects) { ignorePlayerRotation = true });
        }
    }
}
