// Серп замаха тяжёлого оружия (ClubProjectile.SwingSweep): вода срывается с бойка лентой струй,
// у каждой свой хвост. По внешней кромке могут сидеть зубья, остриём наружу и вперёд по ходу.
// Палитру задаёт оружие: причальная свая — красная вода, Зубодробилка — прилив и клыки.
// Сетка 2 px, без дизеринга и ореолов. Immediate + AlphaBlend (premultiplied), сэмплер точечный.

sampler uImage0 : register(s0); // текстура квада не читается
float uOpacity;
float3 uColor;          // свет мира у бойка
float2 uSizePx;         // сторона квада в мировых px, центр квада — плечо
float uSeed;
float uDir;             // сторона удара ±1
float4 uA;              // угол бойка от вертикали, длина серпа (рад), остаток серпа 0..1, высота зуба (0 — без зубьев)
float4 uB;              // внешний радиус, толщина, шаг зубьев в px
float3 uFoam;
float3 uLight;
float3 uBody;
float3 uDark;
float3 uDeep;
float3 uTooth;
float3 uToothShade;

static const float PixelPx = 2.0;
static const float TwoPi = 6.2831853;

float Hash11(float p)
{
    p = frac(p * 0.1031);
    p *= p + 33.33;
    p *= p + p;
    return frac(p);
}

float4 SweepPS(float2 uv : TEXCOORD0) : COLOR0
{
    float2 cells = max(uSizePx / PixelPx, 1.0);
    float2 d = (floor(uv * cells) + 0.5) * PixelPx - uSizePx * 0.5;
    float r = length(d);
    float ang = atan2(d.x * uDir, -d.y);            // 0 — вверх, растёт по ходу удара
    float behind = frac((uA.x - ang) / TwoPi) * TwoPi;
    float span = max(uA.y, 0.01);
    float u = behind / span;                        // 0 — у бойка, 1 — хвост

    float depth = uB.x - r;
    float thick = uB.y * pow(saturate(1.0 - u), 0.8) * (0.55 + 0.45 * smoothstep(0.0, 0.15, u));
    float ring = Hash11(floor(depth / PixelPx) * 1.7 + uSeed);
    float edge = step(depth, 5.0);
    float len = (0.45 + 0.55 * ring + 0.25 * edge) * uA.z;
    float body = step(0.0, depth) * step(depth, thick) * step(u, min(len, 1.0));

    float inner = step(thick * 0.6, depth);
    float3 color = lerp(uBody, uDark, inner);
    color = lerp(color, uLight, step(0.72, ring));
    color = lerp(color, uDeep, inner * step(ring, 0.4));
    color = lerp(color, uLight, step(depth, 7.0));
    color = lerp(color, uFoam, step(depth, 4.0));

    // Зубья едут вместе с бойком: отсчёт от него, к хвосту мельчают
    float over = -depth;
    float pitch = max(uB.z, 4.0);
    float a = behind * uB.x / pitch - 0.35;
    float i = floor(a);
    float size = uA.w * pow(saturate(1.0 - (i + 0.5) * pitch / uB.x / (span * uA.z + 0.001)), 0.6) * (1.0 - 0.25 * Hash11(i + uSeed));
    float slant = a - i + over / pitch * 0.55;
    float height = size * (1.0 - abs(slant - 0.5) * 2.0 / 0.86);
    float tooth = step(-2.0, over) * step(over, height) * step(0.0, i) * step(u, uA.z) * step(3.0, size);
    float shade = step(height - over, 2.6) * step(0.5, slant);
    color = lerp(color, lerp(uTooth, uToothShade, shade), tooth);

    float alpha = max(body, tooth) * uOpacity;
    return float4(color * uColor * alpha, alpha);
}

technique Technique1
{
    pass SweepPass
    {
        PixelShader = compile ps_3_0 SweepPS();
    }
}
