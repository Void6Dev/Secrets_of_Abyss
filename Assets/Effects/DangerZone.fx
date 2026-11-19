// Зона удара — общий телеграф атак босса. Прямоугольник, стоящий на грунте (низ квада —
// поверхность): ровно та область, куда придёт удар.
//   • рамка и линия уровня — яркие и непрозрачные: видны и на дневном небе, где
//     аддитивное свечение пропадает, и в темноте (рамка ещё и светится);
//   • заливка поднимается снизу вверх с uProgress — зона полная, значит удар сейчас;
//   • диагональные полосы бегут, в последней четверти зона мигает;
//   • uSafe = 1 — безопасная зона (брешь в приливе): без полос, мигания и линии уровня.
// Пиксели 2x2, как у спрайтов. Рисовать в Immediate + AlphaBlend (premultiplied).

sampler uImage0 : register(s0); // текстура квада не читается
float uOpacity;
float uTime;
float uProgress;  // 0..1: доля предупреждения, прошедшая до удара
float3 uColor;
float2 uSizePx;   // размер зоны в мировых px
float uSafe;
float uStyle;     // язык телеграфа: 0 обычный, 1 король (трещины), 2 паладин (шевроны), 3 маг (вода)
float uDir;       // ±1 — удар идёт вдоль полосы, заливка бежит по X; 0 — заливка снизу вверх

static const float PixelPx = 2.0;

float Hash(float n) { return frac(sin(n * 12.9898) * 43758.5453); }

float4 ZonePS(float2 uv : TEXCOORD0) : COLOR0
{
    float2 cells = max(uSizePx / PixelPx, 1.0);
    float2 cell = floor(uv * cells);
    float up = uSizePx.y - (cell.y + 0.5) * PixelPx; // px от грунта
    float danger = 1.0 - uSafe;

    // Рамка: бока и верх. Низ — грунт, там её нет
    float edge = min(min(cell.x, cells.x - 1.0 - cell.x), cell.y);
    float border = step(edge, 0.5);

    float2 px = cell * PixelPx;
    float along = uDir >= 0.0 ? uv.x : 1.0 - uv.x;
    float level = uProgress * uSizePx.y;
    float isKing = step(0.5, uStyle) * step(uStyle, 1.5);
    float isKnight = step(1.5, uStyle) * step(uStyle, 2.5);
    float isMage = step(2.5, uStyle);
    float lane = step(0.5, abs(uDir));

    // Граница заливки: у короля рваная (грунт трескается), у мага волнистая (вода поднимается)
    float jag = (Hash(floor(px.x / 6.0)) - 0.5) * 12.0 * isKing;
    float wave = floor(sin(px.x / 11.0 + uTime * 5.0) * 2.0) * PixelPx * isMage;
    float upLevel = up + jag + wave;
    float charged = lane > 0.5 ? step(along, uProgress) : step(upLevel, level);
    float distToLevel = lane > 0.5 ? abs(along - uProgress) * uSizePx.x : abs(upLevel - level);
    float levelLine = step(distToLevel, PixelPx) * step(uProgress, 0.999) * danger;

    // Рисунок у каждого свой: диагонали — общий запасной вариант
    float plain = step(frac((px.x + uSizePx.y - px.y) / 14.0 - uTime * 1.6), 0.45);
    float crackX = abs(frac(px.x / 26.0 + Hash(floor(px.y / 6.0)) * 0.42) - 0.5);
    float cracks = step(crackX, 0.06) * step(frac(px.y / 18.0 + Hash(floor(px.x / 26.0))), 0.8);
    float chevronDir = uDir >= 0.0 ? 1.0 : -1.0;
    float chevrons = step(frac((px.x * chevronDir - abs(up - uSizePx.y * 0.5) * 0.9) / 24.0 - uTime * 2.2), 0.42);
    float bubbleCell = Hash(floor(px.x / 10.0) * 3.1 + floor(px.y / 10.0 + uTime * 3.0));
    float bubbles = step(0.82, bubbleCell) * step(length(frac(px / 10.0 + float2(0.0, uTime * 3.0)) - 0.5), 0.36);
    float rest = 1.0 - isKing - isKnight - isMage;
    float stripe = (plain * rest + cracks * isKing + chevrons * isKnight + bubbles * isMage) * danger;

    float appear = smoothstep(0.0, 0.15, uProgress);
    float late = smoothstep(0.75, 1.0, uProgress);
    // Мигает только обычная зона: у своих языков развязку показывает сама заливка
    float blink = lerp(1.0, 0.8 + 0.2 * sign(sin(uTime * 30.0)) * late, danger * rest);

    float topFade = 1.0 - 0.45 * saturate(up / uSizePx.y);
    float pattern = 0.10 * rest + 0.42 * isKing + 0.26 * isKnight + 0.3 * isMage;
    // Зона рисуется поверх всего (и поверх игрока), поэтому заливка лёгкая: читается рамка,
    // уровень и рисунок, а не сплошная плашка. У грунта — плотнее: опасность идёт по земле
    float ground = 1.0 - saturate(up / 22.0);
    float alpha = (0.1 + pattern * stripe * 0.8 + 0.2 * charged + 0.22 * ground * danger) * topFade;
    float3 color = uColor * (0.7 + 0.3 * charged + 0.3 * stripe * (isKing + isMage));

    float outline = saturate(border + levelLine);
    alpha = lerp(alpha, 0.95, outline);
    color = lerp(color, lerp(uColor, 1.0, 0.5), outline);

    alpha *= appear * blink * uOpacity;
    // Рамка и линия светятся сверх альфы: в темноте они горят, а не тонут
    float3 glow = uColor * 0.35 * outline * appear * uOpacity;
    return float4(color * alpha + glow, alpha); // premultiplied
}

technique Technique1
{
    pass ZonePass
    {
        PixelShader = compile ps_3_0 ZonePS();
    }
}
