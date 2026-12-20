// Остановленное время Перчатки азарта (GloveTimeFx.cs). Экранный фильтр, без волн — тождество.
// От игрока расходится волна остановки: за ней мир гаснет в тёмное вино и теряет цвет, а пятно, где
// стоит игрок, остаётся живым. Когда шарик лёг, идёт вторая волна — и возвращает цвет.
// uv * uScreenResolution — мировые пиксели от левого верхнего угла видимой области, uCenter — в них же.
sampler uImage0 : register(s0);
sampler uImage1 : register(s1);
float3 uColor;
float3 uSecondaryColor;
float uOpacity;
float2 uScreenResolution;
float2 uScreenPosition;
float2 uTargetPosition;
float2 uDirection;
float uProgress;
float uTime;
float uIntensity;
float2 uImageOffset;
float2 uZoom;

float2 uCenter;
float uStop;       // радиус волны остановки, px
float uResume;     // радиус волны возврата, px
float uHole;       // радиус живого пятна вокруг игрока, px
float3 uEdge;      // цвет кромки возврата: золото, багрянец или пепел
float uFlash;      // 0..1 — короткая вспышка цвета кромки по всему кадру

static const float3 Luma = float3(0.299, 0.587, 0.114);
static const float3 Dark = float3(0.035, 0.018, 0.055);
static const float3 Wine = float3(0.42, 0.27, 0.36);
static const float3 StopEdge = float3(0.95, 0.30, 0.36);

float4 TimePS(float2 uv : TEXCOORD0) : COLOR0
{
    float2 view = uv * uScreenResolution;
    float2 cell = floor((view - uCenter) / 2.0) * 2.0 + 1.0;
    float dist = length(cell);
    float2 outward = cell / max(dist, 1.0);

    // Обе волны толкают картинку наружу на ширину кромки
    float stopAt = (uStop - dist) / 46.0;
    float resumeAt = (uResume - dist) / 60.0;
    float stopRim = stopAt > 0.0 && stopAt < 1.0 ? 1.0 - stopAt : 0.0;
    float resumeRim = uResume > 0.0 && resumeAt > 0.0 && resumeAt < 1.0 ? 1.0 - resumeAt : 0.0;
    float push = 14.0 * stopRim * stopRim + 20.0 * resumeRim * resumeRim;
    float2 shifted = uv - floor(outward * push / 2.0) * 2.0 / uScreenResolution;
    float3 col = tex2D(uImage0, saturate(shifted)).rgb;

    float frozen = step(dist, uStop) * step(uResume, dist);
    float lum = dot(col, Luma);
    float3 still = lerp(Dark, Wine, saturate(lum * 1.15)) + col * 0.10;
    still *= 1.0 - 0.45 * smoothstep(180.0, 900.0, dist);       // углы темнее
    // Живое пятно: свой цвет, к краю — тень от колеса
    float alive = 1.0 - smoothstep(uHole * 0.82, uHole, dist);
    float3 stopped = lerp(still, col, alive);
    col = lerp(col, stopped, frozen);

    // Кромки: две ступени яркости, без размытия
    col += StopEdge * (stopRim > 0.86 ? 0.85 : stopRim > 0.62 ? 0.28 : 0.0);
    col += uEdge * (resumeRim > 0.88 ? 0.95 : resumeRim > 0.66 ? 0.38 : resumeRim > 0.4 ? 0.12 : 0.0);
    col += uEdge * uFlash;
    return float4(col, 1.0);
}

technique Technique1
{
    pass TimePass
    {
        PixelShader = compile ps_3_0 TimePS();
    }
}
