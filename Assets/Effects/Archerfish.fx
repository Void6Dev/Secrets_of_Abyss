// Брызгун: вся вода выстрела одним эффектом (ArcherfishFx.cs).
//   JetPass   — сама струя: плотная голова под давлением, тело с витками и пузырями,
//               хвост рвётся на комки и капли. Форма считается вдоль прямой оси от головы
//               назад, поэтому на любой скорости струя сплошная, без разрывов;
//   SplatPass — удар о врага: вспышка, вода сплющивается о цель, разлетается чашей назад
//               и в стороны, тонкий прострел насквозь, корона капель;
//   WallPass  — удар о блок: вода растекается языками вдоль поверхности, веер брызг от неё;
//   RingPass  — кольцо давления у пасти: эллипс поперёк струи, раскрывается и гаснет.
//
// Как TideSpear.fx: форма в мировых пикселях по сетке 2x2, цвета — ступени палитры прилива,
// полупрозрачность струи — упорядоченным дизерингом, всплески рвутся комьями (Clump). Тёмной обводки нет: читаемость дают тёмное
// брюхо (Mid) и светлая спина (Crest/Foam), а не контур.
// Рисовать в Immediate + AlphaBlend (premultiplied).

sampler uImage0 : register(s0); // текстура квада не читается
sampler uNoise : register(s1);  // WaveNoise, wrap (SoAVfx.BindNoise)

float uOpacity;
float2 uSizePx;   // размер квада в мировых px
float2 uPivot;    // опорная точка в px от левого верхнего угла квада
float2 uRot;      // cos и sin угла, на который поворачиваем в локальные оси
float uSeed;      // 0..1
float4 uA;        // параметры прохода — см. распаковку в начале каждого шейдера
float4 uB;
float4 uC;

static const float PixelPx = 2.0;
static const float Pi = 3.14159265;

// Палитра прилива (та же, что у короля, копья и его волн), от глубины к пене
static const float3 CDeep = float3(0.035, 0.15, 0.28);
static const float3 CMid = float3(0.05, 0.33, 0.52);
static const float3 CLite = float3(0.22, 0.62, 0.78);
static const float3 CCrest = float3(0.45, 0.82, 0.90);
static const float3 CFoam = float3(0.88, 0.97, 1.0);
static const float3 CWhite = float3(1.0, 1.0, 1.0);

// Без Abyss: самая тёмная ступень струи — Deep, и то только карманами внутри брюха
float3 Ramp(float t)
{
    float3 c = CDeep;
    c = lerp(c, CMid, step(0.25, t));
    c = lerp(c, CLite, step(0.45, t));
    c = lerp(c, CCrest, step(0.64, t));
    c = lerp(c, CFoam, step(0.82, t));
    c = lerp(c, CWhite, step(0.95, t));
    return c;
}

float Bayer2(float2 a)
{
    a = floor(a);
    return frac(a.x / 2.0 + a.y * a.y * 0.75);
}

float Bayer4(float2 a)
{
    return Bayer2(0.5 * a) * 0.25 + Bayer2(a);
}

float ClumpHash(float2 v)
{
    return frac(sin(dot(v, float2(12.9898, 78.233))) * 43758.5453);
}

// Комья в пару пикселей, 0..1: порог по ним рвёт форму кусками, а не сеткой
float Clump(float2 p)
{
    float2 i = floor(p);
    float2 f = frac(p);
    f = f * f * (3.0 - 2.0 * f);
    float n = lerp(lerp(ClumpHash(i), ClumpHash(i + float2(1.0, 0.0)), f.x),
        lerp(ClumpHash(i + float2(0.0, 1.0)), ClumpHash(i + 1.0), f.x), f.y);
    return saturate((n - 0.15) / 0.7);
}

float Noise(float x, float y)
{
    return tex2D(uNoise, float2(x, y)).r;
}

float Hash(float n)
{
    return frac(sin(n * 12.9898) * 43758.5453);
}

float2 ToLocal(float2 p)
{
    return float2(p.x * uRot.x - p.y * uRot.y, p.x * uRot.y + p.y * uRot.x);
}

float SafePow(float x, float y)
{
    return pow(max(x, 0.0001), y);
}

// Ромб: > 0 внутри, 1 в центре
float Diamond(float x, float y, float len, float halfWidth)
{
    return 1.0 - (abs(x) / max(len, 0.01) + abs(y) / max(halfWidth, 0.01));
}

// Расстояние в px до эллипса с центром (cx, 0) и полуосями rx, ry
float RingDistance(float2 q, float cx, float rx, float ry)
{
    float2 p = float2((q.x - cx) / rx, q.y / ry);
    float e = length(p);
    float2 g = float2((q.x - cx) / (rx * rx), q.y / (ry * ry)) / max(e, 0.001);
    return abs(e - 1.0) / max(length(g), 0.0001);
}

// ---------- СТРУЯ ----------
// Опорная точка — кончик головы, ось x — по ходу полёта.
// Координата sw = путь от пасти до точки: всё, что привязано к sw, стоит в мире на месте,
// а голова проходит сквозь него, — так шлейф «остаётся позади», а не едет вместе со струёй
float4 JetPS(float2 uv : TEXCOORD0) : COLOR0
{
    float len = uA.x;       // длина тела за головой, px
    float hw = uA.y;        // полуширина головы, px
    float squash = uA.z;    // 0..1 — сплющило о цель
    float fade = uA.w;      // 0 — летит, 1 — рассыпалась
    float traveled = uB.x;  // путь кончика от пасти, px
    float age = uB.y;       // тики жизни (дробные)
    float wet = uB.z;       // 1 — под водой
    float mass = uB.w;      // 1..0.5 — сколько воды осталось после пробоев
    float3 light = uC.rgb;  // свет мира у головы
    float upSign = uC.w;    // +1 — экранный верх это локальный -y

    float2 cell = floor(uv * uSizePx / PixelPx);
    float2 q = ToLocal((cell + 0.5) * PixelPx - uPivot);
    float dither = Bayer4(cell);

    float b = -q.x;                     // сколько позади кончика
    float sw = traveled + q.x;          // путь от пасти (мировая привязка)
    float up = -q.y * upSign;           // > 0 — верхняя (освещённая) сторона

    // Голова: короче и шире, когда её сплющило о цель. Лоб рвётся шумом — вода пробивается,
    // а не летит гладкой каплей
    float headLen = hw * (2.3 - 1.3 * squash);
    float jitter = (Noise(q.y / 18.0 + uSeed, age * 0.045 + uSeed * 0.7) - 0.5) * 7.0 * (1.0 - squash);
    float front = jitter * saturate(1.0 - abs(q.y) / max(hw, 1.0));
    float bh = b + front;               // b с рваным лбом
    float capT = saturate(bh / headLen);
    float capW = hw * (1.0 + 0.45 * squash) * SafePow(capT, lerp(0.5, 0.25, squash));

    // Тело: сужается к хвосту, на нём бусины (стоят в мире) и рваные кромки, у каждой своя
    float tb = saturate((b - headLen) / max(len - headLen, 1.0));
    float side = step(0.0, q.y);
    float edge = Noise(sw / 52.0 + uSeed + side * 0.5, side * 0.5 + 0.25 + uSeed * 0.3);
    float beads = 1.0 + 0.16 * sin(sw * 0.17 + uSeed * 6.0);
    // Шея за головой уже колбы — голова читается отдельной сжатой массой, а не концом трубы
    float neck = 1.0 - 0.18 * exp(-max(b - headLen, 0.0) / 6.0);
    float bodyW = hw * lerp(0.82, 0.26, SafePow(tb, 0.9)) * beads * (0.82 + 0.36 * edge) * neck;
    float w = lerp(capW, bodyW, step(headLen, b)) * mass;
    w = max(w, 1.0);

    // Хвост распадается: чем дальше от головы и чем ближе конец жизни, тем больше дыр
    float tear = Noise(sw / 34.0 + uSeed * 3.0, q.y / 18.0 + age * 0.012);
    float keepLevel = 1.2 - 1.35 * SafePow(tb, 1.5) - fade * 1.3;
    float keep = step(tear, keepLevel);

    float v = abs(q.y) / w;
    float inBody = step(-0.5, bh) * step(b, len) * step(v, 1.0) * keep;

    // За хвостом — оторвавшиеся комки и капли: ячейки по 10 px пути, каждая со своим случаем
    float dc = floor(sw / 10.0);
    float dh = Hash(dc * 3.17 + uSeed * 41.0);
    float2 dp = float2((dc + 0.5) * 10.0 - traveled + (Hash(dh * 7.7) - 0.5) * 6.0,
        (Hash(dh * 3.3) - 0.5) * hw * 2.2 * mass);
    float dr = PixelPx * (0.6 + step(0.75, Hash(dh * 5.9)));
    float dropZone = step(len * 0.7, b) * step(b, len * 1.45) * (1.0 - fade * 0.6);
    float dropOn = step(length(q - dp), dr) * step(dh, 0.55) * dropZone
        * step(dither, 1.25 - saturate((b - len * 0.7) / max(len * 0.75, 1.0)));

    // ----- окраска толщи -----
    float vs = q.y / w * upSign * -1.0;             // -1 брюхо, +1 спина
    float t = 0.56;
    t = lerp(t, 0.47, step(vs, -0.25));             // брюхо темнее
    t = lerp(t, 0.36, step(vs, -0.62));             // тёмная кромка брюха: силуэт без обводки
    t = lerp(t, 0.7, step(0.3, vs));                // светлая спина
    t = lerp(t, 0.86, step(0.7, vs) * step(tb, 0.7)); // пенная кромка сверху
    // Тёмные карманы внутри брюха — вода разной толщины
    float pocket = Noise(sw / 40.0 + uSeed * 5.0, q.y / 22.0 + 0.6);
    t = lerp(t, 0.3, step(pocket, 0.2) * step(vs, -0.1) * step(v, 0.85) * step(headLen, b));
    // Струи вдоль тела: светлые прожилки по рядам, текут к хвосту
    float row = floor(q.y / PixelPx);
    float rowN = Hash(row * 0.731 + uSeed * 13.0);
    float seg = frac((sw + age * 9.0 + rowN * 211.0) / (22.0 + 26.0 * rowN));
    float streak = step(0.5, rowN) * step(seg, 0.4) * step(v, 0.8);
    t += 0.17 * streak;

    // Витки: две нити обвивают струю и крутятся. Передняя — пена, задняя — тёмная,
    // так читается объём без всякого 3D. Только в теле, у хвоста гаснут
    float twist = sw * 0.13 - age * 0.55;
    float amp = w * 0.78;
    float s1 = step(abs(q.y - amp * sin(twist)), PixelPx * 0.75);
    float s2 = step(abs(q.y - amp * sin(twist + Pi)), PixelPx * 0.75);
    float f1 = step(0.0, cos(twist));
    float strandZone = step(headLen * 0.7, b) * step(tb, 0.65) * step(dither * 0.6, 0.75 - tb);
    float frontStrand = strandZone * (s1 * f1 + s2 * (1.0 - f1));
    float backStrand = strandZone * (s1 * (1.0 - f1) + s2 * f1) * (1.0 - frontStrand);
    t = lerp(t, 0.3, backStrand * 0.8);
    t = lerp(t, 0.88, frontStrand);

    // Голова: светлее тела, лоб — сплошная пена, по оси у головы бело-голубая жила
    float inCap = 1.0 - step(headLen, b);
    t = lerp(t, max(t, 0.72), inCap);
    float lip = step(bh, PixelPx * 1.6 + 2.0 * squash);
    t = lerp(t, 0.9, lip);
    float coreLen = headLen * 1.3;
    float core = step(abs(vs - 0.1), 0.28) * step(PixelPx, bh) * step(b, coreLen) * step(dither * 0.8, 1.0 - b / coreLen);
    t = lerp(t, 0.97, core);
    // Блик: пара пикселей на верхнем плече лба
    float glint = step(abs(bh - headLen * 0.45), PixelPx) * step(abs(vs - 0.55), 0.22);
    t = lerp(t, 1.0, glint);
    // Сжатие о цель: за головой поперечная пенная полоса — волна давления
    float band = step(abs(b - headLen - 3.0), 2.5) * step(0.35, squash);
    t = lerp(t, 0.9, band);

    // Пузыри внутри: кольца в ячейках 8 px, медленно тянутся к хвосту
    float2 bq = float2(sw - age * 0.6, q.y);
    float2 bc = floor(bq / 8.0);
    float bhash = Hash(bc.x * 7.13 + bc.y * 3.71 + uSeed * 17.0);
    float2 bp = (bc + 0.5) * 8.0 + (float2(Hash(bhash * 9.1), Hash(bhash * 5.3)) - 0.5) * 3.0;
    float bd = length(bq - bp);
    float bubbleChance = lerp(0.14, 0.4, wet);
    float bubble = step(bhash, bubbleChance) * step(abs(bd - 2.2), 1.0) * step(v, 0.7) * step(headLen, b) * step(tb, 0.8);
    t = lerp(t, 0.9, bubble);

    t *= 1.0 - 0.25 * fade;
    float3 water = Ramp(saturate(t));

    // Толща: голова сплошная, к хвосту вода всё прозрачнее (дизеринг пропускает фон)
    float density = lerp(1.0, 0.45, SafePow(tb, 0.8)) * (1.0 - 0.45 * wet) - fade * 0.5;
    float solid = max(step(dither, density), max(lip, max(frontStrand, max(core, glint))));
    float waterOn = inBody * solid;

    float3 color = float3(0.0, 0.0, 0.0);
    float alpha = 0.0;
    color = lerp(color, water * light, waterOn);
    alpha = lerp(alpha, 1.0, waterOn);
    color = lerp(color, Ramp(0.8 + 0.1 * dh) * light, dropOn * (1.0 - waterOn));
    alpha = max(alpha, dropOn);

    return float4(color, alpha) * uOpacity;
}

// ---------- УДАР О ВРАГА ----------
// Опорная точка — место входа, ось x — по ходу струи (в цель)
float4 SplatPS(float2 uv : TEXCOORD0) : COLOR0
{
    float t = uA.x;         // 0..1, жизнь всплеска
    float size = uA.y;      // размах, px
    float flash = uA.z;     // 0..1 — сила вспышки (повторные попадания тише)
    float pierce = uA.w;    // 1 — струя пошла насквозь
    float3 light = uC.rgb;

    float2 cell = floor(uv * uSizePx / PixelPx);
    float2 q = ToLocal((cell + 0.5) * PixelPx - uPivot);
    float clump = Clump(cell / 2.5 + uSeed * 19.0);
    float g = 1.0 - SafePow(1.0 - t, 2.4);     // раскрытие: быстро, потом медленно
    float thin = SafePow(1.0 - t, 0.9);
    float r = length(q);
    float ang = atan2(q.y, -q.x);               // 0 — назад, к стрелку

    float3 color = float3(0.0, 0.0, 0.0);
    float alpha = 0.0;

    // Чаша: вода сплющилась о цель и разлетается назад и вбок — парабола, открытая к стрелку,
    // с тонкой кромкой. Раскрывается и рвётся на пальцы
    float spread = size * (0.3 + 0.55 * g);
    float bend = (q.y * q.y) / max(spread, 1.0) * (0.55 + 0.6 * g);
    float sheetX = -q.x - bend + 2.0 - g * 3.0;
    float sheetT = PixelPx * (0.9 + 1.8 * thin);
    float yn = abs(q.y) / spread;
    float sector = floor((q.y / max(spread, 1.0)) * 7.0 + 7.0);
    float fh = Hash(sector * 1.91 + uSeed * 23.0);
    float finger = lerp(1.0, step(0.38, fh), step(0.55 - 0.25 * t, yn));
    float sheet = step(abs(sheetX), sheetT) * step(yn, 1.0 + 0.25 * fh) * finger
        * step(clump, 1.35 - t * 1.3);
    float sheetTone = lerp(0.9, 0.62, yn) - 0.25 * t;

    // Корона капель: летят назад и вбок, мельчают
    float sectors = 13.0;
    float sid = floor((ang / (2.0 * Pi) + 0.5) * sectors);
    float sa = (sid + 0.5) / sectors * 2.0 * Pi - Pi;
    float jit = Hash(sid * 1.37 + uSeed * 31.0);
    float back = saturate(cos(sa) * 0.8 + 0.45);   // вперёд, в тело цели, капель почти нет
    float2 dropC = float2(-cos(sa), sin(sa)) * size * g * (0.55 + 0.45 * jit) * (0.5 + 0.6 * back);
    dropC.y += t * t * size * 0.35;                 // и падают
    float dropR = PixelPx * (0.5 + step(0.6, jit) + (1.0 - t) * 1.0);
    float dropOn = step(length(q - dropC), dropR) * step(0.12, t) * step(0.3, back) * step(jit, 0.82)
        * step(clump, 1.3 - t);

    // Прострел насквозь: тонкий луч вперёд, живёт половину всплеска
    float spurt = Diamond(q.x - size * 0.35 * g, q.y, size * (0.15 + 0.6 * g), PixelPx * (0.6 + 1.2 * thin))
        * step(0.0, q.x) * pierce * step(t, 0.55);
    float spurtOn = step(0.0001, spurt) * step(clump, 1.2 - t * 1.6);

    // Кольцо поперёк струи у точки входа — первые кадры
    float ry = size * (0.2 + 0.55 * g);
    float rd = RingDistance(q, -g * 5.0, ry * 0.32, ry);
    float ringOn = step(rd, PixelPx * 0.6) * step(t, 0.4) * step(clump, 1.0 - t * 2.0);

    // Вспышка: сплющенная звезда в точке удара, первые кадры почти белая
    float ft = saturate(t / 0.22);
    // Сплющенный ком пены, а не звезда-блик: широкий поперёк, короткий вдоль
    float2 fq = float2(q.x * 1.8, q.y);
    float fr = size * (0.12 + 0.1 * (1.0 - ft)) * flash + 2.0;
    float fl = 1.0 - length(fq) / fr - (Noise(atan2(q.y, q.x) * 0.3 + uSeed, ft * 0.5) - 0.5) * 0.5;
    float flashOn = step(0.0001, fl) * step(t, 0.22) * step(clump, flash * 1.3 - ft);
    float flashT = lerp(0.86, 0.72, ft) + step(0.45, fl) * 0.14;   // белое — только сердцевина

    color = lerp(color, Ramp(0.82) * light, ringOn);
    alpha = max(alpha, ringOn);
    color = lerp(color, Ramp(saturate(0.72 + 0.12 * jit - 0.2 * t)) * light, dropOn);
    alpha = max(alpha, dropOn);
    color = lerp(color, Ramp(saturate(sheetTone)) * light, sheet);
    alpha = max(alpha, sheet);
    color = lerp(color, Ramp(saturate(0.9 - 0.3 * t)) * light, spurtOn);
    alpha = max(alpha, spurtOn);
    color = lerp(color, Ramp(saturate(flashT)), flashOn);
    alpha = max(alpha, flashOn);

    return float4(color, alpha) * uOpacity;
}

// ---------- УДАР О БЛОК ----------
// Опорная точка — место удара на поверхности, ось x — нормаль (из блока наружу).
// Вода растекается по поверхности двумя языками и бьёт веером обратно
float4 WallPS(float2 uv : TEXCOORD0) : COLOR0
{
    float t = uA.x;
    float size = uA.y;
    float flash = uA.z;
    float slant = uA.w;     // -1..1: под каким углом пришла струя (вдоль поверхности, знак y)
    float3 light = uC.rgb;

    float2 cell = floor(uv * uSizePx / PixelPx);
    float2 q = ToLocal((cell + 0.5) * PixelPx - uPivot);
    float clump = Clump(cell / 2.5 + uSeed * 19.0);
    float g = 1.0 - SafePow(1.0 - t, 2.2);
    float thin = SafePow(1.0 - t, 0.8);

    float3 color = float3(0.0, 0.0, 0.0);
    float alpha = 0.0;
    float outside = step(0.0, q.x);

    // Языки вдоль поверхности: по ходу струи (slant) длиннее
    float dirY = sign(q.y + 0.001);
    float reach = size * g * (0.7 + 0.5 * dirY * slant + 0.3 * Noise(dirY * 0.25 + uSeed, 0.3));
    float tongueH = PixelPx * (1.0 + 2.2 * thin) * saturate(1.3 - abs(q.y) / max(reach, 1.0));
    float tongue = outside * step(q.x, tongueH) * step(abs(q.y), reach)
        * step(Noise(q.y / 26.0 + uSeed, t * 0.3), 1.15 - t * 0.6) * step(clump, 1.3 - t * 1.2);

    // Веер: пальцы от поверхности под углами ±(20..70)°, рвутся к концам
    float ang = atan2(q.y, q.x);
    float fan = 9.0;
    float fid = floor((ang / Pi + 0.5) * fan);
    float fa = ((fid + 0.5) / fan - 0.5) * Pi;
    float fj = Hash(fid * 2.13 + uSeed * 19.0);
    float2 fdir = float2(cos(fa), sin(fa));
    float along = dot(q, fdir);
    float across = abs(dot(q, float2(-fdir.y, fdir.x)));
    float flen = size * g * (0.45 + 0.6 * fj) * (1.0 + 0.4 * slant * fdir.y);
    float fingerOn = outside * step(0.0, along) * step(along, flen) * step(abs(fa), 1.25)
        * step(across, PixelPx * (0.9 + thin * (1.0 - along / max(flen, 1.0)) * 1.6))
        * step(fj, 0.78) * step(along / max(flen, 1.0), 1.1 - t * 0.5) * step(clump, 1.3 - t * 1.2);
    // Капли на концах пальцев, падают
    float2 tipC = fdir * flen * 1.08 + float2(0.0, t * t * size * 0.4);
    float tipOn = outside * step(length(q - tipC), PixelPx * (0.6 + step(0.5, fj))) * step(0.15, t)
        * step(abs(fa), 1.3) * step(clump, 1.2 - t);

    // Вспышка: полукруг на поверхности
    float ft = saturate(t / 0.3);
    float fl = Diamond(q.x * 1.3, q.y, size * 0.3 * flash * (1.0 - ft * 0.6) + 2.0, size * 0.45 * flash * (1.0 - ft * 0.4) + 2.0);
    float flashOn = outside * step(0.0001, fl) * step(t, 0.3) * step(clump, flash * 1.4 - ft);

    color = lerp(color, Ramp(0.78) * light, tipOn);
    alpha = max(alpha, tipOn);
    color = lerp(color, Ramp(saturate(0.84 - 0.35 * t - 0.15 * fj)) * light, fingerOn);
    alpha = max(alpha, fingerOn);
    color = lerp(color, Ramp(saturate(0.72 - 0.25 * t + 0.2 * step(q.x, PixelPx))) * light, tongue);
    alpha = max(alpha, tongue);
    color = lerp(color, Ramp(lerp(1.0, 0.82, ft)), flashOn);
    alpha = max(alpha, flashOn);
    return float4(color, alpha) * uOpacity;
}

// ---------- КОЛЬЦО ДАВЛЕНИЯ ----------
// Опорная точка — пасть, ось x — по ходу струи. Эллипс поперёк струи (смотрим сбоку),
// уходит чуть вперёд, раскрывается и рвётся
float4 RingPS(float2 uv : TEXCOORD0) : COLOR0
{
    float t = uA.x;
    float r0 = uA.y;        // радиус на старте, px
    float r1 = uA.z;        // радиус в конце, px
    float drift = uA.w;     // насколько уходит вперёд, px
    float3 light = uC.rgb;

    float2 cell = floor(uv * uSizePx / PixelPx);
    float2 q = ToLocal((cell + 0.5) * PixelPx - uPivot);
    float clump = Clump(cell / 2.5 + uSeed * 19.0);
    float g = 1.0 - SafePow(1.0 - t, 2.0);

    float ry = lerp(r0, r1, g);
    float cx = drift * g;
    float rd = RingDistance(q, cx, ry * 0.3, ry);
    float gap = Noise(atan2(q.y, q.x - cx) / (2.0 * Pi) * 0.7 + uSeed, 0.4 + t * 0.2);
    float on = step(rd, PixelPx * lerp(0.8, 0.5, t)) * step(gap, 0.85 - t * 0.6) * step(clump, 1.0 - t * 1.1);
    float front = step(cx, q.x);
    float tone = lerp(0.74, 0.9, front) - 0.15 * t;
    return float4(Ramp(tone) * light, 1.0) * on * uOpacity;
}

technique Technique1
{
    pass JetPass
    {
        PixelShader = compile ps_3_0 JetPS();
    }
    pass SplatPass
    {
        PixelShader = compile ps_3_0 SplatPS();
    }
    pass WallPass
    {
        PixelShader = compile ps_3_0 WallPS();
    }
    pass RingPass
    {
        PixelShader = compile ps_3_0 RingPS();
    }
}
