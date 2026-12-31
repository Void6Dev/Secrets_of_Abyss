using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.Audio;
using Terraria.DataStructures;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Common.Graphics.Animation;
using SoADev.Common.Graphics.Kelp;
using SoADev.Common.Graphics.Particles;
using SoADev.Common.Utils;
using SoADev.Content.Items.Accessories;

namespace SoADev.Common.Players
{
    // Лоскутная накидка: замер в воде на StillTicks — и вместо героя стоит лоза. Твари Чёрного леса (ForestDweller) такого не
    // замечают, змей (DeepBeast.Light) не видит, прочие враги выберут кого-нибудь другого. Фонарь на это время гаснет.
    // Шевельнулся, взялся за предмет или получил удар — снова виден. Кто выскочил из засады сам, первые AmbushTicks бьёт
    // сильнее, как сам Воздухан. Каждый клиент считает сам: нажатия и так синхронны
    public class RagCloakPlayer : AccessoryPlayer
    {
        private const int StillTicks = 48;
        public const int GrowTicks = 14;                // лоза вырастает до того, как скроет героя
        private const float StillSpeed = 1.4f;          // течение и покачивание не выдают
        private const int AggroDrop = 1200;
        public const int EyeTicks = 16;

        private const int AmbushTicks = 180;
        private const float AmbushDamage = 0.3f;

        private static readonly Color[] LeafColors = [new(24, 89, 79), new(41, 119, 89), new(69, 148, 99), new(108, 182, 104), new(176, 220, 136)];

        private int _still, _ambush;

        public bool Hidden => _still >= StillTicks;

        // Тиков с тех пор, как стал лозой
        public int HiddenFor => _still - StillTicks;

        // Сколько лозы уже выросло
        public float Grown => MathHelper.Clamp((_still - StillTicks + GrowTicks) / (float)GrowTicks, 0f, 1f);

        private float AmbushShare => _ambush / (float)AmbushTicks;

        private bool Moves => Player.controlLeft || Player.controlRight || Player.controlUp || Player.controlDown || Player.controlJump
            || Player.itemAnimation > 0 || Player.velocity.LengthSquared() > StillSpeed * StillSpeed;

        public override void UpdateDead() => _still = _ambush = 0;

        // Лежит в слоте маунта, а его вещей игра сама не обходит
        public override void UpdateEquips()
        {
            Item worn = Player.miscEquips[Player.miscSlotMount];
            if (worn.ModItem is RagCloak)
                Equip(worn, false);
        }

        public override void PostUpdateEquips()
        {
            if (!Equipped)
            {
                _ambush = 0;
                return;
            }
            if (Hidden)
                Player.aggro -= AggroDrop;
            // Ещё спрятан — тоже считается: иначе первый удар, который и выдаёт, шёл бы без прибавки
            if (Hidden || _ambush > 0)
                Player.GetDamage(DamageClass.Generic) += AmbushDamage;
        }

        public override void PostUpdate()
        {
            bool was = Hidden;
            _still = Equipped && !Player.dead && Player.wet && !Player.lavaWet && !Player.mount.Active && !Moves
                && !Player.GetModPlayer<GorgonGripPlayer>().Held ? _still + 1 : 0;
            if (_ambush > 0)
                _ambush--;
            if (was != Hidden)
            {
                if (was && Equipped)
                    _ambush = AmbushTicks;
                Rustle(Hidden);
            }
            if (Main.dedServ)
                return;
            if (_still == StillTicks - GrowTicks)
                SoundEngine.PlaySound(SoundID.Grass with { Pitch = -0.6f, Volume = 0.4f }, Player.Center);
            if (_ambush > 0)
                Trail();
            UpdateStrips();
        }

        // Удар находит и лозу: засада сорвана
        public override void OnHurt(Player.HurtInfo info)
        {
            if (Hidden)
                Rustle(false);
            _still = 0;
        }

        private static void Leaf(Vector2 at, Vector2 velocity, float size, int life)
            => SoAParticles.SpawnDroplet(at, velocity, LeafColors[Main.rand.Next(LeafColors.Length)], size, life, 0.02f, 0.93f);

        private void Rustle(bool hides)
        {
            if (Main.dedServ)
                return;
            SoundEngine.PlaySound(SoundID.Grass with { Pitch = hides ? -0.3f : 0.15f, Volume = 0.7f }, Player.Center);
            for (int i = 0; i < 14; i++)
                Dust.NewDust(Player.position - new Vector2(8f, 40f), Player.width + 16, Player.height + 60, DustID.JungleGrass, 0f, -0.4f, 60, default, 0.9f);
            if (hides)
                return;
            // Лоза разлетается на листья от самого низа до верхушки
            for (int i = 0; i < 34; i++)
            {
                Vector2 at = Player.Bottom - new Vector2(Main.rand.NextFloatDirection() * 16f, Main.rand.NextFloat(150f) * Player.gravDir);
                Leaf(at, (at - Player.Center).SafeNormalize(Vector2.UnitY).RotatedByRandom(0.7f) * Main.rand.NextFloat(1f, 5f), i % 3 == 0 ? 4f : 2f, Main.rand.Next(30, 60));
            }
        }

        // Пока засада в силе, за героем тянутся листья
        private void Trail()
        {
            if (!ShowVisual || !Main.rand.NextBool(AmbushShare > 0.3f ? 3 : 7))
                return;
            float turn = Main.GameUpdateCount * 0.16f + Main.rand.Next(3) * MathHelper.TwoPi / 3f;
            var around = new Vector2(MathF.Cos(turn) * 24f, MathF.Sin(turn) * 28f);
            Leaf(Player.Center + around, Player.velocity * 0.3f + around.RotatedBy(MathHelper.PiOver2) * 0.06f, Main.rand.NextBool(4) ? 4f : 2f, Main.rand.Next(18, 34));
        }

        public override void HideDrawLayers(PlayerDrawSet drawInfo)
        {
            if (!Hidden || drawInfo.headOnlyRender)
                return;
            foreach (PlayerDrawLayer layer in PlayerDrawLayerLoader.Layers)
            {
                if (layer is not RagCloakLayer)
                    layer.Hide();
            }
        }

        #region Лоскуты за спиной

        internal const int Strips = 5, StripNodes = 8;
        private const float StripSegment = 5f;
        private readonly VerletChain[] _strips = new VerletChain[Strips];
        private bool _hung;

        internal VerletChain Strip(int index) => _hung ? _strips[index] : null;

        // Длина своя у каждого: накидка рваная
        internal static int NodesOf(int index) => index switch { 0 => 6, 1 => 8, 2 => 7, 3 => 8, _ => 5 };

        private void UpdateStrips()
        {
            if (!Equipped || !ShowVisual || Player.dead)
            {
                _hung = false;
                return;
            }
            var suit = Player.GetModPlayer<DivingSuitPlayer>();
            Vector2 down = suit.BodyPoint(new Vector2(0f, 20f)) - suit.BodyPoint(Vector2.Zero);
            Vector2 rest = down.SafeNormalize(Vector2.UnitY), behind = new Vector2(-Player.direction, 0f).RotatedBy(Player.fullRotation);
            for (int i = 0; i < Strips; i++)
            {
                _strips[i] ??= new VerletChain(StripNodes, StripSegment);
                Vector2 root = suit.BodyPoint(new Vector2(Player.direction * (3f - i * 3.6f), -12f + i * 1.4f));
                float wave = MathF.Sin(Main.GameUpdateCount * 0.05f + i * 1.7f);
                Vector2 hang = (rest + behind * (0.10f + 0.11f * i + (Player.wet ? 0.07f * wave : 0.02f * wave))).SafeNormalize(rest);
                if (!_hung || Vector2.DistanceSquared(_strips[i][0], root) > 160f * 160f)
                    _strips[i].Reset(root, hang);
                Vector2 pull = Player.wet ? new Vector2(0.03f * wave, 0.05f * Player.gravDir) : new Vector2(0f, 0.32f * Player.gravDir);
                _strips[i].Step(root, hang, -Player.direction * 0.03f, 0.16f, pull, Player.wet ? 0.86f : 0.93f);
            }
            _hung = true;
        }

        #endregion
    }

    // Лоскуты водоросли на спине: каждый — цепочка, кромка с листьями, кое-где синеглазка
    public class RagCloakStripsLayer : PlayerDrawLayer
    {
        private static readonly Color Ink = new(12, 14, 30), Deep = new(15, 62, 68), Leaf = new(41, 119, 89), Lit = new(108, 182, 104), Berry = new(120, 214, 255);

        public override Position GetDefaultPosition() => PlayerDrawLayers.BeforeFirstVanillaLayer;

        public override bool GetDefaultVisibility(PlayerDrawSet drawInfo) => !Main.gameMenu && !drawInfo.headOnlyRender && drawInfo.shadow == 0f
            && !drawInfo.hideEntirePlayer && !drawInfo.drawPlayer.dead && drawInfo.drawPlayer.GetModPlayer<RagCloakPlayer>().Strip(0) != null;

        protected override void Draw(ref PlayerDrawSet drawInfo)
        {
            Player player = drawInfo.drawPlayer;
            var cloak = player.GetModPlayer<RagCloakPlayer>();
            Color light = drawInfo.colorArmorBody;
            Vector2 moved = drawInfo.Position - player.position - Main.screenPosition;
            var cache = drawInfo.DrawDataCache;
            Texture2D pixel = TextureAssets.MagicPixel.Value;
            void Put(Vector2 world, Vector2 size, Color color)
                => cache.Add(new DrawData(pixel, (world + moved).Floor(), CellStroke.Pixel, color, 0f, Vector2.Zero, size, SpriteEffects.None) { ignorePlayerRotation = true });

            Span<Vector2> path = stackalloc Vector2[RagCloakPlayer.StripNodes];
            Color ink = Ink.MultiplyRGB(light), deep = Deep.MultiplyRGB(light), leaf = Leaf.MultiplyRGB(light), lit = Lit.MultiplyRGB(light);
            // Сперва контуры всех лоскутов, потом тела: иначе контур соседа закрашивал бы лист
            for (int pass = 0; pass < 2; pass++)
            {
                for (int i = RagCloakPlayer.Strips - 1; i >= 0; i--)
                {
                    VerletChain strip = cloak.Strip(i);
                    int nodes = RagCloakPlayer.NodesOf(i), phase = i * 3;
                    for (int n = 0; n < nodes; n++)
                        path[n] = strip[n];
                    if (pass == 0)
                    {
                        CellStroke.Walk(path[..nodes], t => t > 0.9f ? 3 : 4, _ => ink, Put);
                        continue;
                    }
                    CellStroke.Walk(path[..nodes], t => t > 0.9f ? 1 : 2, t => ((int)(t * 11f) + phase) % 4 == 0 ? deep : leaf, Put);
                    CellStroke.Walk(path[..nodes], t => ((int)(t * 9f) + phase) % 3 == 0 ? 0 : 1, _ => lit, Put);
                    if (i % 2 == 0)
                        Put(new Vector2(MathF.Floor(path[nodes - 2].X / 2f), MathF.Floor(path[nodes - 2].Y / 2f)) * 2f, new Vector2(4f), Berry);
                }
            }
        }
    }

    // Лоза на месте героя: та же, которой притворяется Воздухан. Вырастает снизу и заслоняет собой
    public class RagCloakLayer : PlayerDrawLayer
    {
        private const int FrameW = 68, FrameH = 160, SwayFrames = 4, EyeFrame = 4, FrameTicks = 14;
        private const float Lift = 40f;                 // комель у ног, а не под полом
        private static Asset<Texture2D> _kelp;

        public override void Load() => _kelp = ModContent.Request<Texture2D>("SoADev/Content/NPCs/Enemies/AirHog_Kelp");
        public override void Unload() => _kelp = null;

        public override Position GetDefaultPosition() => PlayerDrawLayers.AfterLastVanillaLayer;

        public override bool GetDefaultVisibility(PlayerDrawSet drawInfo)
            => !drawInfo.headOnlyRender && drawInfo.shadow == 0f && drawInfo.drawPlayer.GetModPlayer<RagCloakPlayer>().Grown > 0f;

        protected override void Draw(ref PlayerDrawSet drawInfo)
        {
            Player player = drawInfo.drawPlayer;
            var cloak = player.GetModPlayer<RagCloakPlayer>();
            int frame = cloak.HiddenFor < RagCloakPlayer.EyeTicks ? EyeFrame : (int)(Main.GameUpdateCount / FrameTicks + player.whoAmI) % SwayFrames;
            Vector2 center = drawInfo.Position + player.Size / 2f;
            Color light = KelpForestRenderer.ClothLight(center, Lighting.GetColor(center.ToTileCoordinates()));
            // Верхушка идёт от пола вверх: показываем верх кадра на той высоте, до которой дорос
            int shown = (int)(FrameH * SoAEasing.QuadOut(cloak.Grown) / 2f) * 2;
            if (shown <= 0)
                return;
            Vector2 foot = center + new Vector2(0f, (FrameH / 2f - Lift) * player.gravDir) - Main.screenPosition;
            bool upside = player.gravDir < 0f;
            drawInfo.DrawDataCache.Add(new DrawData(_kelp.Value, foot.Floor(), new Rectangle(0, frame * FrameH, FrameW, shown), light, 0f,
                new Vector2(FrameW / 2f, upside ? 0f : shown), 1f, upside ? SpriteEffects.FlipVertically : SpriteEffects.None, 0) { ignorePlayerRotation = true });
        }
    }
}
