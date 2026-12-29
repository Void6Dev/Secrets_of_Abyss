// fxc: /Op
// Круг вязкого времени Перчатки азарта (GloveTimeFx.cs). Экранный фильтр, без волн — тождество.
// От игрока расходится волна и замирает кромкой круга: внутри него мир гаснет в тёмное вино и теряет цвет, а пятно, где
// стоит игрок, остаётся живым. Поверх погасшего мира проступает рубашка игральной карты: решётка с мастями
// вокруг колеса, по ней кругами ходит свет, в воздухе висят золотые пылинки. Когда шарик лёг, идёт вторая
// волна — и возвращает цвет.
// uv * uScreenResolution — мировые пиксели от левого верхнего угла видимой области, uCenter — в них же.
sampler uImage0 : register(s0);
sampler uSuits : register(s1);     // четыре масти 9×9 в ряд (GloveTimeFx.Suits)
float2 uScreenResolution;

float2 uCenter;
float uStop;       // радиус круга, px
float uResume;     // радиус волны возврата, px
float2 uRims;      // 0..1 — сила кромки круга и кромки возврата
float uHole;       // радиус живого пятна вокруг игрока, px
float uWheel;      // радиус колеса, px: решётка начинается за ним
float3 uEdge;      // цвет кромки возврата: золото, багрянец или пепел
float uFlash;      // 0..1 — короткая вспышка цвета кромки по всему кругу
float uClock;      // секунды с начала ставки
float uTension;    // 0..1 — шарик вот-вот ляжет: темнота подступает к колесу
float uMood;       // +1 золото, -1 багрянец: чем светится решётка после исхода
float uBeat;       // 0..1 — удар света по решётке в миг исхода

static const float3 Luma = float3(0.299, 0.587, 0.114);
static const float3 Dark = float3(0.035, 0.018, 0.055);
static const float3 Wine = float3(0.42, 0.27, 0.36);
static const float3 StopEdge = float3(0.95, 0.30, 0.36);
static const float PERIOD = 52.0;    // шаг решётки по диагонали, арт-px

float Hash2(float2 v) { return frac(sin(dot(v, float2(12.9898, 78.233))) * 43758.547); }

float4 TimePS(float2 uv : TEXCOORD0) : COLOR0
{
    float2 view = uv * uScreenResolution;
    float2 art = floor((view - uCenter) / 2.0);        // сетка арт-пикселя от центра колеса
    float2 cell = art * 2.0 + 1.0;
    float dist = length(cell);
    float2 outward = cell / max(dist, 1.0);

    // Обе волны толкают картинку наружу на ширину кромки
    float stopAt = (uStop - dist) / 46.0;
    float resumeAt = (uResume - dist) / 60.0;
    float stopRim = stopAt > 0.0 && stopAt < 1.0 ? 1.0 - stopAt : 0.0;
    float resumeRim = uResume > 0.0 && resumeAt > 0.0 && resumeAt < 1.0 ? 1.0 - resumeAt : 0.0;
    float rims = max(stopRim * uRims.x, resumeRim * uRims.y);
    float open = smoothstep(30.0, 130.0, dist);          // у самого героя волна ещё не гнёт картинку
    float push = (14.0 * stopRim * stopRim * uRims.x + 20.0 * resumeRim * resumeRim * uRims.y) * open;
    float2 texel = 2.0 / uScreenResolution;
    float2 at = uv - floor(outward * push / 2.0) * texel;
    float3 col = tex2Dlod(uImage0, float4(saturate(at), 0.0, 0.0)).rgb;
    if (rims > 0.0)
    {
        // На кромке цвет расслаивается
        float2 slip = floor(outward * rims * 3.0 * open + 0.5) * texel;
        col.r = tex2Dlod(uImage0, float4(saturate(at - slip), 0.0, 0.0)).r;
        col.b = tex2Dlod(uImage0, float4(saturate(at + slip), 0.0, 0.0)).b;
    }

    float frozen = step(dist, uStop) * step(uResume, dist);
    if (frozen > 0.5)
    {
        float lum = dot(col, Luma);
        float3 still = lerp(Dark, Wine, saturate(lum * 1.15)) + col * 0.30;    // снаряды должны читаться
        still *= 1.0 - uTension * 0.35 * smoothstep(uWheel * 0.9, uWheel * 1.4, dist);

        // Рубашка карты: двойная решётка и масть в каждом ромбе
        float2 diag = float2(art.x + art.y, art.x - art.y);
        float2 id = floor(diag / PERIOD);
        float2 inCell = diag - id * PERIOD;
        float lines = min(inCell.x, inCell.y) < 1.5 ? 1.0 : 0.0;
        float inner = min(min(inCell.x, inCell.y), min(PERIOD - inCell.x, PERIOD - inCell.y));
        lines = max(lines, inner >= 5.0 && inner < 6.5 ? 0.45 : 0.0);
        float2 middle = floor(float2(id.x + id.y + 1.0, id.x - id.y) * PERIOD * 0.5);
        float2 local = art - middle + 4.0;
        float inSuit = step(0.0, min(local.x, local.y)) * step(max(local.x, local.y), 8.0);
        float suit = fmod(abs(id.x + id.y * 2.0), 4.0);
        float mark = inSuit * tex2Dlod(uSuits, float4((suit * 9.0 + local.x + 0.5) / 36.0, (local.y + 0.5) / 9.0, 0.0, 0.0)).a;

        // Свет идёт по узору кругами от колеса; целыми ромбами, ступенями
        float away = length(middle) * 2.0;
        float wave = 1.0 - abs(frac(away / 620.0 - uClock * 0.22) * 2.0 - 1.0);
        wave = floor(pow(wave, 5.0) * 4.0 + 0.5) / 4.0;
        float beat = uBeat * saturate(1.5 - away / 900.0);
        float shown = smoothstep(uWheel + 8.0, uWheel + 60.0, dist) * (1.0 - uTension * 0.8);
        float3 ink = uMood > 0.0 ? float3(1.0, 0.74, 0.28) : uMood < 0.0 ? float3(1.0, 0.10, 0.18) : float3(0.86, 0.30, 0.42);
        still += ink * shown * (lines * (0.050 + 0.07 * wave + 0.20 * beat) + mark * (0.075 + 0.26 * wave + 0.55 * beat));

        // Пылинки висят в воздухе и мерцают
        float2 drift = art + float2(0.0, floor(uClock * 3.0));
        float2 moteId = floor(drift / 34.0);
        float2 mote = floor(float2(Hash2(moteId), Hash2(moteId + 7.0)) * 30.0) + 2.0;
        float2 off = abs(drift - moteId * 34.0 - mote);
        float twinkle = frac(Hash2(moteId + 3.0) + uClock * (0.25 + 0.3 * Hash2(moteId + 5.0)));
        twinkle = twinkle < 0.10 ? 1.0 : twinkle < 0.42 ? 0.4 : 0.0;
        float body = off.x + off.y < 0.5 ? 1.0 : off.x + off.y < 1.5 && twinkle > 0.9 ? 0.45 : 0.0;
        still += float3(1.0, 0.70, 0.36) * body * twinkle * 0.7 * step(uWheel * 0.55, dist);

        // Живое пятно: свой цвет, к краю — тень от колеса
        float alive = 1.0 - smoothstep(uHole * 0.82, uHole, dist);
        col = lerp(still, col, alive);
    }

    // Кромки: две ступени яркости, без размытия
    col += StopEdge * uRims.x * (stopRim > 0.86 ? 0.85 : stopRim > 0.62 ? 0.28 : 0.0);
    col += uEdge * uRims.y * (resumeRim > 0.88 ? 0.95 : resumeRim > 0.66 ? 0.38 : resumeRim > 0.4 ? 0.12 : 0.0);
    // Кромка круга несёт двенадцать делений часов
    float hour = frac(atan2(cell.y, cell.x) / 6.2831853 * 12.0 + 0.5) - 0.5;
    col += StopEdge * uRims.x * (stopAt > 0.0 && stopAt < 1.9 && abs(hour) * dist * 0.5236 < 3.0 ? 0.55 : 0.0);
    col += uEdge * uFlash * (1.0 - smoothstep(uStop * 0.7, uStop, dist));
    return float4(col, 1.0);
}

technique Technique1
{
    pass TimePass
    {
        PixelShader = compile ps_3_0 TimePS();
    }
}
