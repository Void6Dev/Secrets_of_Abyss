using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;

namespace SoADev.Content.NPCs.Bosses.KingCrab
{
    // ==========================================================================================
    //  БОЙ СВИТЫ. Паладин и маг сами по себе просто два врага; связки ставит король. Он сидит
    //  под ареной и раз в несколько секунд выбирает приём, в котором участвуют оба:
    //    • благословение тарана — маг заряжает паладина, таран быстрее и оставляет воду за собой;
    //      пока маг кастует, его можно сбить уроном, и он останется стоять открытым;
    //    • катапульта — столб воды вышвыривает паладина туда, где стоит игрок;
    //    • коридор — два столба запирают игрока, по коридору идёт таран (его перепрыгивают);
    //    • рикошет — маг бьёт водой в щит паладина, щит дробит каждый выстрел в веер;
    //    • тиски — с одной стороны встаёт паладин, с другой столб воды, а через карман между ними
    //      король проводит плавник-клешню: уйти некуда, но острие перепрыгивают.
    //  Начало связки видно: на обоих вспыхивает золотой блик. Перед приказом они не начинают
    //  новых атак, чтобы приказ не ждал их вечно. Только сервер: состояния расходятся по сети сами.
    // ==========================================================================================
    public partial class King_crab
    {
        private const int CourtFirstComboDelay = 360;
        private const int CourtComboGapHealthy = 720;   // пока оба целы, связки реже
        private const int CourtComboGapWounded = 480;   // и чаще, когда оба ранены
        private const int CourtHoldLead = 50;           // за столько тиков до приказа перестают начинать атаки
        private const int CourtWaitMax = 180;           // не дождались обоих — пропускаем заход
        private const int CourtRetryTicks = 90;
        private const int CourtComboBusyTicks = 150;    // столько король не мешает своими ударами
        private const int ViseBusyTicks = 200;          // тиски длиннее: плавник идёт после столба
        private const int StrikeHoldTicks = 90;         // пока король бьёт снизу, свита новых атак не начинает
        private const int ComboBreatherTicks = 180;     // после связки король даёт вдохнуть

        private const float CourtCorridorMinDist = 260f;
        private const float CourtCorridorMaxDist = 560f; // дальше таран не успеет, пока столбы бьют
        private const float CourtLaunchMinDist = 200f;
        private const float CourtMaxDist = 900f;
        private const int CorridorBraceTicks = 22;      // таран догоняет момент, когда столбы уже бьют
        private const int BraceMargin = 30;             // запас: стойка не кончится раньше мага

        private enum CourtCombo { BlessedCharge, Catapult, Corridor, Ricochet, Vise }

        private static readonly CourtCombo[] CourtCombos =
            { CourtCombo.BlessedCharge, CourtCombo.Catapult, CourtCombo.Corridor, CourtCombo.Ricochet, CourtCombo.Vise };

        private const float ViseWallOffset = 280f;      // на сколько от игрока встаёт столб
        private const float ViseMinDist = 180f;         // паладин ближе — кармана нет
        private const float ViseMaxDist = 620f;         // дальше — не тиски, а поле
        private const int ViseWallTicks = 150;          // столб стоит, пока идёт плавник
        private const int ViseFinDelay = 12;            // острие выходит после столба, а не с ним

        private int _viseTimer;
        private float _viseStartX;
        private float _viseLength;
        private int _viseDir;

        private int _courtComboTimer;
        private int _courtWait;
        private int _courtBusy;
        private CourtCombo _lastCourtCombo = CourtCombo.Ricochet;

        // Король бьёт снизу: свита доигрывает то, что начала, но новых атак не начинает
        private void HoldCourt()
        {
            int knightIndex = NPC.FindFirstNPC(ModContent.NPCType<CrabKnight>());
            if (knightIndex >= 0)
                ((CrabKnight)Main.npc[knightIndex].ModNPC).HoldForOrder(StrikeHoldTicks);
            int mageIndex = NPC.FindFirstNPC(ModContent.NPCType<CrabMage>());
            if (mageIndex >= 0)
                ((CrabMage)Main.npc[mageIndex].ModNPC).HoldForOrder(StrikeHoldTicks);
        }

        private void ResetCourtDirector()
        {
            _viseTimer = 0;
            _courtComboTimer = CourtFirstComboDelay;
            _courtWait = 0;
            _courtBusy = 0;
        }

        // true — идёт связка, клешни из песка пока молчат
        private bool CourtDirectorTick(Player target)
        {
            if (Main.netMode == NetmodeID.MultiplayerClient)
                return false;
            if (_courtBusy > 0)
                _courtBusy--;

            // Тиски: плавник — следом за столбом воды
            if (_viseTimer > 0 && --_viseTimer == 0 && LaneClear(_viseStartX, _viseDir, _viseLength, target.Bottom.Y, out float viseGround))
                SpawnFin(_viseStartX, viseGround, _viseDir, _viseLength, FinWarnTicks);

            int knightIndex = NPC.FindFirstNPC(ModContent.NPCType<CrabKnight>());
            int mageIndex = NPC.FindFirstNPC(ModContent.NPCType<CrabMage>());
            if (knightIndex < 0 || mageIndex < 0)
                return false; // один остался: связок больше нет, клешни снова работают

            NPC knightNpc = Main.npc[knightIndex];
            NPC mageNpc = Main.npc[mageIndex];
            CrabKnight knight = (CrabKnight)knightNpc.ModNPC;
            CrabMage mage = (CrabMage)mageNpc.ModNPC;

            if (_courtComboTimer > 0)
            {
                _courtComboTimer--;
                if (_courtComboTimer <= CourtHoldLead)
                {
                    knight.HoldForOrder(2);
                    mage.HoldForOrder(2);
                }
                return _courtBusy > 0;
            }

            knight.HoldForOrder(2);
            mage.HoldForOrder(2);
            if (!knight.CourtFree || !mage.CourtFree)
            {
                if (++_courtWait > CourtWaitMax)
                {
                    _courtWait = 0;
                    _courtComboTimer = CourtRetryTicks;
                }
                return _courtBusy > 0;
            }
            _courtWait = 0;

            float distance = Math.Abs(knightNpc.Center.X - target.Center.X);
            int start = Main.rand.Next(CourtCombos.Length);
            for (int i = 0; i < CourtCombos.Length; i++)
            {
                CourtCombo combo = CourtCombos[(start + i) % CourtCombos.Length];
                if (combo == _lastCourtCombo || !CourtComboFits(combo, target, knightNpc, mageNpc, distance))
                    continue;
                StartCourtCombo(combo, knight, knightNpc, mage, target);
                _lastCourtCombo = combo;
                _courtBusy = combo == CourtCombo.Vise ? ViseBusyTicks : CourtComboBusyTicks;
                _strikeTimer = Math.Max(_strikeTimer, _courtBusy + ComboBreatherTicks); // вдох между связкой и ударом короля
                break;
            }

            float health = (knightNpc.life + mageNpc.life) / (float)(knightNpc.lifeMax + mageNpc.lifeMax);
            _courtComboTimer = (int)Microsoft.Xna.Framework.MathHelper.Lerp(CourtComboGapWounded, CourtComboGapHealthy, health);
            return _courtBusy > 0;
        }

        private bool CourtComboFits(CourtCombo combo, Player target, NPC knight, NPC mage, float distance)
        {
            if (distance > CourtMaxDist)
                return false;
            bool grounded = target.velocity.Y == 0f;
            switch (combo)
            {
                case CourtCombo.Catapult:
                    return distance > CourtLaunchMinDist;
                case CourtCombo.Corridor:
                    return grounded && distance > CourtCorridorMinDist && distance < CourtCorridorMaxDist;
                case CourtCombo.Ricochet:
                    // Маг обязан стоять за щитом: иначе струя пройдёт мимо паладина
                    return Math.Sign(target.Center.X - knight.Center.X) == Math.Sign(knight.Center.X - mage.Center.X);
                case CourtCombo.Vise:
                {
                    if (!grounded || distance < ViseMinDist || distance > ViseMaxDist)
                        return false;
                    int side = Math.Sign(knight.Center.X - target.Center.X);
                    if (side == 0)
                        return false;
                    // Плавник идёт от столба к паладину и упирается у его щита
                    float startX = target.Center.X - side * ViseWallOffset;
                    float length = Math.Abs(knight.Center.X - startX) - 40f;
                    return length > 200f && LaneClear(startX, side, length, target.Bottom.Y, out _);
                }
                default:
                    return true;
            }
        }

        private void StartCourtCombo(CourtCombo combo, CrabKnight knight, NPC knightNpc, CrabMage mage, Player target)
        {
            switch (combo)
            {
                case CourtCombo.BlessedCharge:
                    knight.OrderBrace(CrabMage.BlessChannelTicks + BraceMargin);
                    mage.OrderBless();
                    break;
                case CourtCombo.Catapult:
                    knight.OrderBrace(CrabMage.LaunchTelegraphTicks + BraceMargin);
                    mage.OrderGeyserUnder(knightNpc);
                    break;
                case CourtCombo.Corridor:
                    knight.OrderBrace(CorridorBraceTicks, thenCharge: true);
                    mage.OrderCorridor(target);
                    break;
                case CourtCombo.Ricochet:
                    knight.OrderBrace(CrabMage.RicochetTicks);
                    mage.OrderRicochet();
                    break;
                case CourtCombo.Vise:
                {
                    int side = Math.Sign(knightNpc.Center.X - target.Center.X);
                    float wallX = target.Center.X - side * ViseWallOffset;
                    _viseStartX = wallX;
                    _viseDir = side;
                    _viseLength = Math.Abs(knightNpc.Center.X - wallX) - 40f;
                    _viseTimer = CrabMage.LaunchTelegraphTicks + ViseFinDelay;
                    knight.OrderBrace(_viseTimer + FinWarnTicks + 40);
                    mage.OrderWall(wallX, target, ViseWallTicks);
                    break;
                }
            }
        }

        // Бой свиты затянулся — король копит силы под песком: +1% HP раз в 3 с, не выше 70%.
        // Отсчёт по Timer: он синхронизирован, поэтому клиенты показывают лечение почти в тот же тик,
        // а сами HP меняет и рассылает сервер
        private void CourtHealTick(Player target)
        {
            if (Timer >= CourtDuelMaxTicks || !TimerPassedEvery(CourtHealPeriod))
                return;
            int cap = (int)(NPC.lifeMax * CourtHealCap);
            if (NPC.life >= cap)
                return;
            int heal = Math.Min(Math.Max(1, (int)(NPC.lifeMax * CourtHealShare)), cap - NPC.life);
            if (Main.netMode != NetmodeID.MultiplayerClient)
            {
                NPC.life += heal;
                NPC.netUpdate = true;
            }
            if (!Main.dedServ)
                CourtHealFx(heal);
        }

        // Король под песком не виден: лечение показываем на поверхности над ним — бьёт родник
        private void CourtHealFx(int heal)
        {
            float x = NPC.Center.X;
            float surfaceY = SurfaceAbove(x, NPC.Center.Y);
            if (float.IsNaN(surfaceY))
                return;
            Vector2 at = new(x, surfaceY);
            CombatText.NewText(new Rectangle((int)x - 20, (int)surfaceY - 60, 40, 20), CombatText.HealLife, heal);
            SoundEngine.PlaySound(SoundID.Item4 with { Volume = 0.35f, Pitch = -0.3f }, at);
            for (int i = 0; i < 14; i++)
            {
                Dust d = Dust.NewDustPerfect(at + new Vector2(Main.rand.NextFloatDirection() * 24f, -2f), DustID.Water,
                    new Vector2(Main.rand.NextFloatDirection() * 1.2f, -Main.rand.NextFloat(3f, 6.5f)), 0, default, 1.3f);
                d.noGravity = false;
            }
            for (int i = 0; i < 3; i++)
                Dust.NewDustPerfect(at + new Vector2(Main.rand.NextFloatDirection() * 16f, -10f), DustID.HealingPlus,
                    new Vector2(0f, -Main.rand.NextFloat(1f, 2f)), 0, default, 1.1f).noGravity = true;
        }
    }
}
