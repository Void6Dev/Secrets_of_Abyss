// Экранный фильтр охоты чудовища (DeepBeastScreenFx). Мир выцветает до холодной, зернистой
// темноты, и цвет остаётся только у одного — у света из его глаз. Слои:
//   • uDread  — оно где-то здесь: краски уходят, тени глубже, зерно, края кадра темнеют;
//   • uDanger — оно близко: темнота с краёв ползёт к середине рваными языками, зерно грубее,
//     края двоятся. В такт сердцу (uPulse) всё это вздрагивает;
//   • uAlarm  — нашло: темнота по краям наливается красным.
// На нулях — тождество. Всё по сетке арт-пикселя: сдвиги и зерно целыми клетками 2x2.
//
// Стандартный набор параметров ScreenShaderData объявлен целиком, как в RoarShockwave.fx.
sampler uImage0 : register(s0); // экран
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

float uDread;
float uDanger;
float uPulse;
float uAlarm;
float uSeed;        // меняется 12 раз в секунду: зерно дёргается, как плёнка
float uCrawl;       // время языков темноты

static const float3 Luma = float3(0.299, 0.587, 0.114);
static const float3 MurkLuma = float3(0.26, 0.42, 0.46);    // синяя вода не чернеет, а сереет: силуэт в ней виден
static const float3 ColdTone = float3(0.66, 0.98, 1.00);
static const float3 BloodTone = float3(0.20, 0.006, 0.012);

float Hash(float2 p)
{
    p = frac(p * float2(0.1031, 0.1130));
    p += dot(p, p.yx + 33.33);
    return frac((p.x + p.y) * p.x * 17.0);
}

float Smooth(float2 p)
{
    float2 i = floor(p), f = frac(p);
    f = f * f * (3.0 - 2.0 * f);
    return lerp(lerp(Hash(i), Hash(i + float2(1, 0)), f.x),
                lerp(Hash(i + float2(0, 1)), Hash(i + float2(1, 1)), f.x), f.y);
}

float4 BeastPS(float2 uv : TEXCOORD0) : COLOR0
{
    float2 px = uv * uScreenResolution;
    float2 cell = floor(px / 2.0);
    float2 c = (cell * 2.0 + 1.0) / uScreenResolution - 0.5;
    float edge = length(c * float2(1.0, 0.92)) * 2.0;       // 0 — середина, ~1 — край, ~1.36 — угол
    float beat = uPulse * uDanger;

    // Края двоятся: красный и синий расходятся на целые арт-пиксели
    float split = round(smoothstep(0.45, 1.25, edge) * (1.0 * uDread + 1.6 * uDanger + 2.2 * beat));
    float2 side = normalize(c + 0.0001) * split * 2.0 / uScreenResolution;
    float3 col = float3(tex2D(uImage0, uv + side).r, tex2D(uImage0, uv).g, tex2D(uImage0, uv - side).b);

    // Краски уходят. Остаётся тёплое и живое: свет глаз, кровь, красная тревога
    float lum = dot(col, Luma);
    float keep = saturate((max(col.r, col.g * 0.96) - col.b - 0.015) * 8.0);
    // Красный луч на синей воде: без лиловой каймы там, где он слабеет
    float red = saturate((col.r - col.g) * 7.0) * uAlarm;
    col.b = lerp(col.b, min(col.b, col.g), red);
    keep = max(keep, red);
    float3 dead = dot(col, MurkLuma) * ColdTone;
    col = lerp(col, dead, uDread * (1.0 - keep) * (0.66 + 0.16 * uDanger));
    // Слепящее притушено (белые паруса не спорят со светом глаз), тени не трогаем: чудовище — в них
    col /= 1.0 + 0.75 * uDread * max(lum - 0.34, 0.0);

    // Зерно: на тёмном заметнее
    float grain = Hash(cell + uSeed * float2(37.0, 91.0)) - 0.5;
    col += grain * (0.045 * uDread + 0.050 * uDanger + 0.03 * beat) * (1.0 - 0.65 * saturate(lum * 1.6));

    // Темнота с краёв: рваная, живая. Граница разбита зерном, а не размыта
    float2 world = cell * 2.0;
    float tongue = Smooth(world / 150.0 + float2(uCrawl * 0.21, -uCrawl * 0.13)) * 0.62
                 + Smooth(world / 52.0 + float2(-uCrawl * 0.33, uCrawl * 0.24)) * 0.38;
    float reach = 1.52 - 0.16 * uDread - 0.22 * uDanger - 0.09 * beat;
    float dark = smoothstep(reach - 0.52, reach + 0.16, edge + (tongue - 0.5) * 0.34);
    dark = saturate(floor(dark * 7.0 + Hash(cell * 1.7 + 5.0) * 0.9) / 7.0);
    float3 veil = BloodTone * uAlarm * (0.75 + 0.6 * uPulse);
    col = lerp(col, veil, dark * 0.90 * saturate(uDread * 1.2));

    return float4(saturate(col), 1.0);
}

technique Technique1
{
    pass BeastPass
    {
        PixelShader = compile ps_3_0 BeastPS();
    }
}
