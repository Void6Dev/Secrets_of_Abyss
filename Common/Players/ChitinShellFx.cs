using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.DataStructures;
using Terraria.GameContent;
using Terraria.Graphics.Shaders;
using Terraria.ModLoader;

namespace SoADev.Common.Players
{
    // Что сейчас происходит с панцирем на игроке: разлом (Tick от начала) или рост.
    // Split — строка кадра в арт-пикселях: выше неё треснувший лист, ниже целый
    public readonly record struct ShellFx(bool Break, float Tick, float Split, float Strength, int Seed);

    // Накладка поверх хитиновой брони: панцирь лопается кусками или нарастает заново (Assets/Effects/ChitinShell.fx).
    // Копия каждого куска брони ложится сразу за ним самим, поэтому рука остаётся поверх груди,
    // а краска игрока продолжает работать на броне под накладкой
    public class ChitinShellFx : ModSystem
    {
        // Шейдеры брони ищутся по предмету, а своего предмета у накладки нет: отрицательных типов не бывает
        private const int BreakKey = -86001;
        private const int BreakDyedKey = -86002;
        private const int MoltKey = -86003;

        private static readonly Vector2 Chest = new(10f, 16f);     // арт-пиксели кадра 20x28

        private static int _breakShader;
        private static int _breakDyedShader;
        private static int _moltShader;

        public override void SetStaticDefaults()
        {
            if (Main.dedServ)
                return;
            _breakShader = Bind(BreakKey, "BreakPass");
            _breakDyedShader = Bind(BreakDyedKey, "BreakDyedPass");
            _moltShader = Bind(MoltKey, "MoltPass");
        }

        private int Bind(int key, string pass)
        {
            GameShaders.Armor.BindShader(key, new ShellShader(
                Mod.Assets.Request<Effect>("Assets/Effects/ChitinShell", AssetRequestMode.ImmediateLoad), pass));
            return GameShaders.Armor.GetShaderIdFromItemId(key);
        }

        // Листы брони: какой надет → каким станет (рост) или из какого режутся куски (разлом)
        public static void Cover(List<DrawData> cache, ShellFx fx, Dictionary<Texture2D, Texture2D> sheets)
        {
            for (int i = cache.Count - 1; i >= 0; i--)
            {
                DrawData old = cache[i];
                if (old.texture == null || !sheets.TryGetValue(old.texture, out Texture2D sheet))
                    continue;

                DrawData cover = old;
                cover.texture = sheet;
                bool chunks = fx.Break && old.shader == 0;
                cover.shader = chunks ? _breakShader : fx.Break ? _breakDyedShader : _moltShader;
                cache.Insert(i + 1, cover);
                if (chunks || sheet == old.texture || old.sourceRect is not Rectangle frame)
                    continue;

                // Ниже Split — другой лист, и с краской игрока: режем сам кадр, а стык прячет накладка.
                // Краску на куски из шейдера не перенести, поэтому крашеная броня и лопается так же, по строкам
                int split = Math.Clamp((int)fx.Split * 2, 0, frame.Height);
                DrawData grown = old;
                grown.texture = sheet;
                cache[i] = Rows(old, frame, 0, split);
                cache.Insert(i + 1, Rows(grown, frame, split, frame.Height));
            }
        }

        // Строки кадра [from, to) на их же месте. Перевёрнутый спрайт зеркалит кадр внутри прямоугольника
        private static DrawData Rows(DrawData data, Rectangle frame, int from, int to)
        {
            int skipped = data.effect.HasFlag(SpriteEffects.FlipVertically) ? frame.Height - to : from;
            data.sourceRect = new Rectangle(frame.X, frame.Y + from, frame.Width, to - from);
            data.origin.Y -= skipped;
            return data;
        }

        private class ShellShader : ArmorShaderData
        {
            public ShellShader(Asset<Effect> shader, string pass) : base(shader, pass)
            {
            }

            public override void Apply(Entity entity, DrawData? drawData = null)
            {
                if (entity is Player player && player.GetModPlayer<ChitinSetPlayer>().ShellFx is ShellFx fx)
                {
                    EffectParameterCollection p = Shader.Parameters;
                    p["uTick"].SetValue(fx.Tick);
                    p["uSplit"].SetValue(fx.Split);
                    p["uStrength"].SetValue(fx.Strength);
                    p["uSeed"].SetValue((float)fx.Seed);
                    p["uCenter"].SetValue(Chest);
                }
                base.Apply(entity, drawData);
            }
        }
    }
}
