// Ониксовая краска (OnyxDye): как ванильная «цвет и чёрный», но в палитре Onyx Blaster.
// Серое уходит в глянцевый чёрный с лиловым бликом, насыщенное — в неоновый фиолетовый.
// Блик ложится туда, где пиксель светлее соседей, поэтому виден и на тёмной броне.
// Параметры ставит ArmorShaderData; соседи берутся через 2 px — один арт-пиксель.

sampler uImage0 : register(s0);
float2 uImageSize0;

// Цвета сняты с Item_3788
static const float3 Black0 = float3(0.047, 0.047, 0.071);
static const float3 Black1 = float3(0.067, 0.067, 0.090);
static const float3 Black2 = float3(0.106, 0.102, 0.137);
static const float3 Black3 = float3(0.161, 0.149, 0.204);
static const float3 Gloss1 = float3(0.267, 0.243, 0.337);
static const float3 Gloss2 = float3(0.475, 0.439, 0.537);
static const float3 Gloss3 = float3(0.686, 0.639, 0.741);

static const float3 Neon0 = float3(0.153, 0.016, 0.227);
static const float3 Neon1 = float3(0.259, 0.027, 0.388);
static const float3 Neon2 = float3(0.553, 0.012, 0.816);
static const float3 Neon3 = float3(0.678, 0.000, 1.000);

// Сколько своего света у неона в темноте
static const float NeonGlow = 0.45;

float Brightness(float3 c)
{
    return dot(c, float3(0.35, 0.45, 0.20));
}

float3 Straight(float4 c)
{
    return c.rgb / max(c.a, 0.004);
}

// Прозрачный сосед не считается: иначе весь контур спрайта получил бы блик
float Rise(float2 uv, float self)
{
    float4 c = tex2D(uImage0, uv);
    return c.a > 0.5 ? self - Brightness(Straight(c)) : 0.0;
}

float3 BlackRamp(float t)
{
    float3 c = lerp(Black0, Black1, smoothstep(0.08, 0.25, t));
    c = lerp(c, Black2, smoothstep(0.25, 0.42, t));
    c = lerp(c, Black3, smoothstep(0.42, 0.58, t));
    c = lerp(c, Gloss1, smoothstep(0.58, 0.72, t));
    c = lerp(c, Gloss2, smoothstep(0.72, 0.88, t));
    return lerp(c, Gloss3, smoothstep(0.88, 1.05, t));
}

float3 NeonRamp(float t)
{
    float3 c = lerp(Black0, Neon0, smoothstep(0.02, 0.14, t));
    c = lerp(c, Neon1, smoothstep(0.14, 0.28, t));
    c = lerp(c, Neon2, smoothstep(0.26, 0.48, t));
    return lerp(c, Neon3, smoothstep(0.48, 0.70, t));
}

float4 OnyxPS(float4 light : COLOR0, float2 uv : TEXCOORD0) : COLOR0
{
    float4 source = tex2D(uImage0, uv);
    if (source.a <= 0.0)
        return 0.0;

    float3 color = Straight(source);
    float2 step = 2.0 / max(uImageSize0, 1.0);
    float self = Brightness(color);
    float rise = Rise(uv + float2(0, step.y), self) + Rise(uv - float2(0, step.y), self)
               + Rise(uv + float2(step.x, 0), self) + Rise(uv - float2(step.x, 0), self);

    float high = max(color.r, max(color.g, color.b));
    float chroma = high - min(color.r, min(color.g, color.b));
    float neon = smoothstep(0.22, 0.42, chroma);

    float3 black = BlackRamp(self * 0.68 + max(rise, 0.0) * 0.28);
    float tone = high * 0.3 + self * 0.5 + rise * 0.22;
    float3 purple = NeonRamp(tone);

    float glow = neon * NeonGlow * smoothstep(0.3, 0.7, tone);
    float3 lit = lerp(light.rgb, max(light.rgb, light.a), glow);
    return float4(lerp(black, purple, neon) * lit * source.a, source.a * light.a);
}

technique Technique1
{
    pass OnyxPass
    {
        PixelShader = compile ps_3_0 OnyxPS();
    }
}
