# Throughline — інструкції для Claude

Відповідай українською. Автор працює лише з .NET.

## Що це

Throughline — контроль змін наміру для невеликої команди (BA, PM, розробники, QA, клієнт): ланцюг ціль → вимога → історія → критерій → задача → тест → код, де кожна зміна видима з аналізом впливу, а розходження з кодом знаходяться з git і CI. Аналіз впливу детермінований (обхід графа); AI додається поверх: готує зміну, а вноситься вона лише після погодження людьми, яких стосується. Середовище — єдине джерело *наміру* (навіщо, що, як перевірити, хто вирішив); код і git лишаються правдою про поведінку й стан. Бачення й ролі — у README.

Зараз у репозиторії: формат файлу **throughline/1** — ланцюг бачення (ролі, цілі з пріоритетом, словник) → User Stories → критерії приймання → задачі, поряд — вимоги (`functional`/`quality`/`constraint`/`interface`), рішення (короткі ADR: контекст, вибір, `rationale`, `consequences`, заміна через `supersedes`), Definition of Done, правила проєкту (`conventions`: стек, межі, стандарти — контекст для агентів), команда (`team`: люди, логін `github`, посади `roles`; `owner` і `escalate_to` називають посаду, а не людину); без дат, оцінок і статусу — сайт на Blazor WebAssembly, що показує ланцюг і розриви в ньому, і утиліта `throughline` (`src/Throughline.Cli`): `check` і `impact` — аналіз впливу між двома версіями (`Impact` у Core: намір, виконання, контекст; зачеплені історії й задачі; хто погоджує), який CI пише в підсумок PR; команда `state` — стан робіт з історії git (`ProjectState` у Core: задачі зроблені / в роботі, критерії, історії, підозрілі зв'язки, розходження з планом; `GitHistory` у `src/Throughline.Git` читає git, запускаючи його в корені репозиторію документа); команда `tests` — тести як ланка (`TestCoverage` у Core: позначки `[Trait("AC", "US-08/AC-2")]` у коді, результати .trx, критерії без тестів, позначки на неіснуючі критерії); команда `pr` — коментар до PR (`PullRequestReport` у Core: вплив, задачі PR і попередження щодо них, стан після злиття, тести; CI оновлює той самий коментар за позначкою `<!-- throughline -->`); сайт показує стан і тести, якщо в теці поруч лежать `throughline.state.json` і `throughline.tests.json` (CI кладе їх в артефакт `throughline-state`); команда `codeowners` — `.github/CODEOWNERS` з графа (`CodeOwners` у Core: тека — власник бачення, `decisions.thrln` — власники рішень, історія — її власник, `tasks/` — без власника; логіни з `team`; лише частина між `# >>> throughline` і `# <<< throughline`; CI перевіряє `--check`); MCP-сервер `throughline-mcp` (`src/Throughline.Mcp`, офіційний C# SDK, stdio, лише читання): `task_context` (зі станом і тестами критеріїв і розділом «Кого питати»: власник історії й відкритих рішень, `escalate_to`, люди з `team` через `Teams.Who`) і `ready_tasks` з урахуванням стану з git, `state`, `tests`, `check`, `impact` — текст будує `AgentContext` у Core. Логіка з `Throughline.Core` (`Validator`, `Chain`, `DocumentEdits`) — основа сервісу для агентів, тому вона не залежить від UI.

## Джерела правди

- `spec/SPEC.md` і `spec/throughline.schema.json` — формат. Зміна правил: спершу специфікація й схема, потім код і тести.
- `samples/roombooking/` — еталон, тека за розділом «Зберігання» (`project.thrln`, `requirements.thrln`, `decisions.thrln`, `team.thrln` — команда з трьох людей без логінів, по файлу на історію в `stories/` і на задачу в `tasks/`; розширення кожного файлу документа — `.thrln` (`DocumentFolder.Extension`), синтаксис — YAML): перевіряється без жодної помилки й попередження, ланцюг зафіксовано тестами (`RoomBookingChainTests`): 5 ролей, 4 цілі, 25 вимог (14/9/1/1), 19 історій, 56 критеріїв, 41 задача у 8 кроках (ширина 1, 5, 8, 10, 12, 3, 1, 1); кожен критерій закрито задачею, кожну вимогу перевірено чи обслуговано.
- Дат, тривалостей, статусу у форматі немає свідомо: стан обчислюється з git, час для PM — окремий шар поверх формату. Можливості (`provides`/`requires`) не повертати: залежності між задачами — лише `after`, порядок рахує `Schedule`.

## Команди

```bash
dotnet build Throughline.slnx
dotnet test Throughline.slnx
dotnet run --project src/Throughline.Web
cd src/Throughline.Auth && func start   # функція входу; local.settings.json з local.settings.example.json
dotnet run --project src/Throughline.Cli -- check samples/roombooking
dotnet run --project src/Throughline.Cli -- impact <base> <head>
dotnet run --project src/Throughline.Cli -- state samples/roombooking throughline.state.json
dotnet run --project src/Throughline.Cli -- tests samples/roombooking . --trx TestResults --out throughline.tests.json
dotnet run --project src/Throughline.Cli -- pr <base> <head> --branch <гілка> --commits <base>..<head> --src . --trx TestResults
dotnet run --project src/Throughline.Cli -- codeowners samples/roombooking [--check]   # з кореня репозиторію
```

## Правила коду

- `Throughline.Core` не має пакетних залежностей. YAML живе в `Throughline.Yaml`, UI — у `Throughline.Web`.
- Кожен рівень посилається лише вгору: історія → роль (`as`) і цілі; критерій → вимоги (`checks`); задача → критерії (`covers`, завжди `US-08/AC-2`), вимоги, пункти DoD. Зворотні зв'язки рахує `Chain` — не дублюй їх у моделі.
- «Що» (історії, критерії) веде власник, «як» (задачі, кроки) — виконавець; одна задача — одна гілка — один PR. Кроки (`steps`) — без назв класів і методів.
- Префікс ідентифікатора вимоги відповідає виду (`RequirementRules.Kinds`; схема каже те саме — тримай їх однаковими). Українські назви — `Texts` у Web.
- Сайт має екрани для ролей (`View.Screens`: «Огляд» для PM — `OverviewScreen` на `Overview` з Core, вкладка за замовчуванням; «Рішення» для власника — `DecisionsScreen`: варіант рішення показує вплив через `Impact.Compare` з копією документа (`DocumentJson.Copy`), запис — `DocumentEdits.Decide`, лише для відкритого рішення; ухвалене замінюють новим через `supersedes`; «Задачі» для розробника — `TasksScreen` на `TaskBoard` з Core: в роботі, готові, чекають рішення, відкриються наступними, повний контекст задачі й копія `AgentContext.ForTask` для агента; «Перевірка» для QA — `ChecksScreen` на `Checklist` з Core: кожен критерій зі станом тестів і роботи, спершу те, що падає, і злите без зелених тестів; «Для клієнта» — `ClientScreen` на `ClientBrief` з Core: відкриті питання для вибраної людини (спершу той, кому ескалюють, потім власник продукту), цілі простими словами з їх станом, ухвалені рішення, `out_of_scope`; на екранах «Рішення» і «Задачі» свій елемент показано на екрані, решта — у бічній панелі) і інструменти над усім ланцюгом (`View.Tools`: «Зв'язки» на `ColumnGraph`, «Редактор»; у URL `?tab=links|editor`; окремої вкладки «План» немає — кроки є на «Огляді» й у «Задачах», старе `?tab=plan` відкриває «Задачі»). Верхня панель — один ряд: вкладки екранів, кнопка «Запропонувати зміни», меню «Хто ви?» (є, коли в документі є `team`: людина з команди — `localStorage` `throughline.me` за іменем, або за логіном GitHub після входу; «мої питання» — `Inbox` у Core: відкриті рішення її посад, як власника чи через `escalate_to`, і підозрілі зв'язки в її історіях; без `?tab=` сайт відкриває її екран — лише ескалації → «Для клієнта», власник → «Рішення» на першому своєму питанні або «Огляд», решта → «Задачі»; «Рішення» і «Для клієнта» починають з її посади), меню документа (звідки відкрито: GitHub, тека, файл, приклад; завантажити) і меню «Інструменти»; вужче 1100 px вкладки стають списком і вибраний елемент за ключем (`?node=story:US-08`, `req:`, `ac:US-08/AC-2`, `task:`, `goal:`, `role:`, `dec:`, `dod:`, `term:`, `vision`). Джерело — редагований `ThroughlineDocument`: після кожної зміни його пишуть у JSON і перевіряють заново (`Changed()` в `App`), а текст YAML отримують через `DocumentYamlWriter` (без YamlDotNet; рядки, що читач YAML прийняв би за число чи bool, беруться в лапки — тест повного кола в `YamlWriterTests`). Перейменування — лише через `DocumentEdits`, щоб посилання не обривались. Документ — один файл або тека: `DocumentYaml.LoadFiles` збирає теку через `DocumentFolder` (кожна проблема називає свій файл, `Diagnostic.File`), `DocumentYamlWriter.WriteFolder` пише її назад; сайт відкриває теку (`throughline.readFiles`), показує в редакторі YAML файлу вибраного елемента і завантажує теку архівом. Чернетка — `localStorage` (`throughline.saveDraft`, ключ `throughline.draft`, усі файли одним JSON).
- GitHub: `Throughline.GitHub` (без пакетів, лише `HttpClient`) — `GitHubApi` (репозиторії встановлень застосунку, `Load` документа з гілки, `Propose` — гілка + коміт + PR, `Push` — ще коміт у гілку PR, `CiFiles` — стан і тести з останнього артефакту `throughline-state` гілки), `FileChanges.Between` (файл змінено, лише якщо його зміст після читання YAML інший — інакше PR переписав би всі файли й стер коментарі), `OAuth` (посилання на вхід, обмін коду). `Throughline.Auth` — Azure Function `POST /api/token`: тримає секрет GitHub App, відповідає лише `AllowedOrigins`; поряд `POST /api/state` — артефакт CI з токеном людини (сховище артефактів не дає браузеру CORS), браузер питає її через `CiState`; заголовки CORS дає хост Functions (CORS у порталі, `Host.CORS` локально), не код — інакше вони дублюються. На сайті — `GitHubSession` (токен у `sessionStorage`, налаштування `GitHub:ClientId|AuthUrl|AppSlug` в `wwwroot/appsettings.json`, у Pages їх вписує `pages.yml` зі змінних репозиторію; порожні — кнопок GitHub немає) і `GitHubDialog`; зв'язок документа з репозиторієм і PR — `localStorage` `throughline.github.source`; документ з GitHub після відкриття й перезавантаження сам бере стан з CI (меню документа — «Оновити стан з CI»), застосунку потрібен дозвіл Actions (читання). Тести — `GitHubTests` з підставним GitHub.
- Повідомлення перевірки — українською, з кодом (`unknown-acceptance`, `not-planned`…) і шляхом у файлі. Помилка — те, що зламано; попередження — розрив у ланцюгу. Нове правило = код у `Validator`, рядок у таблиці `spec/SPEC.md`, тест у `RulesTests`.
- `TreatWarningsAsErrors` увімкнено.

## Пастки Blazor у цьому проєкті

- Числа в SVG — лише через `Svg.N(...)` (інваріантна культура), інакше кома зламає координати.
- `<text>` у Razor — службовий тег: SVG-`<text>` усередині `@foreach`/`@if` обгортай у `<g>`.
- Параметр компонента типу `string` без `@` передається як літерал: пиши `Focus="@Focus"`, не `Focus="Focus"`.
- `InvariantGlobalization` увімкнено: не використовуй `CultureInfo.GetCultureInfo("uk-UA")`.
- Властивість з іменем типу (`Vision Vision`) ламає зіставлення з шаблоном `case Vision v`: називай такі властивості інакше (`EnsureVision`).

## Що далі (беклог)

Узгоджено, у такому порядку (спершу специфікація, потім код):

- [ ] **Екрани для ролей** — по одному, за макетом (https://claude.ai/artifact/VttdqsnGWA8qNsutSQZZ3F): ~~Огляд (PM)~~, ~~Рішення (власник/BA)~~, ~~Задачі (розробник)~~, ~~Перевірка (QA)~~ (ручна перевірка — ще не вирішено, ймовірно рядком `Verified:` у коміті), ~~Для клієнта~~. Граф лишається інструментом.
- [ ] **Редактор робить PR.** ~~Сайт через GitHub App створює гілку й PR зі змінами з редактора~~ (код є; лишилось зареєструвати застосунок і розгорнути функцію — README, «Вхід через GitHub»). Далі: хто є хто — ~~формат `team` (`team.thrln`, правила `unknown-owner`, `bad-login`, `duplicate-person`)~~, ~~CODEOWNERS із графа~~, ~~люди в «хто погоджує» коментаря PR~~ (`ImpactReport.Who`), ~~на сайті — «мої питання» й екран за замовчуванням за посадою~~, ~~MCP~~.

Далі:

- [ ] Агент: чернетка пропозиції зміни з опису природною мовою (дельти й вплив); LLM-перевірки (неоднозначність, суперечності) — коментарі до PR, не блокують злиття; детерміновані перевірки — блокують.
- [ ] Погодження власників зачеплених історій через CODEOWNERS, згенерований із графа (`codeowners` є; лишилось увімкнути «Require review from Code Owners» у проєкті команди).
- [ ] Час для PM — окремий шар (бажані дати цілей чи релізів, прогноз із темпу злиття PR).
- [ ] Перевірка файлу за JSON Schema у браузері; посилання на файл через URL (`?src=`).
