using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Common.Systems.PocketRoom;
using SoADev.Content.NPCs.Bosses;

namespace SoADev.Common.Systems.CloakArena
{
    // Игрок в мешке скитальца: переносы внутрь и обратно, невесомость под пустотой, а внутри —
    // обычная тяжесть (арена стоит у верхнего края мира, там её почти нет).
    // Переносит себя каждый клиент сам, как при ванильных телепортах.
    public class CloakArenaPlayer : ModPlayer
    {
        private const int LostDelay = 50;           // босса нет, а игрок ещё внутри: столько ждём
        private const int OutCover = 34, OutHold = 12, OutReveal = 40;
        private const int HeldImmunity = 40;
        private const int DarkTicks = 5;            // за столько карта света собирается заново
        private const int RopeRefuse = 2;           // тиков игра не даёт взяться за верёвку: один она вычтет до проверки

        public Vector2 ReturnTo;                    // где накрыло: сюда же и вернёт

        private int _held;                          // тики: висит в пустоте, управление отнято
        private int _soft;                          // тики: упадёт без урона
        private int _dark;                          // тики: карта света после переноса ещё пуста
        private int _lost;
        private Vector2 _lastInside;

        private bool InsideRect => CloakArenaSystem.InRect(Player.Center);

        // Держать игрока в пустоте ещё ticks тиков
        public void Hold(int ticks) => _held = Math.Max(_held, ticks);

        // Мешок перевернули: падение к своду и обратно не ранит ещё ticks тиков
        public void LandSoftly(int ticks) => _soft = Math.Max(_soft, ticks);

        public void Enter(Vector2 center)
        {
            if (!InsideRect || ReturnTo == Vector2.Zero)    // уже внутри — вернуть надо туда, откуда взяли
                ReturnTo = Player.Center;
            Carry(center);
            _lastInside = Player.Center;
        }

        public void Leave()
        {
            if (ReturnTo == Vector2.Zero)
            {
                Player.Spawn(PlayerSpawnContext.RecallFromItem);
                return;
            }
            Leave(ReturnTo);
        }

        public void Leave(Vector2 center)
        {
            Carry(center);
            ReturnTo = Vector2.Zero;
        }

        // Без ванильных вспышки и затемнения: экран и так закрыт пустотой, а искры, питомцы и
        // миньоны переезжают вместе с игроком. Точка — ровно та, что просили: сдвинь на пиксель —
        // и вернувшийся утонет в полу, на котором стоял
        private void Carry(Vector2 center)
        {
            Vector2 shift = center - Player.Center;

            Player.RemoveAllGrapplingHooks();
            Player.StopVanityActions();
            Player.pulley = false;
            Player.Center = center;
            Player.velocity = Vector2.Zero;
            Player.fallStart = Player.fallStart2 = (int)(Player.position.Y / 16f);
            Player.oldPosition = Player.position;
            for (int i = 0; i < Player.shadowPos.Length; i++)
                Player.shadowPos[i] += shift;
            Player.ResetAdvancedShadows();

            foreach (Projectile proj in Main.ActiveProjectiles)
            {
                if (proj.owner != Player.whoAmI || !proj.minion && !Main.projPet[proj.type])
                    continue;
                proj.position += shift;
                for (int i = 0; i < proj.oldPos.Length; i++)
                    proj.oldPos[i] += shift;
                proj.netUpdate = true;
            }

            if (Player.whoAmI != Main.myPlayer)
                return;

            Rectangle seen = new((int)Main.screenPosition.X - 300, (int)Main.screenPosition.Y - 300, Main.screenWidth + 600, Main.screenHeight + 600);
            for (int i = 0; i < Main.maxDust; i++)
            {
                Dust dust = Main.dust[i];
                if (dust.active && seen.Contains(dust.position.ToPoint()))
                    dust.position += shift;
            }

            // Узор космоса стоит на сетке арт-пикселя, поэтому его сдвиг — чётный
            PocketSpace.WorldShift += new Vector2(MathF.Round(shift.X / 2f), MathF.Round(shift.Y / 2f)) * 2f;
            NPC.ResetNetOffsets();
            Lighting.Clear();
            _dark = DarkTicks;
            Main.screenPosition += shift;
            Main.screenLastPosition = Main.screenPosition;
            CameraFocusFx.Carry(shift);
            Main.instantBGTransitionCounter = 10;
            Main.mapTime = Math.Max(Main.mapTime, 5);
            Main.maxQ = true;
            Main.renderNow = true;
            if (Main.netMode == NetmodeID.MultiplayerClient)
                NetMessage.SendData(MessageID.PlayerControls, -1, -1, null, Player.whoAmI);
        }

        // --- Пустота держит ---

        public override void SetControls()
        {
            if (_held <= 0)
                return;
            Player.controlLeft = Player.controlRight = Player.controlUp = Player.controlDown = false;
            Player.controlJump = Player.controlHook = Player.controlMount = false;
            Player.controlUseItem = Player.controlUseTile = Player.controlThrow = false;
            Player.controlQuickHeal = Player.controlQuickMana = false;
        }

        public override void PostUpdateMiscEffects()
        {
            if (InsideRect && Player.gravity > 0f && Player.gravity < Player.defaultGravity && !Player.slowFall)
                Player.gravity = Player.defaultGravity;
        }

        public override void PreUpdateMovement()
        {
            if (_soft > 0)
            {
                _soft--;
                Player.fallStart = Player.fallStart2 = (int)(Player.position.Y / 16f);
            }
            if (_held <= 0)
                return;
            // висит и чуть покачивается, пока вокруг нет мира
            Player.velocity.Y -= Player.gravity * Player.gravDir;
            Player.velocity *= 0.86f;
            Player.velocity.Y += MathF.Sin(Main.GlobalTimeWrappedHourly * 2.4f) * 0.03f;
            Player.fallStart = Player.fallStart2 = (int)(Player.position.Y / 16f);
        }

        // Иначе перенесённый стоит в пустоте чёрным силуэтом, пока карта света не собралась
        public override void DrawEffects(PlayerDrawSet drawInfo, ref float r, ref float g, ref float b, ref float a, ref bool fullBright)
        {
            if (_dark > 0)
                fullBright = true;
        }

        public override void PreUpdate()
        {
            if (_dark > 0)
                _dark--;
            // Верёвки и цепи арены — только вид: в бою «вверх» и «вниз» жмут постоянно, и на них виснешь случайно
            if (InsideRect)
            {
                Player.pulley = false;
                Player.ropeCount = RopeRefuse;
            }
            if (_held <= 0)
                return;
            _held--;
            Lighting.AddLight(Player.Center, 0.85f, 0.85f, 1f);     // в космосе светло: игрока должно быть видно
            Player.immune = true;
            Player.immuneNoBlink = true;
            Player.immuneTime = Math.Max(Player.immuneTime, HeldImmunity);
        }

        // --- Внутри ---

        public override void PostUpdate()
        {
            if (Player.whoAmI != Main.myPlayer || Player.dead)
            {
                _lost = 0;
                return;
            }

            if (CloakArenaSystem.Inside(Player.Center))
                _lastInside = Player.Center;
            else if (InsideRect && _lastInside != Vector2.Zero && CloakArenaSystem.Inside(_lastInside))
            {
                // сквозь стенку мешка не выйти ни жезлом раздора, ни рывком
                Player.Center = _lastInside;
                Player.velocity = Vector2.Zero;
                Player.fallStart = Player.fallStart2 = (int)(Player.position.Y / 16f);
            }

            if (_lost == 0 && (!InsideRect || VoidWanderer.HoldsArena))
                return;
            LetOut();
        }

        // Босс пропал, пока игрок внутри: мешок сам выпускает его туда, откуда забрал
        private void LetOut()
        {
            _lost++;
            int t = _lost - LostDelay;
            if (t < 0)
            {
                if (VoidWanderer.HoldsArena || !InsideRect)
                    _lost = 0;
                return;
            }
            if (t <= OutCover + OutHold)
                Hold(2);
            if (t == OutCover)
                Leave();
            CloakArenaView.Cover(Player.Center, t / (float)OutCover, (t - OutCover - OutHold) / (float)OutReveal, inward: true, Vector4.Zero);
            if (t >= OutCover + OutHold + OutReveal)
                _lost = 0;
        }

        // Смерть внутри: метка на карте и точка возврата — снаружи, где игрока накрыло
        public override void UpdateDead()
        {
            _held = 0;
            if (InsideRect && ReturnTo != Vector2.Zero)
                Player.lastDeathPostion = ReturnTo;
        }

        public override void OnRespawn() => ReturnTo = Vector2.Zero;
    }
}
