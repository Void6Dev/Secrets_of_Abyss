using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.Audio;
using Terraria.Graphics.Shaders;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Common.Graphics.Particles;
using SoADev.Common.Utils;
using SoADev.Content.NPCs.Bosses.KingCrab;
using SoADev.Content.NPCs.Enemies;

namespace SoADev.Content.Projectiles.MotherTongue
{
    // Чаша из-под земли — большой перевёрнутый колокол с клыками. Вырастает под добычей, язык выгибается из неё
    // и хватает, утаскивает внутрь, клыки смыкаются, и чаша расплывается кровью (BloodMelt.fx). Язык бьёт всех, кого задел по длине, клыки — всех, кто над чашей.
    // Боссов и тех, кого нельзя сдвинуть, язык только ранит. Земли под курсором нет — чаша раскрывается в воздухе.
    // Projectile.Center — точка на земле. ai[0] — добыча (-1 — никого), ai[1] — 1, если чаша в земле
    public class MotherTongueMaw : ModProjectile
    {
        private const float CastPx = 420f;              // как далеко от игрока достаёт звон
        private const float GroundDepthPx = 340f;       // глубже под курсором землю не ищем
        private const float AimPx = 130f;               // враг ближе к курсору — чаша вырастет под ним
        private const float LeadTicks = 8f;
        private const float ReachPx = 330f;             // длина языка; текстура длиннее
        private const float EmptyReachPx = 130f;

        private const int EmergeTicks = 12, LashTicks = 7, HoldTicks = 4, DragTicks = 12, ShutTicks = 11, MeltTicks = 30;
        private const int LashAt = EmergeTicks, HoldAt = LashAt + LashTicks, DragAt = HoldAt + HoldTicks, ChompAt = DragAt + DragTicks;
        private const int MeltAt = ChompAt + ShutTicks, SplashAt = MeltAt + 13, TotalTicks = MeltAt + MeltTicks;
        private const int ChompHitTicks = 3;

        private const float TongueDamage = 0.6f, ChompDamage = 1.4f;
        private const float HitWidth = 22f;
        private const float DragSpeedMax = 26f, DragGrip = 0.6f;
        private const float MouthWidth = 116f, MouthAbove = 60f, MouthBelow = 44f;

        // Высота горловины над землёй: спрятана, раскрыта, рывок вверх на смыкании — там же и тает
        private const float HiddenRaise = -62f, OpenRaise = 28f, ChompRaise = 54f;

        private const float GroundSag = 46f, AirSag = 16f;   // в воздухе стекать некуда: кадр кончается под чашей

        // Кадр 168×124, середина горловины — RimPixel. Кадры клыков: 0 сомкнуты, 1 на полпути, 2 раскрыты
        private static readonly Vector2 RimPixel = new(85f, 53f);
        private const int FangFrames = 3;
        private const int ColumnPx = 2;

        private const int Points = 32;

        private static readonly SoundStyle Rise = new("SoADev/Assets/Sounds/Weapons/MotherTongueRise") { Volume = 1f, PitchVariance = 0.06f, MaxInstances = 2 };
        private static readonly SoundStyle Lash = SoundID.Item152 with { Volume = 0.55f, Pitch = -0.35f, PitchVariance = 0.1f, MaxInstances = 3 };
        private static readonly SoundStyle Latch = new("SoADev/Assets/Sounds/Swamp/LeechLatch") { Volume = 0.6f, Pitch = -0.15f, PitchVariance = 0.1f, MaxInstances = 3 };
        private static readonly SoundStyle Chomp = new("SoADev/Assets/Sounds/Weapons/MotherTongueBite") { Volume = 1f, PitchVariance = 0.08f, MaxInstances = 2 };
        private static readonly SoundStyle Swallow = new("SoADev/Assets/Sounds/Swamp/LeechGulp", 1, 2) { Volume = 0.6f, Pitch = -0.5f, MaxInstances = 2 };

        private static readonly SoundStyle Melt = new("SoADev/Assets/Sounds/Swamp/LeechDetach") { Volume = 0.55f, Pitch = -0.5f, PitchVariance = 0.1f, MaxInstances = 2 };

        private static Asset<Texture2D> _front, _tongue;

        private readonly Vector2[] _spine = new Vector2[Points];   // от кончика к корню
        private readonly float[] _along = new float[Points];
        private int _age;
        private Vector2 _tip;                           // куда тянется язык
        private Vector2 _grab;                          // где он схватил
        private bool _holds, _hitHeard, _ate, _frontPass;

        private NPC Prey => Projectile.ai[0] >= 0f && Projectile.ai[0] < Main.maxNPCs ? Main.npc[(int)Projectile.ai[0]] : null;
        private bool Grounded => Projectile.ai[1] > 0f;
        private Vector2 Rim => Projectile.Center - new Vector2(0f, Raise());
        private Vector2 Root => Rim + new Vector2(0f, 6f);
        private float Melted => MathHelper.Clamp((_age - MeltAt) / (float)MeltTicks, 0f, 1f);
        private bool Biting => _age >= ChompAt && _age < ChompAt + ChompHitTicks;

        private static Color Spray => Main.rand.NextBool(3) ? DrownedHauler.BloodFoam : DrownedHauler.BloodWater;
        private static float SprayStep => Main.rand.NextBool(3) ? 4f : 2f;

        public override string Texture => "SoADev/Content/Projectiles/MotherTongue/MotherTongueMaw_Back";

        public override void Load()
        {
            if (Main.dedServ)
                return;
            _front = Mod.Assets.Request<Texture2D>("Content/Projectiles/MotherTongue/MotherTongueMaw_Front");
            _tongue = Mod.Assets.Request<Texture2D>("Content/Projectiles/MotherTongue/MotherTongueMaw_Tongue");
        }

        public override void Unload() => _front = _tongue = null;

        public override void SetStaticDefaults() => ProjectileID.Sets.DrawScreenCheckFluff[Type] = 480;

        public override void SetDefaults()
        {
            Projectile.width = Projectile.height = 40;
            Projectile.friendly = true;
            Projectile.DamageType = DamageClass.Magic;
            Projectile.penetrate = -1;
            Projectile.tileCollide = false;
            Projectile.ignoreWater = true;
            Projectile.hide = true;                     // рисуется дважды: DrawBehind
            Projectile.usesLocalNPCImmunity = true;
            Projectile.localNPCHitCooldown = -1;        // языком — один раз, клыками — ещё один
            Projectile.timeLeft = TotalTicks;
        }

        public override bool ShouldUpdatePosition() => false;

        public override bool? CanCutTiles() => false;

        #region Где вырасти

        // Точка на земле под курсором или под врагом рядом с ним. Дальше CastPx и сквозь стену звон не достаёт
        public static Vector2 Place(Player player, Vector2 cursor, out int prey, out bool grounded)
        {
            Vector2 at = InSight(player, cursor);
            prey = FindPrey(at, at, AimPx);
            Vector2 from = at;
            if (prey >= 0)
                from = new Vector2(Main.npc[prey].Center.X + Main.npc[prey].velocity.X * LeadTicks, Main.npc[prey].Center.Y);
            grounded = TryGround(from, out float y) || prey >= 0 && TryGround(from = Main.npc[prey].Center, out y);
            if (grounded)
                return new Vector2(from.X, y);
            // Под врагом пусто — чаша в воздухе прямо под ним
            return prey >= 0 ? Main.npc[prey].Bottom + new Vector2(0f, OpenRaise) : at + new Vector2(0f, OpenRaise);
        }

        private static Vector2 InSight(Player player, Vector2 cursor)
        {
            Vector2 at = player.MountedCenter, way = cursor - at;
            float length = Math.Min(way.Length(), CastPx);
            Vector2 step = way.SafeNormalize(Vector2.UnitX * player.direction) * 8f;
            for (float gone = 8f; gone <= length; gone += 8f)
            {
                Point tile = (at + step).ToTileCoordinates();
                if (SightVision.BlocksSight(tile.X, tile.Y))
                    break;
                at += step;
            }
            return at;
        }

        private static bool TryGround(Vector2 from, out float y)
        {
            int x = (int)(from.X / 16f), top = (int)(from.Y / 16f);
            y = 0f;
            if (Solid(x, top))
                return false;
            for (int row = top; row <= top + (int)(GroundDepthPx / 16f); row++)
            {
                if (!Solid(x, row) && !Platform(x, row))
                    continue;
                y = Surface(x, row, from.X);
                return true;
            }
            return false;
        }

        private static bool Solid(int x, int y)
        {
            Tile tile = Framing.GetTileSafely(x, y);
            return tile.HasUnactuatedTile && Main.tileSolid[tile.TileType] && !Main.tileSolidTop[tile.TileType];
        }

        private static bool Platform(int x, int y)
        {
            Tile tile = Framing.GetTileSafely(x, y);
            return tile.HasUnactuatedTile && TileID.Sets.Platforms[tile.TileType];
        }

        // Верх блока в столбце worldX с учётом половинок и склонов
        private static float Surface(int x, int y, float worldX)
        {
            Tile tile = Framing.GetTileSafely(x, y);
            float inside = MathHelper.Clamp(worldX - x * 16f, 0f, 16f);
            float down = tile.IsHalfBlock ? 8f : tile.Slope switch
            {
                SlopeType.SlopeDownLeft => inside,
                SlopeType.SlopeDownRight => 16f - inside,
                _ => 0f
            };
            return y * 16f + down;
        }

        // Ближайший к near враг не дальше within от него, до которого можно дотянуться
        private static int FindPrey(Vector2 seenFrom, Vector2 near, float within)
        {
            int best = -1;
            float nearest = within;
            foreach (NPC npc in Main.ActiveNPCs)
            {
                float distance = Vector2.Distance(near, npc.Hitbox.ClosestPointInRect(near));
                if (distance >= nearest || !npc.CanBeChasedBy()
                    || !Collision.CanHitLine(seenFrom, 1, 1, npc.position, npc.width, npc.height))
                    continue;
                nearest = distance;
                best = npc.whoAmI;
            }
            return best;
        }

        #endregion

        public override void AI()
        {
            if (_age == 0)
                Burst();
            _age++;
            if (_age <= DragAt)
                Aim();
            if (_age == LashAt)
                SoundEngine.PlaySound(Lash, Rim);
            if (_age == DragAt)
                Seize();
            if (_age > DragAt && _age < ChompAt)
                Drag();
            if (_age == ChompAt)
                Shut();
            if (_age >= ChompAt && _age < MeltAt)
                Clench();
            Stretch();

            if (Main.dedServ)
                return;
            Lighting.AddLight(Rim, new Vector3(0.5f, 0.09f, 0.08f) * (1f - Melted));
            if (_age >= MeltAt)
                Drip();
            else if (Main.rand.NextBool(4))
                SoAParticles.SpawnBloodDrop(Rim + new Vector2(Main.rand.NextFloat(-52f, 52f), 14f), new Vector2(0f, 0.4f), Spray, SprayStep, 26);
        }

        // ---------- добыча ----------

        private bool Reaches(NPC npc) => Vector2.Distance(Root, npc.Hitbox.ClosestPointInRect(Root)) <= ReachPx;

        // Добыча погибла или ушла до броска — владелец ищет другую, а нет никого — язык хлестнёт впустую
        private void Aim()
        {
            if (Projectile.owner == Main.myPlayer && _age <= HoldAt && Projectile.ai[0] >= 0f
                && (Prey is not { active: true, dontTakeDamage: false } prey || !Reaches(prey)))
            {
                Projectile.ai[0] = FindPrey(Rim - new Vector2(0f, 12f), Rim, ReachPx);
                Projectile.netUpdate = true;
            }
            _tip = Prey is { active: true } target && Reaches(target) ? target.Center : Projectile.Center - new Vector2(0f, OpenRaise + EmptyReachPx);
        }

        private void Seize()
        {
            _grab = _tip;
            _holds = Prey is { active: true, boss: false } prey && prey.knockBackResist > 0f && Reaches(prey);
        }

        private void Drag()
        {
            float t = SoAEasing.QuadIn((_age - DragAt) / (float)DragTicks);
            Vector2 path = Vector2.Lerp(_grab, Root - new Vector2(0f, 14f), t);
            if (!_holds || Prey is not { active: true } prey)
            {
                _tip = _holds ? path : _grab;           // держал и убил — язык уходит с пустым кончиком
                return;
            }
            _tip = prey.Center;
            Pull(prey, path);
        }

        // Клыки сомкнуты — добыча зажата внутри и поднимается вместе с чашей
        private void Clench()
        {
            if (_holds && Prey is { active: true } prey && Vector2.Distance(prey.Center, Rim) < MouthWidth)
                Pull(prey, Rim - new Vector2(0f, 14f));
        }

        // Двигает врага тот, кто им управляет: сервер или одиночная игра
        private static void Pull(NPC prey, Vector2 to)
        {
            if (Main.netMode == NetmodeID.MultiplayerClient)
                return;
            Vector2 pull = (to - prey.Center) * DragGrip;
            if (pull.Length() > DragSpeedMax)
                pull *= DragSpeedMax / pull.Length();
            prey.velocity = Vector2.Lerp(prey.velocity, pull, MathHelper.Clamp(0.35f + prey.knockBackResist, 0f, 1f));
            prey.netUpdate = true;
        }

        private void Shut()
        {
            Array.Clear(Projectile.localNPCImmunity);
            if (Main.dedServ)
                return;
            SoundEngine.PlaySound(Chomp, Rim);
            ScreenShake.Punch(Rim, Vector2.UnitY, 5f, 9f, 14, 900f, "SoAMotherTongueMaw");
            Dirt(6, 4f);
        }

        // ---------- движение ----------

        private float Raise()
        {
            if (_age < EmergeTicks)
                return MathHelper.Lerp(Grounded ? HiddenRaise : OpenRaise, OpenRaise, SoAEasing.BackOut(_age / (float)EmergeTicks, 1.4f));
            if (_age < ChompAt)
                return OpenRaise + 2f * MathF.Sin(_age * 0.9f);
            return MathHelper.Lerp(OpenRaise, ChompRaise, SoAEasing.BackOut(MathHelper.Clamp((_age - ChompAt) / 6f, 0f, 1f), 2.4f));
        }

        // В воздухе прятаться некуда: чаша раздувается из ничего
        private Vector2 Swell()
        {
            return Grounded || _age >= EmergeTicks ? Vector2.One : new Vector2(SoAEasing.BackOut(_age / (float)EmergeTicks));
        }

        private int FangFrame()
        {
            if (_age >= ChompAt)
                return 0;
            if (_age >= ChompAt - 2)
                return 1;
            return _age < 6 ? 0 : _age < 9 ? 1 : 2;
        }

        // Насколько язык высунут, 0..1
        private float Extension()
        {
            if (_age <= LashAt || _age >= ChompAt)
                return 0f;
            if (_age <= HoldAt)
                return SoAEasing.CubicOut((_age - LashAt) / (float)LashTicks);
            return _age <= DragAt || _holds ? 1f : 1f - SoAEasing.QuadIn((_age - DragAt) / (float)DragTicks);
        }

        // Язык выгибается из чаши в сторону от добычи и падает на неё сверху крюком
        private void Stretch()
        {
            float reach = Extension();
            Vector2 root = Root, way = _tip - root;
            float length = way.Length();
            float side = MathF.Abs(way.X) > 12f ? -MathF.Sign(way.X) : Projectile.identity % 2 == 0 ? 1f : -1f;
            float slack = _age <= DragAt ? 1f : 1f - 0.65f * (_age - DragAt) / DragTicks;
            // Добыча рядом с чашей — петля выше и шире, иначе язык сминается в комок
            float near = 1f - MathHelper.Clamp(length / 160f, 0f, 1f);
            Vector2 rise = root + new Vector2(side * (30f + 0.22f * length + 62f * near), -(34f + 0.5f * length + 92f * near)) * slack;
            Vector2 hook = _tip + new Vector2(-side * (34f + 44f * near), -(58f + 62f * near)) * slack;
            float shiver = _age > HoldAt && _age < ChompAt ? 1f : 0f;

            _along[0] = 0f;
            for (int i = 0; i < Points; i++)
            {
                float t = reach * (1f - i / (Points - 1f));     // 0 — корень
                float u = 1f - t;
                Vector2 at = u * u * u * root + 3f * u * u * t * rise + 3f * u * t * t * hook + t * t * t * _tip;
                Vector2 along = 3f * u * u * (rise - root) + 6f * u * t * (hook - rise) + 3f * t * t * (_tip - hook);
                Vector2 across = along.SafeNormalize(Vector2.UnitY).RotatedBy(MathHelper.PiOver2);
                float bow = MathF.Sin(MathHelper.Pi * t);
                _spine[i] = at + across * bow * (MathF.Sin(t * 9f - _age * 0.7f) * 4f + MathF.Sin(t * 15f + _age * 2.4f) * 2f * shiver);
                if (i > 0)
                    _along[i] = _along[i - 1] + Vector2.Distance(_spine[i], _spine[i - 1]);
            }
        }

        #region Урон

        public override bool? CanDamage() => _age > LashAt && _age <= DragAt || Biting ? null : false;

        public override bool? Colliding(Rectangle projHitbox, Rectangle targetHitbox)
        {
            if (Biting)
            {
                // Рывок вверх на смыкании не уносит пасть от того, кто в ней стоит
                Vector2 rim = Projectile.Center - new Vector2(0f, OpenRaise);
                return targetHitbox.Intersects(new Rectangle((int)(rim.X - MouthWidth / 2f), (int)(rim.Y - MouthAbove), (int)MouthWidth, (int)(MouthAbove + MouthBelow)));
            }
            float at = 0f;
            for (int i = 0; i < Points - 1; i++)
                if (Collision.CheckAABBvLineCollision(targetHitbox.TopLeft(), targetHitbox.Size(), _spine[i], _spine[i + 1], HitWidth, ref at))
                    return true;
            return false;
        }

        public override void ModifyHitNPC(NPC target, ref NPC.HitModifiers modifiers)
        {
            modifiers.SourceDamage *= Biting ? ChompDamage : TongueDamage;
            modifiers.HitDirectionOverride = Projectile.Center.X >= target.Center.X ? 1 : -1;
            if (Biting)
                modifiers.Knockback *= 0.2f;
        }

        public override void OnHitNPC(NPC target, NPC.HitInfo hit, int damageDone)
        {
            if (Main.dedServ)
                return;
            if (Biting)
            {
                if (!_ate)
                    SoundEngine.PlaySound(Swallow, Rim);
                _ate = true;
                Blood(Rim - new Vector2(0f, 10f), 20, 3.5f, 8f);
                return;
            }
            if (!_hitHeard)
                SoundEngine.PlaySound(Latch, target.Center);
            _hitHeard = true;
            Blood(target.Hitbox.ClosestPointInRect(_spine[0]), 10, 3f, 2.5f);
        }

        #endregion

        #region Частицы

        private void Burst()
        {
            if (Main.dedServ)
                return;
            SoundEngine.PlaySound(Rise, Projectile.Center);
            Blood(Projectile.Center, 14, 4f, 6f);
            if (!Grounded)
                return;
            ToothbreakerClub.CrackGround(Projectile.Center, 3);
            Dirt(12, 6f);
        }

        private void Dirt(int count, float speed)
        {
            if (Main.dedServ || !Grounded)
                return;
            Color ground = King_crab.GroundColor(Projectile.Center);
            for (int i = 0; i < count; i++)
            {
                float x = Main.rand.NextFloat(-1f, 1f);
                Vector2 at = Projectile.Center + new Vector2(x * 58f, -4f);
                SoAParticles.SpawnTileChunk(at, new Vector2(x * 3f, -Main.rand.NextFloat(speed * 0.5f, speed)),
                    (int)(at.X / 16f), (int)((Projectile.Center.Y + 4f) / 16f), ground, 60);
            }
            for (int side = -1; side <= 1; side += 2)
                SoAParticles.SpawnPuff(Projectile.Center + new Vector2(side * 56f, -10f), new Vector2(side * 1.4f, -0.2f), ground, 2, 0.75f, 26);
        }

        // Чаша стекает: капли срываются с кромки, посередине стекания снизу плещет лужа
        private void Drip()
        {
            if (_age == MeltAt)
                SoundEngine.PlaySound(Melt, Rim);
            if (_age == SplashAt && Grounded)
                SoAImpactFx.Crown(Projectile.Center, 150f, 52f, 0f, 30);
            if (Melted < 0.7f)
                for (int i = 0; i < 2; i++)
                    SoAParticles.SpawnBloodDrop(Rim + new Vector2(Main.rand.NextFloat(-60f, 60f), Main.rand.NextFloat(-20f, 34f) + 40f * Melted),
                        new Vector2(Main.rand.NextFloat(-0.5f, 0.5f), Main.rand.NextFloat(0.5f, 2.5f)), Spray, SprayStep, Main.rand.Next(20, 34));
        }

        private static void Blood(Vector2 at, int count, float spread, float up)
        {
            for (int i = 0; i < count; i++)
                SoAParticles.SpawnBloodDrop(at + new Vector2(Main.rand.NextFloat(-1f, 1f) * spread * 5f, 0f),
                    new Vector2(Main.rand.NextFloat(-spread, spread), -Main.rand.NextFloat(up * 0.2f, up)), Spray, SprayStep, Main.rand.Next(24, 42));
        }

        #endregion

        #region Рисунок

        // Два прохода за кадр: глотка и дальние клыки — за блоками и врагами, язык и передняя стенка — поверх врагов
        public override void DrawBehind(int index, List<int> behindNPCsAndTiles, List<int> behindNPCs,
            List<int> behindProjectiles, List<int> overPlayers, List<int> overWiresUI)
        {
            _frontPass = false;
            behindNPCsAndTiles.Add(index);
            behindProjectiles.Add(index);
        }

        public override bool PreDraw(ref Color lightColor)
        {
            if (_age == 0)
                return false;
            // Темнеет вместе с миром, но не до конца: ночью чаша должна читаться
            Color light = Color.Lerp(Lighting.GetColor((Rim - new Vector2(0f, 12f)).ToTileCoordinates()), Color.White, 0.35f);
            if (!_frontPass)
            {
                _frontPass = true;
                DrawBack(light);
                return false;
            }
            DrawTongue(light);
            if (_age < MeltAt)
            {
                DrawFront(light);
                return false;
            }
            BeginMelt(_front.Value);
            DrawFront(light);
            SoAVfx.EndPixelBatch(Main.spriteBatch);
            return false;
        }

        private void DrawBack(Color light)
        {
            Texture2D tex = Terraria.GameContent.TextureAssets.Projectile[Type].Value;
            if (_age >= MeltAt)
                BeginMelt(tex);
            Main.EntitySpriteDraw(tex, (Rim - Main.screenPosition).Floor(), tex.Frame(1, FangFrames, 0, FangFrame()), light, 0f, RimPixel, Swell(), SpriteEffects.None);
            if (_age >= MeltAt)
                SoAVfx.EndPixelBatch(Main.spriteBatch);
        }

        private void BeginMelt(Texture2D tex)
        {
            Rectangle frame = tex.Frame(1, FangFrames, 0, FangFrame());
            MiscShaderData shader = GameShaders.Misc["SoADev:BloodMelt"];
            EffectParameterCollection set = shader.Shader.Parameters;
            set["uTexSize"].SetValue(tex.Size());
            set["uFrame"].SetValue(new Vector4(frame.X, frame.Y, frame.Width, frame.Height));
            set["uProgress"].SetValue(Melted);
            set["uSag"].SetValue(Grounded ? GroundSag : AirSag);
            set["uSeed"].SetValue(Projectile.identity % 50 * 3.7f);
            SoAVfx.BeginPixelImmediate(Main.spriteBatch);
            shader.Apply();
        }

        private void DrawTongue(Color light)
        {
            if (_age <= LashAt || _age >= ChompAt || _along[Points - 1] < 6f)
                return;
            Color deep = light.MultiplyRGB(new Color(70, 40, 60));
            SoAVfx.BeginPixelImmediate(Main.spriteBatch);
            // У корня язык темнеет: выходит из глубины чаши
            SpriteSpine.Draw(_tongue.Value, _tongue.Value.Bounds, _spine, _along, ReadOnlySpan<float>.Empty, _tip.X > Projectile.Center.X,
                i => Color.Lerp(deep, light, MathHelper.Clamp((_along[Points - 1] - _along[i]) / 34f, 0f, 1f)));
            SoAVfx.EndPixelBatch(Main.spriteBatch);
        }

        // Передняя стенка рисуется поверх блоков, поэтому каждый столбец обрезан по земле под ним
        private void DrawFront(Color light)
        {
            Texture2D tex = _front.Value;
            Rectangle frame = tex.Frame(1, FangFrames, 0, FangFrame());
            Vector2 rim = Rim.Floor();
            if (!Grounded)
            {
                Main.EntitySpriteDraw(tex, rim - Main.screenPosition.Floor(), frame, light, 0f, RimPixel, Swell(), SpriteEffects.None);
                return;
            }
            Vector2 corner = rim - RimPixel.Floor();
            int start = 0, startHeight = VisibleHeight(corner, 0, frame.Height);
            for (int x = ColumnPx; x <= frame.Width; x += ColumnPx)
            {
                int height = x < frame.Width ? VisibleHeight(corner, x, frame.Height) : -1;
                if (height == startHeight)
                    continue;
                if (startHeight > 0)
                    Main.EntitySpriteDraw(tex, (corner + new Vector2(start, 0f) - Main.screenPosition).Floor(),
                        new Rectangle(frame.X + start, frame.Y, x - start, startHeight), light, 0f, Vector2.Zero, 1f, SpriteEffects.None);
                start = x;
                startHeight = height;
            }
        }

        // Сколько пикселей столбца над землёй. Ищем от уровня чаши: вверх, если там блок, иначе вниз
        private int VisibleHeight(Vector2 corner, int x, int full)
        {
            const int MaxTiles = 5;
            float worldX = corner.X + x + 1f;
            int tileX = (int)(worldX / 16f), row = (int)((Projectile.Center.Y - 2f) / 16f);
            if (Solid(tileX, row))
            {
                for (int i = 0; i < MaxTiles && Solid(tileX, row - 1); i++)
                    row--;
            }
            else
            {
                int limit = row + MaxTiles;
                while (row < limit && !Solid(tileX, row))
                    row++;
                if (row == limit)
                    return full;
            }
            int height = (int)(Surface(tileX, row, worldX) - corner.Y);
            return Math.Clamp(height / 2 * 2, 0, full);
        }

        #endregion
    }
}
