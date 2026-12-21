# VacancyService: сохранение и выдача срезов

Первый этап подключения реальных вакансий к рекомендациям. Цепочка:
`VacancyCollectorService → vacancies.raw → VacancyProcessingService → vacancies.processed → VacancyService → PostgreSQL → RecommendationService`.

## Готовность

Сохраняются обработанные данные, теги навыков, направление поиска, регион,
удалённая работа и UUID сбора. Связь со срезом хранится в PostgreSQL, а не в памяти.
Вакансия, срез и связи `vacancy_skills` записываются одной транзакцией. Числовые ID
подготавливает Kafka-обработчик SkillService; VacancyService получает их через
внутренний HTTP API, ожидая готовности. Повторы Kafka не создают дубли.
Подробный контракт — [SkillService/VACANCY-INGESTION.md](../SkillService/VACANCY-INGESTION.md).

HTTP-контракт совместим с `HttpVacancySource` RecommendationService. Алгоритм
рекомендаций уже нормализует коды, названия и синонимы через каталог SkillService.
Прямой зависимости от проектов или таблиц SkillService у VacancyService нет.

VacancyProcessingService классифицирует требования правилами `rules-v1`, используя
названия и синонимы из HTTP-справочника SkillService. Явные распознанные требования
передаются как канонические коды в `required`, `desired`, `mentioned`.
HH `key_skills` сами по себе не считаются обязательными требованиями. Сложные и
неразобранные случаи имеют `structureRecognized: false` и исключаются из охвата.
Пустой план не означает отсутствие требований у работодателя.
Правила, ограничения и контракт для бэкенда — в
[VacancyProcessingService/README.md](../VacancyProcessingService/README.md).

Обычный `compose.yaml` включает реальный HTTP-источник и всю цепочку сбора.
При его ошибке подмены на Demo нет. `compose.vacancies.yaml` — совместимость со старыми командами.

## Запуск

Из корня репозитория:

```sh
docker compose up -d --build
```

- Сайт: http://127.0.0.1:8080.
- Swagger коллектора: http://127.0.0.1:8083/swagger/index.html.
- Swagger срезов: http://127.0.0.1:8082/vacancies/swagger/index.html.
- Aspire: http://127.0.0.1:18888. HTTP-запрос RecommendationService к VacancyService
  сохраняет общий TraceId; Kafka-трассировка фоновой обработки пока не добавлена.

Автоматический сбор по умолчанию отключён: запуск окружения сам по себе не
обращается к hh.ru. Укажите подходящий `HH_USER_AGENT` и при необходимости
`HH_AUTHORIZATION` локально в `.env`, затем вызовите в Swagger
`POST /api/v1/collector/collect`. Одновременно допускается один сбор, повторный
запуск возвращает `409`. Обработка и сохранение выполняются асинхронно после публикации.

Для фонового обновления задайте `VACANCY_SCHEDULED_COLLECTION=true` и
пересоздайте коллектор. Интервал — **пять дней**; первый сбор выполняется сразу.

До первого успешного сбора сайт показывает недоступность данных. При `403` от HH
коллектор отвечает `503` с предложением проверить доступ приложения и настройки
`HH_USER_AGENT` / `HH_AUTHORIZATION`. Ключи указываются только в локальном `.env`.
В `HH_AUTHORIZATION` записывается сам токен без префикса `Bearer` — его добавляет
коллектор. После изменения настроек: `docker compose up -d vacancy-collector-service`.

## Завершённость и повторы

В обоих Kafka-топиках используются `type: vacancy` и `type: snapshot-completed`.
Общие поля: `snapshot` (UUID), `direction` (направление поиска), `collectedAt`
(UTC, начало сбора). Маркер содержит `expectedVacancies`: число уникальных
успешно опубликованных вакансий этого направления. Он проходит через обработчик.

Срез доступен после получения маркера и ровно указанного числа уникальных
вакансий. Маркер может обогнать данные другой Kafka-партиции. До завершения
нового среза выдаётся предыдущий завершённый. Если его нет — `503`.
Завершённый нулевой срез возвращает `200` и пустой массив. Ошибка получения
подробностей или неожиданный обрыв страниц не закрывает срез.

Уникальность — `(snapshot UUID, direction, external vacancy ID)`. Одна вакансия
может принадлежать разным направлениям и новым срезам. Повторный маркер с другим
числом записей и новые записи сверх объявленного числа отвергаются.

Направления сопоставляются с текущими кодами профиля: `Системный аналитик → analyst`,
`C# разработчик → csharp`, `Тестировщик → qa`; канонические коды также принимаются.
Числовые HH professional role IDs не подменяют направление поиска.

Старые сообщения без `direction` пропускаются с записью в журнал: требуется
новый запуск сбора. Исторические строки БД сохраняются, но без метаданных
завершения не выдаются как готовый срез.

## API

`GET /vacancies/snapshots/latest?direction=analyst`:

```json
{
  "schemaVersion": 1,
  "snapshotId": "331063b2-7d54-4ed8-b5d7-f8988557ff48",
  "collectedAt": "2026-12-20T08:00:00+00:00",
  "vacancies": [{
    "id": "123", "direction": "analyst", "title": "Системный аналитик",
    "level": "unspecified", "region": "Москва", "remote": true,
    "required": [], "desired": [], "mentioned": ["SQL", "Git"],
    "url": "https://hh.ru/vacancy/123", "structureRecognized": false,
    "excluded": false
  }]
}
```

`direction` обязателен: `analyst`, `csharp`, `qa`. Лишние и повторные параметры —
`400`; отсутствие завершённого среза или недоступная БД — `503` Problem Details.
Текст вакансии, работодатель и цитаты в ответ не включены. Текст сохраняется во
внутреннем payload для последующей обработки.

До явного определения уровня используется `unspecified`: запись может попасть
только в фильтр «Все уровни». Уровень не выводится из числа лет опыта.
Регион берётся из HH `area.name`; при отсутствии — `Не указан`.
Неподходящие URL не выдаются как ссылки. Ответы имеют `Cache-Control: no-store`.

`GET /vacancies/snapshots/history?direction=analyst&limit=3` возвращает до трёх
завершённых срезов от нового к старому. Применяется тот же критерий завершённости,
что и у latest; частичные срезы не выдаются. При отсутствии срезов возвращается
`[]`, что MarketAnalyticsService показывает как ожидание данных.

`GET /health/live` проверяет процесс, `/health/ready` — БД и новую схему.
Готовность процесса не означает, что первый сбор уже завершён.

## Миграции и конфигурация

Контекст Docker-сборки — корень репозитория. Api, Application, Infrastructure,
Domain сохранены; Application не ссылается на Infrastructure другого сервиса.
Настройки: `ConnectionStrings__DefaultConnection`, `Database__Password`,
`Vacancy__AutoMigrate` (по умолчанию false), `Kafka__Enabled` (по умолчанию true),
`Skills__Address` (по умолчанию `http://skill-service:8080/`).
Режим `--migrate` применяет только миграции VacancyService через `MigrateUp`, без
пересоздания БД. Compose включает автомиграции. Общий старый Migrator не нужен.

Миграция 20261220120000 добавляет метаданные среза, JSON payload, индексы
уникальности и допускает отсутствие необязательных полей HH. Прежние строки и
схемы Auth/Profile/Skill сохраняются. Миграция 20261220151000 добавляет
`skills_resolved`: новые вакансии сохраняются вместе с ID и категориями.
Исторический JSON не меняется. Повторное чтение неизменённого исходного события
заполняет отсутствующие старые связи; завершённые выдачи не перезаписываются.
Если старые события уже удалены Kafka retention, нужен новый сбор для новых срезов.

## Проверки

Нужны .NET 10, Node.js и Docker. Из корня репозитория:

```sh
dotnet build backend/Services/VacancyService/VacancyService.Api/VacancyService.Api.csproj -c Release
dotnet build backend/Services/VacancyService/tests/Integration/Integration.csproj -c Release
dotnet build backend/Services/SkillService/tests/Ingestion/Ingestion.csproj -c Release
node --test backend/Services/VacancyService/tests/snapshot.test.mjs
node --test backend/Services/VacancyService/tests/pipeline.test.mjs
```

Первый набор поднимает отдельную временную PostgreSQL: миграции, исторические
строки, дубли, параллельная доставка, ранний маркер, смена среза, пустой результат,
откат, HTTP/Swagger, перезапуск API и совместимость расчёта рекомендаций.

Второй собирает образы и поднимает отдельный Compose-проект с настоящей Kafka,
коллектором, обработчиком, SkillService и VacancyService с раздельными PostgreSQL.
HH API заменён локальным тестовым HTTP-сервером. Проверяет три направления,
задержку ID, связи с реальными ID навыков и повторную обработку обеими группами
Kafka после сброса offsets. Контейнеры и volumes тестового проекта удаляются после проверки;
основной проект и его БД не используются. Обращений к реальному hh.ru тесты не делают.

Результаты и числа проверок печатаются тестовыми командами; при ошибке сквозной
тест выводит последние журналы сервисов перед удалением временного стенда.
