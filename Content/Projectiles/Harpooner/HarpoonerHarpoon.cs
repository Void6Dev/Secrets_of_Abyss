using System;
using System.IO;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Common.Players;
using SoADev.Content.NPCs.Enemies;

namespace SoADev.Content.Projectiles.Harpooner
{
    // Гарпун утонувшего гарпунщика на верёвке. ai0 — стадия, ai1 — гарпунщик, ai2 — зацепленный игрок.
    //   Полёт: по прямой, ранит. Ушёл дальше MaxRope — сматывается обратно.
    //   Воткнулся в тайл — гарпунщик подтягивается к нему (DrownedHarpooner.Reel).
    //   Попал в игрока — цепляет: игрок едет к гарпунщику (HarpoonHookPlayer), гарпун висит на нём.
    //   Возврат: летит обратно к дулу, долетел — ружьё снова заряжено.
    // Сеть. Попадание в игрока видит только клиент этого игрока (OnHitPlayer): он сам сразу цепляется
    // и шлёт серверу HarpoonHook; рывок, которым вырвался, — HarpoonBreak. Остальное решает сервер.
    // Показ — HarpoonerHarpoon.Visuals.cs: верёвка-верлет, шлейф, дрожь в стене, брызги с верёвки
    public partial class HarpoonerHarpoon : ModProjectile
    {
        public const string TexturePath = "SoADev/Content/Projectiles/Harpooner/HarpoonerHarpoon";
        public override string Texture => TexturePath;

        public const int StateFly = 0;
        public const int StateStuck = 1;
        public const int StateHooked = 2;
        public const int StateReturn = 3;

        private const float MaxRope = 440f;
        private const float ReturnSpeed = 16f;
        private const float TailOffset = 22f;   // от центра до кольца на хвосте, px

        private int State
        {
            get => (int)Projectile.ai[0];
            set => Projectile.ai[0] = value;
        }

        private ref float Age => ref Projectile.localAI[0];

        public override void SetDefaults()
        {
            Projectile.width = 14;
            Projectile.height = 14;
            Projectile.hostile = true;
            Projectile.friendly = false;
            Projectile.tileCollide = true;
            Projectile.ignoreWater = true;   // скорость в воде задаём сами
            Projectile.penetrate = -1;
            Projectile.timeLeft = 600;
            Projectile.aiStyle = -1;
            // Своя неуязвимость: после крючка тычок ружьём (касание NPC) всё равно попадает
            CooldownSlot = ImmunityCooldownID.WrongBugNet;
        }

        private DrownedHarpooner Owner
        {
            get
            {
                NPC npc = Main.npc[(int)Projectile.ai[1]];
                return npc.active && npc.ModNPC is DrownedHarpooner h ? h : null;
            }
        }

        private Vector2 Tail => Projectile.Center - DrawnRotation.ToRotationVector2() * TailOffset;

        public override bool CanHitPlayer(Player target) => State == StateFly
            && target.GetModPlayer<HarpoonHookPlayer>().CanBeHooked;

        public override void AI()
        {
            DrownedHarpooner owner = Owner;
            if (owner == null)
            {
                Projectile.Kill();
                return;
            }

            Age++;
            Projectile.timeLeft = 2;
            Vector2 hand = owner.MuzzleWorld();

            switch (State)
            {
                case StateFly:
                    Projectile.tileCollide = true;
                    Projectile.rotation = Projectile.velocity.ToRotation();
                    // В воде гарпун летит медленнее (ignoreWater — сами решаем насколько, и Projectile.wet игра с ним не ставит)
                    bool wet = Collision.WetCollision(Projectile.position, Projectile.width, Projectile.height);
                    if (wet && Projectile.localAI[1] == 0f)
                    {
                        Projectile.localAI[1] = 1f;
                        Projectile.velocity *= 0.75f;
                    }
                    if (Main.netMode != NetmodeID.Server && wet && Main.rand.NextBool(2))
                    {
                        Dust bubble = Dust.NewDustPerfect(Tail, DustID.BreatheBubble, -Projectile.velocity * 0.05f);
                        bubble.scale = 0.8f;
                    }
                    if (Main.netMode != NetmodeID.MultiplayerClient && Vector2.Distance(hand, Projectile.Center) > MaxRope)
                        StartReturn(Projectile);
                    break;

                case StateStuck:
                    Projectile.tileCollide = false;
                    Projectile.velocity = Vector2.Zero;
                    // Хозяина отвлекли (оглушили) — гарпун выдёргивается обратно
                    if (Main.netMode != NetmodeID.MultiplayerClient && owner.State != DrownedHarpooner.HState.Reel && Age > 10)
                        StartReturn(Projectile);
                    break;

                case StateHooked:
                    Projectile.tileCollide = false;
                    Player victim = Main.player[(int)Projectile.ai[2]];
                    if (!victim.active || victim.dead)
                    {
                        if (Main.netMode != NetmodeID.MultiplayerClient)
                            StartReturn(Projectile);
                        break;
                    }
                    // Висит в игроке, хвостом к гарпунщику
                    Vector2 toOwner = hand - victim.Center;
                    Projectile.rotation = (-toOwner).ToRotation();
                    Projectile.Center = victim.Center - toOwner.SafeNormalize(Vector2.Zero) * 4f;
                    Projectile.velocity = Vector2.Zero;
                    break;

                case StateReturn:
                    Projectile.tileCollide = false;
                    Vector2 back = hand - Projectile.Center;
                    float dist = back.Length();
                    float speed = Math.Min(ReturnSpeed, 4f + Age * 0.8f);
                    Projectile.velocity = back / Math.Max(dist, 1f) * Math.Min(speed, dist);
                    Projectile.rotation = (-back).ToRotation();
                    if (Main.netMode != NetmodeID.MultiplayerClient && dist < 20f)
                    {
                        owner.Rearm();
                        Projectile.Kill();
                    }
                    break;
            }

            if (Main.netMode != NetmodeID.Server)
                UpdateVisuals(owner, hand);
        }

        public static void StartReturn(Projectile p)
        {
            p.ai[0] = StateReturn;
            p.localAI[0] = 0f;
            p.tileCollide = false;
            p.netUpdate = true;
        }

        public override bool OnTileCollide(Vector2 oldVelocity)
        {
            if (State != StateFly)
                return false;

            // Воткнулся: остриё в тайле, хвост наружу
            Projectile.position += oldVelocity * 0.5f;
            Projectile.velocity = Vector2.Zero;
            Projectile.rotation = oldVelocity.ToRotation();
            State = StateStuck;
            Age = 0f;
            if (Main.netMode != NetmodeID.Server)
            {
                SoundEngine.PlaySound(SoundID.Dig with { Pitch = 0.2f }, Projectile.Center);
                Collision.HitTiles(Projectile.Center + oldVelocity * 0.5f, oldVelocity, 8, 8);
            }
            if (Main.netMode != NetmodeID.MultiplayerClient)
            {
                Projectile.netUpdate = true;
                Owner?.OnHarpoonStuck();
            }
            return false;
        }

        // Только клиент задетого игрока: цепляемся сразу, сервер узнаёт пакетом
        public override void OnHitPlayer(Player target, Player.HurtInfo info)
        {
            if (target.whoAmI != Main.myPlayer || State != StateFly)
                return;
            HookLocal(target);
            if (Main.netMode == NetmodeID.MultiplayerClient)
            {
                ModPacket packet = ModContent.GetInstance<SoADev>().GetPacket();
                packet.Write((byte)SoAPacketType.HarpoonHook);
                packet.Write((short)Projectile.identity);
                packet.Send();
            }
            else
            {
                ApplyHook(Projectile, target.whoAmI);
            }
        }

        private void HookLocal(Player target)
        {
            Vector2 along = Projectile.velocity.SafeNormalize(Vector2.UnitX);
            Projectile.ai[0] = StateHooked;
            Projectile.ai[2] = target.whoAmI;
            Projectile.velocity = Vector2.Zero;
            target.GetModPlayer<HarpoonHookPlayer>().Hook(Projectile.whoAmI);
            SoundEngine.PlaySound(SoundID.NPCHit1 with { Pitch = -0.3f }, target.Center);
            for (int i = 0; i < 6; i++)
                Dust.NewDust(target.position, target.width, target.height, DustID.Blood, 0f, -1f);
            // Крючок вошёл — экран дёргает по ходу гарпуна
            ScreenShake.Punch(target.Center, along, 3.5f, 7f, 14);
        }

        // Сервер (или одиночная игра): игрок на крючке
        private static void ApplyHook(Projectile p, int player)
        {
            if ((int)p.ai[0] is not (StateFly or StateHooked))
                return;
            p.ai[0] = StateHooked;
            p.ai[2] = player;
            p.velocity = Vector2.Zero;
            p.netUpdate = true;
            if (Main.npc[(int)p.ai[1]].ModNPC is DrownedHarpooner h)
                h.OnHarpoonHooked(player);
        }

        // Сервер (или одиночная игра): игрок вырвался рывком
        private static void ApplyBreak(Projectile p, int player)
        {
            if ((int)p.ai[0] != StateHooked || (int)p.ai[2] != player)
                return;
            StartReturn(p);
            if (Main.npc[(int)p.ai[1]].ModNPC is DrownedHarpooner h)
                h.OnHarpoonYanked();
        }

        // Клиент: вырвался рывком
        public static void BreakLocal(Projectile p, Player player)
        {
            SoundEngine.PlaySound(SoundID.Item10 with { Pitch = 0.4f, Volume = 0.7f }, player.Center);
            if (Main.netMode == NetmodeID.MultiplayerClient)
            {
                StartReturn(p);
                ModPacket packet = ModContent.GetInstance<SoADev>().GetPacket();
                packet.Write((byte)SoAPacketType.HarpoonBreak);
                packet.Write((short)p.identity);
                packet.Send();
            }
            else
            {
                ApplyBreak(p, player.whoAmI);
            }
        }

        public static void ReceivePacket(SoAPacketType type, BinaryReader reader, int whoAmI)
        {
            int identity = reader.ReadInt16();
            if (Main.netMode != NetmodeID.Server)
                return;
            int index = Projectile.GetByUUID(Main.myPlayer, identity);
            if (index < 0 || !Main.projectile[index].active || Main.projectile[index].type != ModContent.ProjectileType<HarpoonerHarpoon>())
                return;
            if (type == SoAPacketType.HarpoonHook)
                ApplyHook(Main.projectile[index], whoAmI);
            else
                ApplyBreak(Main.projectile[index], whoAmI);
        }
    }
}
