using System;
using System.IO;
using Terraria;

namespace SoADev.Common.Systems.TideOcean
{
    // Снимок биома после каждой генерации мира: папка TideOceanPreview в сохранениях
    public partial class TideOceanPass
    {
        partial void DevExportPreview()
        {
            try
            {
                string path = TideGridPreview.Save(_grid, _sealRects, _gWater,
                    Path.Combine(Main.SavePath, "TideOceanPreview"),
                    $"tide_{Main.maxTilesX}x{Main.maxTilesY}_{Main.ActiveWorldFileData?.Seed ?? 0}.png");
                Log("снимок биома: " + path);
            }
            catch (Exception error)
            {
                // Снимок — вспомогательный; его падение не должно ломать генерацию мира
                Log("снимок биома не сохранён: " + error.Message);
            }
        }
    }
}
