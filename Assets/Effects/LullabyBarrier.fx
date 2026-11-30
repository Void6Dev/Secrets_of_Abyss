// Барьер колыбельной (KeeperLullabySystem): край купола вокруг маяка в кровавую луну.
// Издалека от него видна только тонкая бледная кромка. Проявляется там, где к нему подошли:
//   • вокруг игрока, когда тот у края (снаружи или изнутри), — пятно сот, гаснущее от него;
//   • вокруг тварей у кромки и внутри (они растворяются) — пятна поменьше;
//   • где тварь прошла сквозь кромку — волна по сотам от места входа;
//   • когда песня начинается, барьер вспыхивает весь и гаснет (uFlash).
// Соты — шестиугольники в мировых координатах (не плывут по экрану), линии в арт-пиксель,
// всё на сетке 2x2. В сплошных блоках не рисуется: uMask — по текселю на тайл.
// Рисовать в Immediate + AlphaBlend (premultiplied), квад = видимая часть круга.

sampler uImage0 : register(s0); // текстура квада не читается
sampler uMask : register(s1);   // r = 1 — сплошной тайл

float uOpacity;      // рост/угасание круга 0..1
float uTime;         // секунды
float3 uColor;       // основной сиреневый
float3 uLight;       // светлый — кромка и гребни волн

float2 uOrigin;      // мировая точка левого верхнего угла квада
float2 uSize;        // размер квада в мировых px
float2 uCenter;
float uRadius;

float uBase;         // яркость кромки, когда рядом никого
float uFlash;        // 0..1 — весь барьер виден (начало песни)
float4 uPlayer;      // xy — игрок, z — радиус проявления, w — сила
float4 uSpots[8];    // xy, радиус, сила
float4 uRipples[6];  // xy, возраст 0..1, сила

float2 uMaskOrigin;  // мировая точка левого верхнего угла маски
float uMaskSize;     // сторона маски в мировых px

static const float Band = 64.0;      // глубина полосы сот внутрь от кромки, px
static const float HexArt = 7.0;     // радиус соты в арт-пикселях
static const float RippleReach = 150.0;

float Hash(float2 p)
{
    return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453);
}

float2 Mod(float2 a, float2 b)
{
    return a - b * floor(a / b);
}

// Расстояние до ближайшей грани соты (0 на грани, 0.5 в центре) и центр соты
float HexEdge(float2 p, out float2 id)
{
    const float2 s = float2(1.0, 1.7320508);
    const float2 h = s * 0.5;
    float2 a = Mod(p, s) - h;
    float2 b = Mod(p - h, s) - h;
    float2 g = dot(a, a) < dot(b, b) ? a : b;
    id = p - g;
    return 0.5 - max(dot(abs(g), h), abs(g.x));
}

float Falloff(float dist, float radius)
{
    float t = saturate(1.0 - dist / max(radius, 1.0));
    return t * t * (3.0 - 2.0 * t);
}

float4 BarrierPS(float2 uv : TEXCOORD0) : COLOR0
{
    // центр арт-пикселя в мировых px
    float2 world = (floor((uOrigin + uv * uSize) / 2.0) + 0.5) * 2.0;
    float2 off = world - uCenter;
    float d = length(off);
    float depth = uRadius - d;           // > 0 — внутри
    if (depth < -2.0 || depth > Band)
        return 0;

    float solid = tex2D(uMask, (world - uMaskOrigin) / uMaskSize).r;
    if (solid > 0.5)
        return 0;

    // ---- где барьер проявлен ----
    float reveal = uPlayer.w * Falloff(length(world - uPlayer.xy), uPlayer.z);
    [unroll] for (int i = 0; i < 8; i++)
        reveal = max(reveal, uSpots[i].w * Falloff(length(world - uSpots[i].xy), uSpots[i].z));

    float wave = 0.0;
    [unroll] for (int j = 0; j < 6; j++)
    {
        float4 rp = uRipples[j];
        float dist = length(world - rp.xy);
        float t = rp.z;
        float ringR = lerp(6.0, RippleReach, sqrt(t));
        float ring = saturate(1.0 - abs(dist - ringR) / 10.0) * (1.0 - t);
        float core = Falloff(dist, lerp(48.0, 8.0, t)) * (1.0 - t);
        wave = max(wave, (ring + core * 0.7) * rp.w);
    }
    reveal = saturate(max(reveal, uFlash) + wave * 0.8);

    // ---- рисунок ----
    float g = saturate(1.0 - depth / Band);   // 1 у кромки, 0 в глубине

    // кромка: яркий арт-пиксель, за ним полупиксель тусклее; по ней бежит медленный блик
    float angle = atan2(off.y, off.x);
    float run = 0.5 + 0.5 * sin(angle * 9.0 - uTime * 1.6);
    float edgeCore = step(0.0, depth) * step(depth, 2.0);
    float edgeHalo = step(2.0, depth) * step(depth, 4.0) + step(depth, 0.0);
    float edge = edgeCore + edgeHalo * 0.4;
    float edgeA = edge * (uBase * (0.6 + 0.4 * run) + reveal * 0.85);

    // соты в арт-пикселях мира; каждая сота мерцает по-своему
    float2 id;
    float hexDist = HexEdge(world / 2.0 / HexArt, id) * HexArt;
    float hexLine = step(hexDist, 0.55) * step(4.0, depth);
    float flicker = 0.55 + 0.45 * sin(uTime * 2.3 + Hash(id) * 6.2832);
    float lineA = hexLine * reveal * g * (0.35 + 0.45 * flicker) + hexLine * wave * 0.5;
    float fill = (1.0 - hexLine) * step(4.0, depth) * reveal * g * g * (0.06 + 0.1 * flicker * Hash(id + 3.1));

    float alpha = saturate(edgeA + lineA + fill) * uOpacity;
    if (alpha <= 0.004)
        return 0;
    float bright = saturate(edgeCore * reveal + wave * hexLine + edgeCore * uBase * run * 0.5);
    float3 color = lerp(uColor, uLight, bright);
    // Альфа ниже яркости: барьер светится, а не закрашивает
    return float4(color * alpha, alpha * 0.55);
}

technique Technique1
{
    pass BarrierPass
    {
        PixelShader = compile ps_3_0 BarrierPS();
    }
}
