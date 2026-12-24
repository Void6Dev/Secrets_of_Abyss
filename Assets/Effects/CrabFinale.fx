// Финал боя с Королём-крабом: большая волна и луч сквозь тучи над копьём.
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

// SpritePass — большая волна-клешня (KingCrabTidalWall.png и KingCrabTidalWallHuge.png),
// уложенная на рельеф. Пиксель листа — ровно 2 px мира; логическая клетка снаряда (uSprite.z px мира)
// крупнее: по ней идут рельеф и урон.
//   • ниже рисунка вода продолжается до грунта тем же цветом;
//   • у дна — ступенями муть цвета грунта, песчинки и пузыри;
//   • по линии грунта — клубы пены: под передним краем огромные, к хвосту мельче;
//   • uHole — воздушный купол: в нём воды нет, по кромке пена.
// uSprite: x, y — размер квада в мире, z — логическая клетка, w — кадр.
// uSheet: x, y — размер листа, z — высота кадра (px листа), w — сколько верхних строк видно (подъём).
// uWave.x — длина волны (px мира): квад выступает вперёд за передний край, там только пена.
// uQuadTop — сколько px мира от верха квада до основания волны (без сдвига).
// Купол — в осях без сдвига: x вперёд от переднего края, y вверх от основания.
// Рисовать в Immediate + AlphaBlend
sampler uImage2 : register(s2);
sampler uImage4 : register(s4); // WaveNoise.png, wrap, линейная выборка
float4 uSprite;
float4 uSheet;
float uQuadTop;
float uVeil;      // 0 — сама вода; 1 — вуаль поверх обломков: пена целиком, толща — полупрозрачно
float uAge;       // возраст волны, с: течение, пузыри и вал идут от него (у всех игроков одинаково)
float4 uSilt;     // rgb — цвет мути (грунт под волной), a — доля суши под волной: над морем мути нет

static const float SheetColumns = 2.0;  // кадры на листе — в два столбца
static const float VeilAlpha = 0.5;
static const float MudShare = 0.17;     // муть поднимается на эту долю высоты волны
static const float BubbleShare = 0.5;   // пузыри — до этой доли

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
    float fx = fmod(uSprite.w, SheetColumns);
    float fy = floor(uSprite.w / SheetColumns);
    return tex2Dlod(uImage1, float4((fx * uSheet.x / SheetColumns + col + 0.5) / uSheet.x, (fy * uSheet.z + row + 0.5) / uSheet.y, 0, 0));
}

// Ступени листа KingCrabWave.png
static const float3 Foam0 = float3(1.0, 1.0, 1.0);
static const float3 Foam1 = float3(0.745, 0.933, 0.980);
static const float3 Foam2 = float3(0.451, 0.820, 0.902);
static const float3 Foam3 = float3(0.220, 0.620, 0.780);

// Ряд клубов пены у грунта: клубы бугристые и сливаются, белый кант — только по общему краю ряда.
// f — px вперёд от переднего края, h — px над дном. x — на пене ли, y — ступень (0 белый .. 3 тень)
float2 SurfPuffs(float f, float h, float w, float size, float lift, float speed, float seed)
{
    float deep = -99.0, lit = 9.0;
    float g = f - uAge * speed;
    float id0 = floor(g / w);
    for (int j = -2; j <= 2; j++)
    {
        float id = id0 + j;
        float r1 = Hash21(float2(id, seed)), r2 = Hash21(float2(seed + 3.0, id));
        float cx = (id + 0.5 + (r1 - 0.5) * 0.6) * w;
        float at = cx + uAge * speed;                        // где клуб сейчас, от переднего края
        float env = smoothstep(size * 0.9, -size * 0.2, at)  // впереди края — тает
                  * (0.5 + 0.5 * smoothstep(-0.42 * uWave.x, 0.0, at))
                  * smoothstep(-uWave.x, -0.86 * uWave.x, at);
        float R = size * (0.6 + 0.55 * r2) * env;
        float2 v = float2(g - cx, h - lift * env * (0.3 + 1.2 * r1));
        float ang = atan2(v.y, v.x);
        float r = length(v) * (1.0 + 0.06 * sin(ang * 4.0 + r1 * 40.0 + uAge * 2.0) + 0.03 * sin(ang * 7.0 - uAge * 3.0 + r2 * 20.0));
        float d = R - r;
        float l = length(v - float2(0.25, 0.45) * R) / max(R, 1.0);
        lit = d > deep ? l : lit;
        deep = max(deep, d);
    }
    lit += (N4u(float2(g / 520.0, h / 420.0 - uAge * 0.05)) - 0.5) * 0.5;
    float tone = deep < 4.0 ? 0.0 : lit < 0.42 ? 0.0 : lit < 0.86 ? 1.0 : lit < 1.22 ? 2.0 : 3.0;
    return float2(step(0.0, deep), tone);
}

float4 SpritePS(float2 uv : TEXCOORD0) : COLOR0
{
    float art = uSprite.z;
    float cols = uSheet.x / SheetColumns;
    // Клетка мира 2x2 px = пиксель листа
    float col = floor(uv.x * uSprite.x / 2.0);
    float wx = col * 2.0 + 1.0;
    float u = saturate((floor(min(wx, uWave.x - 1.0) / art) + 0.5) * art / uWave.x);
    float4 prof = tex2Dlod(uImage2, float4(u, 0.25, 0, 0));
    float bed = Decode16(tex2Dlod(uImage2, float4(u, 0.75, 0, 0)).rg);
    float shift = Decode16(prof.rg);
    float ground = Decode16(prof.ba);

    // px мира ниже основания (без сдвига), по сетке в 2 px
    float down = floor(uv.y * uSprite.y / 2.0) * 2.0 + 1.0 - uQuadTop;
    if (down > ground)
        return 0;

    float t = uAge;
    // Купол — без ветвления: внутри if компилятор терял вырез целиком
    float2 toDome = float2(wx - uWave.x, -down) - uHole.xy;
    float hd = length(toDome);
    float dry = 1.0 - uHole.w * step(hd, uHole.z);
    float edgeN = (N4((toDome.x * float2(1.0, 0.7) + toDome.y * float2(-0.6, 1.0)) / 900.0 + t * 0.12) - 0.55) * 22.0;
    // px над дном: пена, муть, пузыри и песок идут по сглаженному дну, а не по ступеням тайлов.
    // Ниже дна (в узкой яме) hg < 0 — там мутная вода до самого грунта
    float hg = bed - down;
    float row = floor(uSheet.w + (down - shift) / 2.0);
    float risen = step(uSheet.z, uSheet.w);
    // Под рисунком (только у вставшей волны) — его нижняя строка до самого грунта
    float below = step(uSheet.w, row);
    float4 c = 0;
    if (col < cols && row >= 0.0 && (below < 0.5 || risen > 0.5))
        c = SheetTexel(col, min(row, uSheet.z - 1.0));

    float lum = dot(c.rgb, float3(0.3, 0.59, 0.11));
    float foam = step(0.62, lum);
    float water = step(0.5, c.a);
    float waveH = uSheet.z * 2.0;
    float full = risen * water;

    // Низ: волна тащит дно. Муть — три ступени без растра, край клубами
    float billow = N4u(float2(wx / 1400.0 - t * 0.03, hg / 900.0 + t * 0.02)) * 0.65
                 + N4u(float2(wx / 560.0 + t * 0.04, hg / 380.0 - t * 0.06)) * 0.35;
    float mudRaw = saturate(1.0 - hg / (waveH * MudShare * (0.35 + 1.3 * billow))) * uSilt.a * full;
    float mud = ceil(mudRaw * 3.0) / 3.0;
    c.rgb = lerp(c.rgb, uSilt.rgb * lerp(0.62, 1.1, foam), mud * 0.55);

    // Песчинки: клетка 2 px на ячейку 10 px, сносит назад и вверх. Гуще там, где гуще муть
    float2 gp = float2(wx + t * 46.0, hg - t * 22.0 + 4000.0);
    float2 gc = floor(gp / 10.0);
    float gh = Hash21(gc);
    float2 gd = floor((gp - gc * 10.0) / 2.0) - floor(float2(frac(gh * 7.3), frac(gh * 13.7)) * 5.0);
    float grain = step(1.0 - 0.22 * mudRaw * mudRaw, gh) * step(abs(gd.x), 0.5) * step(abs(gd.y), 0.5);
    c.rgb = lerp(c.rgb, uSilt.rgb * (frac(gh * 31.0) > 0.5 ? 1.3 : 0.45), grain);

    // Пузыри: поднимаются от грунта, выше — реже. Каждый — 2x2 клетки с бликом, редкие — клетка
    float2 bp = float2(wx + t * 14.0, hg - t * 48.0 + 8000.0);
    float2 bc = floor(bp / 34.0);
    float bh = Hash21(bc + 17.0);
    float2 bd = floor((bp - bc * 34.0) / 2.0) - 2.0 - floor(float2(frac(bh * 5.3), frac(bh * 11.9)) * 12.0);
    float bsize = frac(bh * 23.0) > 0.25 ? 1.0 : 0.0;
    float bubble = step(1.0 - 0.14 * saturate(1.0 - hg / (waveH * BubbleShare)), bh) * full
                 * step(-0.5, bd.x) * step(bd.x, bsize + 0.5) * step(-0.5, bd.y) * step(bd.y, bsize + 0.5);
    c.rgb = lerp(c.rgb, bd.x + bd.y < 0.5 ? Foam1 : Foam3, bubble);

    // Клубы пены по линии грунта: дальний ряд крупный, ближний мельче и быстрее.
    // Пена есть и впереди края: волна гонит её перед собой
    float f = wx - uWave.x;
    float k = art / 4.0;
    float grow = saturate(uSheet.w / uSheet.z * 1.2);
    float2 p1 = SurfPuffs(f, hg, 40.0 * k, 54.0 * k * grow, 28.0 * k, 38.0, 1.0);
    float2 p2 = SurfPuffs(f, hg, 24.0 * k, 26.0 * k * grow, 8.0 * k, 74.0, 5.0);
    float2 pf = lerp(p1, p2, p2.x);
    float boil = pf.x * step(-6.0, hg);
    float3 boilCol = pf.y < 0.5 ? Foam0 : pf.y < 1.5 ? Foam1 : pf.y < 2.5 ? Foam2 : Foam3;
    // Тень клубов на суше — грязная вода
    boilCol = lerp(boilCol, uSilt.rgb * 1.3, uSilt.a * 0.4 * step(2.5, pf.y));
    c.rgb = lerp(c.rgb, boilCol, boil);

    float bright = max(boil * step(pf.y, 1.5), max(foam, bubble)) ;
    float cover = max(water, boil);
    if (uVeil > 0.5)
        cover *= max(max(foam, boil), max(max(bubble, grain), VeilAlpha));

    // Кромка купола — рваная пена; внутри воды нет
    float rim = uHole.w * step(hd, uHole.z + 12.0 + edgeN) * step(0.5, cover);
    c.rgb = lerp(c.rgb, step(hd, uHole.z + 6.0 + edgeN) > 0.5 ? Foam0 : Foam2, rim);
    bright = max(bright, rim);
    cover = max(cover, rim) * dry;

    // Пена почти не темнеет ночью, толща — вместе с миром
    c.rgb *= lerp(uLight, 1.0, bright * 0.6);
    return float4(c.rgb * cover, cover) * uOpacity;
}

// BeaconPass — маяк над куполом: столб пузырей и света, виден с края экрана. uSizePx — квад,
// низ квада — на верхушке купола. Ступенями, гаснет кверху
float4 BeaconPS(float2 uv : TEXCOORD0) : COLOR0
{
    float2 px = (floor(uv * uSizePx / 2.0) + 0.5) * 2.0;
    float x = px.x - uSizePx.x * 0.5;
    float y = uSizePx.y - px.y;
    float t = uAge;
    float up = floor((1.0 - y / uSizePx.y) * 6.0 + 0.5) / 6.0;
    float half0 = (uSizePx.x * 0.5 - 14.0) * (1.0 - 0.6 * y / uSizePx.y); // кверху сужается
    float sway = (N4(float2(0.3, y / 1500.0 - t * 0.10)) - 0.55) * 26.0;
    float d = abs(x - sway);
    float a = step(d, half0 * 0.72) * 0.30 + step(d, half0 * 0.36) * 0.34;
    float3 col = Foam3;
    col = lerp(col, Foam2, step(d, half0 * 0.36));
    a *= min(1.0, up * 1.5);

    // Кольца пузырей всплывают, наверху редеют
    float cellH = 52.0;
    float yy = y - t * 150.0;
    float id = floor(yy / cellH);
    float h1 = Hash21(float2(id, 11.0)), h2 = Hash21(float2(id, 23.0));
    float2 c = float2((h1 - 0.5) * half0 * 1.3 + sway, (id + 0.5) * cellH);
    float R = 8.0 + 11.0 * h2;
    float br = length(float2(x, yy) - c);
    float shell = step(br, R) * step(R - 4.0, br);
    float shine = step(length(float2(x, yy) - c - float2(-0.35, 0.35) * R), 3.2);
    float cy = saturate(1.0 - (c.y + t * 150.0) / uSizePx.y);   // пузырь гаснет целиком, а не по полосе
    float on = max(shell, shine) * step(h2, cy * 1.6);
    col = lerp(col, Foam1, on);
    a = max(a, on * min(1.0, 0.45 + 0.9 * cy));
    a *= uOpacity;
    return float4(col * a, a);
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
    pass BeaconPass
    {
        PixelShader = compile ps_3_0 BeaconPS();
    }
    pass RainbowPass
    {
        PixelShader = compile ps_3_0 RainbowPS();
    }
}
