// Экранный фильтр финала боя с Королём-крабом (FinaleScreenFx). Всё в одном проходе, каждый слой
// включается своей силой, на нулях фильтр — тождество:
//   • uDome — игрок в воздушном куполе, а над куполом толща волны: всё за стенкой пузыря колышется,
//     как сквозь воду, по воде бегут блики. Только сдвиг пикселей, сдвиг оттенка с той же яркостью
//     и светлые блики — кадр от этого не темнеет (правило босса: бой на неизменно светлом экране);
//   • uDesat — обесцвечивание с сохранением яркости (сцена смерти: время будто встало);
//   • uWarm — тёплый свет, когда луч пробил тучи;
//   • uImpact — кадр удара: две краски, светлое становится тушью, тёмное — бумагой;
//   • uFlash — белая вспышка.
// Координаты: uv * uScreenResolution — мировые пиксели от левого верхнего угла видимой области
// (ваниль даёт uScreenResolution = экран / зум). Центр купола C# переводит в те же единицы.
//
// Стандартный набор параметров ScreenShaderData объявлен целиком, как в RoarShockwave.fx.
sampler uImage0 : register(s0); // экран
sampler uImage1 : register(s1);
float3 uColor;
float3 uSecondaryColor;
float uOpacity;          // не используется: ваниль разгоняет его секунду, а кадр удара нужен сразу
float2 uScreenResolution;
float2 uScreenPosition;
float2 uTargetPosition;
float2 uDirection;
float uProgress;
float uTime;
float uIntensity;
float2 uImageOffset;
float2 uZoom;

float4 uDome;    // xy — центр купола (мировые px от угла видимой области), z — радиус, w — сила 0..1
float uImpact;
float uFlash;
float uWarm;
float uDesat;

static const float3 Luma = float3(0.299, 0.587, 0.114);
static const float3 WaterHue = float3(0.55, 0.85, 1.0);
static const float3 Paper = float3(1.0, 0.96, 0.88);
static const float3 Ink = float3(0.07, 0.04, 0.09);

float4 FinalePS(float2 uv : TEXCOORD0) : COLOR0
{
    float2 world = uv * uScreenResolution;
    float2 cell = floor(world / 2.0) * 2.0; // арт-пиксель мира

    // Внутри волны: за стенкой купола мир колышется. Сила растёт от стенки наружу и гаснет
    // далеко от купола — там уже не толща над головой, а просто волна
    float d = length(world - uDome.xy);
    float outside = smoothstep(uDome.z - 2.0, uDome.z + 20.0, d);
    float reach = 1.0 - smoothstep(uDome.z * 3.4, uDome.z * 4.6, d);
    float above = 1.0 - smoothstep(uDome.y - 10.0, uDome.y + 6.0, world.y); // грунт под куполом — не вода
    float k = outside * reach * above * uDome.w;
    float2 wob = float2(sin(cell.y * 0.045 + uTime * 2.1) + 0.5 * sin(cell.y * 0.11 - uTime * 3.3),
                        cos(cell.x * 0.04 - uTime * 1.7) + 0.4 * sin(cell.x * 0.09 + uTime * 2.6));
    // Сдвиг целыми арт-пикселями: пиксель-арт не мылится
    float2 shift = round(wob * 3.0 * k) * 2.0;
    float3 col = tex2D(uImage0, uv + shift / uScreenResolution).rgb;

    float lum = dot(col, Luma);
    float3 hued = WaterHue * (lum / dot(WaterHue, Luma));
    float c = sin(cell.x * 0.031 + uTime * 1.3) * sin(cell.y * 0.037 - uTime * 1.1)
            + sin((cell.x + cell.y) * 0.021 + uTime * 0.9);
    float caustic = step(1.3, c) * 0.09 * k;
    col = lerp(col, hued, 0.3 * k) + float3(0.6, 0.9, 1.0) * caustic;

    // Обесцвечивание без потери яркости и тёплый свет
    lum = dot(col, Luma);
    col = lerp(col, lum.xxx, uDesat);
    col = lerp(col, col * float3(1.1, 1.0, 0.84) + float3(0.05, 0.035, 0.0), uWarm);

    // Кадр удара: две краски
    float3 impact = lerp(Paper, Ink, step(0.42, dot(col, Luma)));
    col = lerp(col, impact, uImpact);

    col = lerp(col, float3(1.0, 1.0, 1.0), uFlash);
    return float4(col, 1.0);
}

technique Technique1
{
    pass FinalePass
    {
        PixelShader = compile ps_3_0 FinalePS();
    }
}
