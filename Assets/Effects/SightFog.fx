// Screen-фильтр зрения (SightVision.cs): внутри зоны зрения темнеет всё, чего персонаж
// не видит по прямой, — тайлы, мобы, свет. Маска видимости — тексель на тайл, читается
// со сглаживанием, поэтому край тени мягкий, а не ступенькой.
// Стандартный набор параметров ScreenShaderData — объявлены ВСЕ, которые ставит ваниль
// (отсутствие любого из них даёт NRE в ScreenShaderData.Apply).
sampler uImage0 : register(s0); // экран
sampler uImage1 : register(s1); // маска видимости: R = 1 видно, 0 нет
float3 uColor;
float3 uSecondaryColor;
float uOpacity;         // сила тьмы: плавно растёт при входе в зону
float2 uScreenResolution;
float2 uScreenPosition;
float2 uTargetPosition;
float2 uDirection;
float uProgress;
float uTime;
float uIntensity;
float2 uImageOffset;
float2 uZoom;
// Свои параметры, ставит SightShaderData.Apply в момент отрисовки
float2 uWorldTopLeft;   // px мира в левом верхнем углу кадра
float2 uWorldViewSize;  // сколько px мира видно в кадре
float2 uMaskOriginTiles;
float2 uMaskSizeTiles;

static const float TilePx = 16.0;
// Невидимое не совсем чёрное: очертания помещения угадываются, но мобов в темноте не разглядеть
static const float DarkFloor = 0.03;

float4 SightPS(float2 uv : TEXCOORD0) : COLOR0
{
    float4 col = tex2D(uImage0, uv);
    float2 world = uWorldTopLeft + uv * uWorldViewSize;
    // Между центрами видимой и невидимой клетки маска даёт 0.5 ровно на их границе.
    // Тень начинаем с этой границы внутрь видимой клетки: иначе за стеной комнаты
    // проступала полоса в полтайла того, что за ней
    float sampled = tex2D(uImage1, (world / TilePx - uMaskOriginTiles) / uMaskSizeTiles).r;
    float visible = smoothstep(0.5, 0.95, sampled);
    float dark = (1.0 - visible) * uOpacity;
    col.rgb *= 1.0 - dark * (1.0 - DarkFloor);
    return col;
}

technique Technique1
{
    pass SightPass
    {
        PixelShader = compile ps_2_0 SightPS();
    }
}
