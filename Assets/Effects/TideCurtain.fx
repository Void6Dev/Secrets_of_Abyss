// Приливная стена Короля-краба (Tide Call): одна большая ломающаяся волна, родня KingCrabWave.png —
// те же восемь ступеней палитры, загнутый гребень и клубы пены у подошвы.
//   • передняя кромка — белая рваная пена, за ней тонкий светлый кант и тёмная толща с жилами,
//     которые тянет вверх по стене;
//   • гребень — губа, загнутая вперёд вокруг тёмной трубы, кончик рвётся каплями;
//   • спина опадает назад и рвётся на пряди: видно, куда волна идёт;
//   • брешь — сквозная труба: внутри тёмная прозрачная глубина, по краю пенный обод;
//   • подошва — клубы пены. Если брешь у земли, клубов нет: там проход.
// Ранят только хитбоксы валов (полоса uSpan.w за кромкой); губа, спина и пена — картинка.
// Всю стену рисует один вал — гребень. Пиксели 2x2 по мировой сетке.
// Рисовать в Immediate + AlphaBlend (premultiplied).

sampler uImage0 : register(s0); // квад, не читается
sampler uImage1 : register(s1); // WaveNoise.png, wrap (SoAVfx.BindNoise)
float uTime;
float uOpacity;
float2 uSizePx;   // размер квада в мировых px
float2 uWorldTL;  // мировой левый верхний угол квада (кратен 2)
float4 uFront;    // x — X кромки у грунта, y — Y грунта, z — направление хода, w — отставание кромки на px высоты
float4 uSpan;     // x — высота воды сейчас, y и z — низ и верх бреши над грунтом, w — толщина, которая ранит
float3 uLight;    // освещённость мира: толща темнеет ночью, пена светится

static const float PixelPx = 2.0;
static const float BackPx = 210.0; // спина за толщей
static const float Pi = 3.14159265;

// Ступени листа KingCrabWave.png
float3 Ramp(float t)
{
    float3 c = float3(0.020, 0.090, 0.188);
    c = lerp(c, float3(0.035, 0.149, 0.278), step(0.14, t));
    c = lerp(c, float3(0.051, 0.329, 0.522), step(0.30, t));
    c = lerp(c, float3(0.094, 0.463, 0.667), step(0.44, t));
    c = lerp(c, float3(0.220, 0.620, 0.780), step(0.57, t));
    c = lerp(c, float3(0.451, 0.820, 0.902), step(0.70, t));
    c = lerp(c, float3(0.745, 0.933, 0.980), step(0.82, t));
    c = lerp(c, float3(1.0, 1.0, 1.0), step(0.92, t));
    return c;
}

float N(float x, float y)
{
    return tex2Dlod(uImage1, float4(x, y, 0, 0)).r;
}

// Крупные пятна без мелкой ряби
float Smooth(float x, float y)
{
    const float o = 0.02;
    return (N(x - o, y - o) + N(x + o, y - o) + N(x - o, y + o) + N(x + o, y + o)) * 0.25;
}

float Hash(float n)
{
    return frac(sin(n * 12.9898) * 43758.5453);
}

// Ряд клубов пены: xy — на клубе ли и тон (кант сверху белый, внутри светло-голубой, низ темнее)
float2 Puffs(float f, float h, float w, float base, float size, float seed)
{
    float2 best = float2(0.0, 0.0);
    float id0 = floor(f / w);
    for (int j = -1; j <= 1; j++)
    {
        float id = id0 + j;
        float rnd = Hash(id * 1.37 + seed);
        float2 c = float2((id + 0.5 + (rnd - 0.5) * 0.4) * w, base + size * (rnd - 0.5) * 0.7);
        float R = size * (0.75 + 0.45 * Hash(id * 2.11 + seed));
        float2 v = float2(f, h) - c;
        float r = length(v);
        float on = step(r, R) + step(h, c.y) * step(abs(v.x), R * 0.9);
        float edge = R - r;
        float tone = lerp(0.86, 0.95, step(edge, 3.0));
        tone = lerp(tone, 0.74, step(5.0, length(v - float2(-0.25, 0.3) * R) - R * 0.55));
        tone = lerp(tone, 0.95, step(edge, 3.0) * step(0.0, v.y));
        best = lerp(best, float2(1.0, tone), step(0.5, on) * step(best.x, 0.5));
    }
    return best;
}

float4 CurtainPS(float2 uv : TEXCOORD0) : COLOR0
{
    float2 cell = floor(uv * uSizePx / PixelPx);
    float2 p = uWorldTL + (cell + 0.5) * PixelPx; // центр арт-пикселя в мире
    float t = uTime;
    float H = uSpan.x;
    float grow = saturate(H / 230.0);           // низкая волна — маленькая губа

    float h = uFront.y - p.y;                    // высота над грунтом
    float f = (p.x - uFront.x) * uFront.z + h * uFront.w; // вперёд от кромки на этой высоте

    // ---- Труба под губой: круг впереди кромки, вокруг него загибается гребень
    float R = 38.0 * grow;
    float2 v = float2(f - 20.0 * grow, h - (H - 40.0 * grow));
    float r = length(v);
    float ang = atan2(v.y, -v.x);                // 0 — назад, к толще; pi/2 — вверх; pi — вперёд
    ang += 2.0 * Pi * step(ang, -Pi * 0.5);
    float along = saturate(ang / 3.75);          // 1 — кончик губы

    float edgeN = Smooth(h / 170.0 - t * 0.55, 0.23) - 0.5;
    float s = -f + edgeN * 26.0;
    float lipN = Smooth(ang * 0.22 - t * 0.5, 0.61);
    float lipW = 46.0 * grow * pow(saturate(1.0 - along), 0.7) * (0.72 + 0.56 * lipN);
    float lip = step(R, r) * step(r, R + lipW) * step(0.45, ang) * step(along, 0.999) * step(PixelPx, lipW);

    // ---- Толща и спина
    float back = saturate((s - uSpan.w) / BackPx);
    float topN = Smooth(s / 190.0 + t * 0.3, 0.41) - 0.5;
    float top = H * (1.0 - 0.97 * pow(back, 0.52)) + topN * 70.0 * (0.12 + back);
    float body = step(0.0, s) * step(h, top) * step(back, 0.999) * step(0.0, h) * step(R, r);
    // Спина рвётся на пряди вдоль хода
    float strand = Smooth(s / 300.0 + t * 0.55, (h + s * 0.35) / 62.0);
    body *= step(0.24 + back * 0.42, strand + 0.12 * step(back, 0.02) + 0.18 * (1.0 - back));

    // Жилы: тянутся вверх по стене и сгибаются к губе
    float e = min(s, r - R);
    float bend = s + 0.00045 * h * h;            // к гребню жилы загибаются вперёд
    float vein = Smooth(bend / 150.0, h / 900.0 - t * 0.2);
    float vein2 = Smooth((bend + 17.0) / 95.0, h / 760.0 - t * 0.28 + 0.37);
    float tone = 0.50 - 0.34 * smoothstep(4.0, 44.0, e) + (vein - 0.5) * 0.9;
    tone = lerp(tone, tone - 0.16, step(0.56, vein2));
    tone += 0.22 * back;
    tone = clamp(tone, 0.05, 0.66);
    tone = lerp(tone, 0.72, step(e, 11.0 + 9.0 * vein2));
    float foamW = 4.0 + 16.0 * saturate(Smooth(h / 60.0 - t * 0.9, 0.77) - 0.32);
    tone = lerp(tone, 0.95, step(e, foamW));
    // Верх спины — пенный кант
    float surf = top - h;
    tone = lerp(tone, 0.72, step(surf, 12.0 + 20.0 * topN));
    tone = lerp(tone, 0.95, step(surf, 5.0 + 16.0 * topN));

    // Губа: снаружи толстая пена, у трубы светлый кант, к кончику вся белая
    float inn = r - R;
    float outer = R + lipW - r;
    float lt = 0.50 + (lipN - 0.5) * 0.6 - 0.2 * step(0.55, vein2);
    lt = lerp(lt, 0.72, step(inn, 5.0));
    lt = lerp(lt, 0.84, step(outer, 14.0 + 14.0 * (lipN - 0.5)));
    lt = lerp(lt, 0.95, step(outer, 8.0 + 10.0 * along));
    lt = lerp(lt, 0.95, step(0.72, along));
    float on = max(body, lip);
    tone = lerp(tone, lt, lip);

    // Глубина трубы: тёмная вода за губой, чтобы завиток читался и на ночном небе
    float cut = length(v - float2(0.62, -0.5) * R) - R * (1.02 + 0.3 * (lipN - 0.5));
    float barrel = step(r, R) * step(0.0, cut) * step(0.3, grow);
    float barrelT = lerp(0.1, 0.34, step(cut, 7.0));

    // ---- Брешь: сквозная труба
    float gb = uSpan.y + (Smooth(s / 90.0 + t * 0.35, 0.15) - 0.5) * 14.0;
    // За толщей, которая ранит, потолок приподнимается аркой и рвётся сильнее
    float gt = uSpan.z + (Smooth(s / 80.0 + t * 0.3, 0.87) - 0.5) * (16.0 + 90.0 * back) + 40.0 * back;
    float hasGap = step(1.0, uSpan.z);
    float grounded = step(uSpan.y, 0.0);
    // Труба раскрывается к передней кромке и к спине: края выгнуты, а не срезаны по линейке
    float mouth = saturate(1.0 - s / 20.0);
    float bow = 3.0 * mouth * mouth + 26.0 * back + 6.0 * (Smooth(s / 46.0 + t * 0.2, 0.55) - 0.4);
    gb -= bow;
    gt += bow;
    gb = lerp(gb, -20.0, grounded);
    float outGap = max(gb - h, h - gt);          // > 0 — в воде над или под брешью
    float inGap = hasGap * step(outGap, 0.0);
    tone = lerp(tone, 0.72, hasGap * step(outGap, 11.0 + 8.0 * (vein - 0.5)) * step(0.0, outGap) * step(-2.0, s));
    tone = lerp(tone, 0.95, hasGap * step(outGap, 5.0 + 10.0 * (vein2 - 0.4)) * step(0.0, outGap) * step(-2.0, s));

    float deepV = Smooth((s + 40.0) / 70.0, h / 260.0 - t * 0.5);
    float hollow = inGap * step(8.0, s) * step(0.0, h) * step(h, top) * step(s, uSpan.w + BackPx * 0.62)
                 * step(0.2 + back * 0.55, strand + 0.1);
    float hollowT = lerp(0.1, 0.18, step(0.5, deepV));
    hollowT = lerp(hollowT, 0.34, step(0.61, deepV));

    on *= 1.0 - inGap;
    float3 col = Ramp(tone);
    float alpha = on;
    col = lerp(col, Ramp(barrelT), barrel * (1.0 - on));
    alpha = max(alpha, barrel * 0.82);
    col = lerp(col, Ramp(hollowT), hollow * (1.0 - on));
    alpha = max(alpha, hollow * 0.58);

    // ---- Капли с потолка бреши и с кончика губы
    float col1 = floor(s / 6.0);
    float dr = Hash(col1 * 3.1);
    float fall = frac(t * (1.1 + dr) + dr * 7.0);
    float dy = uSpan.z - 4.0 - fall * fall * 58.0 - h;
    float drip = hasGap * step(0.55, dr) * step(abs(frac(s / 6.0) - 0.5), 0.18) * step(abs(dy), 3.0 - 1.5 * fall)
               * step(4.0, s) * step(s, uSpan.w) * inGap;
    col = lerp(col, Ramp(0.86), drip);
    alpha = max(alpha, drip);

    // ---- Подошва: клубы пены, впереди толще. У сквозной бреши внизу только плёнка воды
    float fg = (p.x - uFront.x) * uFront.z;      // вперёд от кромки у грунта, без наклона
    float env = smoothstep(46.0, 6.0, fg) * smoothstep(-uSpan.w - BackPx - 20.0, -uSpan.w - 40.0, fg);
    float toe = saturate(H / 60.0) * env * (1.0 - hasGap * grounded);
    float2 p1 = Puffs(fg - t * 34.0, h, 25.0, 13.0 * toe, 17.0 * toe, 1.0);
    float2 p2 = Puffs(fg - t * 58.0 + 9.0, h, 19.0, 4.0 * toe, 11.0 * toe, 5.0);
    float2 pf = lerp(p1, p2, p2.x);
    float foam = pf.x * step(0.0, h) * step(0.12, toe);
    col = lerp(col, Ramp(pf.y), foam);
    alpha = max(alpha, foam);
    float film = hasGap * grounded * step(0.0, h) * step(h, 2.0 + 3.0 * step(0.5, vein)) * step(0.0, -fg) * step(-fg, uSpan.w + BackPx * 0.7);
    col = lerp(col, Ramp(0.72), film);
    alpha = max(alpha, film);

    // Пена светится и ночью, толща темнеет вместе с миром
    float bright = max(step(0.8, tone) * on, max(foam, drip));
    float3 lit = col * lerp(uLight, float3(1.0, 1.0, 1.0), bright * 0.6);
    alpha *= uOpacity;
    return float4(lit * alpha, alpha);
}

technique Technique1
{
    pass CurtainPass
    {
        PixelShader = compile ps_3_0 CurtainPS();
    }
}
