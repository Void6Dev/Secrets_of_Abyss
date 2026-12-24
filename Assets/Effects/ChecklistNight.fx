// fxc: /Op
// Ночь на страницах Boss Checklist (Common/Systems/Telescope/WandererEntry.Draw.cs). Квад на всю книгу,
// всё в арт-пикселях. Ночь растекается от uFront, как чернила, и так же стягивается обратно; рельеф
// страниц (сгиб, пятна) просвечивает, обложка и обрез остаются книгой.
// Рисовать в SpriteSortMode.Immediate + AlphaBlend (premultiplied).

sampler uImage0 : register(s0);   // белый квад
sampler uPaper : register(s1);    // LogUI_Paper самого Boss Checklist
sampler uNoise : register(s2);    // SwampNoise (линейно, по кругу)

float2 uGrid;      // размер книги в арт-пикселях
float3 uFront;     // xy — откуда растекается, z — радиус
float uTime;
float uStars;      // видны ли звёзды, 0..1

static const float Cell = 11.0;

float Bayer2(float2 a)
{
    a = floor(a);
    return frac(a.x * 0.5 + a.y * a.y * 0.75);
}

float Bayer4(float2 a)
{
    return Bayer2(0.5 * a) * 0.25 + Bayer2(a);
}

float3 Iris(float t)
{
    float s = frac(t) * 3.0;
    float f = frac(s);
    float3 c0 = float3(0.46, 0.24, 0.95);
    float3 c1 = float3(0.25, 0.70, 1.00);
    float3 c2 = float3(0.95, 0.42, 0.86);
    float3 a = s < 1.0 ? c0 : s < 2.0 ? c1 : c2;
    float3 b = s < 1.0 ? c1 : s < 2.0 ? c2 : c0;
    return lerp(a, b, f * f * (3.0 - 2.0 * f));
}

float Hash(float2 v)
{
    float3 h = frac(v.xyx * float3(0.1031, 0.1030, 0.0973));
    h += dot(h, h.yzx + 33.33);
    return frac((h.x + h.y) * h.z);
}

float4 NightPS(float4 vertexColor : COLOR0, float2 uv : TEXCOORD0) : COLOR0
{
    float2 p = floor(uv * uGrid);
    float4 paper = tex2D(uPaper, (p + 0.5) / uGrid);
    float tone = dot(paper.rgb, float3(0.30, 0.59, 0.11));
    // Снизу обрез страниц: он темнее бумаги; по углам обложки золото
    float page = step(0.5, paper.a) * step(paper.r - paper.b, 0.36) * (p.y < uGrid.y * 0.905 ? 1.0 : step(0.72, tone))
        * step(abs(p.x + 0.5 - uGrid.x * 0.5), uGrid.x * 0.4835) * step(p.y, uGrid.y * 0.93);

    float2 d = p - uFront.xy;
    float far = length(d);
    float n = tex2D(uNoise, p / 210.0 + float2(0.0, uTime * 0.012)).r;
    float n2 = tex2D(uNoise, p / 74.0 + float2(uTime * 0.02, 0.4)).g;
    // Край рваный, но у самой середины собирается в точку
    float ragged = ((n - 0.5) * 74.0 + (n2 - 0.5) * 30.0) * saturate(uFront.z / 60.0);
    float inside = uFront.z - far + ragged;
    float bay = Bayer4(p);
    if (page < 0.5 || uFront.z <= 0.0 || inside < -9.0 + bay * 9.0)
        return float4(0.0, 0.0, 0.0, 0.0);

    float3 ink = float3(0.075, 0.060, 0.210);
    if (inside < 0.0)
        return float4(ink * 0.8, 1.0) * vertexColor.a;

    // Небо: темнее к краям, наискосок туманность
    float band = saturate(1.0 - abs(dot(p - uGrid * 0.5, float2(0.50, 0.866))) / 95.0);
    float cloud = tex2D(uNoise, p / 260.0 + float2(uTime * 0.006, 0.23)).r;
    float wisp = tex2D(uNoise, p / 120.0 + float2(0.61, -uTime * 0.008)).g;
    float dens = floor(saturate(band * (cloud * 1.5 - 0.22) + (wisp - 0.62) * 0.7) * 5.0 + bay * 0.85) / 5.0;
    float3 col = lerp(float3(0.026, 0.026, 0.088), float3(0.050, 0.052, 0.150), floor(uv.y * 6.0 + bay) / 6.0);
    col += lerp(float3(0.10, 0.12, 0.34), float3(0.30, 0.16, 0.42), wisp) * dens;

    // Звёзды: по одной на клетку, и то не в каждой
    float2 cell = floor(p / Cell);
    float roll = Hash(cell + 3.7);
    float2 at = cell * Cell + 2.0 + floor(float2(Hash(cell + 17.1), Hash(cell + 41.9)) * (Cell - 4.0));
    float2 off = abs(p - at);
    float near = off.x + off.y;
    float tw = 0.5 + 0.5 * sin(uTime * (1.0 + 3.0 * Hash(cell + 9.3)) + roll * 40.0);
    float lit = roll > 0.90 ? (near < 0.5 ? 1.0 : near < 1.5 ? 0.20 + 0.40 * tw : 0.0)
        : roll > 0.42 ? (near < 0.5 ? 0.25 + 0.45 * tw : 0.0) : 0.0;
    col += lerp(float3(0.62, 0.72, 1.0), float3(1.0, 0.90, 0.72), step(0.97, roll)) * lit * uStars;

    // Сгиб и пятна бумаги
    col *= 0.45 + 0.55 * saturate(tone / 0.93);

    // Кромка: светлая нитка и переливчатое свечение за ней
    float glow = floor(saturate(1.0 - inside / 17.0) * 4.0 + bay * 0.8) / 4.0;
    float3 iris = Iris(atan2(d.y, d.x) / 6.2832 + far / 240.0 - uTime * 0.12);
    col += iris * glow * 0.75;
    if (inside < 1.6)
        col = lerp(iris, float3(1.0, 1.0, 1.0), 0.55);
    return float4(col, 1.0) * vertexColor.a;
}

technique Technique1
{
    pass NightPass
    {
        PixelShader = compile ps_3_0 NightPS();
    }
}
