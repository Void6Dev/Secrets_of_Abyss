using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Common.Graphics.Screen;
using SoADev.Common.Systems;
using SoADev.Common.UI;
using SoADev.Common.Utils;
using SoADev.Content.NPCs.Enemies;
using SoADev.Content.Projectiles;
using SoADev.Content.Projectiles.DrownedElderFight;

namespace SoADev.Content.NPCs.Bosses
{
    // Атаки старосты. Тики в константах — на них же держатся позы в .Visuals.cs
    public partial class DrownedElder
    {
        // Выход из озера
        private const int RiseBoilTicks = 150;      // вода кипит, три удара сваей снизу
        private const int RiseHopTicks = 44;
        private const float RiseHeight = 150f;
        private const float HideDepth = 110f;

        // Удар сваей
        private const int SlamWindup = 38;
        private const int SlamWindupFollow = 26;    // второй удар подряд: замах короче, но виден
        private const int SlamSwing = 6;
        private const int SlamRecover = 30;
        private const float SlamReach = 190f;
        private const int SlamDamage = 17;          // ваниль удваивает урон вражеских снарядов
        private const int SlamDamageExpert = 13;
        private const int WaveDamage = 12;
        private const int WaveDamageExpert = 9;

        // Прыжок
        private const int LeapCrouch = 32;
        private const int LeapAim = 18;             // до этого тика точка ещё следит за игроком
        private const int LeapTicks = 40;
        private const float LeapHeight = 170f;
        private const float LeapMax = 640f;
        private static readonly Vector2 LandZone = new(190f, 78f);   // высота — как у удара Smash

        // Невод
        private const int CastWindup = 48;
        private const int CastRecover = 34;
        private const float CastSpeedX = 8f;
        private const int CastDamage = 6;
        private const int ReelMaxTicks = 150;
        private const float ReelSlamRange = 130f;

        // Зов и швартовы
        private const int TollEvery = 34;
        private const int Tolls = 3;
        private const int CallTicks = TollEvery * Tolls + 20;
        private const int MooredWait = 150;         // столько ждёт первую верёвку
        private const int MooredMaxTicks = 780;
        private const int MooredWaveEvery = 105;
        private const int HaulerSiteMin = 6;
        private const int HaulerSiteMax = 46;
        private const int StaggerTicks = 200;

        // Нырок
        private const int DiveWaterTiles = 14;
        private const int DiveSiteTiles = 18;
        private const int DiveHopTicks = 26;
        private const int DiveTicks = 80;
        private const int DiveWarnTicks = 34;       // последние тики под водой: бурун на месте, зона видна

        private const int RoarTicks = 60;
        private const int RoarAt = 14;              // замах кончился, рёв

        private void UpdateRise()
        {
            Vector2 surface = _hop.From - new Vector2(0f, HideDepth);
            NPC.noGravity = NPC.noTileCollide = true;
            if (_hop.Ticks == 0)
                return;   // клиент ещё не получил дугу
            if (Timer <= RiseBoilTicks)
            {
                NPC.velocity = Vector2.Zero;
                NPC.Bottom = _hop.From;
                NPC.direction = _hop.To.X >= _hop.From.X ? 1 : -1;
                DrownedHauler.Boil(surface, Timer / RiseBoilTicks, 46f);
                if (Timer % 50 == 20)
                    TollEffects(surface, 0.7f);
                return;
            }

            float t = Timer - RiseBoilTicks;
            if (t == 1f)
                DrownedHauler.Breach(surface, 2.2f);
            _hop.Move(NPC, t);
            if (t < RiseHopTicks)
                return;
            Land();
            if (Server || _flying)
                Impact(NPC.Bottom, waves: false);
            if (Server)
                SetState(EState.Roar, 1f);
        }

        private void Land()
        {
            NPC.velocity = Vector2.Zero;
            NPC.Bottom = _hop.To;
            NPC.noGravity = NPC.noTileCollide = false;
        }

        // Param: 1 — первый рёв, с именем на экране: пока оно не ушло, староста стоит
        private void UpdateRoar()
        {
            NPC.velocity.X *= 0.8f;
            if (Timer == RoarAt)
                RoarEffects();
            int ticks = Param > 0f ? RoarAt + BossIntro.LengthTicks(IntroBrief) : RoarTicks;
            if (Server && Timer >= ticks)
                EndAttack(30);
        }

        // ---------- свая ----------

        // Param: 0 — первый удар, 1 — второй подряд
        private int WindupTicks => Param > 0f ? SlamWindupFollow : SlamWindup;

        private void UpdateSlam(Player target)
        {
            NPC.velocity.X *= 0.82f;
            if (Timer < WindupTicks - 8)
                FaceTarget(target);
            if (Timer == WindupTicks - 8)
                LockEffects();
            if (Timer == WindupTicks + 1)
                SwingEffects();

            if (Timer == WindupTicks + SlamSwing)
            {
                Vector2 head = new(NPC.Center.X + NPC.direction * SlamReach * 0.6f, NPC.Bottom.Y);
                Impact(head, waves: true);
                if (Server)
                    Smash(new Vector2(NPC.Center.X + NPC.direction * 84f, NPC.Bottom.Y - 36f), 190, 88);
            }

            if (!Server || Timer < WindupTicks + SlamSwing + SlamRecover)
                return;
            if (PhaseTwo && Param == 0f)
                SetState(EState.Slam, 1f);
            else
                EndAttack(64);
        }

        private void FaceTarget(Player target)
        {
            float dx = target.Center.X - NPC.Center.X;
            if (Math.Abs(dx) > 8f)
                NPC.direction = Math.Sign(dx);
        }

        private int ShotDamage(int normal, int expert)
            => (int)(NPC.GetAttackDamage_ForProjectiles(normal, expert) * (BloodTideSystem.Grown ? GrownDamage : 1f));

        // Сервер: область удара на пару тиков
        private void Smash(Vector2 center, int width, int height)
        {
            int damage = ShotDamage(SlamDamage, SlamDamageExpert);
            Projectile.NewProjectile(NPC.GetSource_FromAI(), center, Vector2.Zero, ModContent.ProjectileType<ElderSmash>(),
                damage, 9f, Main.myPlayer, width, height);
        }

        // Удар о землю в точке: у всех — грохот, у сервера — волны в обе стороны
        private void Impact(Vector2 at, bool waves)
        {
            ImpactEffects(at);
            if (!Server || !waves)
                return;
            int damage = ShotDamage(WaveDamage, WaveDamageExpert);
            for (int side = -1; side <= 1; side += 2)
                Projectile.NewProjectile(NPC.GetSource_FromAI(), at + new Vector2(side * 20f, -20f), new Vector2(side * ElderWave.Speed, 0f),
                    ModContent.ProjectileType<ElderWave>(), damage, 5f, Main.myPlayer);
        }

        // ---------- прыжок ----------

        private void UpdateLeap(Player target, bool valid)
        {
            if (Timer <= LeapCrouch)
            {
                NPC.velocity.X *= 0.8f;
                FaceTarget(target);
                if (Timer == LeapAim && Main.netMode != NetmodeID.Server) // точка выбрана: железо лязгнуло — сейчас прыгнет
                    SoundEngine.PlaySound(SoundID.Item37 with { Pitch = -0.6f, Volume = 0.35f }, NPC.Center);
                if (!Server)
                    return;
                // Первый тик — в любом случае: без своей дуги он улетел бы по прошлой
                if (Timer <= LeapAim && (valid || Timer == 1f))
                {
                    // Точка приземления — пол у игрока. Не нашлась (он в воздухе над пропастью) — прыгает на месте
                    float dx = MathHelper.Clamp(target.Center.X + target.velocity.X * 12f - NPC.Center.X, -LeapMax, LeapMax);
                    Vector2 near = new(NPC.Center.X + dx, target.Bottom.Y - 8f);
                    _hop = new ArcHop { From = NPC.Bottom, To = NPC.Bottom, Height = LeapHeight, Ticks = LeapTicks };
                    if (valid && WaterShore.TryFindFloor(near, BodyTilesW, BodyTilesH, 6, 8, 34, out Vector2 floor))
                        _hop.To = floor;
                    if (Timer == LeapAim)
                        SyncNow();
                }
                if (Timer == LeapCrouch)
                {
                    _hop.From = NPC.Bottom;
                    SyncNow();
                }
                return;
            }

            float t = Timer - LeapCrouch;
            if (t == 1f)
                JumpEffects();
            NPC.noGravity = NPC.noTileCollide = true;
            _hop.Move(NPC, t);
            if (t < _hop.Ticks)
                return;
            Land();
            if (Server || _flying)
                Impact(NPC.Bottom, waves: true);
            if (!Server)
                return;
            Smash(NPC.Bottom - new Vector2(0f, 36f), (int)LandZone.X, 84);
            EndAttack(74);
        }

        // ---------- невод ----------

        private void UpdateCast(Player target, bool valid)
        {
            NPC.velocity.X *= 0.8f;
            if (Timer < CastWindup)
            {
                FaceTarget(target);
                CastWindupEffects();
            }
            if (Timer == CastWindup)
            {
                SoundEngine.PlaySound(SoundID.Item1 with { Pitch = -0.7f }, NPC.Center);
                if (Server && valid)
                {
                    ThrowNet(target.Center + target.velocity * 14f);
                    if (PhaseTwo)
                        ThrowNet(target.Center + new Vector2(Math.Sign(target.velocity.X == 0f ? NPC.direction : target.velocity.X) * 150f, 0f));
                }
            }
            if (Server && Timer >= CastWindup + CastRecover)
                EndAttack(56);
        }

        private void ThrowNet(Vector2 aim)
        {
            Vector2 from = LineHand;
            Vector2 to = aim - from;
            float t = MathHelper.Clamp(Math.Abs(to.X) / CastSpeedX, 24f, 60f);
            Vector2 velocity = new(to.X / t, (to.Y - 0.5f * VillagerNet.Gravity * t * t) / t);
            velocity.Y = Math.Max(velocity.Y, -12f);
            Projectile.NewProjectile(NPC.GetSource_FromAI(), from, velocity, ModContent.ProjectileType<ElderNet>(),
                CastDamage, 0f, Main.myPlayer, ai0: NPC.whoAmI + 1);
        }

        public void OnNetCaught(Player player)
        {
            if (State is not (EState.Stalk or EState.Cast) || MooringLine.HoldingPlayer(player.whoAmI) != null)
                return;
            if (MooringLine.Attach(NPC, MooringLine.KindPlayer, player.whoAmI, Vector2.Distance(player.Center, NPC.Center)) == null)
                return;
            _prey = player.whoAmI;
            SetState(EState.Reel);
        }

        public void OnLineLost(bool cut)
        {
            if (State == EState.Reel)
                EndAttack(cut ? 80 : 50);
        }

        // Тянет накрытого к себе; дотянул — бьёт сваей. Замах полный: из-под него ещё можно вырваться
        private void UpdateReel()
        {
            NPC.velocity.X *= 0.8f;
            Player prey = _prey >= 0 ? Main.player[_prey] : null;
            if (prey != null && prey.active)
                FaceTarget(prey);
            if (Timer % 14 == 1 && Main.netMode != NetmodeID.Server)
                SoundEngine.PlaySound(SoundID.Item10 with { Pitch = -0.9f, Volume = 0.4f }, NPC.Center);
            if (!Server)
                return;

            MooringLine line = MooringLine.HeldBy(NPC.whoAmI);
            if (prey == null || line == null || Timer > ReelMaxTicks)
            {
                line?.LetGo();
                EndAttack(40);
                return;
            }
            if (Vector2.Distance(prey.Center, NPC.Center) < ReelSlamRange)
            {
                line.LetGo();
                SetState(EState.Slam);
            }
        }

        // ---------- зов ----------

        private void UpdateCall()
        {
            NPC.velocity.X *= 0.8f;
            if (Timer == 1f)
                RoarEffects();
            if (Timer % TollEvery == 0 && Timer <= TollEvery * Tolls)
            {
                TollEffects(NPC.Bottom, 1f);
                if (Server && Timer / TollEvery <= HaulersToCall)
                    CallHauler();
            }
            if (Server && Timer >= CallTicks)
                SetState(EState.Moored);
        }

        // Первый зов — двое (в Master трое), второй — трое
        private int HaulersToCall => _calls >= 2 || Main.masterMode ? 3 : 2;

        private void CallHauler()
        {
            if (WaterShore.TryFindSite(NPC.Center, HaulerSiteMin, HaulerSiteMax, 2, 3, out WaterShore.Site site))
                DrownedHauler.RiseFrom(NPC.GetSource_FromAI(), site, NPC.whoAmI);
        }

        // Param: 0 — верёвок ещё не было, 1 — держат
        private void UpdateMoored(Player target)
        {
            NPC.velocity.X *= 0.8f;
            if (Server)
            {
                if (_lines > 0 && Param == 0f)
                {
                    Param = 1f;
                    SyncNow();
                }
                else if (_lines == 0 && Param > 0f)
                {
                    ReleaseHaulers();
                    SetState(EState.Stagger);
                    return;
                }
                else if (Param == 0f && Timer > MooredWait)
                {
                    EndAttack(20);   // воды рядом нет — никто не пришёл
                    return;
                }
                else if (Timer > MooredMaxTicks)
                {
                    // Не успели: рвёт швартовы сам, тягуны остаются в бою
                    ReleaseHaulers();
                    SetState(EState.Roar);
                    return;
                }
            }

            // Бьёт, не сходя с места: замах, удар, волны в обе стороны
            int t = MooredBeat;
            if (t < MooredWaveEvery - SlamSwing - 8)
                FaceTarget(target);
            if (t == MooredWaveEvery - SlamSwing - 8)
                LockEffects();
            if (t == MooredWaveEvery - SlamSwing)
                SwingEffects();
            if (t == MooredWaveEvery - 1)
            {
                Impact(new Vector2(NPC.Center.X + NPC.direction * SlamReach * 0.6f, NPC.Bottom.Y), waves: true);
                if (Server)
                    Smash(new Vector2(NPC.Center.X + NPC.direction * 84f, NPC.Bottom.Y - 36f), 190, 88);
            }
        }

        private int MooredBeat => (int)Timer % MooredWaveEvery;

        private void ReleaseHaulers()
        {
            if (!Server)
                return;
            foreach (NPC npc in Main.ActiveNPCs)
            {
                if (npc.ModNPC is DrownedHauler hauler && hauler.Serves(NPC.whoAmI))
                    hauler.LeaveElder();
            }
        }

        private void UpdateStagger()
        {
            NPC.velocity.X *= 0.85f;
            if (Timer == 1f)
                StaggerEffects();
            if (Server && Timer >= StaggerTicks)
                EndAttack(20);
        }

        // ---------- нырок ----------

        private void UpdateDive(Player target, bool valid)
        {
            if (Timer == 1f && Server)
            {
                if (!WaterShore.TryFindWater(NPC.Center, 0, DiveWaterTiles, out Vector2 entry))
                {
                    EndAttack(10);
                    return;
                }
                _hop = new ArcHop { From = NPC.Bottom, To = entry + new Vector2(0f, HideDepth), Height = 90f, Ticks = DiveHopTicks };
                SyncNow();
            }
            NPC.noGravity = NPC.noTileCollide = true;

            if (Timer <= DiveHopTicks)
            {
                if (_hop.Ticks != DiveHopTicks)
                    return;   // клиент ещё не получил дугу
                NPC.direction = _hop.To.X >= _hop.From.X ? 1 : -1;
                _hop.Move(NPC, Timer);
                if (Timer == 2f && Main.netMode != NetmodeID.Server)
                    SoundEngine.PlaySound(SoundID.DD2_OgreAttack with { Pitch = -0.6f, Volume = 0.7f }, NPC.Center);
                if (Timer == DiveHopTicks - 6)
                    DrownedHauler.Breach(_hop.To - new Vector2(0f, HideDepth), 1.6f);
                return;
            }

            float under = Timer - DiveHopTicks;
            NPC.velocity = Vector2.Zero;
            if (under == 1f && Server)
            {
                // Откуда выпрыгнет, решает сразу: бурун идёт туда всё время нырка
                Vector2 around = valid ? target.Center + target.velocity * 20f : NPC.Center;
                if (!WaterShore.TryFindSite(around, 0, DiveSiteTiles, BodyTilesW, BodyTilesH, out WaterShore.Site site)
                    && !WaterShore.TryFindSite(NPC.Center - new Vector2(0f, HideDepth), 0, 40, BodyTilesW, BodyTilesH, out site))
                    site = new WaterShore.Site { Water = NPC.Bottom - new Vector2(0f, HideDepth), Land = NPC.Bottom - new Vector2(0f, HideDepth) };
                _hop = new ArcHop { From = NPC.Bottom, To = site.Land, Height = RiseHeight, Ticks = RiseHopTicks };
                _exit = site.Water + new Vector2(0f, HideDepth);
                _entry = NPC.Bottom;
                SyncNow();
            }

            if (under <= DiveTicks)
            {
                if (Server || _exit != Vector2.Zero)
                {
                    float travel = DiveTicks - DiveWarnTicks;
                    NPC.Bottom = Vector2.Lerp(_entry, _exit, SoAEasing.SmoothStep(MathHelper.Clamp(under / travel, 0f, 1f)));
                    Vector2 surface = NPC.Bottom - new Vector2(0f, HideDepth);
                    float heat = MathHelper.Clamp((under - travel) / DiveWarnTicks, 0f, 1f);
                    DrownedHauler.Boil(surface, 0.35f + 0.65f * heat, 30f + 14f * heat);
                    if (under > travel)
                        NPC.direction = _hop.To.X >= _exit.X ? 1 : -1;   // всплывает уже лицом к берегу
                }
                return;
            }
            if (_exit != Vector2.Zero)
                _hop.From = _exit;

            float t = under - DiveTicks;
            if (t == 1f)
                DrownedHauler.Breach(_hop.From - new Vector2(0f, HideDepth), 2f);
            NPC.direction = _hop.To.X >= _hop.From.X ? 1 : -1;
            _hop.Move(NPC, t);
            if (t < _hop.Ticks)
                return;
            Land();
            if (Server || _flying)
                Impact(NPC.Bottom, waves: true);
            if (!Server)
                return;
            Smash(NPC.Bottom - new Vector2(0f, 36f), (int)LandZone.X, 84);
            _exit = Vector2.Zero;
            EndAttack(60);
        }

        private Vector2 _entry, _exit;

        // ---------- уход ----------

        private void StartLeave()
        {
            ReleaseHaulers();
            MooringLine.HeldBy(NPC.whoAmI)?.LetGo();
            bool water = WaterShore.TryFindWater(NPC.Center, 0, 40, out Vector2 entry);
            if (water)
                _hop = new ArcHop { From = NPC.Bottom, To = entry + new Vector2(0f, HideDepth), Height = 90f, Ticks = DiveHopTicks };
            SetState(EState.Leave, water ? 1f : 0f);
        }

        // Есть вода — прыгает в неё, нет — оседает красной лужей
        private void UpdateLeave()
        {
            NPC.noTileCollide = NPC.noGravity = true;
            if (Param > 0f && Timer <= DiveHopTicks)
            {
                NPC.direction = _hop.To.X >= _hop.From.X ? 1 : -1;
                _hop.Move(NPC, Timer);
                if (Timer == DiveHopTicks - 6)
                    DrownedHauler.Breach(_hop.To - new Vector2(0f, HideDepth), 1.6f);
                return;
            }
            NPC.velocity = new Vector2(0f, 0.8f);
            NPC.alpha = Math.Min(255, NPC.alpha + 5);
            if (Server && NPC.alpha >= 255)
            {
                NPC.active = false;
                if (Main.netMode == NetmodeID.Server)
                    NetMessage.SendData(MessageID.SyncNPC, number: NPC.whoAmI);
            }
        }
    }
}
