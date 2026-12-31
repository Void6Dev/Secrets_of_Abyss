using System.Collections.Generic;
using System.IO;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.DataStructures;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics.Particles;
using SoADev.Content.Items.Armor;
using SoADev.Content.NPCs.Bosses.KingCrab;
using SoADev.Content.Projectiles;

namespace SoADev.Common.Players
{
    // Хитиновый комплект: пока игрока не бьют, панцирь нарастает (GrowTicks). Наросший ослабляет
    // следующий удар на HitReduction, трескается и разлетается осколками во врагов (ChitinShard).
    // Считаются только удары от HitThreshold урона (уже после защиты): мелочь панцирь не ломает
    // и росту не мешает. Сильный удар по недоросшему панцирю начинает рост заново.
    //
    // Готовность видно по самой броне, без текста: треснувшая без шипов → зарастает → целая с шипами.
    // Это три листа шлема и нагрудника, FrameEffects подменяет надетый лист, поэтому краска на них работает.
    // Переходы между листами играет накладка с шейдером (ChitinShellFx).
    //
    // Сеть: удары приходят всем клиентам (OnHurt), надетая броня тоже, так что рост каждый считает сам.
    // Урон, осколки и сам разлом решает только игрок: остальным приходит уже ослабленный удар, порог
    // по нему не проверить, поэтому о разломе говорит пакет ChitinBreak.
    public class ChitinSetPlayer : ModPlayer
    {
        public const int GrowTicks = 600;
        public const float HitReduction = 0.4f;

        private const int ClassicThreshold = 30;       // на Классике бьют слабее: снаряды боссов снимают 30–45
        private const int ExpertThreshold = 50;        // Эксперт и Мастер

        private const int ShardCount = 6;
        private const int ShardDamage = 20;
        private const float ShardKnockback = 3f;
        private const float ShardSpeed = 11f;
        private const float ShardSpread = 0.12f;       // разброс вокруг направления на врага, радианы
        private const float TargetRange = 420f;

        private const int BreakTicks = 34;             // куски отваливаются
        private const int DyedBreakDelay = 6;          // крашеная броня лопается по строкам сверху вниз, а не кусками
        private const float DyedBreakSpeed = 1.8f;     // арт-пикселей за тик
        private const int MoltTicks = 46;              // полоса нового панциря проходит от ног к рогам, к смене листа
        private const float MoltFrom = 32f;            // строки кадра (арт-пиксели): из-под ног
        private const float MoltTo = -6f;              // и за рога
        private const float HalfwayStrength = 0.45f;   // на полпути роста кромка скромнее, чем у готового

        private const string CrackedSuffix = "_Cracked";
        private const string HealingSuffix = "_Healing";

        private static readonly Color ShellColor = new(214, 35, 31);
        private static readonly Color RimColor = new(243, 215, 160);
        private static readonly Color GlintColor = new(255, 215, 160, 0);

        private int _growth;
        private bool _absorbed;                    // этот удар принял панцирь: решено в ModifyHurt, сыграет в OnHurt
        private int _breakAge = BreakTicks;
        private int _fxSeed;

        private readonly Dictionary<Texture2D, Texture2D> _sheets = new();

        public static int HitThreshold => Main.expertMode ? ExpertThreshold : ClassicThreshold;

        public bool Worn;      // комплект надет; сбрасывается каждый тик

        private bool Ready => Worn && _growth >= GrowTicks;

        #region Листы брони

        // Зовёт предмет из Load: рядом с обычным листом (он же целый панцирь) лежат _Cracked и _Healing
        public static void LoadStages(Mod mod, ModItem item, EquipType type)
        {
            if (Main.dedServ)
                return;
            foreach (string suffix in new[] { CrackedSuffix, HealingSuffix })
                EquipLoader.AddEquipTexture(mod, $"{item.Texture}_{type}{suffix}", type, name: item.Name + suffix);
        }

        public static IEnumerable<int> StageSlots(Mod mod, string item, EquipType type)
        {
            yield return EquipLoader.GetEquipSlot(mod, item, type);
            yield return EquipLoader.GetEquipSlot(mod, item + CrackedSuffix, type);
            yield return EquipLoader.GetEquipSlot(mod, item + HealingSuffix, type);
        }

        // Подмена только если лист и правда надет: косметика поверх брони остаётся как есть
        public override void FrameEffects()
        {
            if (!Worn || Ready)
                return;
            string suffix = _growth < GrowTicks / 2 ? CrackedSuffix : HealingSuffix;
            if (Player.head == EquipLoader.GetEquipSlot(Mod, nameof(ChitinHelmet), EquipType.Head))
                Player.head = EquipLoader.GetEquipSlot(Mod, nameof(ChitinHelmet) + suffix, EquipType.Head);
            if (Player.body == EquipLoader.GetEquipSlot(Mod, nameof(ChitinBreastplate), EquipType.Body))
                Player.body = EquipLoader.GetEquipSlot(Mod, nameof(ChitinBreastplate) + suffix, EquipType.Body);
        }

        #endregion

        #region Рост и удар

        public override void ResetEffects() => Worn = false;

        public override void UpdateDead() => Reset();

        private void Reset()
        {
            _growth = 0;
            _breakAge = BreakTicks;
        }

        public override void PostUpdateEquips()
        {
            if (!Worn)
            {
                Reset();
                return;
            }
            if (_breakAge < BreakTicks)
                _breakAge++;
            if (_growth >= GrowTicks)
                return;

            _growth++;
            if (_growth == GrowTicks / 2 - MoltTicks || _growth == GrowTicks - MoltTicks)
                _fxSeed = Main.rand.Next(1000);
            if (_growth == GrowTicks / 2) // треснувший слинял до полузажившего
                SoundEngine.PlaySound(CrabSounds.KingHit with { Pitch = 0.7f, Volume = 0.2f }, Player.Center);
            if (_growth == GrowTicks && !Main.dedServ)
                GrownFx();
        }

        public override void ModifyHurt(ref Player.HurtModifiers modifiers)
        {
            _absorbed = false;
            if (Ready)
                modifiers.ModifyHurtInfo += Absorb;
        }

        // Сколько урона дойдёт после защиты, известно только здесь
        private void Absorb(ref Player.HurtInfo info)
        {
            if (info.Damage < HitThreshold)
                return;
            info.Damage = (int)(info.Damage * (1f - HitReduction));
            _absorbed = true;
        }

        public override void OnHurt(Player.HurtInfo info)
        {
            if (_absorbed)
            {
                _absorbed = false;
                if (Player.whoAmI != Main.myPlayer)
                    return;     // PvP считает удар у всех; о разломе скажет пакет хозяина
                Break();
                ThrowShards();
                if (Main.netMode == NetmodeID.MultiplayerClient)
                    SendBreak(-1, Main.myPlayer);
            }
            else if (info.Damage >= HitThreshold)
                _growth = 0;
        }

        private void Break()
        {
            _growth = 0;
            _breakAge = 0;
            _fxSeed = Main.rand.Next(1000);
            if (!Main.dedServ)
                BreakFx();
        }

        private void SendBreak(int toWho, int fromWho)
        {
            ModPacket packet = Mod.GetPacket();
            packet.Write((byte)SoAPacketType.ChitinBreak);
            packet.Write((byte)Player.whoAmI);
            packet.Send(toWho, fromWho);
        }

        public static void ReceiveBreak(BinaryReader reader, int sender)
        {
            int playerIndex = reader.ReadByte();

            // Сервер не верит клиенту на слово, чей это панцирь
            if (Main.netMode == NetmodeID.Server)
                playerIndex = sender;

            // Клиент ещё входит: игрок может быть не подготовлен
            if (!Main.player[playerIndex].TryGetModPlayer(out ChitinSetPlayer player))
                return;
            player.Break();
            if (Main.netMode == NetmodeID.Server)
                player.SendBreak(-1, playerIndex);
        }

        // Осколки делятся между видимыми врагами рядом; никого нет — разлетаются кругом
        private void ThrowShards()
        {
            var targets = new List<NPC>();
            foreach (NPC npc in Main.ActiveNPCs)
            {
                if (npc.CanBeChasedBy() && npc.Distance(Player.Center) < TargetRange
                    && Collision.CanHitLine(Player.position, Player.width, Player.height, npc.position, npc.width, npc.height))
                    targets.Add(npc);
            }
            targets.Sort((a, b) => a.DistanceSQ(Player.Center).CompareTo(b.DistanceSQ(Player.Center)));

            int damage = (int)Player.GetTotalDamage(DamageClass.Generic).ApplyTo(ShardDamage);
            for (int i = 0; i < ShardCount; i++)
            {
                Vector2 direction = targets.Count > 0
                    ? Player.DirectionTo(targets[i % targets.Count].Center).RotatedByRandom(ShardSpread)
                    : (MathHelper.TwoPi * (i + 0.5f) / ShardCount).ToRotationVector2();
                if (direction == Vector2.Zero)
                    direction = -Vector2.UnitY;
                Projectile.NewProjectile(Player.GetSource_FromThis("ChitinSet"), Player.Center,
                    direction * ShardSpeed * Main.rand.NextFloat(0.85f, 1.1f), ModContent.ProjectileType<ChitinShard>(),
                    damage, ShardKnockback, Player.whoAmI, i % ChitinShard.Variants);
            }
        }

        #endregion

        #region Вид

        // Что играет накладка; null — панцирь в покое
        public ShellFx? ShellFx
        {
            get
            {
                if (!Worn)
                    return null;
                if (_breakAge < BreakTicks)
                    return new ShellFx(true, _breakAge, (_breakAge - DyedBreakDelay) * DyedBreakSpeed, 1f, _fxSeed);

                bool halfway = _growth < GrowTicks / 2;
                int left = (halfway ? GrowTicks / 2 : GrowTicks) - _growth;
                if (left <= 0 || left > MoltTicks)
                    return null;
                float split = MathHelper.Lerp(MoltTo, MoltFrom, left / (float)MoltTicks);
                return new ShellFx(false, 0f, split, halfway ? HalfwayStrength : 1f, _fxSeed);
            }
        }

        public override void TransformDrawData(ref PlayerDrawSet drawInfo)
        {
            if (drawInfo.shadow != 0f || drawInfo.headOnlyRender || ShellFx is not ShellFx fx)
                return;

            // Разлом режется из целого листа, рост — из того, который вот-вот наденется
            string worn = _growth < GrowTicks / 2 ? CrackedSuffix : HealingSuffix;
            string over = !fx.Break && _growth < GrowTicks / 2 ? HealingSuffix : "";
            _sheets.Clear();
            AddSheet(nameof(ChitinHelmet), EquipType.Head, worn, over);
            AddSheet(nameof(ChitinBreastplate), EquipType.Body, worn, over);
            AddSheet(nameof(ChitinGreaves), EquipType.Legs, "", "");
            ChitinShellFx.Cover(drawInfo.DrawDataCache, fx, _sheets);
        }

        private void AddSheet(string item, EquipType type, string worn, string over)
            => _sheets[Sheet(type, EquipLoader.GetEquipSlot(Mod, item + worn, type))]
                = Sheet(type, EquipLoader.GetEquipSlot(Mod, item + over, type));

        private static Texture2D Sheet(EquipType type, int slot) => (type switch
        {
            EquipType.Head => TextureAssets.ArmorHead[slot],
            EquipType.Body => TextureAssets.ArmorBodyComposite[slot],
            _ => TextureAssets.ArmorLeg[slot]
        }).Value;

        private Vector2 Shoulder => Player.MountedCenter + new Vector2(-Player.direction * 9f, -8f * Player.gravDir);

        private void GrownFx()
        {
            SoundEngine.PlaySound(CrabSounds.KingHit with { Pitch = 0.5f, Volume = 0.3f }, Player.Center);
            SoAParticles.SpawnGlint(Shoulder, GlintColor, 18f, 14);
        }

        private void BreakFx()
        {
            SoundEngine.PlaySound(CrabSounds.ShellCrack with { Pitch = -0.2f, Volume = 0.8f }, Player.Center);
            for (int i = 0; i < 12; i++)
            {
                Vector2 velocity = Main.rand.NextVector2Circular(4f, 3f) - new Vector2(0f, 2f * Player.gravDir);
                SoAParticles.SpawnShard(Player.Center + Main.rand.NextVector2Circular(10f, 16f), velocity,
                    i % 3 == 0 ? RimColor : ShellColor, Main.rand.NextFloat(3f, 6f), Main.rand.Next(35, 60));
            }
        }

        #endregion
    }
}
