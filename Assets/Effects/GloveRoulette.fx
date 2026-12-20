// fxc: /Op
// Рулетка Перчатки азарта (GloveRouletteDraw.cs). Колесо целиком считается здесь, текстуры нет: поэтому
// при любом повороте лопатки и обода остаются ровными, а свет стоит на месте — блики лежат на золоте
// неподвижно, под ними крутятся сектора. Сетка — арт-пиксель (2 px), тон берётся ступенью из палитры.
// Снаружи внутрь: губа, дорожка шарика, чаша с ромбами, сектора с цифрами, лунки, золотой конус, дыра —
// в ней стоит сам игрок.
// Рисовать в SpriteSortMode.Immediate + AlphaBlend (premultiplied), пасс — вручную.
// Прототип той же картинки на Python — ~/.cache/soa-art/glove/wheel_proto.py (вне репозитория).

sampler uImage0 : register(s0);   // белый квад
sampler uPalette : register(s1);  // 8 ступеней × материал (точечно)

float uSize;       // сторона квада, px
float uScale;      // раскрытие колеса 0..1+ (чуть проскакивает)
float uRot;        // поворот ротора
float uBet;        // сектор под курсором или ставка; -1 — нет
float uHeat;       // 0..1 — лунки показывают цену расстояния до ставки
float uLift;       // 0..1 — табличка ставки подсвечена
float uResult;     // выпавший сектор; от него расходится волна исхода
float uMood;       // +1 — выигрыш (золото), -1 — проигрыш (багрянец), 0 — пусто
float uSweep;      // сколько прошла волна, в секторах
float uReach;      // где она останавливается: чем удачнее ставка, тем дальше
float uPulse;      // 0..1 — вспышка выпавшего сектора
float4 uBall;      // угол, радиус (арт-px), длина хвоста со знаком (рад), сила хвоста

static const float PI = 3.14159265;
static const float SECTOR = 0.52359878;
static const float LIGHT = -2.3;      // свет сверху слева

static const float R_LIP = 104.0;
static const float R_TRACK = 100.0;
static const float R_BOWL = 92.0;
static const float R_RING = 80.0;
static const float R_NUM = 77.0;
static const float R_POCKET = 60.0;
static const float R_CONE = 45.0;
static const float R_HUB = 31.0;
static const float R_HOLE = 27.0;

static const float GOLD = 0.0;
static const float WOOD = 1.0;
static const float RUBY = 2.0;
static const float EBON = 3.0;
static const float IVORY = 4.0;
static const float MATERIALS = 5.0;

float Wrap(float a) { return a - 2.0 * PI * floor((a + PI) / (2.0 * PI)); }

float4 WheelPS(float2 uv : TEXCOORD0, float4 vertexColor : COLOR0) : COLOR0
{
    float2 p = (floor(uv * uSize * 0.5) + 0.5 - uSize * 0.25) / max(uScale, 0.01);
    float r = length(p);
    clip(R_LIP + 0.2 - r);
    clip(r - R_HOLE);

    float a = atan2(p.y, p.x);
    float facing = cos(a - LIGHT);                    // +1 — сторона к свету
    float metal = pow(abs(facing), 6.0);              // блик точёного металла, двумя клиньями
    float metal2 = pow(abs(cos(a - LIGHT + 0.9)), 14.0);

    float ra = a - uRot + PI / 2.0 + SECTOR * 0.5;    // сектор 0 — сверху
    ra = ra - 2.0 * PI * floor(ra / (2.0 * PI));
    float sector = min(floor(ra / SECTOR), 11.0);
    float within = frac(ra / SECTOR);
    float edge = min(within, 1.0 - within) * SECTOR * r;   // px до лопатки
    float side = fmod(sector, 2.0) < 0.5 ? RUBY : EBON;

    float betAway = abs(sector - uBet);
    betAway = min(betAway, 12.0 - betAway);
    float hasBet = step(-0.5, uBet);
    float resultAway = abs(Wrap(ra - (uResult + 0.5) * SECTOR)) / SECTOR;
    float swept = step(resultAway, min(uSweep, uReach));
    float isResult = step(resultAway, 0.5);

    float m = GOLD;
    float l = 0.0;
    float t;

    if (r >= R_TRACK)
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
        float k = floor(a / (PI / 4.0) + 0.5);
        float da = a - k * PI / 4.0;
        float2 d = float2(da * 86.0, r - 86.0);
        float even = step(abs(frac(k * 0.5)), 0.25);
        float2 half2 = lerp(float2(3.2, 4.6), float2(6.2, 3.2), even);
        float diamond = abs(d.x) / half2.x + abs(d.y) / half2.y;
        if (diamond < 1.35)
        {
            m = GOLD;
            l = diamond < 1.0 ? (d.x * sin(LIGHT - a) + d.y * cos(a - LIGHT) > 0.0 ? 0.92 : 0.5) : 0.02;
            // Исход: ромбы вспыхивают через один
            l = diamond < 1.0 ? l + 0.5 * uPulse * max(uMood, 0.0) * even : l;
        }
    }
    else if (r >= R_NUM)
    {
        t = (r - R_NUM) / (R_RING - R_NUM);
        l = 0.35 + 0.25 * facing * (1.0 - 2.0 * t) + 0.5 * metal;
    }
    else if (r >= R_POCKET)
    {
        // Табличка с цифрой: эмаль с филёнкой
        m = side;
        t = (r - R_POCKET) / (R_NUM - R_POCKET);
        l = 0.40 + 0.10 * facing + 0.22 * metal + 0.28 * metal2 + 0.10 * step(0.88, t) - 0.10 * step(t, 0.1);
        float inset = min(edge, min(r - R_POCKET, R_NUM - r));
        float frame = step(2.6, inset) * step(inset, 3.7);
        float lifted = hasBet * step(betAway, 0.5) * uLift;
        l += 0.16 * frame + 0.14 * lifted;
        if (frame * lifted > 0.5)
        {
            m = GOLD;
            l = 0.82;
        }
    }
    else if (r >= R_CONE)
    {
        // Лунка: глубокая, стенка у света в тени. Дно говорит, чего стоит расстояние до ставки
        m = side;
        t = (r - R_CONE) / (R_POCKET - R_CONE);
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
    else if (r >= R_HUB)
    {
        // Конус: рифлёное золото и по рубину напротив каждого сектора
        t = (r - R_HUB) / (R_CONE - R_HUB);
        float flute = cos(ra * 24.0);
        l = 0.30 + 0.22 * facing + 0.10 * flute * t + 0.42 * metal + 0.25 * metal2 - 0.12 * t;
        l = abs(r - (R_CONE - 2.0)) < 0.7 ? 0.75 + 0.2 * facing : l;
        float2 g = float2((within - 0.5) * SECTOR * r, r - 37.0);
        float gem = length(g);
        if (gem < 3.7)
        {
            m = RUBY;
            float lit = g.x * sin(LIGHT - a) + g.y * facing;     // выпуклость к свету
            l = gem > 2.7 ? 0.05 : lit > 1.2 ? 0.95 : lit > -0.6 ? 0.62 : 0.4;
            l = gem < 2.7 ? l + 0.35 * uPulse * isResult : l;
        }
    }
    else
    {
        t = (r - R_HOLE) / (R_HUB - R_HOLE);
        l = 0.45 - 0.35 * facing * (t * 2.0 - 1.0) + 0.4 * metal;
    }

    // Лопатки между секторами и тень от них в лунках
    if (r < R_NUM && r >= R_CONE)
    {
        if (edge < 1.15)
        {
            m = GOLD;
            l = 0.42 + 0.15 * facing + 0.3 * metal + 0.25 * step(edge, 0.55);
        }
        else if (r < R_POCKET && edge < 1.9)
        {
            l = 0.02;
        }
    }

    // Золотые и тёмные ободки на стыках
    if (abs(r - R_BOWL) < 0.55) { m = GOLD; l = 0.5 - 0.2 * facing + 0.4 * metal; }
    if (abs(r - R_POCKET) < 0.9) { m = GOLD; l = 0.42 - 0.25 * facing + 0.45 * metal; }
    if (abs(r - R_CONE) < 0.9) { m = GOLD; l = 0.12; }
    if (abs(r - R_HUB) < 0.6 || r < R_HOLE + 1.0) { m = GOLD; l = 0.05; }
    if (abs(r - R_TRACK) < 0.5 || abs(r - R_RING) < 0.5 || abs(r - R_NUM) < 0.5) { m = GOLD; l = 0.08; }

    // Волна исхода от выпавшего сектора: золото заливает эмаль или всё чернеет в багрянец
    if (r < R_NUM && r > R_CONE && swept > 0.5 && uMood != 0.0)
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
    l += 0.40 * uPulse * isResult * step(R_CONE, r) * step(r, R_NUM);

    // Хвост шарика: слоновая кость тянется за ним по дорожке и сужается
    float behind = Wrap(uBall.x - a) * (uBall.z < 0.0 ? -1.0 : 1.0);
    float tail = behind / max(abs(uBall.z), 0.001);
    if (uBall.w > 0.0 && tail > 0.0 && tail < 1.0)
    {
        float width = 2.6 * (1.0 - tail);
        float glow = (1.0 - tail) * uBall.w;
        if (abs(r - uBall.y) < width && glow > 0.12)
        {
            m = glow > 0.35 ? IVORY : WOOD;
            l = glow > 0.35 ? 0.15 + glow * 0.85 : 0.62;
        }
    }

    float step8 = (clamp(floor(l * 8.0), 0.0, 7.0) + 0.5) / 8.0;
    float3 col = tex2Dlod(uPalette, float4(step8, (m + 0.5) / MATERIALS, 0.0, 0.0)).rgb;
    return float4(col, 1.0) * vertexColor.a;
}

technique Technique1
{
    pass WheelPass
    {
        PixelShader = compile ps_3_0 WheelPS();
    }
}
