// Стены пещеры с мерцанием (ShimmerVaultView). Один проход собирает кадр из четырёх картинок:
// s0 — агат (AgatePainter), s1 — дальний грот, уже нарисованный по экрану, s2 — метки агата:
// R — нет ничего / проём / тень у края / камень, G — перелив жилы, B — насколько повёрнуто к озеру,
// A — внутри полости; s3 — свет мира, точка на тайл, A — стоит ли там наша природная стена.
// Блики от воды и перелив — на сетке 2x2 px мира и ступенями, чтобы не мылить рисунок.
// Рисовать в Immediate + AlphaBlend + PointClamp.

sampler uImage0 : register(s0);
sampler uScene : register(s1);
sampler uMarks : register(s2);
sampler uLight : register(s3);

float uTime;
float2 uSize;         // рисунок агата в арт-пикселях
float2 uTiles;        // он же в тайлах
float2 uSceneScale;   // uv агата -> uv дальнего грота
float2 uSceneShift;
float uPool;          // строка зеркала озера, арт-пиксели
float uSceneOn;       // 0 — фон выключен в настройках: вместо проёма сплошной агат
float2 uView;         // сдвиг камеры от середины зала, арт-пиксели: перелив плывёт, когда идёшь мимо

static const float CausticReach = 120.0;
static const float StoneFloor = 0.17;     // агат чуть виден и без света: пещера не чёрная
static const float SceneDark = 0.70;      // дальний грот светится сам, свет мира только добавляет

// Перламутр: розовый -> сливочный -> бирюза -> голубой, как у врат (AetherGate.fx)
float3 Nacre(float t)
{
    return float3(0.84, 0.80, 0.90) + float3(0.16, 0.17, 0.10) * cos(6.2831853 * (t + float3(0.0, 0.45, 0.30)));
}

// Сетка света, какую бросает на стены рябь
float Caustic(float2 p)
{
    float a = sin(p.x * 0.11 + uTime * 0.9 + 2.1 * sin(p.y * 0.07 - uTime * 0.5));
    float b = sin(p.y * 0.13 - uTime * 0.7 + 1.9 * sin(p.x * 0.06 + uTime * 0.4));
    float web = 1.0 - abs(a + b) * 0.5;
    return web * web * web * web * web;
}

float4 VaultPS(float2 uv : TEXCOORD0, float4 color : COLOR0) : COLOR0
{
    float4 mark = tex2D(uMarks, uv);
    float2 pixel = floor(uv * uSize);
    float4 cell = tex2D(uLight, (floor(pixel / 8.0) + 0.5) / uTiles);
    float3 light = tex2D(uLight, uv).rgb;
    float bright = max(light.r, max(light.g, light.b));

    float3 stone = tex2D(uImage0, uv).rgb;
    float height = uPool - pixel.y;
    float near = saturate(1.0 - height / CausticReach) * step(0.0, height);
    float3 lit = max(light * 1.12, StoneFloor * mark.a);
    float3 agate = stone * lit;

    float web = floor(Caustic(pixel) * near * mark.b * 5.0 + 0.35) / 5.0;
    agate += web * float3(0.42, 0.34, 0.52) * (0.35 + 0.65 * bright) * mark.a;

    float hue = pixel.x * 0.006 + pixel.y * 0.009 + dot(uView, float2(0.0035, 0.005)) + uTime * 0.035;
    float gleam = floor(mark.g * (0.55 + 0.45 * sin(hue * 19.0)) * 4.0 + 0.5) / 4.0;
    agate += (Nacre(hue) - 0.45) * gleam * (0.12 + 0.55 * bright) * mark.a;

    float3 scene = tex2D(uScene, uv * uSceneScale + uSceneShift).rgb * (SceneDark + 0.42 * bright);
    float shade = mark.r < 0.56 ? 1.0 : mark.r < 0.68 ? 0.62 : 0.36;
    float hole = step(mark.r, 0.9) * uSceneOn;
    float3 result = lerp(agate, scene * shade, hole);

    float shown = step(0.2, mark.r) * step(0.5, cell.a);
    return float4(result, 1.0) * shown * color;
}

technique Technique1
{
    pass VaultPass { PixelShader = compile ps_3_0 VaultPS(); }
}
