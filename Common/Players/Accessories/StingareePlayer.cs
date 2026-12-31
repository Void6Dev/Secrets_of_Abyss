using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics.Particles;
using SoADev.Common.Utils;
using SoADev.Content.Projectiles;

namespace SoADev.Common.Players
{
    // Хвостокол: хвост ската за спиной героя. Подошёл враг — хвост взводится над головой и бьёт жалом, как у самого ската.
    // В воде отдыхает меньше.
    //
    // Цель выбирает только владелец и пускает StingareeSting. Снаряд видят все, он и ведёт хвост (Lead), поэтому
    // отдельного пакета нет. Пока удара нет, хвост висит, качается и отстаёт от хода героя: каждый клиент считает сам.
    //
    // Узлы хвоста — в осях героя: X туда, куда он смотрит, Y к его ногам, ноль в середине. Повернулся — хвост отразился с ним
    public class StingareePlayer : AccessoryPlayer
    {
        public const int NodeCount = 9;

        private const float Reach = 130f;              // от героя до ближнего края врага, px
        private const float Stretch = 165f;            // дальше хвост за убегающим не тянется
        private const int RestTicks = 100;             // от удара до удара
        private const int WetRestTicks = 60;
        private const float StingLength = 17f;         // жало торчит за последним узлом
        private const float StingDepth = 8f;           // и входит во врага

        private const float TailLength = 56f;
        private const float CockedLength = 62f;
        private const float SwaySpeed = 0.045f;
        private const float SwayDegrees = 13f;
        private const float DriftPull = 0.11f;         // как сильно ход героя относит хвост
        private const float DriftFollow = 0.14f;
        private const float RootFollow = 0.55f;        // корень успевает за позой, кончик отстаёт
        private const float TipFollow = 0.2f;
        private const float UnfoldStep = 0.12f;

        private static readonly Vector2 Root = new(-6f, 8f);

        // Углы звеньев от корня к жалу в градусах: 0 — назад, 90 — вверх, 180 — вперёд
        private static readonly float[] AngleStops = [0f, 0.15f, 0.4f, 0.7f, 1f];
        private static readonly float[] Rest = [-34f, -40f, -4f, 56f, 98f];
        private static readonly float[] Gather = [-32f, -36f, -12f, 8f, 2f];
        private static readonly float[] Whip = [60f, 95f, 105f, 80f, 30f];
        private static readonly float[] CockedOver = [25f, 58f, 92f, 140f, 200f];
        private static readonly float[] CockedBack = [62f, 96f, 100f, 50f, -8f];

        private static readonly Color GlintColor = new(255, 251, 187);
        private static readonly Color BubbleColor = new(170, 215, 255);

        private readonly Vector2[] _nodes = new Vector2[NodeCount];
        private readonly Vector2[] _pose = new Vector2[NodeCount];

        private bool _adorned;
        private int _rest;
        private int _led;                              // хвост ведёт снаряд: ещё столько тиков своей позы не ищет
        private float _swayTime;
        private Vector2 _drift;

        // 0..1: насколько хвост вышел из-под одежды
        public float Out { get; private set; }

        public int Dye;

        public ReadOnlySpan<Vector2> Nodes => _nodes;

        private Vector2 Axes => new(Player.direction, Player.gravDir);

        private bool Submerged => Player.wet && !Player.lavaWet && !Player.honeyWet && !Player.shimmerWet;

        public void Adorn() => _adorned = true;

        protected override void OnResetEffects()
        {
            _adorned = false;
            Dye = 0;
        }

        public override void UpdateDead()
        {
            Out = 0f;
            _led = 0;
            _rest = RestTicks;
        }

        public override void PostUpdate()
        {
            if (Player.whoAmI == Main.myPlayer)
                LookForPrey();
            if (!Main.dedServ)
                Hang();
        }

        #region Удар

        private void LookForPrey()
        {
            if (_rest > 0)
                _rest--;
            if (_rest > 0 || !Equipped || FindPrey() is not { } prey)
                return;

            _rest = Submerged ? WetRestTicks : RestTicks;
            Projectile.NewProjectile(AccessorySource, Player.Center, Vector2.Zero, ModContent.ProjectileType<StingareeSting>(),
                Player.GetWeaponDamage(SourceItem), Player.GetWeaponKnockback(SourceItem), Player.whoAmI, prey.whoAmI);
        }

        private NPC FindPrey()
        {
            NPC nearest = null;
            float best = Reach;
            foreach (NPC npc in Main.ActiveNPCs)
            {
                float distance = Player.Center.Distance(NearestPoint(npc));
                if (distance >= best || !npc.CanBeChasedBy()
                    || !Collision.CanHitLine(Player.position, Player.width, Player.height, npc.position, npc.width, npc.height))
                    continue;
                best = distance;
                nearest = npc;
            }
            return nearest;
        }

        private Vector2 NearestPoint(NPC npc) => Vector2.Clamp(Player.Center, npc.TopLeft, npc.BottomRight);

        // Куда воткнётся жало: чуть глубже ближнего края врага, но не дальше, чем тянется хвост
        public Vector2 AimAt(NPC npc)
        {
            Vector2 edge = NearestPoint(npc);
            Vector2 aim = edge + (npc.Center - edge).SafeNormalize(Vector2.Zero) * Math.Min(StingDepth, npc.Distance(edge));
            Vector2 span = aim - Player.Center;
            return Player.Center + span.SafeNormalize(Vector2.UnitX * Player.direction) * Math.Min(span.Length(), Stretch);
        }

        // Зовёт снаряд каждый тик своей жизни
        public void Lead(int age, Vector2 aim)
        {
            _led = 2;
            if (Main.dedServ)
                return;

            Vector2 goal = (aim - Player.Center) * Axes;
            bool over = goal.X > 0f;                   // враг спереди — бьёт через голову, сзади — прямо
            int struck = age - StingareeSting.WindupTicks;
            if (struck <= 0)
            {
                float windup = age / (float)StingareeSting.WindupTicks;
                if (windup < 0.3f)
                    Curl(Gather, TailLength * 0.9f);
                else if (windup < 0.6f)
                    Curl(Whip, CockedLength);
                else
                    Curl(over ? CockedOver : CockedBack, CockedLength);
                Follow(RootFollow, TipFollow * 1.7f);
            }
            else if (struck <= StingareeSting.StrikeTicks + StingareeSting.HoldTicks)
            {
                Lash(goal, over);
                float reached = SoAEasing.CubicOut(Math.Min(1f, struck / (float)StingareeSting.StrikeTicks));
                Follow(reached, reached);
            }
            else
            {
                Curl(Whip, CockedLength);              // отдача: кончик вскинуло
                Follow(RootFollow, TipFollow);
            }
        }

        #endregion

        #region Позы

        private void Hang()
        {
            bool shown = ShowVisual || _adorned || _led > 0;
            Out = MathHelper.Clamp(Out + (shown ? UnfoldStep : -UnfoldStep), 0f, 1f);
            _swayTime += SwaySpeed;
            _drift = Vector2.Lerp(_drift, Player.velocity * Axes, DriftFollow);
            if (_led > 0)
            {
                _led--;
                return;
            }
            if (Out <= 0f)
            {
                Array.Fill(_nodes, Root);
                return;
            }
            Curl(Rest, TailLength * Out, SwayDegrees);
            Follow(RootFollow, TipFollow);
        }

        private void Curl(float[] degrees, float length, float sway = 0f)
        {
            _pose[0] = Root;
            for (int i = 1; i < NodeCount; i++)
            {
                float along = (i - 0.5f) / (NodeCount - 1);
                float angle = AngleAt(degrees, along) + sway * (0.3f + along) * MathF.Sin(_swayTime - along * 2.4f);
                Vector2 link = -MathHelper.ToRadians(angle).ToRotationVector2();
                if (sway > 0f)
                    link = (link - _drift * DriftPull * (0.5f + along)).SafeNormalize(link);
                _pose[i] = _pose[i - 1] + link * length / (NodeCount - 1);
            }
        }

        private static float AngleAt(float[] degrees, float along)
        {
            int i = 1;
            while (along > AngleStops[i])
                i++;
            return MathHelper.Lerp(degrees[i - 1], degrees[i], (along - AngleStops[i - 1]) / (AngleStops[i] - AngleStops[i - 1]));
        }

        // Хвост дугой до цели. Дуга не ниже макушки, если бить через голову
        private void Lash(Vector2 goal, bool over)
        {
            Vector2 rise = Root + (over ? new Vector2(-18f, -40f) : new Vector2(-8f, -32f));
            Vector2 bend = over ? new Vector2(goal.X * 0.45f, Math.Min(goal.Y, -16f) - 34f) : new Vector2(goal.X * 0.6f, goal.Y - 18f);
            Vector2 end = goal - (goal - bend).SafeNormalize(Vector2.UnitX) * StingLength;
            for (int i = 0; i < NodeCount; i++)
            {
                float t = i / (NodeCount - 1f), u = 1f - t;
                _pose[i] = u * u * u * Root + 3f * u * u * t * rise + 3f * u * t * t * bend + t * t * t * end;
            }
        }

        private void Follow(float root, float tip)
        {
            _nodes[0] = Root;
            for (int i = 1; i < NodeCount; i++)
                _nodes[i] = Vector2.Lerp(_nodes[i], _pose[i], MathHelper.Lerp(root, tip, i / (NodeCount - 1f)));
        }

        #endregion

        #region Эффекты удара

        // Кончик жала в мире
        public Vector2 StingTip()
        {
            Vector2 way = (_nodes[^1] - _nodes[^2]).SafeNormalize(Vector2.UnitX);
            return Player.Center + (_nodes[^1] + way * StingLength) * Axes;
        }

        public void CockedFx()
        {
            SoundEngine.PlaySound(SoundID.Item17 with { Volume = 0.35f, Pitch = -0.5f, MaxInstances = 2 }, Player.Center);
            SoAParticles.SpawnGlint(StingTip(), GlintColor, 14f, 10, StingTip);
        }

        public void LashFx(Vector2 aim)
        {
            Vector2 tip = StingTip();
            Vector2 way = aim - tip;
            SoundEngine.PlaySound(SoundID.Item153 with { Volume = 0.35f, Pitch = -0.2f, PitchVariance = 0.15f, MaxInstances = 2 }, aim);
            for (int i = 0; i < 5; i++)
            {
                SoAParticles.SpawnStreak(tip + way * Main.rand.NextFloat(0.6f), way.RotatedByRandom(0.2f) * Main.rand.NextFloat(0.04f, 0.08f),
                    i % 2 == 0 ? StingrayBolt.EdgeColor : StingrayBolt.SparkColor, 2f, 0.02f, Main.rand.Next(7, 12), 2.5f);
            }
            if (!Submerged)
                return;
            for (int i = 0; i < 5; i++)
            {
                SoAParticles.SpawnBubble(tip + way * Main.rand.NextFloat(), way * 0.01f + Main.rand.NextVector2Circular(0.6f, 0.6f),
                    Main.rand.NextFloat(2f, 4f), BubbleColor, Main.rand.Next(40, 70));
            }
        }

        #endregion
    }
}
