// Screen-фильтр рога раковины паладина: звуковые фронты расходятся конусом от раструба.
// Рефракция экрана + лёгкая аберрация на фронте, как у рёва короля (RoarShockwave.fx),
// но волна направленная: по оси uDirection в пределах конуса uSpreadCos, рядом с раструбом
// чуть шире. Фронты стартуют друг за другом с шагом uSpacing (доля жизни).
// Стандартный набор параметров ScreenShaderData — объявлены ВСЕ, которые ставит ваниль.
sampler uImage0 : register(s0); // экран
sampler uImage1 : register(s1);
float3 uColor;
float3 uSecondaryColor;
float uOpacity;
float2 uScreenResolution; // видимая область в мировых px (экран / зум) — так ставит ваниль
float2 uScreenPosition;   // мировой левый верх видимой области (минус offScreenRange)
float2 uTargetPosition; // раструб в мире (ваниль вычитает тот же offScreenRange)
float2 uDirection;      // ось звука на экране
float uProgress;        // 0..1 жизнь волны
float uTime;
float uIntensity;       // сила искажения
float2 uImageOffset;
float2 uZoom;
// Свои параметры
float uFronts;     // число фронтов (1..6)
float uSpacing;    // задержка между фронтами, доля жизни
float uSpreadCos;  // косинус полуугла конуса
float uMaxRadius;  // куда доходит фронт, мировые px

float4 HornPS(float2 uv : TEXCOORD0) : COLOR0
{
    // Всё в мировых px: при любом зуме волна стоит на раструбе
    float2 world = uScreenPosition + uv * uScreenResolution;
    float2 delta = world - uTargetPosition;
    float d = length(delta);
    float2 dir = delta / max(d, 0.001);
    float c = dot(dir, normalize(uDirection));

    // Конус: у самого раструба чуть шире, дальше — заданный угол. Назад и вниз к ногам не идёт:
    // рябь по грунту читается как деформация земли
    float near = saturate(1.0 - d / 60.0);
    float spread = lerp(uSpreadCos, 0.3, near);
    float cone = smoothstep(spread - 0.22, spread + 0.12, c);

    float p = saturate(uProgress);
    float span = max(1.0 - (uFronts - 1.0) * uSpacing, 0.05);
    float wave = 0.0;
    for (int i = 0; i < 6; i++)
    {
        float fi = (float)i;
        float active = step(fi + 0.5, uFronts);
        float pi = (p - fi * uSpacing) / span;
        float live = active * step(0.0001, pi) * step(pi, 1.0);
        pi = saturate(pi);
        float radius = (1.0 - pow(1.0 - pi, 1.7)) * uMaxRadius;
        float band = 12.0 + 46.0 * pi;
        wave += exp(-pow((d - radius) / band, 2.0)) * live * (1.0 - pi) * pow(0.85, fi);
    }

    // Ниже ног героя волна гаснет: грунт не рябит
    float aboveGround = 1.0 - saturate((delta.y - 16.0) / 26.0);
    float strength = uIntensity * uOpacity * cone * aboveGround;
    float2 offset = dir * (wave * strength * 26.0) / uScreenResolution;

    float3 col;
    col.r = tex2D(uImage0, uv - offset * 1.1).r;
    col.g = tex2D(uImage0, uv - offset).g;
    col.b = tex2D(uImage0, uv - offset * 0.9).b;
    col += float3(0.35, 0.75, 1.0) * saturate(wave) * 0.14 * strength;
    return float4(col, 1.0);
}

technique Technique1
{
    pass HornPass
    {
        PixelShader = compile ps_3_0 HornPS();
    }
}
