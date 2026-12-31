// Врата Эфира (AetherGate_tile) и их ключ (AetherKey). Всё считается на сетке 2x2 px мира.
//
// GatePass — спрайт врат 24x56 арт-пикселей, освещённый собственной жемчужиной. Вторая текстура
// AetherGate_Map: слева RG — нормаль, B — высота рельефа * 16 (+128 у перламутра), справа
// цвет, который материал отражает от жемчужины (скважина чёрная, металл — самый яркий синий). Источник бродит внутри жемчужины, от кольца,
// колонн и ромбов ложатся тени по высотам. По перламутру от жемчужины к притолоке бежит волна.
// Открытие (AetherGateView): жемчужина с ключом проворачивается (uTurn), свет идёт от неё к притолоке и
// порогу (uCharge), жемчужина рассыпается (uDissolve), стык высвечивается (uCut), створы рисуются
// по одной (uHalf). У запертых врат всё это 0.
// HaloPass — свечение и лучи в ход по обе стороны, аддитивно (альфа 0).
// KeyPass — ключ: перелив жемчужины и блик по металлу.
// Рисовать в Immediate + AlphaBlend + PointClamp.

sampler uImage0 : register(s0);
sampler uImage1 : register(s1);
float uTime;
float uOpacity;
float uAwake;        // 0 — спят, 1 — рядом игрок с ключом
float3 uLightTL;     // свет мира в углах ряда тайлов, который сейчас рисуется
float3 uLightTR;
float3 uLightBL;
float3 uLightBR;
float2 uQuad;        // HaloPass: размер квада, px мира
float uTurn;         // поворот жемчужины со скважиной, радианы
float uCharge;       // 0..1 — докуда от жемчужины дошёл свет
float uDissolve;     // 0 — жемчужина цела, 1 — её нет
float2 uCut;         // x — докуда от середины высвечен стык створ (0..1), y — его яркость
float uHalf;         // 0 — врата целые, -1 — только верхняя створа, 1 — только нижняя

static const float2 Art = float2(24.0, 56.0);
static const float TileRows = 7.0;        // врата рисуются рядами, у каждого свой свет
static const float2 Pearl = float2(12.0, 28.0);
static const float PearlRadius = 6.6;
static const float LightHeight = 15.0;    // выше — короче тени от кольца
static const float LightReach = 24.0;
static const float LightSteps = 7.0;      // ступени яркости, чтобы свет не мылил пиксели
static const float WaveLength = 46.0;
static const float ChargePath = 40.0;     // чуть дальше самого дальнего угла врат
static const float KeySize = 16.0;
static const float2 KeyPearl = float2(5.5, 10.5);
static const float KeyPearlRadius = 3.0;

// Перламутр эфирия: розовый -> сливочный -> бирюза -> голубой по кругу
float3 Nacre(float t)
{
    return float3(0.84, 0.80, 0.90) + float3(0.16, 0.17, 0.10) * cos(6.2831853 * (t + float3(0.0, 0.45, 0.30)));
}

float3 PearlTint()
{
    return lerp(1.0, Nacre(0.06 + 0.16 * sin(uTime * 0.4)), 0.7);
}

float Breath()
{
    return 0.88 + 0.12 * sin(uTime * 1.7);
}

// Левая половина карты
float2 MapUv(float2 pixel)
{
    return pixel / Art * float2(0.5, 1.0);
}

float HeightAt(float2 pixel)
{
    float2 at = clamp(floor(pixel) + 0.5, 0.5, Art - 0.5);
    float b = tex2Dlod(uImage1, float4(MapUv(at), 0, 0)).b * 255.0;
    return (b - step(127.5, b) * 128.0) / 16.0;
}

// Перелив шара: слои медленно плывут, блик следует за источником
float3 PearlSurface(float3 base, float2 offset, float radius, float2 toLight, float power)
{
    float2 s = offset / radius;
    float layer = dot(s, float2(0.30, 0.38)) + 0.16 * sin(offset.x * 0.9 + uTime * 0.6 + sin(offset.y * 0.7 - uTime * 0.45));
    float3 color = base * lerp(1.0, Nacre(layer + uTime * 0.05), 0.75) * (0.80 + 0.22 * power);
    float3 normal = float3(s, sqrt(saturate(1.0 - dot(s, s))));
    float spot = pow(saturate(dot(normal, normalize(float3(toLight * 0.32 - 0.25, 1.0)))), 34.0);
    return color + floor(spot * 3.0 + 0.4) / 3.0 * 0.45 * power;
}

// Стык створ: ломаная поперёк врат через жемчужину. Всё, что выше неё, — верхняя створа
float SeamY(float x)
{
    return Pearl.y + floor(2.8 * sin(x * 0.83 + 0.6) * sin(x * 0.31 + 2.2) + 0.5);
}

float Grain(float2 pixel)
{
    return frac(sin(dot(pixel, float2(12.9898, 78.233))) * 43758.5453);
}

float4 GatePS(float2 uv : TEXCOORD0) : COLOR0
{
    float2 pos = floor(uv * Art) + 0.5;
    float2 fromPearl = pos - Pearl;
    float inPearl = step(length(fromPearl), PearlRadius);
    float turnSin, turnCos;
    sincos(uTurn, turnSin, turnCos);
    float2 turned = float2(fromPearl.x * turnCos + fromPearl.y * turnSin, fromPearl.y * turnCos - fromPearl.x * turnSin);
    float2 at = lerp(pos, floor(Pearl + turned + 0.001) + 0.5, inPearl);

    float4 base = tex2D(uImage0, at / Art);
    float3 map = tex2D(uImage1, MapUv(at)).rgb;
    float3 reflect = tex2D(uImage1, MapUv(at) + float2(0.5, 0.0)).rgb;
    float nacre = step(0.5, map.b);
    float height = HeightAt(pos);
    float3 normal = float3(map.rg * 2.0 - 1.004, 0.0);
    normal.z = sqrt(saturate(1.0 - dot(normal.xy, normal.xy)));

    float3 ambient = lerp(lerp(uLightTL, uLightTR, uv.x), lerp(uLightBL, uLightBR, uv.x), frac(uv.y * TileRows));
    float power = (lerp(0.62, 1.05, uAwake) * Breath() + 0.55 * uCharge) * (1.0 - 0.75 * uDissolve);

    float2 wander = float2(4.2 * cos(uTime * 0.55), 3.6 * sin(uTime * 0.72));
    float3 ray = float3(Pearl + wander - pos, LightHeight - height);
    float flat = max(length(ray.xy), 0.001);
    float distance = length(ray);
    float3 toLight = ray / distance;

    // Тень: идём к источнику по пикселю и смотрим, не выше ли рельеф луча
    float lit = 1.0;
    for (int k = 1; k <= 9; k++)
    {
        float over = HeightAt(pos + ray.xy / flat * k) - (height + ray.z * k / flat) - 0.2;
        lit *= 1.0 - 0.8 * step(0.0, over) * step(k, flat);
    }

    float falloff = 1.0 / (1.0 + distance * distance / (LightReach * LightReach));
    float diffuse = saturate(dot(normal, toLight)) * lit * falloff * power;
    diffuse = floor(diffuse * 1.7 * LightSteps + 0.5) / LightSteps;

    float metal = step(0.55, reflect.b) * (1.0 - nacre);
    float hole = step(reflect.r, 0.02);
    float grain = lerp(0.35, 1.35, saturate(dot(base.rgb, float3(0.9, 0.9, 0.9)))); // швы и сколы остаются тёмными
    float3 tint = PearlTint();
    float3 color = base.rgb * ambient + reflect * grain * tint * diffuse;

    float glint = pow(saturate(dot(normal, normalize(toLight + float3(0.0, 0.0, 1.0)))), 16.0);
    color += metal * tint * floor(glint * lit * power * 3.0 + 0.3) / 3.0 * 0.45;

    // Инкрустация светится сама, волна уходит от жемчужины к краям
    float path = abs(fromPearl.y) + abs(fromPearl.x) * 0.6;
    float wave = pow(frac(path / WaveLength - uTime * 0.22), 5.0) * lerp(0.35, 1.0, uAwake);
    float3 sheen = Nacre(pos.x * 0.045 + pos.y * 0.06 + uTime * 0.12);
    float3 inlay = base.rgb * sheen * 1.1 * max(ambient, lerp(0.45, 0.62, uAwake) + 0.4 * wave) + sheen * wave * lerp(0.35, 0.22, uAwake);
    float front = uCharge * ChargePath - path;
    float charged = floor(saturate(front / 9.0) * 3.0 + 0.5) / 3.0;
    float crest = step(0.0, front) * step(front, 2.5) * step(uCharge, 0.999);
    inlay += sheen * (0.55 * charged + 0.7 * crest);

    float isPearl = nacre * inPearl;
    inlay = lerp(inlay, PearlSurface(base.rgb, fromPearl, PearlRadius, wander, power) + 0.45 * uCharge * uCharge, isPearl);
    color += (1.0 - nacre) * base.rgb * sheen * (0.5 * charged + 1.2 * crest);
    color = lerp(color, inlay, nacre);

    color += hole * float3(0.55, 0.16, 0.48) * uAwake * (0.35 + 0.25 * sin(uTime * 3.1 + pos.y));
    color += hole * uCharge * float3(1.0, 0.86, 1.0);

    // Жемчужина рассыпается от середины к кольцу, край дыры белый
    float order = (0.6 * length(fromPearl) / PearlRadius + 0.4 * Grain(pos)) * 0.98 + 0.01;
    float gone = inPearl * step(order, uDissolve);
    color = lerp(color, 1.0, inPearl * step(order, uDissolve + 0.16) * step(0.001, uDissolve));

    float seam = SeamY(pos.x) - pos.y;                         // > 0 — выше стыка
    float onSeam = step(abs(seam), 0.6) + 0.35 * step(abs(abs(seam) - 1.5), 0.1);
    color += onSeam * step(abs(fromPearl.x), uCut.x * 12.5) * uCut.y * float3(1.0, 0.84, 1.0);

    float shown = step(0.0, -uHalf * seam) * (1.0 - gone);
    return float4(color, 1.0) * base.a * shown * uOpacity;
}

float4 HaloPS(float2 uv : TEXCOORD0) : COLOR0
{
    float2 q = floor(uv * uQuad * 0.5) + 0.5 - uQuad * 0.25;   // арт-пиксели от жемчужины
    float d = length(q);
    float angle = atan2(q.y, abs(q.x));                        // лучи одинаковы по обе стороны, шва нет
    float side = step(0.0, q.x) * 1.7;

    float rays = 0.5 + 0.5 * sin(angle * 13.0 + side + uTime * 0.31) * sin(angle * 7.0 - side - uTime * 0.23);
    rays = rays * rays;
    float shimmer = 0.85 + 0.15 * sin(q.x * 0.35 - uTime * 1.3 + sin(q.y * 0.5 + uTime * 0.7));
    float reach = 1.0 / (1.0 + d * d / 620.0);
    float fade = smoothstep(0.0, 34.0, uQuad.x * 0.25 - abs(q.x));
    float outside = smoothstep(5.0, 11.0, abs(q.x));           // сами врата лучами не засвечены
    float beam = (0.16 + 0.62 * rays) * shimmer * reach * fade * outside;
    float bloom = 0.30 * exp(-d * d / 150.0);

    float power = lerp(0.6, 1.15, uAwake) * Breath() + 0.8 * uCharge;
    float light = floor((beam + bloom) * power * 96.0 + 0.5) / 96.0;
    float3 color = lerp(PearlTint(), float3(0.62, 0.74, 1.0), saturate(d / 70.0));
    return float4(color * light, 0.0) * uOpacity;
}

float4 KeyPS(float4 light : COLOR0, float2 uv : TEXCOORD0) : COLOR0
{
    float2 pos = floor(uv * KeySize) + 0.5;
    float4 base = tex2D(uImage0, pos / KeySize);
    float2 offset = pos - KeyPearl;
    float bright = max(base.r, max(base.g, base.b));

    // Блик пробегает по стержню от жемчужины к бородке раз в несколько секунд
    float along = (pos.x - pos.y) * 0.5;
    float sweep = 1.0 - saturate(abs(along - (frac(uTime * 0.28) * 34.0 - 10.0)) / 1.6);
    float3 color = base.rgb * light.rgb + sweep * step(0.4, bright) * float3(0.42, 0.38, 0.5) * base.a;

    float isPearl = step(length(offset), KeyPearlRadius) * step(0.4, bright);
    float2 wander = float2(2.8 * cos(uTime * 0.9), 2.4 * sin(uTime * 1.1));
    float3 pearl = PearlSurface(base.rgb, offset, KeyPearlRadius, wander, Breath());
    return float4(lerp(color, pearl * light.rgb, isPearl), base.a) * light.a * uOpacity;
}

technique Technique1
{
    pass GatePass
    {
        PixelShader = compile ps_3_0 GatePS();
    }
    pass HaloPass
    {
        PixelShader = compile ps_3_0 HaloPS();
    }
    pass KeyPass
    {
        PixelShader = compile ps_3_0 KeyPS();
    }
}
