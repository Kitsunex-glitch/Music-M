# BetterLyric — идеи по настройкам и эффектам

Документ описывает уже реализованные возможности контрола `BetterLyric` и
предложения по новым настройкам/эффектам («приколам»). Предложения привязаны к
существующим механизмам кода, чтобы их было проще реализовать.

## Что уже реализовано

Источники: [`BetterLyric.EffectProperties.cs`](./BetterLyric.EffectProperties.cs),
[`Internals/Renderer/LyricsRenderer.cs`](./Internals/Renderer/LyricsRenderer.cs),
[`Internals/Common/LyricsRenderConfig.cs`](./Internals/Common/LyricsRenderConfig.cs).

| Категория | Настройки |
|---|---|
| **Искажение раскладки** | `IsFanLyricsEnabled` + `FanLyricsAngle` (веер), `Is3DLyricsEnabled` + `Lyrics3DXAngle/YAngle/ZAngle` + `Lyrics3DDepth` + `Lyrics3DAutoFitLayout` |
| **Подсветка** | `IsLyricsGlowEffectEnabled` + scope/amount, `IsLyricsScaleEffectEnabled` + amount |
| **Анимация** | `IsLyricsFloatAnimationEnabled` + amount/duration, `IsLyricsBrethingEffectEnabled` + intensity |
| **Скрытие/затухание** | `IsLyricsBlurEffectEnabled`, `IsLyricsFadeOutEffectEnabled`, `IsLyricsOutOfSightEffectEnabled`, `IsLyricsShadowEffectEnabled` |
| **Скролл** | `LyricsScrollDuration` / Top/Bottom duration/delay, `LyricsScrollEasingType/Mode` |
| **По-словно** | `WordByWordEffectMode` |

## Реализованные новые эффекты

Источники: [`BetterLyric.EffectProperties.cs`](./BetterLyric.EffectProperties.cs),
[`Internals/Renderer/LyricsRenderer.cs`](./Internals/Renderer/LyricsRenderer.cs),
[`Internals/Renderer/LyricsLineRenderer.cs`](./Internals/Renderer/LyricsLineRenderer.cs),
[`Common/LyricsDistortionMode.cs`](./Common/LyricsDistortionMode.cs).

| Категория | Настройки | Описание |
|---|---|---|
| **Искажение раскладки** | `LyricsDistortionMode` (`None`/`Wave`/`Curve`/`Mirror`) | Волна (per-char синусоида по Y), арка/дуга, зеркало по горизонтали |
| **Волна** | `LyricsWaveAmplitude`, `LyricsWaveLength`, `LyricsWaveSpeed` | Амплитуда, длина и скорость бега волны |
| **Дуга** | `LyricsCurveAmount`, `LyricsCurveRadius` | Степень изгиба и радиус дуги |
| **Шлейф** | `IsLyricsTrailEffectEnabled`, `LyricsTrailLength`, `LyricsTrailOffset`, `LyricsTrailOpacity` | Полупрозрачные копии строки со сдвигом |
| **Караоке-волна** | `IsLyricsKaraokeWaveEnabled`, `LyricsKaraokeWaveWidth`, `LyricsKaraokeWaveBoost` | Бегущая волна яркости/масштаба по символам вдоль прогресса |
| **Тень текста** | `IsLyricsShadowEffectEnabled`, `LyricsShadowBlur`, `LyricsShadowOffsetX/Y`, `LyricsShadowColor` | Тень с настраиваемым размытием, смещением и цветом |

Все эти эффекты добавлены в панель настроек [`LyricsPage.xaml`](../../Views/ModalsPages/LyricsPage.xaml)
(меню «Эффекты»: группы «Искажение раскладки», «Шлейф», «Караоке-волна», «Тень текста»)
и сохраняются в [`DB/SettingsTable.cs`](../../DB/SettingsTable.cs).

Хит-тест мыши учитывает новые трансформации: [`MouseHitTransformParams`](./BetterLyric.LayoutManager.cs)
и [`GetTransformedLineCorners`](./BetterLyric.LayoutManager.cs) применяют зеркало и
искажение раскладки так же, как рендерер — наведение совпадает с видимым текстом.

## Предложения по новым настройкам и «приколам»

### 1. Новые виды искажения раскладки (в пару к fan/3D)

- **Волна (sine-wave)** — строка смещается по Y синусоидой вдоль X. Ложится на
  существующий механизм `AngleTransition`/`YOffsetTransition` — можно добавить
  per-char `WavePhaseTransition` в
  [`Internals/Renderer/RenderLyricsChar.cs`](./Internals/Renderer/RenderLyricsChar.cs).
- **Арка/дуга (curved)** — строки изгибаются по окружности; параметры
  `CurveRadius`, `CurveAmount`. Реализуется аналогично fan, но поворот зависит
  от X-позиции символа, а не строки.
- **Перспектива «туннель»** — усиление 3D с авто-наклоном по мере удаления строки
  от активной (масштаб + Z-сдвиг по `distanceFactor`, который уже вычисляется в
  [`BetterLyric.Animator.cs`](./BetterLyric.Animator.cs)).
- **Зеркало (mirror)** — отражение текста по вертикали/горизонтали
  (`Matrix3x2.CreateScale(-1,1)`), как «водоём».

### 2. Эффекты для активной строки

- **Пульсация по басу** — уже есть `bassEnergy` в
  [`LyricsRenderer.Update`](./Internals/Renderer/LyricsRenderer.cs); можно
  добавить настройку «масштаб/свечение от бита».
- **Trail/шлейф** — оставлять полупрозрачные копии предыдущих кадров строки
  (двойная отрисовка со сдвигом и альфой).
- **Каскадный вход слов** — слова появляются по одному со stagger-задержкой
  (можно переиспользовать `StaggeredLayout` из
  [`Helpers/Staggered/StaggeredLayout.cs`](../../Helpers/Staggered/StaggeredLayout.cs)).
- **Караоке-волна по символам** — градиент «пропетости» уже есть
  (`PlayedPrimaryOpacityTransition`); добавить бегущую волну яркости по буквам.

### 3. Цвет и оформление

- **Градиент по строкам/символам** — цвет, интерполируемый по X или по
  расстоянию от активной строки.
- **Тематические палитры** — уже есть `lyricsGlowColor`; расширить до палитры из
  обложки (в проекте есть
  [`CoverPaletteService.cs`](../../Services/CoverPaletteService.cs) — можно
  завязать цвета на обложку).
- **Обводка/тень с настройкой blur и offset** — `IsLyricsShadowEffectEnabled`
  сейчас булев; расширить до `ShadowBlur`/`ShadowOffsetX/Y`/`ShadowColor`.

### 4. Поведение и UX

- **Авто-режим от размера окна** — включать/выключать fan/3D в зависимости от
  ширины (комбинировать с `isAutoLayoutEnabled`).
- **Реакция на громкость/спектр** — `bassEnergy` уже прокидывается; добавить
  настройки treble/mid-реакции.
- **Пресеты** — сохранение наборов настроек («Классика», «Неон», «3D-сцена»,
  «Веер») в [`DB/SettingsTable.cs`](../../DB/SettingsTable.cs).
- **Плавная смена настроек** — сейчас смена углов 3D вызывает
  `RequestAnimationRefresh`; можно анимировать переход углов (`ValueTransition`),
  чтобы изменения были плавными, а не мгновенными.

### 5. Производительность/качество — РЕАЛИЗОВАНО

- **Motion blur** на быстром скролле — реализовано через `IsMotionBlurEnabled` +
  `MotionBlurAmount`; [`UpdateLines`](./BetterLyric.Animator.cs) усиливает
  `BlurAmountTransition` пропорционально скорости скролла.
- **Анти-алиасинг для 3D** — реализовано через `Is3DSupersamplingEnabled` +
  `Lyrics3DSupersamplingScale`; [`LyricsRenderer.Draw`](./Internals/Renderer/LyricsRenderer.cs)
  рендерит слой в увеличенном масштабе (`ScaleEffect` up → `Transform3DEffect`
  → `ScaleEffect` down с `HighQualityCubic`).
- **Кэш трансформированных углов** — [`FindMouseHoverLineIndex`](./BetterLyric.LayoutManager.cs)
  теперь принимает `VisibleStart`/`VisibleEnd` (из `MouseHitTransformParams`) и
  перебирает только видимый диапазон (±2 строки), а не весь текст. Управляется
  `IsMouseHitCacheEnabled`.

Настройки оптимизаций добавлены в группу «Оптимизация» в панели настроек
[`LyricsPage.xaml`](../../Views/ModalsPages/LyricsPage.xaml).

## Важное замечание по синхронизации наведения мыши

Ранее область наведения мыши (хит-тест) не совпадала с видимым текстом при
включённом веере (`IsFanLyricsEnabled`) и 3D (`Is3DLyricsEnabled`): проверялся
«сырой» прямоугольник строки без учёта трансформаций.

Исправление заменило проверку прямоугольной оболочки (AABB) на проверку
попадания в **наклонный четырёхугольник** строки (`IsPointInQuad`) с
перспективным делением для 3D. Ключевые точки кода:

- [`GetTransformedLineCorners`](./BetterLyric.LayoutManager.cs) — 4 видимых угла
  строки (повторяет цепочку трансформаций `LyricsRenderer.DrawLyrics`:
  масштаб вокруг центра → поворот веера → сдвиг → 3D-матрица с перспективой).
- [`IsPointInQuad`](./BetterLyric.LayoutManager.cs) — попадание точки в
  четырёхугольник (разбиение на два треугольника).
- [`MouseHitTransformParams`](./BetterLyric.LayoutManager.cs) — параметры
  трансформаций для хит-теста.

Этот же механизм (`GetTransformedLineCorners`) стоит переиспользовать для любых
будущих эффектов искажения раскладки — тогда новые «приколы» сразу получат
корректный хит-тест.

## Что проще всего добавить первым

Наиболее быстрые в реализации (опираются на уже существующие переходы и сервисы):

1. **Волна** — новый per-char переход поверх `AngleTransition`.
2. **Пресеты настроек** — сериализация в `SettingsTable`.
3. **Каскадный вход слов** — через `StaggeredLayout`.
4. **Палитра из обложки** — через `CoverPaletteService`.
