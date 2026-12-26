// Screen-фильтр опьянения (Вивида): мир медленно качается и кренится, по нему идут волны,
// накатами двоится, к краям теплеет и темнеет. Возле героя (середина экрана) волны слабее,
// чтобы бой читался. Фазу и накат считает DrunkScreenFx.
// Стандартный набор параметров ScreenShaderData — объявлены ВСЕ, которые ставит ваниль.
sampler uImage0 : register(s0); // экран
sampler uImage1 : register(s1);
float3 uColor;
float3 uSecondaryColor;
float uOpacity;
float2 uScreenResolution; // видимая область в мировых px (экран / зум) — так ставит ваниль
float2 uScreenPosition;
float2 uTargetPosition;
float2 uDirection;
float uProgress;
float uTime;
float uIntensity;       // 0..1 сила опьянения
float2 uImageOffset;
float2 uZoom;
// Свои параметры
float uPhase;           // секунды с начала опьянения
float uSwell;           // 0..1 накат: на нём картинка двоится

float4 DrunkPS(float2 uv : TEXCOORD0) : COLOR0
{
    float k = uIntensity;
    float2 px = (uv - 0.5) * uScreenResolution;
    float fromHero = length(px);
    float calm = lerp(0.45, 1.0, smoothstep(80.0, 460.0, fromHero));

    // Весь кадр: крен, приближение (прячет края за экраном) и снос
    float angle = sin(uPhase * 0.55) * 0.016 * k;
    float zoom = 1.0 - (0.045 + 0.012 * sin(uPhase * 0.43)) * k;
    float s = sin(angle);
    float c = cos(angle);
    float2 at = float2(px.x * c - px.y * s, px.x * s + px.y * c) * zoom;
    at += float2(sin(uPhase * 0.61) * 9.0, sin(uPhase * 0.47 + 1.0) * 6.0) * k;

    // Волны по кадру
    at.x += (sin(px.y * 0.011 + uPhase * 1.5) * 9.0 + sin(px.y * 0.026 - uPhase * 1.1) * 3.5) * k * calm;
    at.y += sin(px.x * 0.008 + uPhase * 1.2) * 7.0 * k * calm;

    // Двоение: второй глаз смотрит чуть в сторону
    float2 apart = float2(5.0 + 13.0 * uSwell, 3.0 * sin(uPhase * 0.8)) * k;
    float3 col = tex2D(uImage0, at / uScreenResolution + 0.5).rgb;
    float3 left = tex2D(uImage0, (at - apart) / uScreenResolution + 0.5).rgb;
    float3 right = tex2D(uImage0, (at + apart) / uScreenResolution + 0.5).rgb;
    float ghost = k * (0.10 + 0.32 * uSwell) * lerp(0.7, 1.0, calm);
    col = lerp(col, left * float3(1.06, 0.97, 0.9) * 0.5 + right * float3(0.97, 1.0, 1.04) * 0.5, ghost);

    // Хмельное тепло и мягкая виньетка
    float edge = saturate(dot(uv - 0.5, uv - 0.5) * 2.0);
    col *= lerp(float3(1.0, 1.0, 1.0), float3(1.07, 1.0, 0.88), k * (0.5 + 0.5 * edge));
    col *= 1.0 - edge * 0.2 * k;
    return float4(col, 1.0);
}

technique Technique1
{
    pass DrunkPass
    {
        PixelShader = compile ps_3_0 DrunkPS();
    }
}
