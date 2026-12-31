using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using SoADev.Common.Graphics;
using SoADev.Common.Graphics.Particles;
using SoADev.Common.Utils;

namespace SoADev.Content.NPCs.Enemies
{
    // Показ балянуса, только косметика клиента. Известь и грунт — в свете мира, светятся лишь блики.
    //   • Приоткрыт: усики взмахивают, вода со взвесью тянется к щели; раковина чуть клонится к игроку.
    //   • Замах: клонится сильнее — видно, куда ударит; вода сбегается к щели, со створок сыплется крошка,
    //     под конец в щели блик.
    //   • Выстрел: вспышка, известковое облако и конус пузырей по стволу, раковина оседает и отпрыгивает.
    //   • Раскрыт: из жерла тянет муть. Захлопнулся — крошка из-под створок.
    //   • Поддели: створка отлетает осколками. Удар по закрытому — искра и звон, по раскрытому — мякоть.
    internal partial class BarnacleCannoneer
    {
        private static readonly Color Lime = new(214, 200, 180);
        private static readonly Color LimeShade = new(150, 132, 134);
        private static readonly Color WaterMote = new(170, 215, 245);
        private static readonly Color BubbleColor = new(190, 220, 245);
        private static readonly Color Flesh = new(206, 104, 118);

        private const float PeekLean = 0.06f;
        private const float WindupLean = 0.14f;
        private const int SquashTicks = 16;
        private const int FeedPeriod = 34;

        private BState _shownState;
        private bool _shown;
        private float _lean;
        private float _squash;      // сила оседания, 0 — нет
        private int _squashTimer;
        private int _feedTimer;

        // Оседает рывком, потом один раз отпрыгивает выше обычного
        private float Squash => _squashTimer <= 0 ? 0f
            : _squash * (float)Math.Cos((1f - _squashTimer / (float)SquashTicks) * MathHelper.Pi * 1.5f) * _squashTimer / SquashTicks;

        // Ось ствола с наклоном
        private Vector2 Barrel => Normal.RotatedBy(_lean);

        public override void PostAI()
        {
            if (Main.dedServ)
                return;

            // Смена состояния, а не первый такт: в мультиплеере состояние приходит уже со вторым тиком
            if (_shown && State != _shownState)
                OnStateShown(_shownState);
            _shownState = State;
            _shown = true;

            if (_squashTimer > 0)
                _squashTimer--;
            UpdateLean();

            switch (State)
            {
                case BState.Peek:
                    FeedFx();
                    break;
                case BState.Windup:
                    WindupFx();
                    break;
                case BState.Reload:
                    ReloadFx();
                    break;
            }
        }

        private void UpdateLean()
        {
            float limit = State switch
            {
                BState.Peek => PeekLean,
                BState.Windup or BState.Fire => WindupLean,
                _ => 0f
            };
            float goal = 0f;
            if (limit > 0f && Side != Surface.None && NPC.HasValidTarget)
            {
                float turn = MathHelper.WrapAngle((Main.player[NPC.target].Center - Mouth).ToRotation() - Normal.ToRotation());
                goal = MathHelper.Clamp(turn * 0.25f, -limit, limit);
            }
            _lean = MathHelper.Lerp(_lean, goal, 0.12f);
        }

        private void Sit(float strength)
        {
            _squash = strength;
            _squashTimer = SquashTicks;
        }

        private void OnStateShown(BState from)
        {
            switch (State)
            {
                case BState.Closed when from is BState.Peek or BState.Reload:
                    Sit(0.12f);
                    if (from == BState.Peek)
                        SoundEngine.PlaySound(SoundID.Tink with { Pitch = -0.5f, Volume = 0.5f }, NPC.Center);
                    CrumbsFx(5, 1.2f);
                    BubblesFx(4, 0.8f);
                    break;
                case BState.Peek:
                    _feedTimer = 8;
                    break;
                case BState.Windup:
                    SoundEngine.PlaySound(SoundID.Item85 with { Pitch = -0.4f, Volume = 0.6f }, NPC.Center);
                    break;
                case BState.Fire:
                    FireFx();
                    break;
                case BState.Pried:
                    PryFx();
                    break;
            }
        }

        // Взмах усиков: взвесь плывёт к щели
        private void FeedFx()
        {
            if (!NPC.wet || --_feedTimer > 0)
                return;
            _feedTimer = FeedPeriod + Main.rand.Next(-6, 10);
            DrawIn(3, 26f, 0.3f);
            if (Main.rand.NextBool(3))
                BubblesFx(1, 0.5f);
        }

        // Штрихи воды сбегаются к щели и гаснут на ней
        private void DrawIn(int count, float reach, float strength)
        {
            const int Travel = 14;
            for (int i = 0; i < count; i++)
            {
                Vector2 from = Barrel.RotatedByRandom(1.1f) * reach * Main.rand.NextFloat(0.7f, 1.2f);
                SoAParticles.SpawnStreak(Mouth + from, -from / Travel * 1.2f, WaterMote * strength, 2f, gravity: 0f, life: Travel, lengthPerSpeed: 2.5f);
            }
        }

        private void WindupFx()
        {
            float t = MathHelper.Clamp(Timer / WindupTicks, 0f, 1f);
            if (NPC.wet && Main.rand.NextFloat() < 0.25f + 0.5f * t)
                DrawIn(1, 34f + 14f * t, 0.3f + 0.4f * t);
            if (NPC.wet && Main.rand.NextBool(4))
                BubblesFx(1, 0.7f);
            if (!NPC.wet && Main.rand.NextBool(4))
                SoAParticles.SpawnDroplet(Mouth, Barrel.RotatedByRandom(0.6f) * Main.rand.NextFloat(0.6f, 1.8f), WaterMote * 0.8f);
            // Створки распирает — с них сыплется
            if (t > 0.4f && Main.rand.NextBool(3))
                CrumbsFx(1, 0.6f);
            if (Timer == WindupTicks - 10)
                SoAParticles.SpawnGlint(Mouth, new Color(255, 246, 222), 12f, 12, () => Mouth);
        }

        private void FireFx()
        {
            Vector2 barrel = Barrel;
            SoundEngine.PlaySound(SoundID.Item17 with { Pitch = -0.5f }, NPC.Center);
            SoundEngine.PlaySound(SoundID.Item61 with { Pitch = 0.2f, Volume = 0.3f }, NPC.Center);
            Sit(0.26f);
            SoAImpactFx.Burst(Mouth + barrel * 4f, 46f, Color.White, Lime, 8);
            SoAParticles.AddLight(Mouth, new Color(255, 236, 200), 0.5f, 8);
            for (int i = 0; i < 5; i++)
            {
                SoAParticles.SpawnPuff(Mouth + barrel * (4f * i), barrel.RotatedByRandom(0.35f) * Main.rand.NextFloat(0.8f, 1.2f + 0.7f * i),
                    Color.Lerp(Lime, LimeShade, Main.rand.NextFloat()), i < 2 ? 2 : 1, 0.75f, Main.rand.Next(26, 44));
            }
            for (int i = 0; i < 9; i++)
            {
                Vector2 velocity = barrel.RotatedByRandom(0.5f) * Main.rand.NextFloat(1.5f, 5f);
                SoAParticles.SpawnGrain(Mouth, velocity, i % 2 == 0 ? Lime : LimeShade, gravity: NPC.wet ? 0.08f : 0.26f);
                if (NPC.wet)
                    SoAParticles.SpawnBubble(Mouth + Main.rand.NextVector2Circular(3f, 3f), velocity * 0.7f, Main.rand.NextFloat(2f, 5f), BubbleColor, Main.rand.Next(40, 80));
            }
            // Отдача поднимает пыль вдоль поверхности
            if (Side == Surface.None)
                return;
            Vector2 foot = NPC.Center - Normal * CenterOffset, along = new(-Normal.Y, Normal.X);
            for (int i = -1; i <= 1; i += 2)
                SoAParticles.SpawnPuff(foot + along * (10f * i) + Normal * 4f, along * (0.9f * i), LimeShade, 1, 0.55f, 30);
        }

        private void ReloadFx()
        {
            if (Main.rand.NextBool(9))
                SoAParticles.SpawnPuff(Mouth, Normal.RotatedByRandom(0.4f) * 0.5f, LimeShade, 1, 0.4f, 34);
            if (Main.rand.NextBool(14))
                BubblesFx(1, 0.6f);
        }

        private void PryFx()
        {
            SoundEngine.PlaySound(SoundID.Shatter with { Pitch = 0.5f, Volume = 0.6f }, NPC.Center);
            SoAImpactFx.Burst(Mouth, 52f, Color.White, Lime, 9);
            SoAParticles.SpawnGlint(Mouth, Color.White, 18f, 12);
            for (int i = 0; i < 9; i++)
            {
                SoAParticles.SpawnShard(Mouth, Normal.RotatedByRandom(1.2f) * Main.rand.NextFloat(2f, 5f), Color.Lerp(Lime, Color.White, Main.rand.NextFloat(0.5f)),
                    Main.rand.NextBool(3) ? 6f : 4f, 60);
            }
            FleshFx(5, 0);
            BubblesFx(8, 1.6f);
        }

        // Известковая крошка со створок
        private void CrumbsFx(int count, float speed)
        {
            Vector2 along = new(-Normal.Y, Normal.X);
            for (int i = 0; i < count; i++)
            {
                SoAParticles.SpawnGrain(Mouth + along * Main.rand.NextFloat(-8f, 8f) - Normal * Main.rand.NextFloat(0f, 8f),
                    Normal.RotatedByRandom(1f) * Main.rand.NextFloat(0.3f, 1f) * speed, Main.rand.NextBool() ? Lime : LimeShade, gravity: NPC.wet ? 0.07f : 0.26f);
            }
        }

        private void BubblesFx(int count, float speed)
        {
            if (!NPC.wet)
                return;
            for (int i = 0; i < count; i++)
            {
                SoAParticles.SpawnBubble(Mouth + Main.rand.NextVector2Circular(4f, 3f), Barrel.RotatedByRandom(0.6f) * Main.rand.NextFloat(0.4f, 1.2f) * speed,
                    Main.rand.NextFloat(2f, 4f), BubbleColor, Main.rand.Next(50, 90));
            }
        }

        private void FleshFx(int count, int hitDirection)
        {
            for (int i = 0; i < count; i++)
            {
                SoAParticles.SpawnBloodDrop(Mouth + Main.rand.NextVector2Circular(5f, 4f),
                    new Vector2(hitDirection * Main.rand.NextFloat(0.3f, 1.8f) + Main.rand.NextFloat(-0.8f, 0.8f), -Main.rand.NextFloat(0.3f, 2f)),
                    Color.Lerp(Flesh, new Color(120, 40, 66), Main.rand.NextFloat()), Main.rand.NextBool(3) ? 4f : 2f, Main.rand.Next(34, 60),
                    gravity: NPC.wet ? 0.05f : 0.24f, drag: 0.96f);
            }
        }

        public override void HitEffect(NPC.HitInfo hit)
        {
            if (Main.netMode == NetmodeID.Server)
                return;

            bool shut = State is BState.Closed or BState.Loose or BState.Peek;
            bool dead = NPC.life <= 0;
            if (!dead)
            {
                if (shut)
                    SoundEngine.PlaySound(SoundID.Tink with { Pitch = _crooked ? -0.2f : 0.2f }, NPC.Center);
                else
                    SoundEngine.PlaySound(SoundID.NPCHit1 with { Pitch = 0.3f }, NPC.Center);
                Sit(shut ? 0.05f : 0.12f);
            }

            // Удар приходит с той стороны, откуда бьют: искра и крошка летят обратно
            Vector2 at = NPC.Center + new Vector2(-hit.HitDirection * 8f, Main.rand.NextFloat(-6f, 4f));
            Vector2 back = new(-hit.HitDirection, -0.5f);
            if (shut && !dead)
            {
                SoAParticles.SpawnGlint(at, new Color(255, 246, 222), 12f, 10);
                for (int i = 0; i < 3; i++)
                    SoAParticles.SpawnStreak(at, back.RotatedByRandom(0.8f) * Main.rand.NextFloat(2f, 4.5f), new Color(255, 226, 170), 2f, life: 12, lengthPerSpeed: 2f);
            }
            for (int i = 0; i < (dead ? 16 : 4); i++)
            {
                SoAParticles.SpawnGrain(at, back.RotatedByRandom(dead ? 3f : 0.9f) * Main.rand.NextFloat(0.8f, 3f), i % 2 == 0 ? Lime : LimeShade,
                    gravity: NPC.wet ? 0.1f : 0.26f);
            }
            if (!shut || dead)
                FleshFx(dead ? 12 : 4, hit.HitDirection);
            if (!dead)
                return;

            SoAImpactFx.Burst(NPC.Center, 60f, Color.White, Lime, 9);
            BubblesFx(12, 1.8f);
            for (int i = 0; i < 4; i++)
                SoAParticles.SpawnPuff(NPC.Center + Main.rand.NextVector2Circular(8f, 6f), Main.rand.NextVector2Circular(1.2f, 1f), i % 2 == 0 ? Lime : LimeShade, 2, 0.75f, 44);
            for (int i = 0; i < 8; i++)
                SoAParticles.SpawnShard(NPC.Center, Main.rand.NextVector2Circular(4f, 4f) + Normal * 1.5f, Color.Lerp(Lime, LimeShade, Main.rand.NextFloat()), Main.rand.NextBool(3) ? 6f : 4f);

            // Раковина раскалывается надвое, крышка отлетает — от той же точки и под тем же углом, что в PreDraw
            bool onWall = Side != Surface.None;
            Vector2 foot = onWall ? NPC.Center - Normal * CenterOffset : NPC.Bottom + new Vector2(0f, BaseInset);
            float rotation = onWall ? Normal.ToRotation() + MathHelper.PiOver2 : 0f;
            BodyGores.Burst(NPC, "BarnacleCannoneer", BodyGores.BarnacleCannoneer, foot, new Vector2(14f, 32f - BaseInset), 28,
                NPC.whoAmI % 2 != 0, hit, rotation);
        }
    }
}
