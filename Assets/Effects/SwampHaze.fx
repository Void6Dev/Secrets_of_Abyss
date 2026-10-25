// Screen-фильтр болота у деревни (SwampHazeFx в SwampAtmosphere.cs): воздух над стоячей водой.
//   • грейд: тени уходят в глубокий зелёный, полутона — в оливу, кадр темнеет; яркое
//     (огни, окна, светлячки) почти не трогается — сумрак болота не гасит его огней;
//   • туман стелется по рельефу: густой у самой земли и воды, вверх редеет, клубится и ползёт;
//   • днём сквозь полог бьют наклонные лучи — у земли их съедает туман;
//   • виньетка: кадр смыкается, как под пологом.
// Всё — только под открытым небом: маска uImage1 (тексель на тайл, размыта) говорит, где земля.
// R — туман 0..1 (в грунт гаснет за ~8 тайлов, в доме ослаблен), G — высота над землёй
// (0..1 на MaskHeightTiles), B — грейд (гаснет в грунт гораздо мягче, за ~24 тайла: цвет
// уходит под землю плавно, без полосы по линии поверхности). Виньетка — эффект экрана,
// маской не режется. Пиксели эффектов 2x2, как у спрайтов.
// Объявлены ВСЕ стандартные параметры ScreenShaderData (без любого из них — NRE в Apply).
sampler uImage0 : register(s0); // экран
sampler uImage1 : register(s1); // маска неба (линейно)
sampler uImage2 : register(s2); // шум SwampNoise (линейно, по кругу)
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
float uVignette;
float2 uWorldTopLeft;   // px мира в левом верхнем углу кадра
float2 uWorldViewSize;  // сколько px мира видно в кадре
float2 uMaskOriginTiles;
float2 uMaskSizeTiles;

static const float PixelPx = 2.0;
static const float TilePx = 16.0;
static const float MaskHeightTiles = 32.0;
static const float RaySlant = 0.42;     // лучи падают слева сверху
static const float3 Luma = float3(0.299, 0.587, 0.114);

float4 HazePS(float2 uv : TEXCOORD0) : COLOR0
{
    float4 scene = tex2D(uImage0, uv);
    float2 world = uWorldTopLeft + uv * uWorldViewSize;
    world = floor(world / PixelPx) * PixelPx;

    float2 maskUv = (world / TilePx - uMaskOriginTiles) / uMaskSizeTiles;
    float4 mask = tex2D(uImage1, maskUv);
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

    // Туман по рельефу: два слоя шума, ползут в разные стороны
    float t = uTime;
    float n = tex2D(uImage2, float2(world.x / 700.0 + t * 0.006, world.y / 380.0)).r * 0.55
            + tex2D(uImage2, float2(world.x / 260.0 - t * 0.01, world.y / 180.0)).b * 0.45;
    float wisp = smoothstep(0.3, 0.8, n);
    float ground = exp(-height / uGroundMistTiles);
    float fog = uFogDensity * (0.2 + 0.8 * ground) * (0.35 + 0.65 * wisp);
    color = lerp(color, uColor, saturate(fog) * (1.0 - keep * 0.6) * fogMask);

    // Лучи сквозь полог
    float rayU = (world.x + world.y * RaySlant) / 1600.0 + t * 0.002;
    float ray = smoothstep(0.55, 0.85, tex2D(uImage2, float2(rayU, 0.37)).g) * 0.8;
    ray *= tex2D(uImage2, float2(rayU * 3.1, 0.71)).r * 0.6 + 0.4;
    ray *= 0.6 + 0.4 * tex2D(uImage2, float2(world.x / 500.0 + t * 0.01, world.y / 300.0)).b;
    ray *= (1.0 - exp(-height / 8.0)) * uRays;
    color += uSecondaryColor * ray * (1.0 - keep) * fogMask;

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
