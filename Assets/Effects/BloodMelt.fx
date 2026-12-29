// fxc: /Op
// Спрайт превращается в кровь и стекает (чаша колокола, MotherTongueMaw). Пятна крови расползаются по нему, столбцы
// съезжают вниз каждый со своей скоростью, остаток разъедают дыры, сначала сверху.
// Сетка 2 px, без дизеринга и ореолов. Immediate + AlphaBlend (premultiplied), сэмплер точечный.

sampler uImage0 : register(s0);
float2 uTexSize;        // вся текстура, px
float4 uFrame;          // кадр: xy — угол, zw — размер, px
float uProgress;        // 0..1
float uSag;             // насколько далеко съезжают столбцы, арт-пиксели
float uSeed;

static const float3 Foam = float3(1.000, 0.715, 0.600);
static const float3 Light = float3(0.878, 0.300, 0.270);
static const float3 Body = float3(0.694, 0.142, 0.190);
static const float3 Dark = float3(0.430, 0.070, 0.150);
static const float3 Deep = float3(0.170, 0.030, 0.095);

float Hash21(float2 p)
{
    float3 q = frac(p.xyx * float3(0.1031, 0.1030, 0.0973));
    q += dot(q, q.yzx + 33.33);
    return frac((q.x + q.y) * q.z);
}

float Noise(float2 p)
{
    float2 i = floor(p), f = frac(p);
    f = f * f * (3.0 - 2.0 * f);
    return lerp(lerp(Hash21(i), Hash21(i + float2(1, 0)), f.x),
                lerp(Hash21(i + float2(0, 1)), Hash21(i + float2(1, 1)), f.x), f.y);
}

float4 MeltPS(float4 light : COLOR0, float2 uv : TEXCOORD0) : COLOR0
{
    float2 cell = floor((uv * uTexSize - uFrame.xy) / 2.0);
    float t = saturate(uProgress);

    // Струи по 2–4 пикселя шириной: соседние столбцы текут вместе, но не все разом
    float run = Noise(float2(cell.x / 4.5, uSeed)) * 0.7 + Noise(float2(cell.x / 1.6, uSeed + 7.0)) * 0.3;
    float sag = floor(pow(t, 1.7) * uSag * (0.25 + 1.5 * run));
    float2 from = float2(cell.x, cell.y - sag);
    float inside = step(0.0, from.y);
    float4 tex = tex2Dlod(uImage0, float4((uFrame.xy + from * 2.0 + 1.0) / uTexSize, 0, 0));

    // Тон спрайта переходит в тон крови
    float lum = dot(tex.rgb, float3(0.3, 0.55, 0.15));
    float strand = Noise(float2(cell.x / 1.8, from.y / 9.0 + uSeed));
    lum = saturate(lum + (strand - 0.5) * 0.25);
    float3 blood = lum < 0.12 ? Deep : lum < 0.30 ? Dark : lum < 0.55 ? Body : lum < 0.80 ? Light : Foam;

    float spread = t * 2.6 - Noise(from / 6.0 + uSeed) * 0.75 - 0.05;
    float3 color = spread > 0.0 ? blood : tex.rgb;
    if (spread > 0.0 && spread < 0.10 && lum > 0.12)
        color = Light;

    // Дыры: верх уходит раньше низа
    float hold = Noise(from / 5.0 + uSeed + 31.0) * 0.6 + saturate(cell.y / (uFrame.w * 0.5)) * 0.4;
    float gone = (t - 0.4) / 0.6 * 1.02;
    float alpha = tex.a * inside * step(gone, hold);
    if (gone > 0.0 && hold - gone < 0.05)
        color = Light;

    return float4(color * light.rgb, 1.0) * alpha * light.a;
}

technique Technique1
{
    pass MeltPass
    {
        PixelShader = compile ps_3_0 MeltPS();
    }
}
