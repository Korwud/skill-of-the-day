# Core — общие компоненты backend

Это библиотека, не самостоятельный сервис или Docker-контейнер. Содержит:

- `Configurations`: фабрика подключений PostgreSQL и обработка
  `ConnectionStrings:DefaultConnection` с переопределением `Database:Password`.
- `Web`: общая настройка контроллеров, Swagger и middleware для использующих её API.
- `Observability`: `AddServiceTelemetry` и `UseServiceRequestLogging` для журналов,
  HTTP-метрик, TraceId и экспорта OTLP в Aspire.

Код прежнего `observability/ServiceDefaults` перенесён в `Core.Observability`.
Все ссылки проектов и Dockerfile обновлены; отдельный проект ServiceDefaults удалён.
Скриншоты, документация и интеграционные тесты Aspire остаются в `observability/`
и в Docker-образы не копируются. Бизнес-логика и таблицы принадлежат сервисам.

Версии пакетов заданы в `backend/Directory.Packages.props`. Даже образы API Gateway
и старого Auth вне `backend/` копируют этот файл вместе с `backend/Shared/Core`.
Контекст сборки таких Dockerfile — корень репозитория.

Проверка общей библиотеки: сборка `backend/Skill-of-the-day.sln`, Docker-сборки API,
`node --test observability/tests/telemetry.test.mjs` после запуска основного Compose,
а также сквозные проверки вакансий и справочников. Тест Aspire создаёт и удаляет
свой временный аккаунт.
