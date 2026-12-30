using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.UI;

namespace SoADev.Common.Graphics
{
    // Иконка-ответ в мире вместо строки в чате: над тем, что не поддалось, вспыхивает и дрожит
    // то, что нужно, — ключ над запертым люком, голова босса над печатью, приманка над чашей
    // алтаря. Висит секунду и тает. Только у своего клиента; звук ставит вызывающий
    public class WorldIconPing : ModSystem
    {
        private const int LifeTicks = 75;
        private const int PopTicks = 6;
        private const int ShakeTicks = 16;
        private const int FadeTicks = 22;
        private const float RiseSpeed = 0.25f;   // px/тик вверх
        private const float SameSpotPx = 28f;     // повторный пинг в том же месте перезапускает старый
        private const int MaxPings = 8;

        private struct Ping
        {
            public Vector2 World;
            public Texture2D Texture;
            public Rectangle Frame;
            public Color Glow;
            public bool Shake;
            public int Age;
        }

        private static readonly List<Ping> Pings = new();

        // Иконка предмета (первый кадр, если предмет анимированный)
        public static void ShowItem(Vector2 world, int itemType, bool shake = true, Color? glow = null)
        {
            if (Main.dedServ || itemType <= ItemID.None)
                return;
            Main.instance.LoadItem(itemType);
            Texture2D tex = TextureAssets.Item[itemType].Value;
            Rectangle frame = Main.itemAnimations[itemType] != null
                ? Main.itemAnimations[itemType].GetFrame(tex, 0)
                : tex.Frame();
            Show(world, tex, frame, shake, glow);
        }

        // Значок босса с карты — «это держит он»
        public static void ShowBossHead(Vector2 world, int npcType, bool shake = true, Color? glow = null)
        {
            if (Main.dedServ)
                return;
            int index = NPCID.Sets.BossHeadTextures[npcType];
            if (index < 0 || index >= TextureAssets.NpcHeadBoss.Length || TextureAssets.NpcHeadBoss[index] == null)
                return;
            Texture2D tex = TextureAssets.NpcHeadBoss[index].Value;
            Show(world, tex, tex.Frame(), shake, glow);
        }

        public static void ShowTexture(Vector2 world, string path, bool shake = true, Color? glow = null)
        {
            if (Main.dedServ)
                return;
            Texture2D tex = ModContent.Request<Texture2D>(path, AssetRequestMode.ImmediateLoad).Value;
            Show(world, tex, tex.Frame(), shake, glow);
        }

        public static void Show(Vector2 world, Texture2D texture, Rectangle frame, bool shake, Color? glow)
        {
            if (Main.dedServ || texture == null)
                return;
            var ping = new Ping
            {
                World = world,
                Texture = texture,
                Frame = frame,
                Glow = glow ?? new Color(140, 200, 255),
                Shake = shake,
            };
            for (int k = 0; k < Pings.Count; k++)
            {
                if (Pings[k].Texture == texture && Vector2.DistanceSquared(Pings[k].World, world) < SameSpotPx * SameSpotPx)
                {
                    Pings[k] = ping;
                    return;
                }
            }
            if (Pings.Count >= MaxPings)
                Pings.RemoveAt(0);
            Pings.Add(ping);
        }

        public override void PostUpdateEverything()
        {
            for (int k = Pings.Count - 1; k >= 0; k--)
            {
                Ping p = Pings[k];
                if (++p.Age >= LifeTicks)
                {
                    Pings.RemoveAt(k);
                    continue;
                }
                Pings[k] = p;
            }
        }

        public override void ClearWorld() => Pings.Clear();

        public override void ModifyInterfaceLayers(List<GameInterfaceLayer> layers)
        {
            if (Pings.Count == 0)
                return;
            int index = layers.FindIndex(l => l.Name == "Vanilla: Entity Health Bars");
            layers.Insert(Math.Max(0, index), new LegacyGameInterfaceLayer("SoADev: World Icon Ping", () =>
            {
                Draw(Main.spriteBatch);
                return true;
            }, InterfaceScaleType.Game));
        }

        private static void Draw(SpriteBatch sb)
        {
            Texture2D glowTex = SoAVfx.SoftGlow;
            foreach (Ping p in Pings)
            {
                float fadeIn = Math.Min(1f, p.Age / (float)PopTicks);
                float fadeOut = Math.Min(1f, (LifeTicks - p.Age) / (float)FadeTicks);
                float alpha = fadeIn * fadeOut;

                // Выскакивает с перелётом и оседает
                float scale = p.Age < PopTicks
                    ? MathHelper.Lerp(0.6f, 1.25f, p.Age / (float)PopTicks)
                    : MathHelper.Lerp(1.25f, 1f, Math.Min(1f, (p.Age - PopTicks) / 8f));

                Vector2 offset = new(0f, -p.Age * RiseSpeed);
                if (p.Shake && p.Age < ShakeTicks)
                    offset.X += MathF.Sin(p.Age * 1.7f) * 3f * (1f - p.Age / (float)ShakeTicks);

                Vector2 at = (Main.ReverseGravitySupport(p.World - Main.screenPosition) + offset).Floor();

                // Мягкое пятно позади — иконка не тонет в пёстром фоне
                Color glow = SoAVfx.Additive(p.Glow) * (0.55f * alpha);
                float glowScale = Math.Max(p.Frame.Width, p.Frame.Height) * 2.4f / glowTex.Width * scale;
                sb.Draw(glowTex, at, null, glow, 0f, glowTex.Size() / 2f, glowScale, SpriteEffects.None, 0f);

                sb.Draw(p.Texture, at, p.Frame, Color.White * alpha, 0f, p.Frame.Size() / 2f, scale, SpriteEffects.None, 0f);
            }
        }
    }
}
