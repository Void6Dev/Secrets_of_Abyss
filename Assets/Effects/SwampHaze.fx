// Screen-фильтр болота у деревни (SwampHazeFx в SwampAtmosphere.cs): воздух над стоячей водой
// и сама вода.
//   • грейд: тени уходят в глубокий зелёный, полутона — в оливу, кадр темнеет; яркое
//     (огни, окна, светлячки) почти не трогается — сумрак болота не гасит его огней;
//   • туман жмётся к земле и воде, рвётся на клочья с просветами и ползёт; выше — редкий,
//     задник не заливает. В тени он темнее, в луче светится;
//   • днём сквозь полог бьют лучи — отдельные пучки, широкие мягкие и тонкие яркие: наклон
//     от солнца, каждый пучок сам загорается и гаснет, по ним проходят тени облаков. Блоки,
//     сваи и кроны отбрасывают тень (маска, канал A): сквозь землю свет не идёт. Луч светится
//     тем ярче, чем гуще в нём туман, в нём плавают пылинки, то, что в нём стоит, освещено;
//     уходя в воду, он круто преломляется и гаснет на глубине;
//   • вода озера (uImage3, SwampWaterSurface; ряд 0 — зеркало, ряд 1 — дно): у зеркала кадр сдвигается на высоту вязкой
//     волны, по зеркалу — ряска и маслянистый блик, в толще — медленная муть;
//   • виньетка: кадр смыкается, как под пологом.
// Воздух — только под открытым небом: маска uImage1 (тексель на тайл, размыта) говорит, где земля.
// R — туман 0..1 (в грунт гаснет за ~8 тайлов, в доме ослаблен), G — высота над землёй
// (0..1 на MaskHeightTiles), B — грейд (гаснет в грунт гораздо мягче, за ~24 тайла: цвет
// уходит под землю плавно, без полосы по линии поверхности), A — сколько солнца доходит сюда
// сквозь всё, что выше по лучу. Виньетка — эффект экрана, маской не режется.
// Пиксели эффектов 2x2, как у спрайтов.
// Объявлены ВСЕ стандартные параметры ScreenShaderData (без любого из них — NRE в Apply).
sampler uImage0 : register(s0); // экран
sampler uImage1 : register(s1); // маска неба (линейно)
sampler uImage2 : register(s2); // шум SwampNoise (линейно, по кругу)
sampler uImage3 : register(s3); // столбцы зеркала озера (по точкам)
float3 uColor;          // цвет тумана
float3 uSecondaryColor; // цвет лучей
float uOpacity;         // присутствие 0..1
float2 uScreenResolution;
float2 uScreenPosition;
float2 uTargetPosition;
float2 uDirection;
float uProgress;
float uTime;
float uIntensity;       // сила грейда 0..1
float2 uImageOffset;
float2 uZoom;
// Свои параметры (ставят SwampHazeFx и SwampHazeShaderData)
float3 uLift;           // куда уходят тени
float uLiftAmount;
float3 uGrade;          // множитель цвета грейда
float uDarken;
float uFogDensity;
float uGroundMistTiles; // туман гаснет вверх от земли в e раз за столько тайлов
float uRays;            // сила лучей
float uRaySlant;        // px вбок на px вниз
float uRayPivotY;       // px мира: вокруг этой высоты лучи поворачиваются за солнцем
float uVignette;
float2 uWorldTopLeft;   // px мира в левом верхнем углу кадра
float2 uWorldViewSize;  // сколько px мира видно в кадре
float2 uMaskOriginTiles;
float2 uMaskSizeTiles;
// Вода
float uWater;           // 0..1, 0 — воды не трогаем
float uWaveLeft;        // px мира левого столбца
float uWaveWidth;       // px мира на всю текстуру столбцов
float uSurfaceBase;     // px мира, от которого отсчитана высота зеркала

static const float PixelPx = 2.0;
static const float TilePx = 16.0;
static const float MaskHeightTiles = 32.0;
static const float MaxWave = 8.0;       // = SwampWaterSurface.MaxWavePx
static const float WaveBandPx = 14.0;   // волна сдвигает кадр на столько px вверх и вниз от зеркала
static const float RayGain = 1.1;
static const float3 Luma = float3(0.299, 0.587, 0.114);
static const float3 DuckLight = float3(1.25, 1.65, 0.65);  // ряска — множители к цвету воды под ней
static const float3 DuckDark = float3(0.8, 1.2, 0.5);

float Hash(float2 p)
{
    return frac(sin(dot(p, float2(12.9898, 78.233))) * 43758.5453);
}

float4 MaskAt(float2 world)
{
    return tex2D(uImage1, (world / TilePx - uMaskOriginTiles) / uMaskSizeTiles);
}

float ColumnU(float worldX)
{
    return (worldX + 1.0 - uWaveLeft) / max(uWaveWidth, 1.0);
}

float Height16(float4 c)
{
    return uSurfaceBase + round(c.g * 255.0) * 256.0 + round(c.b * 255.0);
}

// x — волна (px, + вверх), y — ровное зеркало (px мира), z — 1 вода, 0.5 свая в воде, 0 воды нет
float3 Column(float worldX)
{
    float4 c = tex2D(uImage3, float2(ColumnU(worldX), 0.25));
    float wave = (c.r * 255.0 - 127.5) / 127.5 * MaxWave;
    return float3(wave, Height16(c), c.a);
}

// Один пучок на клетку шириной cell вдоль u: есть ли он, ширина и место в клетке — от хэша
// клетки. Середина ярче края, край мягкий. Каждый пучок живёт своим: медленно загорается,
// светит и гаснет, со своей скоростью и фазой
float Beam(float u, float cell, float wmin, float wmax, float soft, float chance, float seed)
{
    float k = floor(u / cell);
    float w = lerp(wmin, wmax, Hash(float2(k, seed + 1.7)));
    float center = (k + 0.5) * cell + (Hash(float2(k, seed + 3.3)) - 0.5) * (cell - w - 2.0 * soft);
    float d = abs(u - center);
    float core = 1.0 - smoothstep(w * 0.5 - soft, w * 0.5 + soft, d);
    float e = saturate(d / (w * 0.5 + soft));
    core *= 0.65 + 0.35 * (1.0 - e * e);
    float speed = 0.12 + 0.2 * Hash(float2(k, seed + 5.1));
    float life = smoothstep(-0.55, 0.45, sin(uTime * speed + Hash(float2(k, seed + 7.9)) * 6.283));
    return core * life * step(Hash(float2(k, seed)), chance);
}

// Лучи вдоль u = x - slant * (y - pivot): на одном луче u одно и то же. Широкие мягкие
// столбы и тонкие яркие пучки, по ним проходят тени облаков. Полог качается — края дышат
float Shafts(float u)
{
    u += sin(uTime * 0.4 + u * 0.01) * 2.0;
    float wide = Beam(u, 200.0, 50.0, 120.0, 36.0, 0.85, 0.0);
    float thin = Beam(u, 130.0, 12.0, 26.0, 6.0, 0.5, 11.0);
    float cloud = 0.55 + 0.45 * smoothstep(0.25, 0.65, tex2D(uImage2, float2(u / 7000.0 - uTime * 0.004, 0.91)).b);
    return saturate(wide * 1.1 + thin * 0.45) * cloud;
}

float4 HazePS(float2 uv : TEXCOORD0) : COLOR0
{
    float t = uTime;
    float2 world = uWorldTopLeft + uv * uWorldViewSize;
    world = floor(world / PixelPx) * PixelPx;

    // ---- Вода: у зеркала кадр сдвигается на высоту волны ----
    float3 col = Column(world.x);
    col.y = floor(col.y / PixelPx) * PixelPx;           // зеркало — по сетке арт-пикселей
    float onLake = step(0.25, col.z) * uWater;
    float rest = world.y - col.y;                       // под ровным зеркалом
    float wave = col.x * step(0.75, col.z) * uWater;
    float band = saturate(1.0 - abs(rest) / WaveBandPx);
    float shift = round(wave * band / PixelPx) * PixelPx;
    float4 scene = tex2D(uImage0, uv + float2(0.0, shift / uWorldViewSize.y));
    float depth = rest + round(wave / PixelPx) * PixelPx; // под сдвинутым зеркалом
    float bed = Height16(tex2D(uImage3, float2(ColumnU(world.x), 0.75)));
    float inWater = onLake * step(0.0, depth) * step(world.y, bed);
    float lit = saturate(dot(scene.rgb, Luma) * 3.0);   // в тени и ночью вода тёмная — и всё на ней
    // Дальше всё умножается на inWater — но высоко над зеркалом exp(-depth) уходит в
    // бесконечность, а inf * 0 = NaN, и пиксель чернеет. Поэтому глубина — только вниз
    float below = max(depth, 0.0);

    // Гребни к солнцу светлее, впадины темнее
    float slope = Column(world.x + PixelPx).x - Column(world.x - PixelPx).x;
    float facing = slope * sign(uRaySlant + 0.0001) * step(0.75, col.z);
    float crest = inWater * step(depth, 4.0);
    scene.rgb *= 1.0 + crest * (0.35 * saturate(facing * 0.4) - 0.12 * saturate(-facing * 0.4));

    // Ряска: пятна медленно плывут, в пятне — крупинки по арт-пикселю, в один-два ряда
    float drift = floor(t * 1.5 / PixelPx) * PixelPx;
    float duckX = world.x - drift;
    float patch = smoothstep(0.45, 0.62, tex2D(uImage2, float2(duckX / 900.0, 0.53)).g);
    float speck = Hash(float2(floor(duckX / PixelPx), 1.0));
    float row1 = step(depth, PixelPx - 0.5) * step(speck, patch * 0.95);
    float row2 = step(PixelPx - 0.5, depth) * step(depth, PixelPx * 2.0 - 0.5) * step(speck, patch * 0.55);
    float3 duck = scene.rgb * lerp(DuckDark, DuckLight, step(0.5, Hash(float2(floor(duckX / PixelPx), 7.0))));
    scene.rgb = lerp(scene.rgb, duck, saturate(row1 + row2) * inWater * step(0.75, col.z));

    // Маслянистый блик у зеркала: радужная плёнка, тянется вслед за ряской
    float sheenN = tex2D(uImage2, float2((world.x - drift * 0.5) / 260.0, world.y / 90.0 + t * 0.01)).r;
    float sheen = smoothstep(0.64, 0.72, sheenN) * exp(-below / 10.0) * (1.0 - patch);
    float3 sheenColor = lerp(float3(0.55, 0.8, 0.45), float3(0.75, 0.6, 0.95), frac(world.x / 300.0 + t * 0.02));
    scene.rgb += sheenColor * sheen * 0.12 * lit * inWater;

    // Муть в толще: тёмные и светлые разводы ползут еле-еле
    float murk = tex2D(uImage2, float2(world.x / 420.0 + t * 0.004, world.y / 260.0 - t * 0.003)).b;
    scene.rgb *= lerp(1.0, 0.86 + 0.26 * murk, saturate(below / 24.0) * inWater);

    // Солнце под водой: луч у зеркала преломляется круче и гаснет вглубь, по дну — блики
    float sunAtSurface = MaskAt(float2(world.x, col.y - 12.0)).a;
    float uWaterRay = world.x - uRaySlant * 0.6 * below - uRaySlant * (col.y - uRayPivotY);
    float caustic = smoothstep(0.55, 0.8, tex2D(uImage2, float2(world.x / 140.0 + t * 0.02, world.y / 70.0 - t * 0.015)).g);
    float under = Shafts(uWaterRay) * sunAtSurface * uRays * exp(-below / 40.0) * (0.5 + caustic);
    scene.rgb += uSecondaryColor * under * 0.22 * inWater;

    // ---- Воздух ----
    float4 mask = MaskAt(world);
    float fogMask = mask.r * uOpacity;
    float gradeMask = mask.b * uOpacity;
    float height = mask.g * MaskHeightTiles;

    float luma = dot(scene.rgb, Luma);
    float keep = smoothstep(0.62, 0.95, luma);

    // Грейд — по своей, мягкой маске
    float3 color = scene.rgb * (1.0 - uLiftAmount) + uLift * uLiftAmount;
    color = lerp(color, color * uGrade, uIntensity);
    color *= 1.0 - uDarken;
    color = lerp(color, scene.rgb, keep);
    color = lerp(scene.rgb, color, gradeMask);

    // Свет в этой точке воздуха: узор лучей и тень от всего выше по лучу (A)
    float u = world.x - uRaySlant * (world.y - uRayPivotY);
    float sun = mask.a;
    float light = Shafts(u) * sun * uRays;
    float glow = saturate(light * 2.2);

    // Туман жмётся к земле и воде и рвётся на клочья с просветами, выше — редкий.
    // В тени он темнее, в луче — светится: так и видно, где идёт свет
    float n = tex2D(uImage2, float2(world.x / 900.0 + t * 0.004, world.y / 420.0)).r * 0.6
            + tex2D(uImage2, float2(world.x / 340.0 - t * 0.008, world.y / 200.0)).b * 0.4;
    float wisp = smoothstep(0.32, 0.62, n);
    float ground = exp(-height / uGroundMistTiles);
    float dens = (0.05 + 0.95 * ground) * (0.2 + 0.8 * wisp);
    float3 fogColor = lerp(uColor * 0.72, uColor + uSecondaryColor * 0.5, glow);
    color = lerp(color, fogColor, saturate(uFogDensity * dens) * (1.0 - keep * 0.6) * fogMask);

    // Лучи: свет, рассеянный воздухом вдоль пучка, — немного всегда, в тумане сильнее.
    // Вокруг — слабое широкое сияние. Что стоит в луче, освещено им
    float halo = smoothstep(0.3, 0.85, tex2D(uImage2, float2(u / 5200.0, 0.19)).g) * sun * uRays * 0.1;
    float beam = saturate(light * (0.55 + 1.1 * dens) * RayGain + halo);

    // Пылинки: по одной на клетку 24 px у трети клеток, качаются и мерцают; видны только в луче
    float2 cell = floor(world / 24.0);
    float seed = Hash(cell);
    float2 mote = cell * 24.0 + 4.0 + float2(Hash(cell + 3.1), Hash(cell + 7.7)) * 14.0
                + float2(sin(t * 0.35 + seed * 40.0), cos(t * 0.27 + seed * 25.0)) * 3.0;
    mote = floor(mote / PixelPx) * PixelPx;
    float2 md = abs(world - mote);
    float speckle = step(seed, 0.35) * step(md.x + md.y, 0.5) * (0.5 + 0.5 * sin(t * 1.7 + seed * 60.0));
    beam = saturate(beam + speckle * glow * 0.8);

    float air = fogMask * (1.0 - inWater);
    float3 shafted = (1.0 - (1.0 - color) * (1.0 - uSecondaryColor * beam)) * (1.0 + light * 0.3);
    color = lerp(color, shafted, air * (1.0 - keep));

    // Виньетка — эффект кадра, не мира: только по присутствию
    float2 centered = uv - 0.5;
    float vignette = 1.0 - uVignette * uOpacity * smoothstep(0.25, 0.75, dot(centered, centered) * 2.0);
    color *= lerp(1.0, vignette, 1.0 - keep);

    return float4(color, scene.a);
}

technique Technique1
{
    pass HazePass
    {
        PixelShader = compile ps_3_0 HazePS();
    }
}
