# Правило определения уровня вакансии

Небольшая библиотека без внешних зависимостей. Одно правило используется
VacancyProcessingService при создании события и VacancyService при чтении старых
событий без определённого уровня. Отдельный контейнер ей не нужен.

Версия: `hh-title-level-v1`. Источник — только название вакансии HH `name`.
HH `experience.id/name` описывает стаж и сохраняется отдельно. Диапазон стажа
не переводится в Junior/Middle/Senior. Описание и навыки не входят в правило.

| Уровень | Явные обозначения в названии |
| --- | --- |
| `intern` | Intern, Internship, Trainee, стажёр/стажер, стажировка |
| `junior` | Junior, Jr, джун, джуниор, младший/младшая |
| `middle` | Middle, мидл, миддл |
| `senior` | Senior, Sr, сеньор, синьор, старший/старшая |

Регистр и совместимые формы Unicode нормализуются. Совпадает целое слово;
`Internal`, `Seniority`, `SRE` и `Junior2` не являются грейдом. `Middle+` относится
к Middle, повтор Junior/Junior+ — к Junior. Разные уровни в одном названии
(`Middle/Senior`, `Junior-Middle`) дают `unspecified` с причиной
`ambiguous-title-grade`. Обозначение с префиксом «не», not, non или pre также
остаётся неопределённым. Lead, «ведущий», отсутствие грейда или только стаж
сохраняют `unspecified`. Классификация по названию не подтверждает квалификацию
по всем требованиям работодателя.

Новые события несут `level`, `levelClassifierVersion`, `levelClassificationIssue`.
Старые события с `level=unspecified` и без версии получают вычисляемый уровень в
HTTP-проекции; исходный payload и даты срезов не меняются. Ранее заданный уровень
сохраняется. Версия правила выдаётся на уровне среза только при едином значении
для всех его вакансий. При изменении версии MarketAnalyticsService начинает
новую серию трендов для выбранного уровня. Общая серия «Все уровни» сохраняется.

Проверки входят в `VacancyProcessingService/tests/ClassificationTests`,
`VacancyService/tests/Integration` и `MarketAnalyticsService/tests/market.test.mjs`.
