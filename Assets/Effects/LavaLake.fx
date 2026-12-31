// Лава озера Шлакоеда (LavaLairBackdrop.Lake.cs). Рисуется один квад на весь экран: s0 — карта клеток, точка на тайл:
// R — глубина от зеркала, (тайлы + 1) / 8, G — свет, B — сколько клетки красить, считая сверху. Глубина и свет между клетками текут
// плавно, поэтому у лавы нет стыков ни у потолков, ни на разных уровнях. s1 — узор, палитра и яркость (lake.py):
// цвет — ступень палитры от яркости на этой глубине плюс узор, узор стоит в мире. Всё на сетке 2x2 px мира.
// Рисовать в Immediate + LinearClamp.

sampler uMap : register(s0);
sampler uArt : register(s1);

float2 uCells;      // размер карты в тайлах
float2 uOrigin;     // её угол в узоре, арт-пиксели, не меньше нуля
float3 uFrame;      // кадр: канал
float uSheet;       // и полоса
float uCut;         // 1 — резать по зеркалу: лава ложится прямо в кадр, а не на уже нарисованную жидкость

static const float TileRows = 8.0;
static const float BodyRows = 192.0;
static const float2 ArtSize = float2(1024.0, 774.0);
static const float CoolSteps = 4.0;     // в темноте лава сперва краснеет: от одного затемнения блики уходят в оливковый
static const float RunRow = 768.0, RampRow = 772.0, BaseRow = 773.0;

float3 Art(float x, float row)
{
    return tex2D(uArt, float2(frac((x + 0.5) / ArtSize.x), (row + 0.5) / ArtSize.y)).rgb;
}

float Pattern(float3 packed)
{
    return dot(packed, uFrame) * 12.75 - 3.0;
}

float4 LakePS(float4 color : COLOR0, float2 uv : TEXCOORD0) : COLOR0
{
    float2 art = floor(uv * uCells * TileRows);
    float4 cell = tex2D(uMap, (art + 0.5) / TileRows / uCells);
    float painted = tex2D(uMap, (floor((art + 0.5) / TileRows) + 0.5) / uCells).b;

    float depth = floor((cell.r * 8.0 - 1.0) * TileRows);
    float row = max(depth, 0.0);

    float2 at = art + uOrigin;
    float pattern = Pattern(Art(at.x, uSheet * BodyRows + at.y - floor(at.y / BodyRows) * BodyRows));
    float level = Art(min(row, 60.0), BaseRow).r * 12.75 + pattern * saturate((row - 1.0) / 8.0);
    level += Pattern(Art(at.x, RunRow + uSheet)) * step(row, 2.5);
    level -= (1.0 - cell.g) * CoolSteps;

    float3 lava = Art(clamp(floor(level + 0.5), 0.0, 10.0), RampRow) * saturate(cell.g * 1.6);
    float shown = step((art.y + 0.5) / TileRows - floor((art.y + 0.5) / TileRows), painted) * (1.0 - uCut * step(depth, -0.5));
    return float4(lava, 1.0) * shown * color;
}

technique Technique1
{
    pass LakePass { PixelShader = compile ps_3_0 LakePS(); }
}
