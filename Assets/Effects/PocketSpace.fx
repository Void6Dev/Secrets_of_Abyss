// fxc: /Op
// Космос Карманной пустоты (PocketSpace.cs). Окно в космос на стенах комнаты, пустота, что накрывает
// место при раскрытии, и воронка из мешка — один и тот же космос, поэтому пустота, сходя, оставляет
// его на стенах. Всё на сетке арт-пикселя (2 px), слои с параллаксом от камеры.
//   SpacePass  — стены комнаты: квад на всю комнату, маска клеток (R — есть стена, G — свет).
//                Туманность переливается (тон течёт по облакам и во времени, по ней бежит волна блика),
//                три слоя мерцающих звёзд, редкие падающие звёзды; тень у кромки окна; солнце (пасхалка).
//   CoverPass  — пустота при раскрытии/сворачивании: R маски — насколько клетка закрыта; клетка растёт
//                квадратом из середины, край светится переливом; по закрытой пустоте бежит кольцо (uPulse).
//   FunnelPass — воронка: конус из горла мешка вверх, спиральные рукава переливаются, у края — обод.
//   CloakPass  — мешок Пустотного скитальца (VoidWanderer.Visuals.cs): подкладка — тот же космос, ткань
//                освещена миром. Здесь же сборка и распад по шуму.
//   GasPass    — сам скиталец: туманность по плотности из маски. Газ течёт назад, края и дыры дышат,
//                звёзды в нём мерцают.
//   ArenaPass  — изнанка мешка на арене второй фазы (CloakArenaView.cs): внутри звёздная подкладка
//                в складках, снаружи стенок — бархат; складки сходятся к завязанной горловине.
//   RiftPass   — прореха за бегущим скитальцем (NightRifts.cs): ночь рвётся, как ткань, внутри тот же космос.
//   GalaxyPass — маленькая галактика за статуей реликвии скитальца (VoidWandererRelic.cs): наклонённый
//                диск с двумя рукавами, uPulse — волна света от середины.
// Рисовать в SpriteSortMode.Immediate + AlphaBlend (premultiplied), пасс — вручную.
// Собирается без пре-шейдеров (строка «fxc: /Op» выше): FNA считает их неверно — выражения из одних
// параметров (1/uCells, сдвиги слоёв) приходили не те, и маска читалась клеткой рамки.

sampler uImage0 : register(s0);   // белый квад
sampler uMask : register(s1);     // клетки (точечно, у края — повтор края)
sampler uNoise : register(s2);    // SwampNoise: R, G — облака, B — прожилки (линейно, по кругу)
sampler uSunTex : register(s3);   // ванильное солнце (линейно, премультиплицировано)

float4 uArea;      // мировой прямоугольник квада: x, y, w, h (px)
float2 uCells;     // SpacePass, CoverPass: размер маски в клетках
float2 uCamera;    // центр кадра в мире (px) — параллакс слоёв
float uTime;
float uSeed;       // своё у каждой комнаты: падающие звёзды не синхронны
float4 uSun;       // xy — центр солнца в его слое (px), z — размер текстуры (px), w — сила 0..1
float uFloor;      // яркость космоса в полной темноте (0..1)
float4 uPulse;     // CoverPass: xy — центр кольца в мире, z — радиус (px), w — сила
float4 uCalm;      // CoverPass: xy — центр тихого места в мире, z — радиус (px), w — 1 плащ скитальца, 0 мешок
float4 uFunnel;    // FunnelPass: xy — горло мешка в мире (px), z — высота, w — радиус раструба
float2 uFunnelSpin;// x — сила 0..1, y — направление вращения (±1)
float4 uFrameUv;   // CloakPass, GasPass: кадр в листе (uv): xy — угол, zw — размер
float4 uCloak;     // CloakPass, GasPass: x — отражён, y — 1 без мешка (GasPass), w — собран 0..1
float4 uArena;     // ArenaPass: xy — угол арены в мире (px), zw — горловина мешка (px); маска R — снаружи стенок
float4 uStar;      // ArenaPass: звезда на дальнем плане. xy — где (px), z — докуда светит (px), w — закрутка вокруг неё (рад)
float4 uStarLight; // ArenaPass: rgb — её свет на складках, w — насколько подкладка погасла 0..1
float uStarPull;   // ArenaPass: сколько px подкладки она втянула; меньше нуля — отбросила
float uVeil;       // ArenaPass: 1 — только то, что снаружи стенок: закрыть им дальний план
float4 uRift;      // RiftPass: x — строка маски (uv), y — столбцов в маске, z — 1 рвётся сверху вниз, 0 вбок, w — знак: куда бежит, 2 — холодная

static const float ArtPx = 2.0;
static const float TilePx = 16.0;

float Frac(float x) { return x - floor(x); }

float Hash(float2 p)
{
    p = p - 289.0 * floor(p / 289.0);
    return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453);
}

float2 Hash2(float2 p)
{
    p = p - 289.0 * floor(p / 289.0);
    return frac(sin(float2(dot(p, float2(127.1, 311.7)), dot(p, float2(269.5, 183.3)))) * 43758.5453);
}

// Упорядоченный дизеринг 4x4 по арт-пикселям
float Bayer2(float2 a)
{
    a = floor(a);
    return frac(a.x * 0.5 + a.y * a.y * 0.75);
}

float Bayer4(float2 a)
{
    return Bayer2(0.5 * a) * 0.25 + Bayer2(a);
}

// Перелив: фиалка → бирюза → розовый → синий и снова фиалка
float3 Iris(float t)
{
    float3 c0 = float3(0.46, 0.24, 0.95);
    float3 c1 = float3(0.25, 0.70, 1.00);
    float3 c2 = float3(0.95, 0.42, 0.86);
    float3 c3 = float3(0.30, 0.34, 1.00);
    float s = frac(t) * 4.0;
    float f = frac(s);
    f = f * f * (3.0 - 2.0 * f);
    float3 a = s < 1.0 ? c0 : s < 2.0 ? c1 : s < 3.0 ? c2 : c3;
    float3 b = s < 1.0 ? c1 : s < 2.0 ? c2 : s < 3.0 ? c3 : c0;
    return lerp(a, b, f);
}

// Сдвиг слоя с параллаксом k (0 — стоит на экране, 1 — стоит в мире), кратный арт-пикселю
float2 LayerOffset(float k)
{
    return floor(uCamera * (1.0 - k) / ArtPx) * ArtPx;
}

float3 StarLayer(float2 ap, float k, float cell, float chance, float seed)
{
    float2 q = floor((ap - LayerOffset(k)) / ArtPx);
    float2 c = floor(q / cell);
    float h = Hash(c + seed);
    float2 pos = c * cell + floor(Hash2(c + seed + 7.1) * (cell - 2.0)) + 1.0;
    float2 d = abs(q - pos);
    float tw = 0.5 + 0.5 * sin(uTime * (0.8 + h * 3.2) + h * 40.0);
    float present = step(h, chance);
    float big = step(h, chance * 0.16);
    float core = step(d.x + d.y, 0.5);
    float arm = step(d.x + d.y, 1.5) * step(min(d.x, d.y), 0.5) * (1.0 - core);
    float bright = core * (0.25 + 0.75 * tw) * (0.5 + 0.5 * k) + arm * big * saturate(tw * 1.8 - 0.8) * 0.8;
    float3 tint = Iris(h * 7.0) * 0.45 + 0.62;
    return tint * bright * present;
}

// Падающая звезда: раз в несколько секунд, не в каждый промежуток, в слое k = 0.5
float3 Meteor(float2 ap)
{
    float t = uTime / 4.5 + uSeed;
    float idx = floor(t);
    float f = frac(t);
    float h = Hash(float2(idx, uSeed * 3.7));
    float life = 0.2;
    if (h > 0.5 || f > life)
        return float3(0.0, 0.0, 0.0);
    float2 off = LayerOffset(0.5);
    float2 q = floor((ap - off) / ArtPx);
    float2 room = floor((uArea.xy + uArea.zw * 0.5 - off) / ArtPx);
    float2 start = room + (Hash2(float2(idx, uSeed + 3.0)) - 0.5) * uArea.zw / ArtPx;
    float side = h < 0.25 ? 1.0 : -1.0;
    float2 dir = normalize(float2(side, 0.35 + h));
    float2 head = start + dir * (f / life) * 60.0;
    float2 rel = q - head;
    float along = -dot(rel, dir);
    float across = abs(dot(rel, float2(-dir.y, dir.x)));
    float len = 9.0;
    float on = step(across, 0.6) * step(-0.5, along) * step(along, len);
    float fade = saturate(1.0 - along / len) * sin(f / life * 3.14159);
    return float3(0.85, 0.92, 1.0) * on * fade;
}

float3 Space(float2 ap, float bright)
{
    float2 q = (ap - LayerOffset(0.2)) / ArtPx;
    float2 p = q / 120.0;
    float2 drift = float2(uTime * 0.006, uTime * -0.004);
    float wx = tex2D(uNoise, p * 0.55 + drift + float2(0.21, 0.67)).g;
    float wy = tex2D(uNoise, p * 0.55 - drift + float2(0.53, 0.11)).g;
    float2 pw = p + (float2(wx, wy) - 0.5) * 0.5;
    float n = tex2D(uNoise, pw + drift * 0.5).r;
    float fil = tex2D(uNoise, pw * 2.3 + float2(0.37, 0.19) - drift).b;
    float dens = saturate((n - 0.24) * 2.2) * (0.5 + 0.5 * fil);
    float hue = n * 2.2 + wx * 1.3 + (q.x + q.y) * 0.003 - uTime * 0.07;
    float3 neb = Iris(hue);

    // Перелив: широкая волна блика бежит наискосок, сдвигает тон и поднимает облака
    float wave = sin((q.x * 0.8 - q.y * 0.55) / 26.0 - uTime * 1.3 + n * 5.0);
    float sheen = pow(saturate(wave), 4.0);
    float dd = saturate(dens * (1.0 + sheen * 1.1) * bright);
    float lvl = floor(dd * 4.0 + Bayer4(q) * 0.55) / 4.0 * step(0.1, dd);

    float deepN = tex2D(uNoise, q / 700.0).g;
    float3 col = lerp(float3(0.020, 0.012, 0.050), float3(0.055, 0.030, 0.120), deepN);
    col += neb * lvl * 0.85 + Iris(hue + 0.4) * sheen * lvl * 0.75;
    col += StarLayer(ap, 0.25, 9.0, 0.55, 1.3);
    col += StarLayer(ap, 0.45, 13.0, 0.6, 5.7);
    col += StarLayer(ap, 0.7, 19.0, 0.7, 9.1);
    col += Meteor(ap);
    return col;
}

// Солнце: летит в дальнем слое (k = 0.1), подсвечивает туманность вокруг себя
float3 ApplySun(float3 col, float2 ap)
{
    if (uSun.w <= 0.0)
        return col;
    float2 rel = ap - LayerOffset(0.1) - uSun.xy;
    float d = length(rel) / (uSun.z * 0.5);
    float glow = exp(-d * 2.2) * 0.55 * uSun.w;
    col = col * (1.0 + glow * 1.5) + float3(1.0, 0.62, 0.25) * glow;
    float2 suv = rel / uSun.z + 0.5;
    float inside = step(abs(suv.x - 0.5), 0.5) * step(abs(suv.y - 0.5), 0.5);
    float4 s = tex2D(uSunTex, suv) * inside * uSun.w;
    return col * (1.0 - s.a) + s.rgb;
}

float4 MaskAt(float2 cell)
{
    return tex2D(uMask, (cell + 0.5) / uCells);
}

// Свет клеток (G) — билинейно между центрами клеток, шагом в арт-пиксель
float CellLight(float2 cellF)
{
    float2 c = cellF - 0.5;
    float2 i = floor(c);
    float2 f = c - i;
    float a = MaskAt(i).g;
    float b = MaskAt(i + float2(1.0, 0.0)).g;
    float e = MaskAt(i + float2(0.0, 1.0)).g;
    float g = MaskAt(i + float2(1.0, 1.0)).g;
    return lerp(lerp(a, b, f.x), lerp(e, g, f.x), f.y);
}

// Расстояние до края окна (до соседней клетки без стены), px
float EdgeDistance(float2 cell, float2 inCell)
{
    float d = 64.0;
    d = MaskAt(cell + float2(-1.0, 0.0)).r < 0.5 ? min(d, inCell.x) : d;
    d = MaskAt(cell + float2(1.0, 0.0)).r < 0.5 ? min(d, TilePx - inCell.x) : d;
    d = MaskAt(cell + float2(0.0, -1.0)).r < 0.5 ? min(d, inCell.y) : d;
    d = MaskAt(cell + float2(0.0, 1.0)).r < 0.5 ? min(d, TilePx - inCell.y) : d;
    return d;
}

float4 SpacePS(float4 vertexColor : COLOR0, float2 uv : TEXCOORD0) : COLOR0
{
    float2 world = uArea.xy + uv * uArea.zw;
    float2 ap = floor(world / ArtPx) * ArtPx + 1.0;
    float2 cellF = (ap - uArea.xy) / TilePx;
    float2 cell = floor(cellF);
    if (MaskAt(cell).r < 0.5)
        return float4(0.0, 0.0, 0.0, 0.0);

    float light = lerp(uFloor, 1.0, saturate(CellLight(cellF)));
    float3 col = Space(ap, 0.9 + 0.2 * light) * light;
    float edge = EdgeDistance(cell, (cellF - cell) * TilePx);
    col *= 0.45 + 0.55 * saturate(edge / 14.0);
    col = ApplySun(col, ap);
    return float4(col, 1.0) * vertexColor.a;
}

// --- CoverPass ---

float CoverAt(float2 cell)
{
    float inside = step(0.0, cell.x) * step(0.0, cell.y) * step(cell.x, uCells.x - 1.0) * step(cell.y, uCells.y - 1.0);
    return MaskAt(cell).r * inside;
}

float4 CoverPS(float4 vertexColor : COLOR0, float2 uv : TEXCOORD0) : COLOR0
{
    float2 world = uArea.xy + uv * uArea.zw;
    float2 ap = floor(world / ArtPx) * ArtPx + 1.0;
    float2 cellF = (ap - uArea.xy) / TilePx;
    float2 cell = floor(cellF);
    float c = CoverAt(cell);
    if (c <= 0.001 || MaskAt(cell).b > 0.5)           // b — клетка закрыта раньше: краем не считается и не рисуется
        return float4(0.0, 0.0, 0.0, 0.0);

    float2 inCell = (cellF - cell) * TilePx;          // 1, 3, ... 15
    float2 dc = abs(inCell - 8.0);
    float m = max(dc.x, dc.y);                         // 1, 3, 5, 7
    float size = clamp(round(c * 8.0) * 2.0, 2.0, 16.0);
    float halfSize = size * 0.5;
    float3 iris = Iris(uTime * 0.25 + (ap.x - ap.y) * 0.004 + c * 0.5);
    // Плащом скитальца закрыт весь экран: космос темнее, а вокруг фигур — одни звёзды
    float calm = saturate(1.35 - length(ap - uCalm.xy) / max(uCalm.z, 1.0));
    float bright = uCalm.w > 0.5 ? lerp(0.62, 0.16, calm) : 0.8;

    if (size < 16.0)
    {
        // клетка растёт квадратом из середины, кромка светится, вокруг — бледный ореол
        if (m < halfSize - 2.0)
            return float4(Space(ap, bright), 1.0) * vertexColor.a;
        if (m < halfSize)
        {
            float3 rim = lerp(iris * 1.3, float3(0.39, 0.23, 0.58), c);
            return float4(rim, 1.0) * vertexColor.a;
        }
        if (m < halfSize + 2.0)
            return float4(iris * 0.35, 0.35) * vertexColor.a;
        return float4(0.0, 0.0, 0.0, 0.0);
    }

    float3 col = Space(ap, bright);
    // край пустоты — где соседняя клетка ещё (или уже) не закрыта
    float edge = 0.0;
    edge = CoverAt(cell + float2(-1.0, 0.0)) < 1.0 && inCell.x < 2.0 ? 1.0 : edge;
    edge = CoverAt(cell + float2(1.0, 0.0)) < 1.0 && inCell.x > 14.0 ? 1.0 : edge;
    edge = CoverAt(cell + float2(0.0, -1.0)) < 1.0 && inCell.y < 2.0 ? 1.0 : edge;
    edge = CoverAt(cell + float2(0.0, 1.0)) < 1.0 && inCell.y > 14.0 ? 1.0 : edge;
    col = lerp(col, iris * 1.2, edge);

    // кольцо по закрытой пустоте в миг подмены
    if (uPulse.w > 0.0)
    {
        float r = length(ap - uPulse.xy);
        float band = abs(r - uPulse.z);
        float ring = step(band, 3.0) + step(band, 7.0) * 0.4 * Bayer4(ap / ArtPx);
        col += Iris(uTime * 0.4 + r * 0.01) * saturate(ring) * uPulse.w;
    }
    return float4(col, 1.0) * vertexColor.a;
}

// --- FunnelPass ---

float4 FunnelPS(float4 vertexColor : COLOR0, float2 uv : TEXCOORD0) : COLOR0
{
    float2 world = uArea.xy + uv * uArea.zw;
    float2 ap = floor(world / ArtPx) * ArtPx + 1.0;
    float2 lp = ap - uFunnel.xy;
    float power = uFunnelSpin.x;
    float height = uFunnel.z * power;
    float h = -lp.y;
    float k = h / max(height, 1.0);
    float grow = 0.4 + 0.6 * power;
    float r = (3.0 + k * k * uFunnel.w) * grow;
    float rTop = (3.0 + uFunnel.w) * grow;

    // раструб сверху: эллипс-обод
    float ey = (h - height) / max(rTop * 0.28, 1.0);
    float e = (lp.x / rTop) * (lp.x / rTop) + ey * ey;
    float spin = uTime * 7.0 * uFunnelSpin.y;

    float3 col = float3(0.0, 0.0, 0.0);
    float alpha = 0.0;
    if (k >= 0.0 && k <= 1.0 && abs(lp.x) <= r)
    {
        float u = lp.x / r;
        float th = asin(clamp(u, -1.0, 1.0));
        float ang = th + spin * (1.25 - 0.6 * k) - k * 7.0 * uFunnelSpin.y;
        float arms = cos(ang * 3.0);
        float lvl = floor(saturate((arms - 0.35) / 0.65) * 3.0 + Bayer4(ap / ArtPx) * 0.6) / 3.0;
        float3 armCol = Iris(k * 0.9 + th * 0.15 - uTime * 0.3);
        col = Space(ap, 0.6) * 0.85 + armCol * lvl * 0.9;
        float rim = step(0.8, abs(u));
        col = lerp(col, float3(0.62, 0.48, 1.0) * (0.5 + 0.5 * k), rim * 0.6);
        alpha = lerp(0.55, 0.92, k);
    }
    // обод раструба поверх конуса, его задняя половина — темнее
    if (abs(e - 1.0) < 0.35 / max(power, 0.3))
    {
        float front = step(0.0, ey);
        col = Iris(atan2(ey, lp.x / rTop) * 0.16 + uTime * 0.5) * (front > 0.5 ? 1.25 : 0.6);
        alpha = 1.0;
    }
    else if (e < 1.0)
    {
        col = Space(ap, 0.9) * 1.1;
        alpha = max(alpha, 0.9);
    }
    // горло мешка светится
    float glow = exp(-length(lp) / 6.0) * power;
    col += float3(0.6, 0.45, 1.0) * glow;
    alpha = saturate(max(alpha, glow * 0.8));
    alpha *= power;
    return float4(col * alpha, alpha) * vertexColor.a;
}

// --- CloakPass, GasPass ---
// Маска листа: R — свет подкладки (0 — не подкладка), G — плотность тела в мешке, B — плотность тела без мешка

// Точка кадра 0..1, лицом вправо
float2 FramePoint(float2 uv)
{
    float2 f = (uv - uFrameUv.xy) / uFrameUv.zw;
    f.x = uCloak.x > 0.5 ? 1.0 - f.x : f.x;
    return f;
}

// Скиталец собирается из звёзд пятнами по шуму: x — есть ли уже этот пиксель, y — 1 у кромки пятна, z — узор
float3 Gather(float2 q)
{
    float cut = saturate((tex2D(uNoise, q / 52.0 + float2(uSeed, 0.3)).r - 0.15) * 1.3) * 0.8 + Bayer4(q) * 0.2;
    float edge = uCloak.w * 1.1 - cut;
    return float3(step(0.0, edge) * step(0.001, uCloak.w), edge < 0.08 && uCloak.w < 0.999 ? 1.0 : 0.0, cut);
}

float4 CloakPS(float4 vertexColor : COLOR0, float2 uv : TEXCOORD0) : COLOR0
{
    float4 cloth = tex2D(uImage0, uv);
    float lining = tex2D(uMask, uv).r;
    float2 f = FramePoint(uv);
    float2 ap = floor((uArea.xy + f * uArea.zw) / ArtPx) * ArtPx + 1.0;
    // Блик туманности в подкладке придавлен: светлее всего в мешке — сам скиталец
    float3 sp = Space(ap, 1.05);
    sp = sp / (1.0 + 0.45 * max(sp.r, max(sp.g, sp.b)));
    float3 col = lining > 0.02 ? sp * lining * 1.25 : cloth.rgb * vertexColor.rgb;

    float3 g = Gather(floor(f * uArea.zw / ArtPx));
    float on = cloth.a * g.x;
    col = lerp(col, Iris(uTime * 0.3 + g.z * 2.0) * 1.2, g.y);
    return float4(col * on, on) * vertexColor.a;
}

// Цвет газа нарисован в листе, плотность — в маске. Шум течёт сквозь тело назад и выедает края и
// просветы; чисто белые пиксели листа — звёзды: они плотные всегда и мерцают каждая по-своему
float4 GasPS(float4 vertexColor : COLOR0, float2 uv : TEXCOORD0) : COLOR0
{
    float4 m = tex2D(uMask, uv);
    float dens = uCloak.y > 0.5 ? m.b : m.g;
    float3 paint = tex2D(uImage0, uv).rgb;
    float2 q = floor(FramePoint(uv) * uArea.zw / ArtPx);

    float big = tex2D(uNoise, q / 58.0 + float2(uTime * 0.035, uTime * -0.020)).r;
    float fine = tex2D(uNoise, q / 24.0 + float2(uTime * -0.050, uTime * 0.030)).b;
    float flow = saturate((big - 0.2) * 1.3) * 0.6 + fine * 0.4;
    float thin = uCloak.y > 0.5 ? 1.36 : 1.5;         // без мешка он реже: сквозь него видно космос
    float alpha = saturate((dens * thin - flow * 0.95) * 2.0);
    alpha = saturate(floor(alpha * 4.0 + Bayer4(q) * 0.5) / 4.0);

    float wave = saturate(sin((q.x * 0.8 - q.y * 0.55) / 17.0 - uTime * 1.6 + big * 5.0));
    wave = wave * wave * wave * wave;
    float3 col = paint * (0.78 + floor(flow * 4.0 + 0.3) * 0.13);
    col += Iris(big * 1.6 + q.y * 0.006 - uTime * 0.08) * floor(wave * 3.0 + 0.4) * 0.08 * saturate(dens * 1.4 - 0.3);

    float star = step(0.98, min(paint.r, min(paint.g, paint.b)));
    float rate = 1.6 + frac((q.x * 7.0 + q.y * 13.0) / 5.0) * 2.5;
    float twinkle = 0.5 + 0.5 * sin(uTime * rate + q.x * 2.1 + q.y * 3.7);
    col = lerp(col * vertexColor.rgb, (0.60 + 0.40 * twinkle).xxx, star);
    alpha = max(alpha, star) * step(0.02, dens);

    float3 g = Gather(q);
    alpha *= g.x;
    col = lerp(col, Iris(uTime * 0.3 + g.z * 2.0) * 1.2, g.y);
    return float4(saturate(col) * alpha, alpha) * vertexColor.a;
}

// --- ArenaPass ---

// Складки лучами от горловины: -1..1
float Fold(float ang, float r)
{
    float w1 = tex2D(uNoise, float2(ang * 0.31 + 0.13, r / 640.0)).g - 0.5;
    float w2 = tex2D(uNoise, float2(ang * 0.7 + 0.61, r / 420.0 + 0.3)).r - 0.5;
    float a = ang * 21.0 + w1 * 3.2 + sin(uTime * 0.35) * 0.12;      // мешок чуть покачивается на ходу
    float f = sin(a) * 0.6 + sin(a * 2.3 + w2 * 4.0) * 0.32;
    float tight = saturate(1.0 - r / 150.0);                          // у шнура ткань собрана мелко
    return f * (1.0 - tight * 0.4) + sin(ang * 34.0 + w1 * 3.0) * tight * 0.8;
}

float4 ArenaPS(float4 vertexColor : COLOR0, float2 uv : TEXCOORD0) : COLOR0
{
    float2 world = uArea.xy + uv * uArea.zw;
    float2 ap = floor(world / ArtPx) * ArtPx + 1.0;
    float2 cell = floor((ap - uArena.xy) / TilePx);
    float inRect = step(0.0, cell.x) * step(0.0, cell.y) * step(cell.x, uCells.x - 1.0) * step(cell.y, uCells.y - 1.0);
    float outside = inRect > 0.5 ? MaskAt(cell).r : 1.0;
    if (uVeil > 0.5 && outside < 0.5)
        return 0.0;

    // Чёрная дыра тянет подкладку на себя: рисунок берём дальше от неё, чем он лежит
    float2 ray = ap - uStar.xy;
    float far = length(ray) + 0.01;
    float pull = clamp(uStarPull * abs(uStarPull) / (far + 60.0), -far * 0.8, 900.0);
    float spin = uStar.w * exp(-far / 420.0);
    float2 bent = float2(ray.x * cos(spin) - ray.y * sin(spin), ray.x * sin(spin) + ray.y * cos(spin)) * (1.0 + pull / far);
    float2 screen = ap;
    ap = abs(uStarPull) + abs(uStar.w) > 0.001 ? floor((uStar.xy + bent) / ArtPx) * ArtPx + 1.0 : ap;
    float fall = 1.0 / (1.0 + (far / max(uStar.z, 1.0)) * (far / max(uStar.z, 1.0)));

    float2 d = (ap - uArena.zw) / ArtPx;
    float r = length(d);
    float f = Fold(atan2(d.x, d.y), r);
    float bay = Bayer4(screen / ArtPx);
    float3 star = uStarLight.rgb * fall;

    if (outside > 0.5)
    {
        float v = clamp(0.44 + f * 0.42 - clamp((r - 260.0) / 900.0, 0.0, 0.18), 0.0, 0.999);
        float i = clamp(floor(v * 5.0 + (bay - 0.4) * 0.9), 0.0, 4.0);
        float3 c = i < 0.5 ? float3(0.039, 0.024, 0.133) : i < 1.5 ? float3(0.063, 0.039, 0.188)
            : i < 2.5 ? float3(0.090, 0.067, 0.275) : i < 3.5 ? float3(0.125, 0.106, 0.369) : float3(0.173, 0.165, 0.486);
        c += floor(star * (0.10 + 0.34 * saturate(f)) * 9.0 + bay * 0.9) / 9.0;
        return float4(saturate(c), 1.0) * vertexColor.a;
    }

    // Подкладка: космос, приглушённый складками (бой должен читаться), гребни складок ловят свет
    float lvl = floor(saturate(0.5 + f * 0.5) * 4.0 + bay * 0.7) / 4.0;
    float ridge = floor(saturate((f - 0.35) * 2.2) * 3.0 + bay * 0.8) / 3.0;
    float3 col = Space(ap, 0.72) * (0.24 + 0.30 * lvl) + float3(0.094, 0.075, 0.290) * ridge * 0.8;
    // сквозь завязанную горловину пробивается немного света
    col += floor(exp(-r / 70.0) * float3(0.30, 0.26, 0.55) * 8.0 + bay * 0.9) / 8.0;
    col *= 1.0 - uStarLight.w;
    // звезда светит на складки: гребни ловят свет, впадины остаются в тени
    col += floor(star * (0.12 + 0.30 * lvl + 0.26 * ridge) * 12.0 + bay * 0.9) / 12.0;
    return float4(saturate(col), 1.0) * vertexColor.a;
}

// --- RiftPass ---
// Маска: столбец на каждый арт-пиксель пути. RG — середина прорехи поперёк пути (арт-пиксели от края
// квада), B — полуширина в половинках арт-пикселя, A — жар: 1 у только что порванного

float4 RiftPS(float4 vertexColor : COLOR0, float2 uv : TEXCOORD0) : COLOR0
{
    float2 world = uArea.xy + uv * uArea.zw;
    float2 ap = floor(world / ArtPx) * ArtPx + 1.0;
    float2 q = floor((ap - uArea.xy) / ArtPx);
    float2 w = floor(ap / ArtPx);                       // узор края стоит в мире, а не едет за квадом
    float along = uRift.z > 0.5 ? q.y : q.x;
    float across = uRift.z > 0.5 ? q.x : q.y;
    float run = uRift.z > 0.5 ? w.y : w.x;
    float4 m = tex2D(uMask, float2((along + 0.5) / uRift.y, uRift.x));
    float wide = floor(m.b * 255.0 + 0.5) * 0.5;
    if (wide < 0.4)
        return float4(0.0, 0.0, 0.0, 0.0);
    float heat = m.a;
    float d = across - floor(m.r * 255.0 + 0.5) * 256.0 - floor(m.g * 255.0 + 0.5);
    float side = d < 0.0 ? 0.0 : 1.0;

    // Рваный край: крупные языки и мелкая бахрома, сверху и снизу свои
    float big = tex2D(uNoise, float2(run / 74.0 + side * 0.43, 0.17 + side * 0.31)).r;
    float small = Hash(float2(floor(run / 2.0), side * 17.0 + 3.0));
    float slow = tex2D(uNoise, float2(run / 190.0 + side * 0.11, 0.71)).r;
    float reach = wide * (0.40 + 0.70 * big + 0.55 * slow) + (small - 0.5) * min(wide, 5.0) * 0.7;
    float edge = reach - abs(d);
    float3 iris = Iris(run * 0.006 + uTime * 0.35 + side * 0.15);
    iris = lerp(iris, float3(0.31, 0.62, 0.98), step(1.5, abs(uRift.w)) * 0.75);
    float bay = Bayer4(w);

    if (edge < 0.0)
    {
        // Отогнутые лоскуты: бархат той же ткани, что и мешок. Редкие, каждый своего размера, по ветру назад
        float cell = run / 19.0 + side * 0.5;
        float h = Hash(float2(floor(cell), side * 5.0 + 11.0));
        float f = frac(cell) * uRift.w < 0.0 ? 1.0 - frac(cell) : frac(cell);
        float peak = 0.22 + 0.3 * h;
        float tooth = f < peak ? f / peak : saturate(1.0 - (f - peak) / (0.25 + 0.45 * h));
        float flap = floor(tooth * tooth * step(0.38, h) * (3.0 + h * 10.0) * saturate(wide / 8.0));
        if (-edge < flap)
        {
            float rim = step(flap - 1.0, -edge);
            float tone = saturate(1.0 + edge / max(flap, 1.0) * 0.8 + (bay - 0.5) * 0.4);
            float3 velvet = tone > 0.66 ? float3(0.28, 0.27, 0.72) : tone > 0.33 ? float3(0.17, 0.165, 0.486) : float3(0.09, 0.067, 0.275);
            return float4(lerp(velvet, lerp(float3(0.42, 0.40, 0.92), float3(1.0, 1.0, 1.0), heat), rim), 1.0) * vertexColor.a;
        }
        // Зарево вокруг
        float glow = saturate(1.0 + (edge + flap) / (2.5 + 5.0 * heat)) * (0.22 + 0.5 * heat);
        glow = floor(glow * 5.0 + bay * 0.9) / 5.0;
        return float4(iris * glow, glow * 0.35) * vertexColor.a;
    }
    if (edge < 1.0)
        return float4(lerp(iris * 1.25, float3(1.0, 1.0, 1.0), 0.35 + 0.65 * heat), 1.0) * vertexColor.a;

    // Светлее всего в прорехе — сам бегущий: космос внутри придавлен
    float3 col = Space(ap, 1.2);
    col = col / (1.0 + 0.40 * max(col.r, max(col.g, col.b)));
    // Внутри несётся свет: длинные полосы назад по ходу
    float lane = tex2D(uNoise, float2(run / 210.0 + uTime * 0.9, floor(d / 2.0) / 19.0)).b;
    float rush = floor(saturate((lane - 0.52) * 4.5) * 3.0 + bay * 0.7) / 3.0;
    col += iris * rush * (0.20 + 0.75 * heat);
    // Верхний край бросает тень внутрь — видна глубина; у самого края отсвет
    col *= side < 0.5 ? 0.45 + 0.55 * saturate(edge / 7.0) : 1.0;
    col += iris * saturate(1.0 - edge / (2.5 + 3.0 * heat)) * 0.7;
    // Только что порванное раскалено: белая жила посередине, вокруг неё — перелив
    float core = wide * saturate(heat * 1.5 - 0.45) * (0.45 + 0.5 * big);
    float vein = core < 0.5 ? 99.0 : abs(d) - core;
    col = vein < 0.0 ? float3(1.0, 1.0, 1.0) : vein < 2.0 ? lerp(iris, float3(1.0, 1.0, 1.0), 0.45) : col + iris * heat * heat * saturate(1.0 - vein / 9.0) * 0.6;
    return float4(saturate(col), 1.0) * vertexColor.a;
}

// --- GalaxyPass ---

static const float2 GalaxyTilt = float2(0.940, -0.342);     // наклон диска: cos и sin (как в VoidWandererRelic.OnDisk)
static const float GalaxyFlat = 0.38;                       // сплюснут: видим почти с ребра

float4 GalaxyPS(float4 vertexColor : COLOR0, float2 uv : TEXCOORD0) : COLOR0
{
    float2 q = floor(uv * uArea.zw / ArtPx) + 0.5 - uArea.zw * 0.5 / ArtPx;
    float2 d = float2(q.x * GalaxyTilt.x + q.y * GalaxyTilt.y, (q.y * GalaxyTilt.x - q.x * GalaxyTilt.y) / GalaxyFlat);
    float r = length(d) + 0.01;
    float reach = uArea.z * 0.5 / ArtPx;
    float ang = atan2(d.y, d.x);
    float spin = ang * 2.0 - log(r + 3.0) * 4.6 + uTime * 0.55;
    float arm = 0.5 + 0.5 * cos(spin);
    // Рукава рвёт облаками, которые крутятся вместе с диском
    float turn = uTime * 0.275;
    float2 own = float2(d.x * cos(turn) - d.y * sin(turn), d.x * sin(turn) + d.y * cos(turn));
    float cloud = tex2D(uNoise, own / 46.0 + uSeed).r;
    float fade = saturate(1.0 - r / reach);
    float dens = (arm * arm * 1.15 + 0.12) * (0.35 + 1.1 * cloud) * fade * 1.7 + exp(-r / 5.0) * 0.7;

    float ring = saturate(1.0 - abs(r - uPulse.z) / 3.5) * uPulse.w * saturate(fade * 3.0);
    dens = saturate(dens + ring * 0.55);
    float lvl = floor(dens * 5.0 + 0.25) / 5.0;

    float3 iris = Iris(0.62 - r * 0.021 + cloud * 0.35 - uTime * 0.03);
    float3 col = lerp(iris * 0.75, iris + 0.35, saturate(lvl * 1.4 - 0.5)) + ring * 0.35;
    float2 grain = floor(own / 1.6);
    float h = Hash(grain + 3.1);
    float speck = step(0.955, h) * step(0.2, lvl) * (0.45 + 0.55 * sin(uTime * (1.0 + h * 40.0 % 3.0) + h * 90.0));
    col = lerp(col, float3(0.95, 0.97, 1.0), saturate(speck));
    float alpha = lvl * 0.8;
    return float4(saturate(col) * alpha, alpha) * vertexColor.a;
}

technique Technique1
{
    pass SpacePass
    {
        PixelShader = compile ps_3_0 SpacePS();
    }
    pass CoverPass
    {
        PixelShader = compile ps_3_0 CoverPS();
    }
    pass FunnelPass
    {
        PixelShader = compile ps_3_0 FunnelPS();
    }
    pass CloakPass
    {
        PixelShader = compile ps_3_0 CloakPS();
    }
    pass GasPass
    {
        PixelShader = compile ps_3_0 GasPS();
    }
    pass ArenaPass
    {
        PixelShader = compile ps_3_0 ArenaPS();
    }
    pass RiftPass
    {
        PixelShader = compile ps_3_0 RiftPS();
    }
    pass GalaxyPass
    {
        PixelShader = compile ps_3_0 GalaxyPS();
    }
}
