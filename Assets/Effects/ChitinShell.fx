// fxc: /Op
// Панцирь хитинового комплекта (Common/Players/ChitinShellFx.cs). Рисуется накладкой поверх листа брони,
// поэтому сама броня и её краска остаются нетронутыми.
// BreakPass — целый лист трескается от uCenter и отваливается кусками, открывая треснувший под ним.
// BreakDyedPass — только трещины: куски крашеной брони сюда не попадают, накладка не знает её цвета.
// MoltPass — полоса мягкого бледного панциря идёт от ног к рогам: ниже неё уже новая броня, выше ещё старая.
// Всё в арт-пикселях кадра 20x28: он общий у шлема, тела и ног, так что трещины идут по фигуре насквозь.

sampler uImage0 : register(s0);
float2 uImageSize0;
float4 uSourceRect;

float uTick;       // тиков от начала
float uSplit;      // строка кадра, на которой старый лист сменяется новым
float uStrength;   // яркость кромки: на полпути роста она скромнее
float uSeed;
float2 uCenter;    // откуда расходится, арт-пиксели кадра

static const float CellSize = 5.5;
static const float BandHalf = 4.5;      // полоса мягкого панциря, половина высоты
static const float CrackSpeed = 2.4;    // арт-пикселей за тик

static const float3 White = float3(1.00, 0.96, 0.84);
static const float3 Amber = float3(0.96, 0.72, 0.28);
static const float3 Soft0 = float3(0.27, 0.15, 0.26);
static const float3 Soft1 = float3(0.72, 0.44, 0.42);
static const float3 Soft2 = float3(0.98, 0.78, 0.62);
static const float3 Soft3 = float3(1.00, 0.95, 0.84);

float2 Hash2(float2 v)
{
    float3 h = frac(v.xyx * float3(0.1031, 0.1030, 0.0973) + uSeed * 0.137);
    h += dot(h, h.yzx + 33.33);
    return frac((h.xx + h.yz) * h.zy);
}

float Tone(float3 c)
{
    return dot(c, float3(0.35, 0.45, 0.20));
}

float2 ArtPixel(float2 uv)
{
    return floor((uv * uImageSize0 - uSourceRect.xy) * 0.5);
}

float4 Sheet(float2 p)
{
    float2 inside = step(0.0, p) * step(p, uSourceRect.zw * 0.5 - 1.0);
    float4 c = tex2D(uImage0, (uSourceRect.xy + p * 2.0 + 1.0) / uImageSize0);
    return c * inside.x * inside.y;
}

// xy — середина ближайшего куска, z — расстояние до границы с соседним
float3 Chunk(float2 p)
{
    float2 grid = floor(p / CellSize);
    float near = 100.0;
    float next = 100.0;
    float2 middle = 0.0;
    for (int y = -1; y <= 1; y++)
    {
        for (int x = -1; x <= 1; x++)
        {
            float2 cell = grid + float2(x, y);
            float2 at = (cell + 0.15 + Hash2(cell) * 0.7) * CellSize;
            float d = distance(p, at);
            if (d < near)
            {
                next = near;
                near = d;
                middle = at;
            }
            else if (d < next)
                next = d;
        }
    }
    return float3(middle, next - near);
}

// Свет: раскалённое светится само, остальное — как броня. light приходит умноженным на прозрачность игрока
float4 Lit(float3 color, float glow, float4 light)
{
    return float4(color * lerp(light.rgb, light.aaa, glow), light.a);
}

// Остывающая трещина; a = 0 — здесь её нет
float4 Crack(float2 p, float border)
{
    float heat = uTick - distance(p, uCenter) / CrackSpeed;
    if (border >= 0.62 || heat <= 0.0)
        return 0.0;
    return float4(heat < 1.6 ? White : heat < 5.0 ? Amber : Soft0, 1.0);
}

float4 BreakPS(float4 light : COLOR0, float2 uv : TEXCOORD0) : COLOR0
{
    float2 p = ArtPixel(uv);
    float3 chunk = Chunk(p);
    float2 away = chunk.xy - uCenter;
    float far = length(away);

    // Кусок сперва отходит на арт-пиксель, потом отваливается
    float leave = 9.0 + far * 0.7 + Hash2(chunk.xy).x * 7.0;
    float loose = step(leave - 6.0, uTick);
    float2 from = p - loose * floor(away / max(far, 0.01) + 0.5);
    float3 source = Chunk(from);
    float4 shell = Sheet(from);
    if (shell.a < 0.5 || uTick > leave || distance(source.xy, chunk.xy) > 0.01)
        return 0.0;

    float4 crack = Crack(p, chunk.z);
    if (crack.a > 0.5)
        return Lit(crack.rgb, step(0.5, crack.r) * 0.9, light);
    float flash = step(leave - 2.0, uTick);
    return Lit(lerp(shell.rgb, Soft2, flash * 0.4), flash * 0.25, light);
}

float4 BreakDyedPS(float4 light : COLOR0, float2 uv : TEXCOORD0) : COLOR0
{
    float2 p = ArtPixel(uv);
    float4 crack = Crack(p, Chunk(p).z);
    // Выше uSplit целого панциря уже нет, трещине там не на чем держаться
    if (Sheet(p).a < 0.5 || p.y < uSplit || crack.a < 0.5 || crack.r < 0.5)
        return 0.0;
    return Lit(crack.rgb, 0.9, light);
}

float4 MoltPS(float4 light : COLOR0, float2 uv : TEXCOORD0) : COLOR0
{
    float2 p = ArtPixel(uv);
    float4 shell = Sheet(p);
    if (shell.a < 0.5)
        return 0.0;

    // Полоса идёт снизу вверх; края рваные, пластинками
    float2 rag = Hash2(Chunk(p).xy);
    float above = uSplit - p.y;                         // < 0 — полоса здесь уже прошла
    float lead = above - BandHalf + rag.x * 3.0;
    float trail = -above - BandHalf + rag.y * 4.0;
    if (lead > 0.0 || trail > 0.0)
        return 0.0;

    float tone = saturate(Tone(shell.rgb) * 1.25);
    float3 soft = tone < 0.12 ? Soft0 : tone < 0.42 ? Soft1 : tone < 0.72 ? Soft2 : Soft3;
    if (lead > -1.0 && tone >= 0.12)
        return Lit(lerp(soft, White, uStrength), 0.8 * uStrength, light);
    if (trail > -2.0)       // твердеет: сквозь мягкий панцирь уже виден цвет брони
        return Lit(soft, 0.0, light) * 0.5;
    return Lit(soft, 0.2 * uStrength, light);
}

technique Technique1
{
    pass BreakPass
    {
        PixelShader = compile ps_3_0 BreakPS();
    }
    pass BreakDyedPass
    {
        PixelShader = compile ps_3_0 BreakDyedPS();
    }
    pass MoltPass
    {
        PixelShader = compile ps_3_0 MoltPS();
    }
}
