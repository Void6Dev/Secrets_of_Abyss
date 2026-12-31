using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using SoADev.Common.Graphics.Particles;
using SoADev.Content.NPCs.Enemies;
using Terraria;
using Terraria.GameContent;
using Terraria.ModLoader;
using Terraria.ModLoader.IO;

namespace SoADev.Common.Utils
{
    // Горы лежат атласами: Assets/Gores/<Моб>.png — один ряд одинаковых ячеек, по куску в ячейке,
    // слева направо в порядке имён из списка ниже. Ширина ячейки = ширина PNG / число имён.
    // Где кусок стоит внутри ячейки — неважно: прозрачные края срезаются при загрузке.
    // Гор получает имя <Моб><Кусок>; зеркальный двойник с суффиксом L делается сам.
    //
    // Режем на отдельные текстуры, а не через Gore.Frame: ваниль считает столкновения гора по
    // размеру всей текстуры, и кусок из атласа висел бы над полом
    [Autoload(Side = ModSide.Client)]
    public sealed class GoreAtlases : ModSystem
    {
        private const string Folder = "Assets/Gores/";

        // Мясо разорванного давлением (PressureBurstPlayer). Первые три куска торчат и из швов тела.
        // Стоят выше списка: статические поля заполняются по порядку
        public const string FleshAtlas = "PressureBurst";
        public static readonly string[] Flesh = ["Meat1", "Meat2", "Meat3", "Ribs", "Bone", "Guts", "Eye", "Skin"];

        private static readonly (string Atlas, string[] Pieces)[] Atlases =
        [
            ("BarnacleCannoneer", Names(BodyGores.BarnacleCannoneer)),
            ("CrabKnight", Names(BodyGores.CrabKnight)),
            ("CrabMage", Names(BodyGores.CrabMage)),
            ("DrownedElder", ["Arm", "Foot", "Hat", "Net", "PostButt", "PostHead"]),
            ("DrownedHarpooner", ["Helmet", "Tank", "Torso", "LegBack", "LegFront"]),
            ("DrownedHauler", ["Coil", "Hat"]),
            ("DrownedVillager", Names(BodyGores.DrownedVillager)),
            ("Eel", ["Head", "Body", "Tail"]),
            ("LavaWorm", ["Stone1", "Stone2", "Stone3", "Stone4", "Stone5", "Stone6", "HookUp", "HookLow"]),
            ("LighthouseKeeper", Names(BodyGores.LighthouseKeeper)),
            ("Fibber", Names(BodyGores.Fibber)),
            ("GorgonStar", Names(BodyGores.GorgonStar)),
            ("AirHog", Names(BodyGores.AirHog)),
            (FleshAtlas, Flesh),
            ("ShadowJelly", Names(BodyGores.ShadowJelly)),
            ("Stingray", Names(BodyGores.Stingray)),
            ("SwampPiranha", Names(BodyGores.SwampPiranha)),
            ("TideCrab", Names(BodyGores.TideCrab)),
        ];

        private readonly List<AtlasGore> _gores = new();
        private readonly List<Asset<Texture2D>> _cut = new();

        private static string[] Names(BodyGores.Piece[] pieces) => pieces.Select(piece => piece.Name).ToArray();

        // Куски со своим поведением; остальные — простые горы
        private static AtlasGore Create(string atlas, string piece) => (atlas, piece) switch
        {
            ("DrownedHarpooner", "Helmet") => new DiverHelmetGore(),
            (FleshAtlas, _) => new FleshGore(FleshGore.Blood),
            ("ShadowJelly", _) => new FleshGore(new Color(74, 40, 112)),
            _ => new AtlasGore(),
        };

        public override void Load()
        {
            foreach ((string atlas, string[] pieces) in Atlases)
            {
                for (int i = 0; i < pieces.Length; i++)
                {
                    foreach (bool mirrored in new[] { false, true })
                    {
                        AtlasGore gore = Create(atlas, pieces[i]);
                        gore.Setup(atlas, pieces[i], i, pieces.Length, mirrored);
                        Mod.AddContent(gore);
                        _gores.Add(gore);
                    }
                }
            }
        }

        // К этому моменту tML уже поставил каждому гору весь атлас — меняем на вырезанный кусок
        public override void PostSetupContent()
        {
            foreach (IGrouping<string, AtlasGore> group in _gores.GroupBy(gore => gore.Atlas))
            {
                byte[] pixels = ImageIO.ReadRaw(new MemoryStream(Mod.GetFileBytes(Folder + group.Key + ".rawimg")),
                    out int width, out int height);
                int cells = group.First().Cells;
                if (width % cells != 0)
                    Mod.Logger.Warn($"Gore atlas {group.Key}: width {width} is not divisible by {cells} pieces");

                foreach (AtlasGore gore in group)
                {
                    Rectangle area = Trim(pixels, width, height, gore.Cell * (width / cells), width / cells);
                    if (area.IsEmpty)
                    {
                        Mod.Logger.Warn($"Gore atlas {group.Key}: cell {gore.Cell} ({gore.Name}) is empty");
                        area = new Rectangle(gore.Cell * (width / cells), 0, 2, 2);
                    }
                    gore.Size = area.Size();
                    // AsyncLoad: иначе загрузка ждала бы главный поток на каждом куске
                    Asset<Texture2D> texture = Mod.Assets.CreateUntracked<Texture2D>(
                        Cut(pixels, width, area, gore.Mirrored), gore.Name + ".rawimg", AssetRequestMode.AsyncLoad);
                    TextureAssets.Gore[gore.Type] = texture;
                    _cut.Add(texture);
                }
            }
        }

        public override void Unload()
        {
            Asset<Texture2D>[] cut = _cut.ToArray();
            _cut.Clear();
            _gores.Clear();
            Main.QueueMainThreadAction(() =>
            {
                foreach (Asset<Texture2D> texture in cut)
                    texture.Dispose();
            });
        }

        private static Rectangle Trim(byte[] pixels, int width, int height, int cellX, int cellW)
        {
            int left = int.MaxValue, top = int.MaxValue, right = -1, bottom = -1;
            for (int y = 0; y < height; y++)
            {
                for (int x = cellX; x < cellX + cellW; x++)
                {
                    if (pixels[(y * width + x) * 4 + 3] == 0)
                        continue;
                    left = Math.Min(left, x);
                    right = Math.Max(right, x);
                    top = Math.Min(top, y);
                    bottom = Math.Max(bottom, y);
                }
            }
            return right < 0 ? Rectangle.Empty : new Rectangle(left, top, right - left + 1, bottom - top + 1);
        }

        // Кусок в том же формате, в котором tML хранит картинки мода (.rawimg)
        private static MemoryStream Cut(byte[] pixels, int width, Rectangle area, bool mirrored)
        {
            MemoryStream stream = new();
            BinaryWriter writer = new(stream);
            writer.Write(ImageIO.VERSION);
            writer.Write(area.Width);
            writer.Write(area.Height);
            for (int y = area.Top; y < area.Bottom; y++)
            {
                for (int i = 0; i < area.Width; i++)
                {
                    int x = mirrored ? area.Right - 1 - i : area.Left + i;
                    writer.Write(pixels, (y * width + x) * 4, 4);
                }
            }
            writer.Flush();
            stream.Position = 0;
            return stream;
        }
    }

    // Кусок из атласа. Регистрирует GoreAtlases, а не автозагрузка
    [Autoload(false)]
    public class AtlasGore : ModGore
    {
        private string _name;

        internal string Atlas { get; private set; }
        internal int Cell { get; private set; }
        internal int Cells { get; private set; }
        internal bool Mirrored { get; private set; }

        // Размер обрезанного куска в пикселях
        public Vector2 Size { get; internal set; }

        public override string Name => _name;
        public override string Texture => "SoADev/Assets/Gores/" + Atlas;

        internal void Setup(string atlas, string piece, int cell, int cells, bool mirrored)
        {
            _name = atlas + piece + (mirrored ? "L" : "");
            Atlas = atlas;
            Cell = cell;
            Cells = cells;
            Mirrored = mirrored;
        }
    }

    // Мясо в воде не падает камнем: тормозит, медленно тонет и первое время кровит (медуза — чернилами)
    [Autoload(false)]
    public class FleshGore(Color trail) : AtlasGore
    {
        private const float Drag = 0.92f, SinkSpeed = 0.8f, SinkResponse = 0.05f;
        private const float VanillaGravity = 0.2f;

        internal static readonly Color Blood = new(120, 14, 26);

        public override bool Update(Gore gore)
        {
            if (!SoACombat.IsInWater(gore.position + Size / 2f))
                return true;
            gore.velocity.X *= Drag;
            // Тяготение ванильного гора прибавится после — вычитаем его в пределе скорости
            gore.velocity.Y = MathHelper.Lerp(gore.velocity.Y * Drag, SinkSpeed, SinkResponse) - VanillaGravity;
            if (gore.velocity.LengthSquared() > 2f && Main.rand.NextBool(4))
                SoAParticles.SpawnCloud(gore.position + Size / 2f, gore.velocity * 0.2f, trail, 1, 0.65f, 50, 0.94f, -0.002f);
            return true;
        }
    }
}
