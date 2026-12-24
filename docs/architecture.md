# Архитектура Galacdick

Технические решения и предлагаемые классы. Игровые правила — [gamedesign.md](gamedesign.md).

## 1. Технологии (решения)

- **.NET 10 / C# 14** (SDK 10.0.109 установлен), всё новое: file-scoped namespaces, records,
  primary constructors, collection expressions, required members, pattern matching.
- **Telegram.Bot** (последняя стабильная с NuGet), **long polling** — не вебхук: не нужен
  публичный endpoint, идеально для маленького бота. Примеры: `.ai/Telegram.Bot.Examples/`,
  документация: `.ai/book/`.
- **EF Core 10 + PostgreSQL** (`Npgsql.EntityFrameworkCore.PostgreSQL` — канонический
  провайдер, рекомендуемый документацией Microsoft; «официального от Microsoft» не
  существует), богатая доменная модель: логика замера живёт в домене, а не в сервисах.
  Миграции через `dotnet ef` (локальный tool).
- **Без DI-контейнера и Generic Host** (решение): ручная композиция в `Program.cs`.
  Сложность проекта — в формулах и генерации фраз, не в инфраструктуре.
- **Ресурсы — JSON** через `System.Text.Json` (ноль внешних зависимостей), см. phrases-algorithm.md §7.
- RNG: `Random.Shared`. Токен бота: env-переменная `GALACDICK_BOT_TOKEN` (в git не попадает).
- Обработка апдейтов **последовательная** (трафик группового бота мал; заодно нет гонок
  при записи в БД).

## 2. Структура решения

```
galacdick.slnx                    — солюшен (новый XML-формат .NET 10)
src/Galacdick/                    — основной проект: консольное приложение
  Program.cs                      — композиция: конфиги → БД (миграция) → бот → polling
  Domain/
    Member.cs                     — агрегат: игрок в чате + поведение Measure(...)
    GrowthEngine.cs               — чистая математика роста/отвала (growth-algorithm.md)
    MeasurementMode.cs            — Calm | Risky | AllIn (+ множители)
    MeasurementOutcome.cs         — record-иерархия: Growth | Fall | CooldownRefusal
    GameConfig.cs                 — все коэффициенты (грузится из gameconfig.json)
  Data/
    BotDbContext.cs               — EF Core, PostgreSQL (Npgsql), маппинг Member
  Messaging/
    PhraseCatalog.cs              — загрузка/валидация пулов фраз из JSON
    PhraseEngine.cs               — результат замера и один анекдот (phrases-algorithm.md)
    LengthFormatter.cs            — log10-метры → «2.06 тыс. км» по лестнице units.json
    ComparisonPicker.cs           — выбор объекта-сравнения + склонения
    RussianPlurals.cs             — one/few/many
  Telegram/
    GalacdickBot.cs               — роутинг /grow (+шорткаты /grow_safe /grow_risk
                                    /grow_allin) /cut /top /help + callback кнопок + клавиатура
                                    режимов (callback: "grow:{userId}:{mode}")
    ChatEventDetector.cs          — чистый детект событий чата (король до/после замера)
  Resources/                      — *.json, CopyToOutputDirectory
    gameconfig.json  units.json  comparisons.json  phrases/*.json
tests/Galacdick.Tests/            — xUnit (предложение, см. §6)
tools/Galacdick.Sim/              — Монте-Карло тюнинг-симулятор (предложение, см. §6)
```

## 3. Основные классы

| Класс | Ответственность |
|---|---|
| `Member` | Агрегат (ChatId, UserId): `LogLength`, `LastMeasuredOn`, кеш имени, статистика, кольцо анти-повтора. Поведение: `Measure(mode, config, rng, today, enforceCooldown = true)` — кулдаун (в личке бот передаёт `false`: лимита нет, диздок §1) → вызов `GrowthEngine` → мутация состояния → `MeasurementOutcome`. |
| `GrowthEngine` | Статическая чистая математика: `Hazard(x)`, `RollGrowth(...)`, `RollDrop(...)` — псевдокод growth-algorithm.md §6. Без состояния и БД — тривиально тестируется и гоняется симулятором. |
| `MeasurementOutcome` | `Grown` / `Fallen` / `Cooldown` / `Cut` — всё, что нужно `PhraseEngine` для текста. |
| `GameConfig` | Типизированные коэффициенты из `gameconfig.json`; значения зеркалят диздок §4. |
| `BotDbContext` | `DbSet<Member>`, композитный ключ (ChatId, UserId), строка подключения (env `GALACDICK_DB_CONNECTION` / сокет по умолчанию). |
| `PhraseCatalog` | Однократная загрузка и валидация всех JSON-пулов (битые плейсхолдеры/пустые бакеты → отказ старта). |
| `PhraseEngine` | Форматирует результат, выбирает один текст по исходу и масштабу с учётом редкости и повторов. Отдельно готовит объявления чата. |
| `LengthFormatter` / `ComparisonPicker` | Форматирование длины; выбор и склонение сравнения. |
| `GalacdickBot` | Команды и callback'и; проверка «чужой кнопки»; кулдаун только в группах (`ChatType.Private` → `enforceCooldown: false`; даблклик по клавиатуре в личке гасит кольцо отработавших message.Id — одна клавиатура = один замер); детект событий чата через `ChatEventDetector`: свержение короля / отвал лидера — сравнение топ-1 до и после замера (`KingOfChatAsync`). Усекает DisplayName до 128 символов перед Create/Rename (лимит колонки — только метаданные). |
| `Program` | ~50 строк ручной композиции. |

Поток замера — общее ядро `MeasureAsync` (кнопка и шорткаты `/grow_*`): грузим/создаём
`Member` → король «до» → `member.Measure(...)` → `PhraseEngine.Compose(...)` → `SaveChanges` →
показ текста (кнопка редактирует сообщение с клавиатурой, шорткат шлёт новое). События чата —
отдельным шагом `ComposeEventsAsync` (король «после» свежим контекстом) уже ПОСЛЕ показа:
замер закоммичен, и сбой запроса короля не должен оставить игрока без текста результата.

Для `/cut` бот хранит в памяти до 256 активных запросов. Ключом служит пара
`(ChatId, UserId)`, значением — ID сообщения с кнопками и число замеров на момент запроса.
Бот принимает решение владельца только для последней клавиатуры и только один раз.
После перезапуска нужен новый запрос. При подтверждении `Member.Cut` проверяет число
замеров и текущий размер, затем сбрасывает длину и взводит `BeyondUniverseArmed`.

## 4. Схема БД (таблица `members`)

| Колонка | Тип | Примечание |
|---|---|---|
| ChatId + UserId | bigint, PK | составной ключ |
| DisplayName | varchar(128) | кеш для /top и событий |
| LogLength | double precision | единственная игровая величина (x) |
| LastMeasuredOn | date (DateOnly) | календарный день по Москве |
| BeyondUniverseArmed | boolean | гистерезис события «за пределы» |
| TotalMeasurements / TotalFalls | integer | для фраз («это твой 5-й отвал, коллекционируешь?») |
| MaxLogLength | double precision | личный рекорд — для фраз, не рейтинг |
| RecentPhraseIds / RecentComparisonIds | text[] | кольца анти-повтора (нативные массивы Npgsql) |
| CreatedAtUtc | timestamptz | писать только `DateTimeKind.Utc` — иначе Npgsql бросит |

БД: `galacdick` на локальном PostgreSQL, подключение через unix-сокет (peer-auth под
пользователем ОС). Строка подключения — env `GALACDICK_DB_CONNECTION`, по умолчанию
`Host=/var/run/postgresql;Database=galacdick`. Тесты слоя данных создают на том же сервере
временную БД `galacdick_test_<guid>` на каждый тест и дропают её за собой.

## 5. Команды разработки (только dotnet CLI — решение)

```bash
dotnet new sln -n galacdick
dotnet new console -n Galacdick -o src/Galacdick && dotnet sln add src/Galacdick
dotnet add src/Galacdick package Telegram.Bot
dotnet add src/Galacdick package Npgsql.EntityFrameworkCore.PostgreSQL
dotnet add src/Galacdick package Microsoft.EntityFrameworkCore.Design
dotnet new tool-manifest && dotnet tool install dotnet-ef
dotnet ef migrations add Initial --project src/Galacdick
dotnet build / dotnet run --project src/Galacdick
```

Настройка бота у BotFather: `/newbot` (username с `bot`-суффиксом); меню команд бот
регистрирует сам при старте (`SetMyCommands` в Program.cs), `/setcommands` у BotFather не
нужен. Privacy mode можно **оставить включённым** — боту хватает команд и callback'ов.

## 6. Вспомогательные проекты (решено: делаем оба)

- **`tools/Galacdick.Sim`** — консолька: N виртуальных игроков × M дней на реальном
  `GrowthEngine`, вывод метрик против acceptance-таблицы диздока §7. Тюнинг стены — только
  через неё.
- **`tests/Galacdick.Tests`** — xUnit: математика движка (границы, пол, гистерезис),
  склонения, форматтер, валидация ресурсов.
- Оба не тянут зависимостей в основной проект.
