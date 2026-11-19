// Финал боя с Королём-крабом: «Последний прилив» и луч сквозь тучи над копьём.
// Прототип формы и цвета снят в numpy, перед портом сюда сверен картинкой.
// Пиксели 2x2, как у спрайтов: всё считается по центрам клеток.
//
// WavePass — гигантская ломающаяся волна. Квад: от хвоста (uv.x = 0) до кончика завитка
// (uv.x = 1), низ квада — подножие волны. Едет влево — квад зеркалят в SpriteEffects.
//   • спина волны — длинный подъём к гребню;
//   • завиток — кольцо вокруг «трубы», сужается к кончику, кончик дышит;
//   • труба — воздух внутри волны, лёгкая дымка;
//   • белая вода у подножия, кипит под кончиком завитка;
//   • uHole — воздушный купол: в нём воды нет, по кромке пена.
// Рисовать в Immediate + AlphaBlend (premultiplied).
//
// RaysPass — широкий наклонный столб света сквозь тучи на копьё, пылинки в свету и
// пятно света вокруг копья. Рисовать аддитивно (SoAVfx.GlowBlend).
//
// RainbowPass — радуга над морем после шторма: шесть ровных полос, концы тают к горизонту
// Рисовать в AlphaBlend (premultiplied), квад — описанный прямоугольник
// видимой дуги.

sampler uImage0 : register(s0); // квад, не читается
sampler uImage1 : register(s1); // WaveNoise.png, wrap (SoAVfx.BindNoise)
float uTime;
float uOpacity;
float2 uSizePx;   // размер квада в мировых px
float4 uWave;     // x — длина хвоста (px от uv.x = 0 до подножия), y — высота гребня, z — подъём 0..1
float4 uHole;     // xy — центр купола (px: x вперёд от подножия, y вверх от основания), z — радиус, w — есть ли
float3 uLight;    // освещённость мира у волны (ночью волна темнеет вместе с миром)

static const float PixelPx = 2.0;
static const float3 Deep  = float3(0.035, 0.15, 0.28);
static const float3 Mid   = float3(0.05, 0.33, 0.52);
static const float3 Lite  = float3(0.22, 0.62, 0.78);
static const float3 Crest = float3(0.45, 0.82, 0.90);
static const float3 Foam  = float3(0.88, 0.97, 1.00);

float N(float2 p)
{
    return tex2D(uImage1, p).r;
}

float4 WavePS(float2 uv : TEXCOORD0) : COLOR0
{
    float2 px = (floor(uv * uSizePx / PixelPx) + 0.5) * PixelPx;
    float x = px.x - uWave.x;          // + вперёд по ходу
    float y = uSizePx.y - px.y;        // вверх от основания
    float h = uWave.y * uWave.z;
    float t = uTime;
    if (h < 4.0)
        return 0;

    float cx = 0.16 * h, cy = 0.46 * h, r1 = 0.28 * h;
    float wob = (N(float2(x / 1100.0 + t * 0.04, 0.3)) - 0.5) * 0.05 * h;
    float top = h * (0.30 + 0.70 * smoothstep(-uWave.x, 0.0, x)) + wob;

    float dx = x - cx, dy = y - cy;
    float d = length(float2(dx, dy));
    float th = degrees(atan2(dy, dx));

    float inBand = step(abs(dy), r1);
    float faceX = inBand > 0.5 ? cx - sqrt(max(r1 * r1 - dy * dy, 0.0))
                : (y < cy ? cx + (cy - r1 - y) * 1.2 : 1e9);

    // Завиток: внешний радиус сходит на нет к кончику, кончик дышит.
    // На макушке завиток выходит ровно на высоту гребня — шва между спиной и завитком нет
    float tipA = -30.0 + 12.0 * sin(t * 1.1);
    float a = saturate((th - tipA) / (90.0 - tipA));
    float r2 = r1 + 0.025 * h + (0.54 * h + wob - r1 - 0.025 * h) * pow(a, 0.6);
    float front = step(-0.02 * h, dx);
    float lip = front * step(r1, d) * step(d, r2) * step(tipA, th);
    float body = (1.0 - front) * step(y, top) * step(x, faceX);
    float water = saturate(lip + body);

    // Глубина от верхней поверхности — одна шкала для спины и завитка
    float surf = front > 0.5 ? r2 - d : top - y;
    float depth = saturate(surf / (0.42 * h));
    // Изнанка трубы в тени, стенка перед ней — на просвет
    float shadow = saturate(1.0 - (d - r1) / (0.07 * h)) * 0.45 * step(r1, d);
    float faceDist = front > 0.5 ? 1e9 : faceX - x;
    float backlit = saturate(1.0 - faceDist / (0.22 * h));
    float k = saturate(min(depth, 1.0 - 0.55 * backlit) + shadow);
    float band = floor(k * 5.0) / 5.0;
    float3 col = band < 0.2 ? Crest : band < 0.4 ? Lite : band < 0.6 ? lerp(Mid, Lite, 0.5) : band < 0.8 ? Mid : Deep;

    // Струи: вверх по стенке и по кругу завитка
    float fu = front > 0.5 ? d / (0.9 * h) + t * 0.02 : x / (2.2 * h);
    float fv = front > 0.5 ? th / 140.0 - t * 0.5 : y / (0.35 * h) - t * 0.45;
    float streak = step(0.64, N(float2(fu * 0.35 + 0.13, fv * 0.9)));
    col = lerp(col, lerp(col, Crest, 0.4), streak);

    // Пена: рваная полоса по гребню и кончик завитка
    float fn = N(float2(front > 0.5 ? th / 200.0 + t * 0.3 : x / 500.0 - t * 0.15, 0.55));
    float foamEdge = water * step(surf, 6.0 + 16.0 * fn);
    float tip = lip * step(a, 0.10);

    // Белая вода: кипящий вал у подножия, выше всего под кончиком завитка
    float tipX = cx + r1 * cos(radians(tipA)) * 1.15;
    float wwTop = 0.10 * h + 0.10 * h * N(float2(x / (0.9 * h) - t * 0.6, 0.21))
                + 0.06 * h * exp(-pow((x - tipX) / (0.18 * h), 2.0));
    float wwLeft = -0.15 * h - 0.12 * h * N(float2(0.3, y / 150.0 + t * 0.4));
    float wwRight = tipX + 0.35 * h * N(float2(0.7, y / 200.0 + t * 0.3));
    float ww = step(y, wwTop) * step(wwLeft, x) * step(x, wwRight);
    float speck = step(N(float2(x / (0.25 * h) - t * 1.1, y / (0.2 * h) + t * 0.6)), 0.35);

    col = lerp(col, Foam, saturate(foamEdge + tip));
    col = lerp(col, lerp(Foam, lerp(Lite, Foam, 0.4), speck), ww);
    float alpha = max(water * 0.95, ww * 0.97);

    // Труба: воздух внутри волны, лёгкая дымка
    float barrel = step(d, r1) * step(-r1, dx) * (1.0 - water) * (1.0 - ww);
    col = lerp(col, Lite, barrel);
    alpha = max(alpha, barrel * 0.22);

    // Спина растекается тонким слоем
    alpha *= smoothstep(-uWave.x, -uWave.x + 260.0, x);

    // Воздушный купол: внутри воды нет, по кромке пена
    if (uHole.w > 0.5)
    {
        float hd = length(float2(x, y) - uHole.xy);
        float rim = step(uHole.z - 8.0, hd) * step(hd, uHole.z) * step(0.01, alpha);
        col = lerp(col, Foam, rim);
        alpha *= step(uHole.z - 8.0, hd);
    }

    // Пена светится и ночью, толща — темнеет вместе с миром
    float3 lit = col * lerp(uLight, 1.0, saturate(foamEdge + tip + ww) * 0.6);
    alpha *= uOpacity;
    return float4(lit * alpha, alpha);
}

float Hash21(float2 p)
{
    float3 q = frac(p.xyx * float3(0.1031, 0.1030, 0.0973));
    q += dot(q, q.yzx + 33.33);
    return frac((q.x + q.y) * q.z);
}

// Один широкий столб света сквозь тучи, наклонный, упирается в копьё. Квад — описанный
// прямоугольник столба; сам столб считается здесь, чтобы пиксельная сетка осталась
// экранной (повёрнутый квад повернул бы и пиксели).
// uBeam: x — X верха оси, y — X низа оси (px квада), z — полуширина вверху, w — внизу.
// uWave.x — длина оси столба по вертикали (px), ниже неё — только пятно света вокруг копья
// Байер 2x2 по клеткам арт-пикселей: мягкий переход ступенями в шахматку, как в пиксель-арте
float Bayer2(float2 cell)
{
    float2 m = fmod(cell, 2.0);
    return (m.x * 2.0 + abs(m.x - m.y)) * 0.25 + 0.125; // 0.125, 0.625, 0.875, 0.375
}

float4 RaysPS(float2 uv : TEXCOORD0) : COLOR0
{
    float2 cellId = floor(uv * uSizePx / PixelPx);
    float2 px = (cellId + 0.5) * PixelPx;
    float len = uWave.x;
    float v = px.y / len;                 // 0 — тучи, 1 — копьё
    float t = uTime;

    float vc = saturate(v);
    float center = lerp(uHole.x, uHole.y, vc);
    float half_ = lerp(uHole.z, uHole.w, vc);
    float a = (px.x - center) / half_;    // -1..1 поперёк столба
    float across = saturate(1.0 - abs(a));

    // Внутри столба вдоль оси скользят узкие яркие полосы и тёмные просветы —
    // объём света в пыльном воздухе, а не заливка
    float s1 = N(float2(a * 0.55 + t * 0.015, v * 0.06 - t * 0.01));
    float s2 = N(float2(a * 1.3 - t * 0.02 + 0.37, v * 0.04));
    float shafts = smoothstep(0.58, 0.72, s1) * 0.45 + smoothstep(0.62, 0.78, s2) * 0.3
                 - smoothstep(0.32, 0.18, s1) * 0.3;

    float profile = pow(across, 0.8);
    float fromClouds = smoothstep(0.0, 0.35, v);
    float breathe = 0.93 + 0.07 * sin(t * 1.3);
    float light = saturate(profile * (0.62 + shafts) * fromClouds * (0.75 + 0.25 * vc) * breathe) * step(v, 1.0);

    // Ореол и пятно у копья: ниже конца столба свет не обрывается, а растекается по песку
    float2 toEnd = float2((px.x - uHole.y) / (uHole.w * 1.6), (px.y - len) / 36.0);
    float pool = exp(-dot(toEnd, toEnd)) * 0.75;
    float2 toHalo = float2(px.x - uHole.y, (px.y - len + 30.0) * 1.3) / 70.0;
    float halo = exp(-dot(toHalo, toHalo)) * 0.6 * breathe;

    // Ступени с дизерингом: 6 уровней, переходы шахматкой. К бокам и низу квада всё гаснет
    // в ноль — пятно света не режется прямоугольником
    float border = saturate(min(min(px.x, uSizePx.x - px.x), uSizePx.y - px.y) / 40.0);
    float total = saturate(light + pool + halo) * border;
    float level = floor(total * 6.0 + Bayer2(cellId)) / 6.0;

    // Пылинки: одна точка 2 px на редкую клетку, медленно опускаются, мерцают
    float2 drift = float2(px.x, px.y - t * 18.0);
    float2 cell = floor(drift / 12.0);
    float2 inCell = drift - cell * 12.0;
    float twinkle = 0.6 + 0.4 * sin(t * 4.0 + Hash21(cell) * 40.0);
    float mote = step(0.982, Hash21(cell)) * step(abs(inCell.x - 6.0), 1.0) * step(abs(inCell.y - 6.0), 1.0)
               * step(0.15, light) * twinkle;

    // Ядро — тёплое белое, края — золото
    float3 core = float3(1.0, 0.96, 0.84);
    float3 edge = float3(1.0, 0.70, 0.36);
    float3 col = lerp(edge, core, saturate(pow(across, 1.6) + halo));
    return float4((col * level * 0.85 + core * mote) * uOpacity, 1.0);
}

// SpritePass — нарисованная волна (KingCrabTidalWall.png), уложенная на рельеф, плюс воздушный купол.
// Квад — прямоугольник вокруг всей волны вместе с запасом под сдвиги; сам лист кадров и профиль
// грунта читаются вручную:
//   • uImage1 — лист кадров (точечная выборка, s1);
//   • uImage2 — профиль грунта, 2 строки, тексель на столбец арта. Строка 0: rg — на сколько px мира
//     столбец опущен (сглаженный рельеф: волна ложится на берег), ba — где под столбцом грунт (px ниже
//     основания). Строка 1: rg — дно для пены и мути (грунт без узких ям, px ниже основания).
//     Все числа — 16 бит: старший байт, младший, +32768.
// Ниже опущенного основания до грунта — та же толща: нижний ярус рисунка (тёмная вода и пенный
// вал) повторяется вниз ярус за ярусом, каждый со сдвигом вбок, — волна продолжается до дна ямы,
// а не висит над ней. Ниже грунта — пусто: бугор закрывает воду.
// У самого грунта волна тащит дно с собой (всё — поверх арта, тайлы не трогаются):
//   • муть цвета грунта (uSilt) клубами, гуще к земле, — только над сушей (uSilt.a);
//   • песчинки в мути сносит назад и вверх; пузыри поднимаются до середины волны;
//   • кипящий пенный вал по линии грунта, выше всего под передним краем;
//   • задний край сходит на нет клином, а не обрублен по краю кадра.
// uImage3 — карта толщи, uImage4 — WaveNoise (wrap), uAge — возраст волны в секундах.
// uSprite: x, y — размер квада в мире, z — сторона арт-пикселя, w — кадр.
// uSheet: x, y — размер листа, z — высота кадра, w — сколько верхних строк кадра видно (подъём).
// uQuadTop — сколько px мира от верха квада до основания волны (без сдвига).
// Купол (uHole) — в осях без сдвига: x вперёд от переднего края, y вверх от основания.
// Рисовать в Immediate + AlphaBlend
sampler uImage2 : register(s2);
sampler uImage3 : register(s3); // карта толщи: r — сколько арт-пикселей до ближайшего воздуха (x4), линейная выборка
sampler uImage4 : register(s4); // WaveNoise.png, wrap, линейная выборка
float4 uSprite;
float4 uSheet;
float uQuadTop;
float uVeil;      // 0 — сама вода; 1 — вуаль поверх обломков: пена целиком, толща — полупрозрачно
float uAge;       // возраст волны, с: течение, пузыри и вал идут от него (у всех игроков одинаково)
float4 uSilt;     // rgb — цвет мути (грунт под волной), a — доля суши под волной: над морем мути нет

// Толща. Арт залит ровно: низ той же яркости, что середина. Здесь вода темнеет с глубиной
// (далеко от поверхности и ближе к грунту) и светится бирюзой на просвет там, где слой тонкий:
// у гребня, на стенке трубы, по кромке спины. Тонкая вода ещё и чуть прозрачна.
// Переходы — ступенями, между ними узкая полоса шахматки по клеткам 2 px
static const float3 Abyss = float3(0.016, 0.075, 0.18);
static const float3 Backlit = float3(0.14, 0.78, 0.74);
static const float ThickPx = 22.0;    // арт-пикселей до воздуха, с которых вода — уже толща
static const float ThinPx = 8.0;      // тоньше этого — на просвет
static const float DepthSteps = 6.0;
static const float ThinAlpha = 0.74;
static const float VeilAlpha = 0.5;

static const float SkirtBottom = 4.0; // нижние строки рисунка пусты и полупрозрачны — их заменяет толща до грунта
static const float3 FillDark = float3(0.004, 0.22, 0.44);   // самый тёмный цвет палитры арта: им закрыты дыры в ярусах
static const float FillRows = 24.0;     // высота яруса: столько нижних сплошных строк рисунка повторяется вниз
static const float FillStep = 61.0;     // сдвиг яруса вбок, столбцов: ярусы не стоят друг под другом
static const float MudShare = 0.24;     // муть поднимается на эту долю высоты волны
static const float BubbleShare = 0.5;   // пузыри — до этой доли
static const float TailCols = 22.0;     // = TailCols в KingCrabTidalWall.cs: столько столбцов арта занимает клин хвоста
static const float TailSlope = 1.6;     // = TailSlope там же: арт-пикселей высоты на столбец
static const float TailFloor = 4.0;     // = TailFloor там же

// WaveNoise: пятно шума — около 1/16 текстуры, значения в основном 0.38..0.74 (середина 0.55).
// Чтобы получить клубы размером F px, координату делят на ~16 F
float N4(float2 p)
{
    return tex2Dlod(uImage4, float4(p, 0, 0)).r;
}

// То же, растянутое на 0..1
float N4u(float2 p)
{
    return saturate((N4(p) - 0.38) / 0.36);
}

float Decode16(float2 hl)
{
    return round(hl.x * 255.0) * 256.0 + round(hl.y * 255.0) - 32768.0;
}

float4 SheetTexel(float col, float row)
{
    return tex2Dlod(uImage1, float4((col + 0.5) / uSheet.x, (uSprite.w * uSheet.z + row + 0.5) / uSheet.y, 0, 0));
}

// Тексель волны: кадр, под ним (у вставшей волны) — ярусы толщи до грунта; за краями — пусто.
// uSheet.w — сколько верхних строк кадра видно на подъёме
float4 ArtTexel(float col, float row)
{
    if (col < 0.0 || col >= uSheet.x || row < 0.0)
        return 0;
    // Граница рисунка и первого яруса — не по линейке: гуляет на несколько строк от столбца к столбцу
    float last = uSheet.z - SkirtBottom - floor(N4u(float2(col / 420.0, 0.11)) * 8.0);
    if (uSheet.w >= uSheet.z && row >= last)
    {
        float k = row - last;
        float tier = floor(k / FillRows);
        float4 fill = SheetTexel(fmod(col + (tier + 1.0) * FillStep, uSheet.x), last - FillRows + k - tier * FillRows);
        return fill.a > 0.5 ? fill : float4(FillDark, 1.0);
    }
    if (row >= uSheet.w)
        return 0;
    return SheetTexel(col, row);
}

// Шахматка по клеткам 2 px: -0.5 или 0.5. Между ступенями ложится узкая полоса шахматки,
// а не россыпь одиночных точек (Байер 4x4 на широких плавных переходах читался сеткой)
float Checker(float2 cell)
{
    return fmod(cell.x + cell.y, 2.0) - 0.5;
}

bool SameTexel(float4 a, float4 b)
{
    float4 d = abs(a - b);
    return d.r + d.g + d.b + d.a < 0.02;
}

float4 SpritePS(float2 uv : TEXCOORD0) : COLOR0
{
    float art = uSprite.z;
    float cols = uSheet.x;
    float rows = uSheet.w;
    // Клетка мира 2x2 px: и по X, и по Y. Арт-пиксель — 4 или 5 px мира, так что в каждом
    // по две клетки (при 5 — две или три): их и сглаживает EPX ниже
    float wx = floor(uv.x * uSprite.x / 2.0) * 2.0 + 1.0;
    float colF = wx / art;
    float col = min(floor(colF), cols - 1.0);
    float4 prof = tex2Dlod(uImage2, float4((col + 0.5) / cols, 0.25, 0, 0));
    float bed = Decode16(tex2Dlod(uImage2, float4((col + 0.5) / cols, 0.75, 0, 0)).rg);
    float shift = Decode16(prof.rg);
    float ground = Decode16(prof.ba);

    // px мира ниже основания (без сдвига), по сетке в 2 px
    float down = floor(uv.y * uSprite.y / 2.0) * 2.0 + 1.0 - uQuadTop;
    if (down > ground)
        return 0;

    float d = down - shift;               // ниже опущенного основания
    float rowF = rows + d / art;
    float row = floor(rowF);
    float t = uAge;
    // px над дном: пена, муть, пузыри и песок идут по сглаженному дну, а не по ступеням тайлов.
    // Ниже дна (в узкой яме) hg < 0 — там мутная вода до самого грунта
    float hg = bed - down;
    // Толща под рисунком — только у вставшей во весь рост волны. Нижние SkirtBottom строк рисунка
    // пусты или полупрозрачны — их тоже заливает она, иначе даже на ровном песке волна висит над ним
    bool skirt = rows >= uSheet.z && row >= rows - SkirtBottom;
    float4 c = 0;
    if (row >= 0.0 && (row < rows || skirt))
    {
        // EPX (Scale2x): арт-пиксель делится на четверти, и четверть на углу лесенки берёт цвет
        // двух соседей, если те совпали. Диагонали и дуги получают ступень в 2 px мира вместо 4-5:
        // рисунок перестаёт читаться увеличенной картинкой. Цвета — только из палитры арта
        c = ArtTexel(col, row);
        float sx = colF - col < 0.5 ? -1.0 : 1.0;
        float sy = rowF - row < 0.5 ? -1.0 : 1.0;
        float4 h = ArtTexel(col + sx, row);
        float4 v = ArtTexel(col, row + sy);
        float4 ho = ArtTexel(col - sx, row);
        float4 vo = ArtTexel(col, row - sy);
        if (SameTexel(h, v) && !SameTexel(h, vo) && !SameTexel(v, ho))
            c = h;
    }

    // Хвост: задний край сходит к грунту клином с рваной кромкой
    float above = rows - rowF;            // арт-пикселей над основанием
    float tailTop = TailFloor + colF * TailSlope + (N4(float2(colF / 60.0 - t * 0.2, 0.83)) - 0.5) * 6.0;
    if (colF < TailCols && above > tailTop && !skirt)
        c = 0;

    // Толща и просвет
    float2 cellId = float2(floor(uv.x * uSprite.x / 2.0), floor(uv.y * uSprite.y / 2.0));
    float dither = Checker(cellId);
    float lum = dot(c.rgb, float3(0.3, 0.59, 0.11));
    float foam = smoothstep(0.58, 0.72, lum);
    float air = skirt ? ThickPx : tex2Dlod(uImage3, float4(colF / cols, rowF / uSheet.z, 0, 0)).r * 63.75;
    float low = saturate((rowF / uSheet.z - 0.2) / 0.8);    // 0 — гребень, 1 — основание
    float deep = saturate(air / ThickPx) * (0.3 + 0.85 * low);
    deep = saturate(floor(deep * DepthSteps + dither * 0.22 + 0.5) / DepthSteps);
    float thin = saturate(1.0 - air / ThinPx) * (1.0 - 0.75 * low);
    thin = saturate(floor(thin * 3.0 + dither * 0.3 + 0.5) / 3.0) * (1.0 - foam);
    float3 water = lerp(c.rgb * lerp(1.1, 0.52, deep), Abyss, deep * 0.42);
    water = lerp(water, Backlit, thin * 0.55);
    // Пена в глубине — в тени толщи: ярче всего гребень
    float3 froth = c.rgb * lerp(1.0, float3(0.72, 0.82, 0.92), deep);
    c.rgb = lerp(water, froth, foam);

    // Низ: волна тащит дно. Всё — только у вставшей волны и только там, где есть вода
    float full = step(uSheet.z, rows) * step(0.01, c.a);
    float waveH = uSheet.z * art;
    float billow = N4u(float2(wx / 1400.0 - t * 0.03, hg / 900.0 + t * 0.02)) * 0.65
                 + N4u(float2(wx / 560.0 + t * 0.04, hg / 380.0 - t * 0.06)) * 0.35;
    float mudRaw = saturate(1.0 - hg / (waveH * MudShare * (0.4 + 1.2 * billow))) * uSilt.a * full;
    float mud = floor(mudRaw * 4.0 + dither * 0.3 + 0.5) / 4.0;
    // Муть темнее пены и лишь чуть светлее толщи: взвесь песка, а не туман
    c.rgb = lerp(c.rgb, uSilt.rgb * lerp(0.62, 1.15, foam), mud * lerp(0.62, 0.4, foam));

    // Песчинки: клетка 2 px на ячейку 10 px, сносит назад и вверх. Гуще там, где гуще муть
    float2 gp = float2(wx + t * 46.0, hg - t * 22.0 + 4000.0);
    float2 gc = floor(gp / 10.0);
    float gh = Hash21(gc);
    float2 gd = floor((gp - gc * 10.0) / 2.0) - floor(float2(frac(gh * 7.3), frac(gh * 13.7)) * 5.0);
    float grain = step(1.0 - 0.3 * mudRaw * mudRaw, gh) * step(abs(gd.x), 0.5) * step(abs(gd.y), 0.5);
    c.rgb = lerp(c.rgb, uSilt.rgb * (frac(gh * 31.0) > 0.5 ? 1.3 : 0.45), grain);

    // Пузыри: поднимаются от грунта, выше — реже. Каждый — 2x2 клетки с бликом, редкие — клетка
    float2 bp = float2(wx + t * 14.0, hg - t * 48.0 + 8000.0);
    float2 bc = floor(bp / 30.0);
    float bh = Hash21(bc + 17.0);
    float2 bd = floor((bp - bc * 30.0) / 2.0) - 2.0 - floor(float2(frac(bh * 5.3), frac(bh * 11.9)) * 10.0);
    float bsize = frac(bh * 23.0) > 0.25 ? 1.0 : 0.0;
    float bubble = step(1.0 - 0.16 * saturate(1.0 - hg / (waveH * BubbleShare)), bh) * full
                 * step(-0.5, bd.x) * step(bd.x, bsize + 0.5) * step(-0.5, bd.y) * step(bd.y, bsize + 0.5);
    c.rgb = lerp(c.rgb, bd.x + bd.y < 0.5 ? Foam : Crest * 0.9, bubble);

    // Кипящий вал по линии грунта: клубы пены, под передним краем выше, к хвосту ниже.
    // Три тона (свет, полутень, тень), у самой земли — грязная пена цвета грунта
    float lead = smoothstep(-0.3 * cols * art, 0.0, wx - cols * art);
    float boilMax = (16.0 + 40.0 * lead) * art / 4.0;
    float churn = N4u(float2(wx / 420.0 - t * 0.13, hg / 300.0 + t * 0.10)) * 0.65
                + N4u(float2(wx / 170.0 + t * 0.30, hg / 120.0 - t * 0.22)) * 0.35;
    float boil = step(hg / boilMax, churn * 1.5 - 0.1) * step(-4.0, hg) * full;
    float tone = N4u(float2(wx / 240.0 - t * 0.2, hg / 170.0 + t * 0.16)) + hg / boilMax * 0.3;
    float3 boilCol = tone > 0.6 ? Foam : tone > 0.3 ? float3(0.66, 0.84, 0.94) : float3(0.40, 0.62, 0.84);
    boilCol = lerp(boilCol, uSilt.rgb * 1.25, uSilt.a * 0.45 * step(tone, 0.42));
    c.rgb = lerp(c.rgb, boilCol, boil);

    float cover = lerp(1.0, ThinAlpha, thin) * (1.0 - max(boil, max(bubble, grain)))
                + max(boil, max(bubble, grain));
    if (uVeil > 0.5)
        cover *= max(max(step(0.5, foam), boil), max(max(bubble, grain), VeilAlpha));
    c *= step(0.01, c.a) * cover;

    float2 p = float2(wx - cols * art, -down);
    if (uHole.w > 0.5)
    {
        float hd = length(p - uHole.xy);
        float inside = step(hd, uHole.z - art * 2.0);
        float rim = step(uHole.z - art * 2.0, hd) * step(hd, uHole.z) * step(0.01, c.a);
        c = lerp(c, float4(Foam, 1.0), rim);
        c *= 1.0 - inside;
    }

    // Пена (светлое) почти не темнеет ночью, толща — вместе с миром
    float bright = saturate((dot(c.rgb, float3(0.3, 0.59, 0.11)) / max(c.a, 0.001) - 0.55) * 2.5);
    c.rgb *= lerp(uLight, 1.0, bright * 0.6);
    return c * uOpacity;
}

// uArc: xy — центр дуги (px квада), z — внешний радиус, w — ширина одной полосы.
// uHorizonPx — y горизонта в px квада: к нему концы дуги гаснут
float4 uArc;
float uHorizonPx;

float4 RainbowPS(float2 uv : TEXCOORD0) : COLOR0
{
    float2 cellId = floor(uv * uSizePx / PixelPx);
    float2 px = (cellId + 0.5) * PixelPx;
    float d = length(px - uArc.xy);
    float t = (uArc.z - d) / uArc.w;            // 0 — внешний край, 6 — внутренний
    if (t < 0.0 || t >= 6.0)
        return 0;

    // Шесть ровных полос, без смешения соседей: чёткая пиксельная радуга
    float3 col = t < 1.0 ? float3(0.95, 0.22, 0.24)
               : t < 2.0 ? float3(1.00, 0.55, 0.16)
               : t < 3.0 ? float3(1.00, 0.86, 0.24)
               : t < 4.0 ? float3(0.32, 0.80, 0.36)
               : t < 5.0 ? float3(0.26, 0.56, 1.00)
               :           float3(0.56, 0.32, 0.88);
    float edge = (t < 1.0 || t >= 5.0) ? 0.85 : 1.0;
    // Концы уходят в дымку над морем — ступенями шахматки, сама дуга залита ровно
    float fade = saturate((uHorizonPx - px.y) / (uArc.z * 0.45));
    float a = uOpacity * edge;
    if (fade < 0.999)
        a = floor(a * fade * 4.0 + Bayer2(cellId)) / 4.0;
    // Обычное наложение, а не сложение: на светлом небе сложение выцветало в белое
    return float4(col * a, a);
}

technique Technique1
{
    pass WavePass
    {
        PixelShader = compile ps_3_0 WavePS();
    }
    pass RaysPass
    {
        PixelShader = compile ps_3_0 RaysPS();
    }
    pass SpritePass
    {
        PixelShader = compile ps_3_0 SpritePS();
    }
    pass RainbowPass
    {
        PixelShader = compile ps_3_0 RainbowPS();
    }
}
