// fxc: /Op
// Рулетка Перчатки азарта (GloveRouletteDraw.cs). Колесо целиком считается здесь, текстуры нет: поэтому
// при любом повороте лопатки и обода остаются ровными, а свет стоит на месте — блики лежат на золоте
// неподвижно, под ними крутятся сектора. Сетка — арт-пиксель (2 px), тон берётся ступенью из палитры.
// Снаружи внутрь: гирлянда ламп, губа, дорожка шарика, чаша с ромбами, сектора с цифрами, лунки, золотой
// конус, дыра — в ней стоит сам игрок.
// WheelPass — колесо или один его осколок (uOnly): линии разлома у них общие, поэтому трещины на целом колесе
// проходят ровно там, где оно потом разваливается. HaloPass — всё, что светит из-за колеса.
// Рисовать в SpriteSortMode.Immediate + AlphaBlend (premultiplied), пасс — вручную.

sampler uImage0 : register(s0);   // белый квад
sampler uPalette : register(s1);  // 8 ступеней × материал (точечно)

float uSize;       // сторона квада, px
float uScale;      // размер колеса 0..1
float uRot;        // поворот ротора
float uBet;        // сектор под курсором или ставка; -1 — нет
float uHeat;       // 0..1 — лунки показывают цену расстояния до ставки
float uPop;        // 0..1+ — сектор ставки выдвинут наружу
float uResult;     // выпавший сектор; от него расходится волна исхода
float uMood;       // +1 — выигрыш (золото), -1 — проигрыш (багрянец), 0 — пусто
float uSweep;      // сколько прошла волна, в секторах
float uReach;      // где она останавливается: чем удачнее ставка, тем дальше
float uPulse;      // 0..1 — вспышка выпавшего сектора
float4 uBall;      // угол, радиус (арт-px), длина хвоста со знаком (рад), сила хвоста
float3 uBuild;     // сборка: конус 0..1+, раздача (в секторах, 0..DEAL_END), обод 0..1 (смыкается сверху вниз)
float4 uLamp;      // фаза бега, сила бега, общая вспышка, свет от шарика
float uSheen;      // где сейчас полоса блика, арт-px от центра; далеко за колесом — нет
float uBurnt;      // выгоревшие сектора, бит на сектор
float uTake;       // 0..1 — середина светится: тузов можно сбросить
float uCrack;      // 0..1 — трещины от выпавшего сектора
float uOnly;       // номер осколка 0..23 или -1 — всё колесо
float4 uShard;     // осколок: центр в колесе (арт-px), cos, sin поворота

// HaloPass
float3 uGlow;      // цвет света
float4 uRays;      // сила, длина (арт-px), поворот, полуширина веера от выпавшего сектора (рад)
float uFan;        // мировой угол выпавшего сектора
float3 uRing;      // ударное кольцо: радиус, ширина (арт-px), сила
float3 uDial;      // засечки времени: доля горящих, сила, угол стрелки

static const float PI = 3.14159265;
static const float SECTOR = 0.52359878;
static const float LIGHT = -2.3;      // свет сверху слева

static const float R_OUT = 111.6;
static const float R_LAMP = 107.6;
static const float R_LIP = 104.0;
static const float R_TRACK = 100.0;
static const float R_BOWL = 92.0;
static const float R_RING = 80.0;
static const float R_NUM = 77.0;
static const float R_POCKET = 60.0;
static const float R_CONE = 45.0;
static const float R_HUB = 31.0;
static const float R_HOLE = 27.0;

static const float LAMPS = 48.0;
static const float DEAL_SPAN = 5.0;   // сколько секторов едут одновременно
static const float DEAL_SHIFT = 46.0;

static const float GOLD = 0.0;
static const float WOOD = 1.0;
static const float RUBY = 2.0;
static const float EBON = 3.0;
static const float IVORY = 4.0;
static const float LAMP = 5.0;
static const float MATERIALS = 6.0;

float Wrap(float a) { return a - 2.0 * PI * floor((a + PI) / (2.0 * PI)); }
float Hash(float n) { return frac(sin(n * 12.9898) * 43758.547); }

// Ломаная линия: прямые отрезки между случайными узлами, -0.5..0.5
float Jag(float x, float seed)
{
    float i = floor(x);
    return lerp(Hash(i + seed), Hash(i + 1.0 + seed), x - i) - 0.5;
}

float4 WheelPS(float2 uv : TEXCOORD0, float4 vertexColor : COLOR0) : COLOR0
{
    float2 p = floor(uv * uSize * 0.5) + 0.5 - uSize * 0.25;
    // Осколок крутится, а сетка пикселей стоит: поворачивается точка, а не квад
    if (uOnly > -0.5)
        p = float2(p.x * uShard.z + p.y * uShard.w, p.y * uShard.z - p.x * uShard.w) + uShard.xy;
    p /= max(uScale, 0.01);
    float r = length(p);
    clip(R_OUT - r);
    clip(r - R_HOLE * min(uBuild.x, 1.0));

    float a = atan2(p.y, p.x);
    float facing = cos(a - LIGHT);                    // +1 — сторона к свету
    float metal = pow(abs(facing), 6.0);              // блик точёного металла, двумя клиньями
    float metal2 = pow(abs(cos(a - LIGHT + 0.9)), 14.0);

    float ra = a - uRot + PI / 2.0 + SECTOR * 0.5;    // сектор 0 — сверху
    ra = ra - 2.0 * PI * floor(ra / (2.0 * PI));
    float sector = min(floor(ra / SECTOR), 11.0);
    float within = frac(ra / SECTOR);
    float side = fmod(sector, 2.0) < 0.5 ? RUBY : EBON;

    float betAway = abs(sector - uBet);
    betAway = min(betAway, 12.0 - betAway);
    float hasBet = step(-0.5, uBet);
    float isBet = hasBet * step(betAway, 0.5);
    float resultAway = abs(Wrap(ra - (uResult + 0.5) * SECTOR)) / SECTOR;
    float burnt = step(0.5, frac(floor(uBurnt / exp2(sector) + 0.001) * 0.5));
    float swept = step(resultAway, min(uSweep, uReach));
    float isResult = step(resultAway, 0.5);

    // ---------- разлом ----------
    float border = floor(ra / SECTOR + 0.5);
    float seed = fmod(border, 12.0) * 7.0;
    float cut = ra - border * SECTOR + Jag(r / 9.0, seed + 3.0) * 0.20 + Jag(r / 3.5, seed + 61.0) * 0.05;
    float piece = cut >= 0.0 ? border : border - 1.0;
    piece = fmod(piece + 12.0, 12.0);
    float split = 79.0 + Jag(within * 4.0, sector * 5.0 + 17.0) * 11.0 * min(1.0, 6.0 * min(within, 1.0 - within));
    float crack = min(abs(cut) * r, abs(r - split));
    if (uOnly > -0.5)
        clip(abs(piece + 12.0 * step(split, r) - uOnly) < 0.5 ? 1.0 : -1.0);
    // Тонкие ответвления внутри секторов — только на целом колесе
    float hair = abs(within - 0.5 + Jag(r / 6.0, sector * 5.0 + 190.0) * 0.6) * SECTOR * r;
    hair = Hash(sector + 33.0) > 0.35 && uOnly < -0.5 ? hair : 9.0;

    // ---------- раздача секторов ----------
    // Сектора по одному выезжают из-под конуса, как карты из руки; выбранный приподнят наружу
    float x = saturate((uBuild.y - sector) / DEAL_SPAN) - 1.0;
    float dealt = 1.0 + 2.5 * x * x * x + 1.5 * x * x;
    float sr = r + (1.0 - dealt) * DEAL_SHIFT - 2.6 * uPop * isBet;
    float edge = min(within, 1.0 - within) * SECTOR * r;   // px до лопатки

    float hubR = r / max(uBuild.x, 0.05);
    float rimAt = abs(Wrap(a + PI * 0.5)) / PI;            // 0 — верх, 1 — низ
    float rimShown = step(rimAt, uBuild.z);

    float m = GOLD;
    float l = 0.0;
    float t;

    if (r >= R_CONE && sr >= R_CONE && sr < R_NUM)
    {
        if (sr >= R_POCKET)
        {
            // Табличка с цифрой: эмаль с филёнкой
            m = side;
            t = (sr - R_POCKET) / (R_NUM - R_POCKET);
            l = 0.40 + 0.10 * facing + 0.22 * metal + 0.28 * metal2 + 0.10 * step(0.88, t) - 0.10 * step(t, 0.1);
            float inset = min(edge, min(sr - R_POCKET, R_NUM - sr));
            float frame = step(2.6, inset) * step(inset, 3.7);
            l += 0.16 * frame + 0.16 * isBet;
            if (frame * isBet > 0.5)
            {
                m = GOLD;
                l = 0.88;
            }
        }
        else
        {
            // Лунка: глубокая, стенка у света в тени. Дно говорит, чего стоит расстояние до ставки
            m = side;
            t = (sr - R_CONE) / (R_POCKET - R_CONE);
            float bowl = 0.14 * facing * (t * 2.0 - 1.0);
            l = 0.10 + 0.30 * (1.0 - t) - bowl + 0.10 * metal;
            if (hasBet * uHeat > 0.5)
            {
                float worth = betAway < 0.5 ? 1.0 : betAway < 1.5 ? 0.62 : betAway < 2.5 ? 0.38 : 0.2;
                m = betAway < 3.5 ? GOLD : betAway < 4.5 ? EBON : RUBY;
                l = betAway < 3.5 ? 0.10 + 0.16 * worth + 0.5 * worth * (1.0 - t * 0.6) - bowl + 0.1 * metal
                    : betAway < 4.5 ? 0.08 + 0.14 * (1.0 - t) : 0.04 + 0.16 * (1.0 - t);
            }
        }

        // Выгоревший сектор: уголь, по жилам тлеет жар, лунка закрыта ровной заслонкой
        if (burnt > 0.5)
        {
            float vein = abs(within - 0.5 + Jag(r / 5.0, sector * 7.0 + 90.0) * 0.9) * SECTOR * r;
            float glowing = 0.5 + 0.5 * sin(uLamp.x * 0.5 + sector * 2.4 + r * 0.25);
            m = vein < 0.75 ? RUBY : EBON;
            l = vein < 0.75 ? 0.30 + 0.42 * glowing : 0.05 + 0.12 * Hash(floor(ra * 22.0) + floor(r / 2.5) * 57.0);
            if (sr < R_POCKET && vein >= 0.75)
                l = 0.16 + 0.10 * facing + 0.12 * step(abs(sr - 52.0), 1.0);
        }

        // Лопатки между секторами и тень от них в лунках
        if (edge < 1.15)
        {
            m = GOLD;
            l = 0.42 + 0.15 * facing + 0.3 * metal + 0.25 * step(edge, 0.55);
        }
        else if (sr < R_POCKET && edge < 1.9)
        {
            l = 0.02;
        }
        if (abs(sr - R_POCKET) < 0.9) { m = GOLD; l = 0.42 - 0.25 * facing + 0.45 * metal; }
        // Пока едет — край карты
        if (dealt < 0.98 && R_NUM - sr < 1.6) { m = IVORY; l = 0.8; }

        // Волна исхода от выпавшего сектора: золото заливает эмаль или всё чернеет в багрянец
        if (swept > 0.5 && uMood != 0.0 && (burnt < 0.5 || uMood < 0.0))
        {
            float front = saturate(1.0 - (uSweep - resultAway) * 0.8);
            if (uMood > 0.0)
            {
                l = m == GOLD ? l + 0.12 : l * 0.75 + 0.28;
                m = GOLD;
                l += 0.35 * front;
            }
            else
            {
                l = m == GOLD ? l * 0.7 : l * 0.55 + 0.06;
                m = RUBY;
                l += 0.45 * front;
            }
        }
        l += 0.40 * uPulse * isResult;
    }
    else if (r < R_CONE)
    {
        clip(uBuild.x - 0.05);
        clip(R_CONE - hubR);
        clip(hubR - R_HOLE);
        if (hubR >= R_HUB)
        {
            // Конус: рифлёное золото и по рубину напротив каждого сектора; к выбранному тянется свет
            t = (hubR - R_HUB) / (R_CONE - R_HUB);
            float flute = cos(ra * 24.0);
            l = 0.30 + 0.22 * facing + 0.10 * flute * t + 0.42 * metal + 0.25 * metal2 - 0.12 * t;
            l += isBet * uPop * (0.16 + 0.22 * t) + uTake * 0.30;
            l = abs(hubR - (R_CONE - 2.0)) < 0.7 ? 0.75 + 0.2 * facing : l;
            float2 g = float2((within - 0.5) * SECTOR * hubR, hubR - 37.0);
            float gem = length(g);
            if (gem < 3.7)
            {
                m = RUBY;
                float lit = g.x * sin(LIGHT - a) + g.y * facing;     // выпуклость к свету
                l = gem > 2.7 ? 0.05 : lit > 1.2 ? 0.95 : lit > -0.6 ? 0.62 : 0.4;
                l = gem < 2.7 ? l + 0.35 * uPulse * isResult + 0.3 * isBet * uPop + 0.3 * uTake : l;
            }
        }
        else
        {
            t = (hubR - R_HOLE) / (R_HUB - R_HOLE);
            l = 0.45 - 0.35 * facing * (t * 2.0 - 1.0) + 0.4 * metal;
        }
        if (abs(hubR - R_CONE) < 0.9) l = 0.12;
        if (abs(hubR - R_HUB) < 0.6 || hubR < R_HOLE + 1.0) l = 0.05;
    }
    else if (r >= R_NUM)
    {
        clip(rimShown - 0.5);
        if (r >= R_LIP)
        {
            // Гирлянда: патроны в чёрной эмали, снаружи золотой кант
            float k = floor(a / (2.0 * PI / LAMPS) + 0.5);
            float ka = k * 2.0 * PI / LAMPS;
            float2 d = float2((a - ka) * R_LAMP, r - R_LAMP);
            float bulb = length(d);
            float order = fmod(k + LAMPS, LAMPS);
            float chase = pow(1.0 - frac((order - uLamp.x) / 8.0), 3.0) * uLamp.y;
            float near = saturate(1.0 - abs(Wrap(ka - uBall.x)) * 2.6) * uLamp.w;
            float blink = step(0.5, frac((order + floor(uLamp.x)) * 0.5));
            float lampAway = abs(Wrap(ka - uRot + PI / 2.0 - uResult * SECTOR)) / SECTOR;
            float lampSwept = step(lampAway, min(uSweep, uReach + 0.5)) * step(0.5, abs(uMood));
            float level = max(max(chase, near), 0.10);
            // Пустая ставка: лампы гаснут одна за другой в обе стороны от выпавшей лунки
            level *= uMood == 0.0 && lampAway < uSweep ? 0.0 : 1.0;
            level = lampSwept > 0.5 ? (uMood > 0.0 ? max(level, 0.45 + 0.55 * blink) : 0.0) : level;
            level = max(level, uLamp.z);

            m = EBON;
            l = 0.10 + 0.16 * facing * ((r - R_LIP) / (R_OUT - R_LIP) * 2.0 - 1.0) + 0.12 * metal;
            if (bulb < 4.4 && level > 0.4) { m = LAMP; l = 0.12 + 0.34 * level; }
            if (bulb < 2.7) { m = LAMP; l = 0.14 + 0.66 * level; }
            if (bulb < 2.7 && uMood < 0.0 && lampSwept > 0.5) { m = RUBY; l = 0.2; }
            if (bulb < 1.3 || bulb < 2.7 && d.x * sin(ka) - d.y * 0.4 > 1.4) l += 0.2 * step(0.25, level);
            if (r > R_OUT - 1.5) { m = GOLD; l = 0.46 + 0.22 * facing + 0.4 * metal; }
            if (r > R_OUT - 0.7) { m = GOLD; l = 0.06; }
        }
        else if (r >= R_TRACK)
        {
            t = (r - R_TRACK) / (R_LIP - R_TRACK);
            float bulge = sin(saturate(t) * PI);
            l = 0.18 + 0.42 * bulge + 0.25 * facing * (t * 2.0 - 1.0) + 0.35 * metal * bulge;
            l = r > R_LIP - 0.9 ? 0.06 : l;
        }
        else if (r >= R_BOWL)
        {
            m = WOOD;
            t = (r - R_BOWL) / (R_TRACK - R_BOWL);
            l = 0.20 + 0.30 * (1.0 - t) - 0.22 * facing * t + 0.12 * metal + 0.35 * metal2 * step(abs(t - 0.35), 0.2);
        }
        else if (r >= R_RING)
        {
            m = WOOD;
            float grain = sin(r * 2.1 + sin(a * 3.0) * 2.0 + sin(a * 11.0) * 0.6);
            l = 0.42 - 0.20 * facing + 0.07 * step(0.55, grain) + 0.30 * metal + 0.25 * metal2;

            // Ромбы-отбойники: две грани, свет выбирает верхнюю
            float dk = floor(a / (PI / 4.0) + 0.5);
            float da = a - dk * PI / 4.0;
            float2 dd = float2(da * 86.0, r - 86.0);
            float even = step(abs(frac(dk * 0.5)), 0.25);
            float2 half2 = lerp(float2(3.2, 4.6), float2(6.2, 3.2), even);
            float diamond = abs(dd.x) / half2.x + abs(dd.y) / half2.y;
            if (diamond < 1.35)
            {
                m = GOLD;
                l = diamond < 1.0 ? (dd.x * sin(LIGHT - a) + dd.y * cos(a - LIGHT) > 0.0 ? 0.92 : 0.5) : 0.02;
                // Исход: ромбы вспыхивают через один
                l = diamond < 1.0 ? l + 0.5 * uPulse * max(uMood, 0.0) * even : l;
            }
        }
        else
        {
            t = (r - R_NUM) / (R_RING - R_NUM);
            l = 0.35 + 0.25 * facing * (1.0 - 2.0 * t) + 0.5 * metal;
        }
        if (abs(r - R_BOWL) < 0.55) { m = GOLD; l = 0.5 - 0.2 * facing + 0.4 * metal; }
        if (abs(r - R_TRACK) < 0.5 || abs(r - R_RING) < 0.5 || abs(r - R_NUM) < 0.5) { m = GOLD; l = 0.08; }

        // Обод смыкается двумя раскалёнными концами
        float weld = (uBuild.z - rimAt) * PI * r;          // арт-px до раскалённого края
        if (uBuild.z < 0.999 && weld < 9.0) { m = LAMP; l = weld < 1.6 ? 0.95 : weld < 4.0 ? 0.7 : 0.5; }
        else if (uBuild.z < 0.999 && weld < 22.0) l += 0.18;
    }
    else
    {
        // Щель под выдвинутым сектором; пока сектора не розданы, здесь ничего нет
        clip(sr < R_CONE && dealt > 0.9 ? 1.0 : -1.0);
        m = EBON;
        l = 0.02;
    }

    // Полоса блика проходит по лаку сверху слева
    float sheen = dot(p, float2(0.743, 0.669)) - uSheen;
    l += sheen > 0.0 && sheen < 9.0 && m != LAMP ? 0.10 : sheen > 12.0 && sheen < 15.0 && m != LAMP ? 0.08 : 0.0;

    // Хвост шарика: слоновая кость тянется за ним по дорожке и сужается
    float behind = Wrap(uBall.x - a) * (uBall.z < 0.0 ? -1.0 : 1.0);
    float tail = behind / max(abs(uBall.z), 0.001);
    if (uBall.w > 0.0 && tail > 0.0 && tail < 1.0)
    {
        float width = 2.6 * (1.0 - tail);
        float glow = (1.0 - tail) * uBall.w;
        if (abs(r - uBall.y) < width && glow > 0.12)
        {
            m = glow > 0.5 ? IVORY : LAMP;
            l = glow > 0.5 ? 0.25 + glow * 0.75 : 0.35 + glow;
        }
    }

    // Трещины бегут от выпавшего сектора: чёрная щель, по краям жар
    if (uCrack > 0.0)
    {
        float reached = uCrack * 8.0 - resultAway - abs(r - 52.0) / 26.0;
        float line2 = min(crack, reached > 1.5 ? hair + 0.25 : 9.0);
        if (reached > 0.0 && line2 < 1.9)
        {
            m = RUBY;
            l = line2 < 0.7 ? 0.0 : saturate(1.0 - reached * 0.25) * 0.5 + 0.42;
        }
    }
    if (uOnly > -0.5)
    {
        l = crack < 1.0 ? 0.0 : l;
        m = crack < 1.0 ? RUBY : m;
    }

    float step8 = (clamp(floor(l * 8.0), 0.0, 7.0) + 0.5) / 8.0;
    float3 col = tex2Dlod(uPalette, float4(step8, (m + 0.5) / MATERIALS, 0.0, 0.0)).rgb;
    return float4(col, 1.0) * vertexColor.a;
}

// Ступень яркости вместо плавного перехода
float Steps(float v, float n) { return floor(saturate(v) * n + 0.5) / n; }

float4 HaloPS(float2 uv : TEXCOORD0, float4 vertexColor : COLOR0) : COLOR0
{
    float2 p = floor(uv * uSize * 0.5) + 0.5 - uSize * 0.25;
    float r = length(p);
    float a = atan2(p.y, p.x);
    float rim = R_OUT * uScale;
    float3 col = 0.0;

    // Ударное кольцо идёт и по колесу, и мимо него
    float q = (uRing.x - r) / max(uRing.y, 0.5);
    if (q > 0.0 && q < 1.0)
        col += uGlow * uRing.z * (q < 0.22 ? 1.0 : q < 0.5 ? 0.45 : 0.16);

    float shade = 0.0;
    if (r > rim - 3.0)
    {
        float out01 = (r - rim) / max(uRays.y, 1.0);

        // Два веера лучей крутятся навстречу; длина у каждого луча своя, к концу он сходится в остриё
        float turn = (a + uRays.z) / (2.0 * PI) * 16.0;
        float len = 0.55 + 0.45 * Hash(floor(turn) + 16.0 * step(floor(turn), -0.5) + 5.0);
        float left = saturate(1.0 - out01 / len);
        float ray = step(abs(frac(turn) - 0.5), 0.34 * left) * (0.35 + 0.65 * Steps(left, 3.0));
        float turn2 = (a - uRays.z * 0.6) / (2.0 * PI) * 22.0;
        float left2 = saturate(1.0 - out01 / 0.62);
        float ray2 = step(abs(frac(turn2) - 0.5), 0.24 * left2) * (0.35 + 0.65 * Steps(left2, 2.0));
        float fan = step(abs(Wrap(a - uFan)), uRays.w);
        col += uGlow * uRays.x * fan * (ray * 0.55 + ray2 * 0.35);

        // Свет ободка: две ступени
        float close = r - rim;
        col += uGlow * uRays.x * fan * (close < 3.0 ? 0.4 : close < 8.0 ? 0.18 : 0.0);

        // Циферблат: 60 засечек, каждая пятая длиннее
        float tick = floor(a / (PI / 30.0) + 0.5);
        float ta = (a - tick * PI / 30.0) * r;
        float order = fmod(tick + 15.0 + 60.0, 60.0);
        float major = step(fmod(order, 5.0), 0.5);
        float inner = 117.0 * uScale;
        float on = step(order, uDial.x * 60.0 - 0.5);
        if (abs(ta) < (major > 0.5 ? 1.05 : 0.55) && r > inner && r < inner + (major > 0.5 ? 6.0 : 3.0))
            col += lerp(float3(0.20, 0.07, 0.10), float3(0.95, 0.62, 0.42), on) * uDial.y * (major > 0.5 ? 0.9 : 0.55);

        // Стрелка у выбранного сектора: треугольник остриём к колесу
        float2 h = float2(Wrap(a - uDial.z) * r, r - 114.0);
        if (uDial.y > 0.0 && uPop > 0.0 && h.y > 0.0 && h.y < 9.0 && abs(h.x) < h.y * 0.62 + 0.5)
        {
            float rimEdge = min(9.0 - h.y, h.y * 0.62 + 0.5 - abs(h.x));
            shade = 1.0;
            col = rimEdge < 1.0 ? float3(0.16, 0.03, 0.05) : h.x < 0.0 ? float3(1.0, 0.83, 0.36) : float3(0.77, 0.47, 0.12);
        }
    }

    // Тень под колесом отрывает его от мира
    float drop = length(p - float2(2.0, 3.5));
    float cover = r < rim - 1.0 ? 0.0 : drop < rim ? 0.55 : drop < rim + 4.0 ? 0.25 : 0.0;
    shade = max(shade, cover * uDial.y);
    return float4(col, shade) * vertexColor.a;
}

technique Technique1
{
    pass WheelPass
    {
        PixelShader = compile ps_3_0 WheelPS();
    }
    pass HaloPass
    {
        PixelShader = compile ps_3_0 HaloPS();
    }
}
