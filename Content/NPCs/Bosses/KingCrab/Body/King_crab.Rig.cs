using Microsoft.Xna.Framework;

namespace SoADev.Content.NPCs.Bosses.KingCrab
{
    // ==========================================================================================
    //  НАСТРОЙКА РИГА КОРОЛЯ-КРАБА — все числа позы, размеров и походки
    // ==========================================================================================
    public partial class King_crab
    {
        // ---------- ТЕЛО ----------
        private const float BodyLift = 10f;          // на сколько px панцирь приподнят над землёй: краб сидит низко, на разведённых лапах
        private const float BodySquashAmount = 0.32f; // предел деформации тела (squash & stretch)

        // ---------- НОГИ ----------
        // Досягаемость ноги = (LegBoneUpperPx + LegBoneLowerPx) * LegScale и должна быть заметно
        // БОЛЬШЕ расстояния бедро→грунт, иначе IK клампится, колени распрямляются в спички и
        // стопы повисают над землёй. Сейчас задействовано ~0.88 длины (156 px): стойка широкая.
        private const float LegScale = 1.5f;         // мера всех чисел ног ниже (кости, раскоряка, гребок)
        private const float LegArtScale = 1f;        // сами спрайты нарисованы в мировом размере: пиксель 2x2, как у туши
        private const float LegBoneUpperPx = 60f;    // пивот→колено, до LegScale; на KingCrabLegUpper.png (96x40) это 90 px
        private const float LegBoneLowerPx = 44f;    // колено→лапка; на KingCrabLegLower.png (72x24) это 66 px

        // Пивоты (сустав ВНУТРИ текстуры) — менять только при перерисовке спрайта
        private static readonly Vector2 UpperPivot = new(3f, 21f);
        private static readonly Vector2 LowerPivot = new(3f, 11f);

        // Бёдра относительно центра тела (правая сторона; левая зеркалится по X).
        // 4 ноги на бок, сверху вниз. Бедро УТОПЛЕНО под кромку панциря на ~12 px: острый
        // кончик сегмента прячется под телом, наружу выходит уже толстая часть.
        // Кромка по узкой стороне (справа водоросли, панцирь уже): 76 на y=2, 84 на 16, 77 на 30, 69 на 44.
        private static readonly Vector2[] HipLocal =
        {
            new(55f, 14.5f),
            new(72f, 16f),
            new(65f, 30f),
            new(60f, 48f),
        };

        // Насколько стопа стоит наружу от бедра по X (крабья раскоряка), в px ноги до LegScale.
        // Нижние бёдра ниже — им и шагать дальше: стопы расходятся веером, колени аркой над ними.
        // Длина массива обязана совпадать с HipLocal — это число ног на бок.
        private static readonly float[] FootSpread = { 60.5f, 67f, 74f, 81.5f };

        // ---------- ПОХОДКА ----------
        private const int StepDuration = 12;         // тиков на шаг в покое
        private const int StepDurationFast = 6;      // тиков на шаг на полной скорости
        private const float StepTrigger = 30f;       // отход стопы до перестановки в покое
        private const float StepTriggerFast = 18f;   // то же на полной скорости (короче шаг)
        private const float StepLift = 14f;          // высота подъёма стопы в покое
        private const float StepLiftFast = 24f;      // выше на скорости — читаемая рысь
        private const float StepLead = 12f;          // базовый заброс стопы вперёд
        private const float StepLeadPerSpeed = 2.4f; // доп. заброс за каждую единицу скорости
        private const float FullSpeed = 7f;          // при какой |velocity.X| походка «на полной»
        private const float FootProbeDepth = 240f;   // как глубоко искать землю под стопой
        private const float LegReachSafety = 0.95f;  // доля длины ноги, дальше которой стопу не ставим

        // Крабья походка: фаза идёт по пути, лапы двумя четвёрками в противофазе
        private const float GaitCyclePx = 160f;       // сколько туша проходит за полный цикл лап
        private const float GaitMoveSpeed = 1.1f;     // медленнее этого лапы просто подтягиваются
        private const float GaitLegWave = 0.07f;      // сдвиг фазы между соседними парами лап
        private const float GaitLiftWindow = 0.42f;   // доля цикла, когда четвёрке можно отрываться
        private const float GaitTriggerShare = 0.45f; // с какого отставания лапа готова шагать
        private const float GaitOverdueShare = 1.7f;  // а с такого идёт вне очереди, чтобы не отстать совсем
        private const float FootLiftBias = 0.7f;      // < 1: стопа поднимается раньше середины шага
        private const int LandStepBase = 2;           // тиков на постановку передней стопы при посадке

        // ---------- РУКА ----------
        // Оба сегмента руки стоят ВЕРТИКАЛЬНО, как нарисованы (наклоняются только с панцирем),
        // и сидят на «кубике» клешни бок о бок: малый — со стороны серпа, большой — у пинцера,
        // низами вровень. Едут вместе с запястьем и по дуге поворота клешни, но сами не крутятся.
        private const float ArmScale = 1f;           // 1:1 — пиксель арта 2x2, как у тела
        // Центры сегментов от точки крепления клешни (ClawBaseShoulder), в px текстуры клешни
        // без зеркала (+X — к пинцеру, в стойке это к телу). Кубик в KingCrabClawBase.png — x 38..73, y 12..40.
        // Не readonly: их двигает внутриигровой редактор (/soacrab rig, King_crab.RigEditor.cs)
        private static Vector2 ArmUpperOnClaw = new(8f, 5f);    // KingCrabArmUpper.png (22x26), большой
        private static Vector2 ArmLowerOnClaw = new(17f, -1f);  // KingCrabArmLower.png (16x20), малый
        // От плеча (ClawShoulderX/Y, кромка панциря) до ближнего сегмента — цепочка таких же
        // вертикальных звеньев (малый сегмент) с этим шагом: щели между телом и клешнёй нет ни в одной позе
        private const float ArmChainStep = 10f;

        // Как рука соединяет плечо с клешнёй (Docs/art_refs/crab_arm/ — макеты вариантов):
        //   Chain    — цепочка малых сегментов, звеньев больше с вылетом (старый вид)
        //   Under    — корень руки под кромкой панциря, наружу выезжает одна кость
        //   Segments — всегда три звена нахлёстом, крупнее к клешне; на вылете звенья тянутся
        // Не readonly: переключается в лаборатории рига (F7)
        internal enum ArmStyle { Chain, Under, Segments }
        private static ArmStyle ArmLook = ArmStyle.Under;
        private const float ArmRootInset = 24f;      // Under: на сколько px корень кости уходит под панцирь от плеча
        private const float ArmBoneThickness = 1.1f; // Under: толщина кости (временная текстура — LegUpper)
        private const float ArmSegmentOverlap = 1.45f; // Segments: длина звена в долях трети руки (>1 — нахлёст)
        private const float ArmSegmentInset = 6f;    // Segments: первое звено чуть уходит в гнездо

        // ---------- КЛЕШНИ ----------
        // Плечевой сегмент садится на КРОМКУ панциря (на этой высоте она в ±94–99 px от центра),
        // перекрывая её: так он читается суставом, а не блямбой посреди морды. При 110 сустав
        // висел снаружи кромки, и на выпадах между рукой и панцирем открывалась щель.
        private static float ClawShoulderX = 90.5f;    // вынос плеча вперёд от центра тела (начало цепочки руки)
        private static float ClawShoulderY = -21f;   // высота плеча относительно центра тела
        // Запястье — тоже от ЦЕНТРА ТЕЛА, а не от плеча. Поэтому плечо и клешню можно
        // двигать порознь. Разница между ними и есть длина, которую перекрывает рука.
        private static Vector2 ClawWristRest = new(116f, -30f); // рука 2x-арта короткая (33 px): клешня ближе к панцирю

        private const float ClawScale = 1f;          // размер клешни относительно панциря
        private const float ClawStanceRaise = 0.3f;  // базовый подъём клешни в стойке (рад)
        private const float ClawRestOpen = 0.25f;    // пинцер приоткрыт в стойке (0..1)
        private const float ClawOpenAngle = 0.5f;    // разворот когтя при полном раскрытии (рад)
        private const float ClawBackRestBias = 0.45f; // доп. разворот дальней клешни наружу
        private const float ClawSquashDip = 12f;     // просадка запястий при плюхе тела (px на ед. squash)
        private const float ClawDirFix = 1f;         // = -1, если клешни смотрят в противоположную сторону

        // Анкеры ВНУТРИ текстур клешни — менять только при перерисовке спрайтов
        private static readonly Vector2 ClawBaseShoulder = new(57f, 15f); // крепление к запястью
        private static readonly Vector2 ClawBaseHinge = new(66f, 53f);    // шарнир когтя в base
        private static readonly Vector2 ClawTipHinge = new(10f, 15f);     // тот же шарнир в tip (82x38)

        // ---------- ПОЛИРОВКА: ВЕС И ИНЕРЦИЯ ----------
        // Эти числа добавлены поверх рига и на существующие позы не влияют, пока равны нулю.
        private const float GaitBobHeight = 5f;      // на сколько корпус оседает в фазе переноса лап
        private const float StepLiftRearBias = 0.12f; // насколько ниже поднимает стопу каждая следующая (задняя) нога
        private const float LegSpreadPerAux = 1f;    // множитель канала Aux слоя legs на FootSpread
        private const int IdleStepMinDelay = 180;    // раз в столько тиков одна нога переступает в покое
        private const int IdleStepMaxDelay = 300;
        private const float IdleStepDistance = 8f;   // и на столько px
        private const float CliffProbeLeadCut = 0.5f; // насколько урезать заброс стопы у обрыва
        private const float SquashSpringK = 0.22f;   // жёсткость пружины плюхи (даёт отскок)
        private const float SquashSpringDamp = 0.42f; // и её демпфирование
        private const float ClawSquashDipExtra = 4f;  // доп. просадка запястий именно на приземлении

        // ---------- ЕДИНОЕ ТЕЛО: ИНЕРЦИЯ ТУШИ (King_crab.Physique.cs) ----------
        private const float ChassisStiffness = 0.085f;   // как быстро туша возвращается на бёдра
        private const float ChassisDamping = 0.17f;      // < 2*sqrt(k): один заметный перелёт
        private const float ChassisInertiaX = 0.8f;      // сколько разгона уходит в отставание
        private const float ChassisInertiaY = 0.55f;
        private const float ChassisMaxX = 30f;
        private const float ChassisMaxY = 24f;
        private const float IdleSwayRate = 0.021f;       // медленный перенос веса в покое
        private const float IdleSwayPx = 3.5f;
        private const float IdleSwayRoll = 0.014f;
        private const float RootAccelClamp = 22f;        // сетевая подвижка позиции не должна бить как удар

        private const float RollStiffness = 0.07f;
        private const float RollDamping = 0.16f;
        private const float RollMax = 0.17f;
        private const float RollPerAccel = 0.005f;
        private const float RollPerStep = 0.009f;        // перенос веса на опорную лапу

        // ---------- РАЗВОРОТ ----------
        // Боевое направление меняется мгновенно, туша догоняет его поворотом: на середине
        // разворота король смотрит на нас боком, клешни проходят одна перед другой
        private const float YawStiffness = 0.04f;
        private const float YawDamping = 0.26f;
        private const float YawMinWidth = 0.58f;         // ширина панциря в профиль
        private const float ClawYawMinWidth = 0.4f;

        // ---------- ИНЕРЦИЯ КЛЕШНЕЙ ----------
        // Клип задаёт траекторию и момент удара; поверх — затухающий остаток по ускорению.
        // Передняя жёстче и тяжелее, задняя запаздывает — одна и та же поза читается вразнобой
        private static readonly float[] ClawFollowGain = { 0.55f, 0.75f };
        private static readonly float[] ClawBodyGain = { 0.5f, 0.75f };
        private static readonly float[] ClawInertiaStiffness = { 0.2f, 0.13f };
        private static readonly float[] ClawInertiaDamping = { 0.2f, 0.16f };
        private const float ClawInertiaMax = 30f;
        private const float ClawPitchInertiaGain = 0.6f;
        private const float ClawPitchInertiaMax = 0.34f;
        private const float PincerInertiaGain = 0.7f;
        private const float PincerInertiaMax = 0.3f;

        // ---------- ПАНЦИРЬ ----------
        private const int ShellStripPx = 6;              // высота полосы панциря, px текстуры
        private const float ShellWobbleStiffness = 0.2f;
        private const float ShellWobbleDamping = 0.11f;
        private const float ShellWobbleMax = 7f;
        private const float ShellWaveRate = 0.55f;       // рад за тик: рябь бежит от точки удара
        private const float ShellWaveFreq = 11f;
        private const float ShellShearPerLag = 0.6f;     // верх панциря запаздывает за низом

        // ---------- ЯРОСТЬ: ТУША МЕНЯЕТСЯ ----------
        private const float RageStanceDrop = 9f;         // ниже к грунту
        private const float RageStanceSpread = 0.14f;    // и шире

        // ---------- СМЕРТЬ: ЛАПЫ ПОДЛАМЫВАЮТСЯ ----------
        private const float DeathBuckleStart = 204f;     // тик сцены смерти, когда сдаёт первая (задняя) лапа: к падению на 238
        private const float DeathBuckleStep = 9f;        // на сколько позже следующая пара
        private const float DeathBuckleSideLag = 4f;     // правая сторона держится чуть дольше
        private const float DeathBuckleTicks = 18f;
        private const float DeathBuckleSlide = 3.2f;     // px за тик в начале срыва

        // ---------- ЧЕЛЮСТЬ ----------
        private const float JawMaxPx = 18f;              // ход нижней пластины, px текстуры
        private const float JawRageAjar = 0.22f;

        // ---------- УСИКИ И ВОДОРОСЛИ ----------
        private const int FeelerNodes = 9;
        private const float FeelerSegment = 9f;
        private static readonly Vector2 FeelerRoot = new(34f, -56f);
        private const int KelpNodes = 6;
        private const float KelpSegment = 7f;
        // Где на панцире нарисованы плети: своя точка у каждого борта, спрайт зеркалится вместе с ними
        private static readonly Vector2[] KelpRoots = { new(-98f, 34f), new(-88f, 24f), new(100f, -8f) };

        // ---------- ТОЧКИ КЛЕШНИ ВНУТРИ ТЕКСТУРЫ ----------
        private static readonly Vector2 ClawBaseSpike = new(12f, 2f);     // верхний рог: им клешня бьёт в грунт
        private static readonly Vector2 ClawBaseTip = new(130f, 85f);     // кончик неподвижной половины
        private static readonly Vector2 ClawMovingTip = new(80f, 12f);    // кончик подвижного когтя
        // Внешняя дуга клешни: по ней клешня касается грунта
        private static readonly Vector2[] ClawOutline =
        {
            new(10f, 3f), new(6f, 30f), new(16f, 62f), new(42f, 88f), new(70f, 101f), new(100f, 100f), new(130f, 85f),
        };
        private const float ClawContactCheckBand = 60f;   // выше этой полосы над грунтом проверять незачем
        private const float ClawContactProbeUp = 40f;     // откуда вниз искать грунт под клешнёй

        // ---------- КОРОНА ----------
        private const float CrownOffsetX = 10f;       // вынос короны вперёд: сидит на «лбу»
        private const float CrownOffsetY = -60f;     // высота короны над центром тела
        private const float CrownCareTilt = 0.1f;    // наклон, когда король её придерживает
        private const float CrownCarePress = 4f;     // и прижатие вниз (px)
    }
}
