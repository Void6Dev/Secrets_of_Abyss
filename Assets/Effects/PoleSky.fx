// fxc: /Op
// Небо Полярной звезды (PoleSky.cs): туманность и звёзды кружат вокруг полюса, каждая тянет дугу. Всё на сетке
// арт-пикселя (2 px). Рисовать в Immediate + AlphaBlend (premultiplied). Без пре-шейдера: FNA считает его неверно.

sampler uImage0 : register(s0);
sampler uNoise : register(s1);    // шум (линейно, повтор)

float2 uSize;      // размер квада, px
float uTime;
float4 uPole;      // xy — полюс в кваде (px), z — радиус границы (px), w — проявлено 0..1
float4 uTurn;      // x — поворот (рад), y — длина дуг (рад), z — удар доли 0..1, w — ночь стоит 0..1

static const float TAU = 6.28318;

float Hash(float2 p)
{
    p = p - 289.0 * floor(p / 289.0);
    return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453);
}

float Bayer2(float2 a) { a = floor(a); return frac(a.x * 0.5 + a.y * a.y * 0.75); }
float Bayer4(float2 a) { return Bayer2(0.5 * a) * 0.25 + Bayer2(a); }

float3 Iris(float t)
{
    float3 c0 = float3(0.46, 0.24, 0.95);
    float3 c1 = float3(0.25, 0.70, 1.00);
    float3 c2 = float3(0.95, 0.42, 0.86);
    float3 c3 = float3(0.30, 0.34, 1.00);
    float s = frac(t) * 4.0;
    float f = frac(s);
    f = f * f * (3.0 - 2.0 * f);
    float3 a = s < 1.0 ? c0 : s < 2.0 ? c1 : s < 3.0 ? c2 : c3;
    float3 b = s < 1.0 ? c1 : s < 2.0 ? c2 : s < 3.0 ? c3 : c0;
    return lerp(a, b, f);
}

float N(float2 p) { return tex2Dlod(uNoise, float4(p, 0.0, 0.0)).r; }

// Дуги слоя: кольца шириной band арт-пикселей, в каждом своя россыпь звёзд
float3 Trails(float r, float angle, float band, float dense, float chance, float seed, float spin)
{
    float ring = floor(r / band);
    float line0 = floor(Hash(float2(ring, seed)) * band);
    float on = step(abs(floor(r - ring * band) - line0), 0.5);
    float cells = max(3.0, floor(ring * band * dense / 40.0) + 3.0);
    float a = frac((angle - uTurn.x * spin) / TAU + Hash(float2(ring, seed + 4.0))) * cells;
    float id = floor(a);
    float h = Hash(float2(id + seed * 3.0, ring));
    on *= step(h, chance);
    float at = (a - id) * TAU / cells;                       // радианы от начала клетки
    float one = 1.2 / max(r, 1.0);                           // арт-пиксель в радианах
    float len = min(max(uTurn.y * (0.35 + 0.65 * frac(h * 17.0)), one), TAU / cells * 0.92);
    float along = at / len;
    on *= step(along, 1.0);
    float bright = 0.45 + 0.55 * frac(h * 31.0);
    float fade = lerp(1.0, sin(saturate(along) * 3.14159), saturate(len / one / 8.0 - 0.15));    // концы длинной дуги тают
    return (Iris(h * 7.0 + ring * 0.013) * 0.55 + 0.45) * on * bright * fade;
}

float4 SkyPS(float4 vertexColor : COLOR0, float2 uv : TEXCOORD0) : COLOR0
{
    float2 px = floor(uv * uSize / 2.0);
    float2 d = px - floor(uPole.xy / 2.0);
    float r = length(d), edge = uPole.z / 2.0;
    float angle = atan2(d.y, d.x);
    float inside = smoothstep(edge + 2.0, edge - 26.0, r);
    float outside = saturate((r - edge) / 160.0);

    float3 col = lerp(float3(0.045, 0.040, 0.135), float3(0.020, 0.016, 0.066), saturate(r / 620.0));

    // туманность кружит вместе со звёздами, но медленнее
    float s, c;
    sincos(-uTurn.x * 0.6, s, c);
    float2 q = float2(d.x * c - d.y * s, d.x * s + d.y * c) / 340.0;
    float2 bend = float2(N(q * 0.8 + uTime * 0.003), N(q * 0.8 + 0.43)) - 0.5;
    float n = N(q + bend * 0.5 + 0.21);
    float fil = N(q * 2.4 + bend + 0.57);
    float dens = saturate((n - 0.38) * 2.4) * (0.4 + 0.8 * fil);
    float lvl = floor(dens * 5.0 + Bayer4(px) * 0.7) / 5.0;
    col += Iris(n * 1.4 + r / 900.0) * lvl * lerp(0.36, 0.13, inside);

    float3 stars = Trails(r, angle, 5.0, 1.0, 0.50, 1.7, 1.0) * 0.75
        + Trails(r, angle, 9.0, 0.7, 0.55, 5.3, 1.0)
        + Trails(r, angle, 17.0, 0.5, 0.60, 9.1, 1.0) * 1.15;
    float loud = lerp(0.62 + 0.38 * outside, 0.20, inside) * (1.0 + 0.35 * uTurn.w);
    col += stars * loud;

    // свет полюса и кольцо, что бежит от него на каждую долю
    float glow = floor(saturate(1.0 - r / 130.0) * 6.0 + Bayer4(px) * 0.8) / 6.0;
    col += float3(0.16, 0.24, 0.50) * glow * glow * (0.7 + 0.5 * uTurn.z);
    float rim = saturate(1.0 - abs(r - edge) / 26.0);
    rim = floor(rim * 4.0 + Bayer4(px) * 0.8) / 4.0;
    col += float3(0.13, 0.22, 0.46) * rim * (0.45 + 0.75 * uTurn.z);

    float alpha = uPole.w * lerp(0.94, 0.97, inside);
    return float4(col * uPole.w, alpha);
}

technique Technique1
{
    pass SkyPass
    {
        PixelShader = compile ps_3_0 SkyPS();
    }
}
