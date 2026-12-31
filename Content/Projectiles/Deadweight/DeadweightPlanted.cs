using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Common.Graphics.Particles;
using SoADev.Common.Utils;
using SoADev.Common.Weapons;
using SoADev.Content.Items.Weapons;
using SoADev.Content.NPCs.Enemies;

namespace SoADev.Content.Projectiles
{
    // Свая, вбитая в землю правой кнопкой. Стоит сама, руки у игрока свободны:
    //  - волна от удара (DeadweightWave) дошла до неё — гудит и гонит свои волны в обе стороны;
    //  - вторая ПКМ выдёргивает: из ямы бьёт столб воды, ранит и подбрасывает;
    //  - время вышло или из-под неё выкопали землю — уходит вниз.
    // Фазы меняет только владелец. ai[0] — PostState, ai[1] — сколько раз прогудела.
    // Projectile.Bottom — точка на земле, куда вбита
    public class DeadweightPlanted : ModProjectile
    {
        private enum PostState { Planting, Planted, Pulled, Sinking }

        private const int RaiseTicks = 12;
        private const int DriveTicks = 6;
        private const int StandTicks = 480;
        private const int PullTicks = 16;
        private const int SinkTicks = 26;

        private const float Reach = 46f;          // от игрока до сваи
        private const int SearchUp = 3;           // тайлов от ног, где ищем землю
        private const int SearchDown = 4;
        private const int HeadroomTiles = 4;
        private const float Buried = 32f;         // столько пикселей сваи в земле
        private const float RaiseHeight = 26f;
        private const float HeldCloser = 24f;     // на замахе свая ближе к игроку: древко идёт через кисти
        private const float StandHeight = 84f;

        private const float RingWaveDamageMult = 0.5f;
        private const float RingReach = 24f;
        private const int RingCooldown = 12;      // две волны одного удара — один гул
        private const int SwayTicks = 40;

        private const int GeyserHitTicks = 8;
        private const float GeyserWidth = 104f;
        private const float GeyserHeight = 112f;
        // Отдача столба вся идёт вверх; у кого отдачи нет (боссы), тот остаётся на месте
        private const float TossKnockbackMult = 1.5f;

        // Точки спрайта 96×96: низ рукояти и боёк. Спрайт лежит по диагонали, стоймя — поворот на -45°
        private static readonly Vector2 FootPixel = new(4f, 91f);
        private static readonly Vector2 HeadPixel = new(66f, 29f);
        private const float Upright = -MathHelper.PiOver4;
        private const float DrawScale = 1f;

        private static readonly Color Glow = new(255, 70, 50, 0);
        private static readonly Color MudDust = new(96, 74, 62);
        private static readonly SoundStyle Toll = new("SoADev/Assets/Sounds/Tide/DrownedBell") { Volume = 0.5f, Pitch = 0.35f, MaxInstances = 2 };

        private PostState _shownState;
        private int _timer;
        private int _seenRings;
        private int _sinceRing = SwayTicks;
        private readonly DeadweightTackle _tackle = new();

        private PostState State => (PostState)Projectile.ai[0];
        private Player Owner => Main.player[Projectile.owner];
        private Vector2 Ground => Projectile.Bottom;
        private Vector2 Head => Ground + new Vector2(0f, Buried - (FootPixel - HeadPixel).Length() * DrawScale);

        private static Color Spray => Main.rand.NextBool(3) ? DrownedHauler.BloodFoam : DrownedHauler.BloodWater;
        private static float SprayStep => Main.rand.NextBool(3) ? 4f : 2f;

        public override string Texture => Deadweight.HeldTexturePath;

        public override void SetDefaults()
        {
            Projectile.width = 24;
            Projectile.height = (int)StandHeight;
            Projectile.friendly = true;
            Projectile.DamageType = DamageClass.Melee;
            Projectile.penetrate = -1;
            Projectile.tileCollide = false;
            Projectile.ignoreWater = true;
            Projectile.usesLocalNPCImmunity = true;
            Projectile.localNPCHitCooldown = -1;
            Projectile.hide = true; // рисуется за тайлами: закопанный конец не виден
            Projectile.timeLeft = RaiseTicks + DriveTicks + StandTicks + PullTicks + SinkTicks + 120;
        }

        public override bool ShouldUpdatePosition() => false;

        #region Вызовы от предмета и волны

        public static DeadweightPlanted FindOwned(Player player)
        {
            foreach (Projectile projectile in Main.ActiveProjectiles)
                if (projectile.owner == player.whoAmI && projectile.ModProjectile is DeadweightPlanted post)
                    return post;
            return null;
        }

        // Земля или настил перед игроком, и над ними есть место для сваи
        public static bool TryFindGround(Player player, int direction, out Vector2 ground)
        {
            int x = (int)((player.Center.X + direction * Reach) / 16f);
            int feet = (int)((player.Bottom.Y + 2f) / 16f);
            ground = default;
            for (int y = feet - SearchUp; y <= feet + SearchDown; y++)
            {
                if (!WorldGen.InWorld(x, y, HeadroomTiles + 2) || !WaterShore.Standable(x, y) || WaterShore.BlocksFall(x, y - 1))
                    continue;
                for (int above = 2; above <= HeadroomTiles; above++)
                    if (WaterShore.BlocksFall(x, y - above))
                        return false;
                ground = new Vector2(x * 16f + 8f, y * 16f + (Main.tile[x, y].IsHalfBlock ? 8f : 0f));
                return true;
            }
            return false;
        }

        public bool CanPull => State == PostState.Planted;

        // Только у владельца
        public void Pull() => Enter(PostState.Pulled);

        // Волна задела сваю. Только у владельца; true — эта волна своё отзвонила
        public static bool TryRing(Projectile wave)
        {
            if (FindOwned(Main.player[wave.owner]) is not { State: PostState.Planted } post)
                return false;
            if (Math.Abs(wave.Center.X - post.Ground.X) > RingReach
                || wave.Bottom.Y < post.Head.Y || wave.position.Y > post.Ground.Y + 8f)
                return false;

            if (post._sinceRing >= RingCooldown)
            {
                post.Projectile.ai[1]++;
                post.Projectile.netUpdate = true;
                for (int side = -1; side <= 1; side += 2)
                    DeadweightWave.Spawn(post.Projectile, post.Ground, side, RingWaveDamageMult, fromPost: true);
            }
            return true;
        }

        #endregion

        private void Enter(PostState state)
        {
            Projectile.ai[0] = (float)state;
            Projectile.netUpdate = true;
        }

        public override void AI()
        {
            Player owner = Owner;
            bool mine = Projectile.owner == Main.myPlayer;
            if (mine && (!owner.active || owner.dead))
            {
                Projectile.Kill();
                return;
            }

            // Смена фазы приходит и от своей логики, и пакетом — обрабатывается одинаково
            if (State != _shownState)
            {
                _shownState = State;
                _timer = 0;
                if (State == PostState.Planted)
                    DriveEffects();
                else if (State == PostState.Pulled)
                    GeyserEffects();
                else if (State == PostState.Sinking)
                    SoundEngine.PlaySound(SoundID.WormDigQuiet with { Volume = 0.7f, Pitch = -0.4f }, Ground);
            }
            _timer++;
            _sinceRing++;
            if ((int)Projectile.ai[1] != _seenRings)
            {
                _seenRings = (int)Projectile.ai[1];
                _sinceRing = 0;
                RingEffects();
                _tackle.Push(new Vector2(Main.rand.NextBool() ? 5f : -5f, -4f));
            }

            switch (State)
            {
                case PostState.Planting:
                    HoldArms(owner);
                    if (mine && _timer >= RaiseTicks + DriveTicks)
                        Enter(PostState.Planted);
                    break;
                case PostState.Planted:
                    Standing();
                    if (mine && (_timer >= StandTicks || !OnGround()))
                        Enter(PostState.Sinking);
                    break;
                case PostState.Pulled:
                    if (_timer < PullTicks - 4)
                        WeaponPose.Apply(owner, ArmPose.Both(-MathHelper.Pi * 0.8f, -MathHelper.Pi * 0.7f), enterTicks: 4);
                    if (mine && _timer >= PullTicks)
                        Projectile.Kill();
                    break;
                case PostState.Sinking:
                    if (!Main.dedServ && Main.rand.NextBool(2))
                        SoAParticles.SpawnBloodDrop(Ground + new Vector2(Main.rand.NextFloat(-14f, 14f), -2f),
                            new Vector2(Main.rand.NextFloat(-1f, 1f), -Main.rand.NextFloat(0.8f, 2.4f)), Spray, SprayStep, 24);
                    if (mine && _timer >= SinkTicks)
                        Projectile.Kill();
                    break;
            }

            if (!Main.dedServ)
            {
                Pose(out Vector2 foot, out float rotation, out float scale);
                _tackle.Step(foot + (DeadweightTackle.HookPixel - FootPixel).RotatedBy(rotation) * scale, scale, onGround: false);
            }
        }

        // Руки поднимают сваю и вгоняют её вниз вместе со спрайтом
        private void HoldArms(Player owner)
        {
            owner.ChangeDir(Ground.X >= owner.Center.X ? 1 : -1);
            float raise = SoAEasing.CubicOut(WeaponPose.Phase(_timer, 0f, RaiseTicks));
            float drive = SoAEasing.QuadIn(WeaponPose.Phase(_timer, RaiseTicks, DriveTicks));
            float arm = MathHelper.Lerp(MathHelper.Lerp(-MathHelper.Pi * 0.4f, -MathHelper.Pi * 0.65f, raise), -MathHelper.Pi * 0.38f, drive);
            WeaponPose.Apply(owner, ArmPose.Both(arm, arm + 0.2f), enterTicks: 4);
        }

        private bool OnGround()
        {
            int x = (int)(Ground.X / 16f), y = (int)((Ground.Y + 2f) / 16f);
            return WaterShore.Standable(x, y);
        }

        private void Standing()
        {
            if (Main.dedServ)
                return;
            Lighting.AddLight(Head, 0.3f, 0.07f, 0.05f);
            if (Main.rand.NextBool(9))
                SoAParticles.SpawnBloodDrop(Head + new Vector2(Main.rand.NextFloat(-14f, 14f), Main.rand.NextFloat(0f, 14f)),
                    new Vector2(0f, 0.4f), Spray, SprayStep, 34);
        }

        #region Эффекты

        private void DriveEffects()
        {
            if (Main.dedServ)
                return;
            SoundEngine.PlaySound(SoundID.DD2_MonkStaffGroundImpact with { Volume = 0.9f, Pitch = -0.35f }, Ground);
            SoundEngine.PlaySound(SoundID.Item70 with { Volume = 0.5f }, Ground);
            if (Projectile.owner == Main.myPlayer)
                ScreenShake.Punch(Ground, Vector2.UnitY, 4f, 6f, 14, 1000f, FullName);
            ToothbreakerClub.CrackGround(Ground, 1);
            Chunks(3, 5f);
            for (int i = 0; i < 5; i++)
                SoAParticles.SpawnSmoke(Ground + new Vector2(Main.rand.NextFloat(-12f, 12f), 0f),
                    new Vector2(Main.rand.NextFloat(-2.5f, 2.5f), -Main.rand.NextFloat(0.3f, 1f)), MudDust, 10f, 36f, 0.4f, 45);
            Splash(12, 3f, 5f);
        }

        private void RingEffects()
        {
            if (Main.dedServ)
                return;
            SoundEngine.PlaySound(Toll, Head);
            SoAImpactFx.Crown(Ground, 150f, 60f, 0f, 24);
            SoAParticles.SpawnGlint(Head, DrownedHauler.BloodFoam, 30f, 14);
            SoAParticles.AddLight(Head, new Color(255, 90, 70), 0.9f, 16);
            // Гул стряхивает воду с камня во все стороны
            for (int i = 0; i < 14; i++)
                SoAParticles.SpawnBloodDrop(Head, Main.rand.NextVector2CircularEdge(1f, 1f) * Main.rand.NextFloat(1.5f, 4.5f), Spray, SprayStep, 28);
        }

        private void GeyserEffects()
        {
            if (Main.dedServ)
                return;
            SoundEngine.PlaySound(SoundID.Item70 with { Volume = 0.8f, Pitch = 0.1f }, Ground);
            SoundEngine.PlaySound(SoundID.Splash with { Volume = 1f, Pitch = -0.4f }, Ground);
            if (Projectile.owner == Main.myPlayer)
                ScreenShake.Punch(Ground, -Vector2.UnitY, 5f, 6f, 16, 1000f, FullName);
            SoAImpactFx.Crown(Ground, 200f, GeyserHeight, 0f, 30);
            Chunks(4, 7.5f);
            Splash(30, 4f, 10f);
            SoAParticles.AddLight(Ground - new Vector2(0f, 30f), new Color(255, 90, 70), 1f, 18);
        }

        private void Chunks(int count, float speed)
        {
            int tileX = (int)(Ground.X / 16f), tileY = (int)((Ground.Y + 2f) / 16f);
            for (int i = 0; i < count; i++)
                SoAParticles.SpawnTileChunk(Ground + new Vector2(Main.rand.NextFloat(-14f, 14f), -4f),
                    new Vector2(Main.rand.NextFloat(-3f, 3f), -Main.rand.NextFloat(speed * 0.5f, speed)), tileX, tileY, MudDust, 70);
        }

        private void Splash(int count, float spread, float height)
        {
            for (int i = 0; i < count; i++)
            {
                float side = Main.rand.NextFloat(-1f, 1f);
                SoAParticles.SpawnBloodDrop(Ground + new Vector2(side * 18f, -4f),
                    new Vector2(side * spread, -Main.rand.NextFloat(height * 0.25f, height)), Spray, SprayStep, Main.rand.Next(26, 46));
            }
        }

        #endregion

        #region Столб воды

        public override bool? CanDamage() => State == PostState.Pulled && _timer <= GeyserHitTicks ? null : false;

        public override bool? Colliding(Rectangle projHitbox, Rectangle targetHitbox)
            => new Rectangle((int)(Ground.X - GeyserWidth / 2f), (int)(Ground.Y - GeyserHeight), (int)GeyserWidth, (int)GeyserHeight + 8)
                .Intersects(targetHitbox);

        public override void ModifyHitNPC(NPC target, ref NPC.HitModifiers modifiers)
        {
            // Направление 0: отдача чисто вертикальная и уходит остальным в обычном пакете удара
            modifiers.HitDirectionOverride = 0;
            modifiers.Knockback *= TossKnockbackMult;
        }

        #endregion

        public override void DrawBehind(int index, List<int> behindNPCsAndTiles, List<int> behindNPCs,
            List<int> behindProjectiles, List<int> overPlayers, List<int> overWiresUI)
            => behindNPCsAndTiles.Add(index);

        // Где низ сваи, как она наклонена и насколько выросла в этом тике
        private void Pose(out Vector2 foot, out float rotation, out float scale)
        {
            float lift = 0f, closer = 0f, tilt = 0f;
            scale = 1f;
            switch (State)
            {
                case PostState.Planting:
                    float raise = WeaponPose.Phase(_timer, 0f, RaiseTicks);
                    float drive = SoAEasing.QuadIn(WeaponPose.Phase(_timer, RaiseTicks, DriveTicks));
                    lift = Buried + RaiseHeight * SoAEasing.CubicOut(raise);
                    lift = MathHelper.Lerp(lift, 0f, drive);
                    int toOwner = Math.Sign(Owner.Center.X - Ground.X);
                    closer = toOwner * HeldCloser * (1f - drive);
                    tilt = toOwner * 0.5f * (1f - SoAEasing.CubicOut(raise));
                    scale = MathHelper.Lerp(0.3f, 1f, SoAEasing.CubicOut(raise));
                    break;
                case PostState.Pulled:
                    float pull = WeaponPose.Phase(_timer, 0f, PullTicks);
                    lift = 120f * SoAEasing.QuadOut(pull);
                    scale = 1f - SoAEasing.CubicIn(pull);
                    break;
                case PostState.Sinking:
                    lift = -(StandHeight + 16f) * SoAEasing.QuadIn(WeaponPose.Phase(_timer, 0f, SinkTicks));
                    tilt = (float)Math.Sin(_timer * 1.7f) * 0.02f;
                    break;
            }

            float ring = RingFade;
            tilt += (float)Math.Sin(_sinceRing * 0.9f) * 0.07f * ring * ring;
            foot = Ground + new Vector2(closer, Buried - lift);
            rotation = Upright + tilt;
            scale *= DrawScale;
        }

        private float RingFade => 1f - Math.Min(_sinceRing / (float)SwayTicks, 1f);

        public override bool PreDraw(ref Color lightColor)
        {
            Pose(out Vector2 foot, out float rotation, out float scale);
            Texture2D tex = TextureAssets.Projectile[Type].Value;
            Vector2 position = foot - Main.screenPosition;
            Color light = Lighting.GetColor(Head.ToTileCoordinates());
            Main.EntitySpriteDraw(tex, position, null, light, rotation, FootPixel, scale, SpriteEffects.None, 0);
            float ring = RingFade;
            if (ring > 0f)
                Main.EntitySpriteDraw(SilhouetteCache.Get(tex), position, null, Glow * (0.6f * ring * ring), rotation, FootPixel,
                    scale, SpriteEffects.None, 0);
            _tackle.Draw(light, scale, Vector2.Zero);
            return false;
        }
    }
}
