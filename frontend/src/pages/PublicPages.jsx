import { useAuth } from "../components/AuthProvider";
import { request } from "../auth";
import React, { useEffect, useState } from "react";
import {
  directions,
  PUBLIC_SKILL_COUNT,
  requirementTypes,
  countLabel,
} from "../data";
import { Link, RouteExample, TypeTag, LevelSelect, RequirementLegend } from "../components/UI";

import Term from "../components/Term";
import SkillTrends from "../components/SkillTrends";
import { useMarketData, MarketDataState, marketDate } from "../components/MarketData";
import { useCatalog } from "../components/CatalogProvider";
import { authDestination, authPath, skillPath } from "../navigation";
import RegionPicker from "../RegionPicker";
import useMarketFilters from "../components/useMarketFilters";
import { defaultMarketFilters } from "../market-filters";

function MarketCard({ direction, level }) {
  const state = useMarketData({ direction, level });
  const { data } = state;
  return <article className="panel market-card">
    <h3>{directions[direction].name}</h3>
    <MarketDataState {...state} />
    {data && <>
      <p className="slice-date"><Term name="updated" /> · {marketDate(data.snapshotDate)}</p>
      <p><Term name="vacancies" />: {data.total}</p>
      <div className="market-card-heading small"><span>Навык / тип требования</span><span>Вакансий с навыком</span></div>
      {data.ranking.slice(0, PUBLIC_SKILL_COUNT).map(item => <div className="market-card-row" key={item.skill}>
        <div><strong>{item.skill}</strong><TypeTag type={item.category} /></div>
        <span className="market-count"><span className="sr-only">{countLabel(item.category)}: </span>{item.count}</span>
      </div>)}
      {!data.ranking.length && <p className="empty-message">Для выбранного уровня пока нет учтённых ключевых навыков.</p>}
      {data.excludedVacancies > 0 && <p className="small muted">Не учтено вакансий: {data.excludedVacancies}. Вакансия не соответствует направлению, список ключевых навыков пуст или содержит неизвестные навыки либо вакансия исключена вручную.</p>}
    </>}
  </article>;
}
function MarketCards({ level = "all" }) {
  return <div className="three-columns market-cards">
    {Object.keys(directions).map(direction => <MarketCard key={direction} direction={direction} level={level} />)}
  </div>;
}
export function Landing() {
  const [level, setLevel] = useState("all");
  return (
    <>
      <section className="hero">
        <div className="container hero-grid">
          <div className="hero-copy">
            <span className="eyebrow">Личный roadmap по требованиям рынка</span>
            <h1>
              Ваш следующий навык.
              <br />
              Больше возможностей.
            </h1>
            <p>
              Сравните требования вакансий со своими навыками и составьте
              персональный план изучения.
            </p>
            <div className="actions">
              <Link to="plan" className="button inverse">
                Составить мой план
              </Link>
              <Link to="market" className="button on-dark">
                Посмотреть статистику
              </Link>
            </div>
            <p className="small hero-steps">
              Ваши навыки → требования вакансий → личный план
            </p>
          </div>
          <RouteExample />
        </div>
      </section>
      <section className="container principles three-columns">
        {[
          [
            "01",
            "Учитываем исходные навыки",
            "Выберите направление, регион и отметьте изученные навыки.",
          ],
          [
            "02",
            "Показываем прирост охвата",
            "Показываем, как шаг влияет на охват. Отдельный навык может не открыть новых вакансий.",
          ],
          [
            "03",
            "Объясняем основания",
            "Откройте вакансии, на требованиях которых построена рекомендация.",
          ],
        ].map(([number, title, description]) => (
          <article className="feature-card" key={number}>
            <span className="feature-number">{number}</span>
            <h2>{number === "02" ? <Term name="gain">{title}</Term> : title}</h2>
            <p>{description}</p>
          </article>
        ))}
      </section>
      <section className="container section">
        <div className="section-heading">
          <h2>Сводная статистика по направлениям</h2>
          <Link to="market" className="button secondary">
            Подробная статистика
          </Link>
        </div>
        <div className="public-scope">
          <p className="small muted">По сохранённым вакансиям HH</p>
          <LevelSelect value={level} onChange={setLevel} />
        </div>
        <MarketCards level={level} />
      </section>
      <section className="container cta">
        <h2>Ваш план развития — на основе требований вакансий.</h2>
        <Link to="plan" className="button inverse">
          Открыть мой roadmap
        </Link>
      </section>
    </>
  );
}
export function Market() {
  const { catalog } = useCatalog();
  const codes = new Map(catalog.skills.map(skill => [skill.name, skill.code]));
  const [{ direction, level, region, type, query }, changeFilters] = useMarketFilters();
  const state = useMarketData({ direction, level, region, type, query });
  const { data } = state;
  const keySkillsOnly = ["hh-key-skills-v1", "hh-key-skills-auto-v2"].includes(data?.classifierVersion);
  useEffect(() => { if (keySkillsOnly && type !== "all") changeFilters({ type: "all" }); }, [keySkillsOnly, type]);
  return <section className="container page">
    <h1>Какие навыки нужны работодателям</h1>
    {data && <div className="market-summary">
      <p className="slice-date"><Term name="updated" /> · {marketDate(data.snapshotDate)}</p>
      <p><Term name="vacancies" />: {data.total}</p>
    </div>}
    <div className="market-filters">
      <label>Направление<select aria-label="Направление" value={direction} onChange={event => {
        changeFilters({ direction: event.target.value, region: "all" });
      }}>{Object.entries(directions).map(([key, value]) => <option value={key} key={key}>{value.name}</option>)}</select></label>
      <RegionPicker single selected={region === "all" ? [] : [region]} onChange={values => changeFilters({ region: values[0] || "all" })} />
      <LevelSelect value={level} onChange={level => changeFilters({ level })} />
      {!keySkillsOnly && <label><span><Term name={type === "all" ? "classification" : type}>Тип требования</Term></span>
        <select aria-label="Тип требования" value={type} onChange={event => changeFilters({ type: event.target.value })}>
          <option value="all">Все типы требований</option>
          {Object.entries(requirementTypes).map(([key, name]) => <option value={key} key={key}>{name}</option>)}
        </select>
      </label>}
    </div>
    <div className="market-filter-actions">
      <p className="small muted">Фильтры сохранены в адресе страницы — ссылку можно скопировать и отправить.</p>
      <button type="button" className="button secondary compact" onClick={() => changeFilters(defaultMarketFilters)}>Сбросить фильтры статистики</button>
    </div>
    <RequirementLegend keySkillsOnly={keySkillsOnly} />
    <section className="panel ranking">
      <h2>Рейтинг навыков выбранного среза</h2>
      <input type="search" aria-label="Поиск навыка" placeholder="Найти навык…" maxLength={120} value={query} onChange={event => changeFilters({ query: event.target.value })} />
      <MarketDataState {...state} />
      {data && <div className="ranking-list">
        {data.ranking.map(item => <article className="ranking-row" key={item.skill}>
          <strong>{item.skill}</strong><TypeTag type={item.category} />
          <span><Term name={item.category === "mentioned" ? "mention" : "requirement"}>{countLabel(item.category)}</Term>: {item.count}</span>
          <span className="small">{item.delta === null ? "Пока один срез" : `${item.delta > 0 ? "+" : ""}${item.delta} к срезу ${marketDate(data.previousSnapshotDate)}`}</span>
          {codes.has(item.skill) && <Link to={skillPath(direction, codes.get(item.skill))} className="text-link">Учесть в плане ↗</Link>}
        </article>)}
        {!data.ranking.length && <p className="empty-message">{data.total ? "Навык не найден. Измените поиск." : "Нет вакансий для расчёта по выбранным фильтрам."}</p>}
      </div>}
    </section>
    {data && <>
      {data.excludedVacancies > 0 && <p className="notice">Не учтено вакансий: {data.excludedVacancies}. Вакансия не соответствует направлению, список ключевых навыков пуст или содержит неизвестные навыки либо вакансия исключена вручную.</p>}
      {data.unspecifiedLevelCount > 0 && <p className="small muted">У {data.unspecifiedLevelCount} вакансий уровень не определён. Они доступны при выборе «Уровень не указан» или «Все уровни».</p>}
      <SkillTrends snapshots={data.trends} intervalDays={data.updateIntervalDays} />
    </>}
    <div className="notice">Рейтинг показывает навыки сохранённых вакансий HH. Персональный порядок изучения зависит от ваших навыков.</div>
    <div className="actions end"><Link to="plan" className="button">Перейти к персональному roadmap</Link></div>
  </section>;
}
export function Auth({ mode }) {
  const [message, setMessage] = useState(""),
    [show, setShow] = useState(false),
    [policy, setPolicy] = useState(null),
    [policyError, setPolicyError] = useState(""),
    [policyAttempt, setPolicyAttempt] = useState(0),
    [registered, setRegistered] = useState(false);
  const register = mode === "register",
    reset = mode === "reset";
  const { login } = useAuth();
  const [pending, setPending] = useState(false);
  useEffect(() => {
    let active = true;
    setPolicyError("");
    request("/config", undefined, { method: "GET" })
      .then((value) => {
        if (typeof value?.requireConfirmedEmail !== "boolean")
          throw new Error("Не удалось загрузить настройки регистрации.");
        if (active) setPolicy(value);
      })
      .catch((error) => {
        if (active) setPolicyError(error.message);
      });
    return () => { active = false; };
  }, [policyAttempt]);
  async function submit(event) {
    event.preventDefault();
    if (register && !policy) return;
    const element = event.currentTarget;
    const form = new FormData(element);
    if (register && form.get("password") !== form.get("repeat")) {
      setMessage("Пароли не совпадают. Проверьте повтор пароля.");
      return;
    }
    setPending(true);
    setMessage("");
    try {
      const email = form.get("email").trim(),
        password = form.get("password");
      if (reset) {
        await request("/forgot-password", { email });
        setMessage(
          "Если адрес зарегистрирован и восстановление доступно, письмо для восстановления отправлено.",
        );
      } else if (register) {
        await request("/register", { email, password });
        setMessage(
          policy.requireConfirmedEmail
            ? "Если адрес доступен для регистрации, мы отправили письмо. Подтвердите почту перед входом."
            : "Можно сразу войти с указанной почтой и паролем. Для существующего аккаунта используйте прежний пароль.",
        );
        setRegistered(true);
      } else {
        await login(email, password);
        location.hash = authDestination(location.hash);
      }
      element.reset();
    } catch (error) {
      setMessage(error.message);
    } finally {
      setPending(false);
    }
  }
  async function resend(event) {
    const email = new FormData(
      event.currentTarget.closest("section").querySelector("form"),
    )
      .get("email")
      .trim();
    if (!email) {
      setMessage("Введите почту в поле выше.");
      return;
    }
    setPending(true);
    try {
      await request("/resend-confirmation", { email });
      setMessage("Если почта ожидает подтверждения, новое письмо отправлено.");
    } catch (error) {
      setMessage(error.message);
    } finally {
      setPending(false);
    }
  }
  return (
    <section className="container auth-page">
      <div className="auth-story">
        <h1>
          Сегодня — навык.
          <br />
          Завтра — возможность.
        </h1>
        <p>
          Ваш план начинается с того, что вы уже знаете. Отметьте навыки и
          двигайтесь по roadmap.
        </p>
        <section className="auth-mini-route">
          <h2>От основ — к следующей возможности</h2>
          <div>
            {["SQL", "REST API", "Git"].map((skill, i) => (
              <React.Fragment key={skill}>
                {i > 0 && (
                  <span className="mini-arrow" aria-hidden="true">
                    →
                  </span>
                )}
                <article>
                  <strong>{skill}</strong>
                  <span className="small">Шаг {i + 1}</span>
                </article>
              </React.Fragment>
            ))}
          </div>
          <p className="small">Демо: <Term name="coverage">охват</Term> 20% → 35% → 60% → 80%</p>
        </section>
      </div>
      <section className="panel auth-card">
        <h2>
          {reset
            ? "Восстановите доступ"
            : register
              ? "Создайте профиль"
              : "С возвращением"}
        </h2>
        <p>
          {reset
            ? "Укажите электронную почту"
            : register
              ? "Ваш первый шаг к roadmap"
              : "Войдите в свой аккаунт"}
        </p>
        {!reset && (
          <nav className="segments" aria-label="Вход и регистрация">
            <Link
              to={authPath("login", location.hash)}
              className={!register ? "button" : "button secondary"}
              aria-current={!register ? "page" : undefined}
            >
              Вход
            </Link>
            <Link
              to={authPath("register", location.hash)}
              className={register ? "button" : "button secondary"}
              aria-current={register ? "page" : undefined}
            >
              Регистрация
            </Link>
          </nav>
        )}
        {policyError && (
          <div role="alert" className="notice">
            <p>{policyError}</p>
            <button type="button" className="text-link" onClick={() => setPolicyAttempt((value) => value + 1)}>
              Повторить загрузку настроек
            </button>
          </div>
        )}
        {register && policy?.requireConfirmedEmail === false && (
          <p className="small">Подтверждение почты не требуется. После регистрации можно сразу войти.</p>
        )}
        <form onSubmit={submit}>
          <label>
            Электронная почта
            <input
              type="email"
              name="email"
              autoComplete="email"
              required
              placeholder="alex@example.test"
            />
          </label>
          {!reset && (
            <>
              <label>
                Пароль
                <div className="password-field">
                  <input
                    aria-label="Пароль"
                    name="password"
                    type={show ? "text" : "password"}
                    required
                    minLength={register ? 12 : 1}
                    maxLength={128}
                    autoComplete={
                      register ? "new-password" : "current-password"
                    }
                  />
                  <button type="button" onClick={() => setShow(!show)}>
                    {show ? "Скрыть" : "Показать"}
                  </button>
                </div>
              </label>
              {register && (
                <label>
                  Повторите пароль
                  <input
                    name="repeat"
                    type="password"
                    required
                    minLength={12}
                    maxLength={128}
                    autoComplete="new-password"
                  />
                </label>
              )}
            </>
          )}
          <button className="button full" disabled={pending || (register && !policy)}>
            {pending
              ? "Подождите…"
              : reset
                ? "Отправить ссылку"
                : register
                  ? "Зарегистрироваться"
                  : "Войти"}
          </button>
        </form>
        {!reset && !register && (
          <Link to={authPath("reset", location.hash)} className="button secondary full">
            Забыли пароль?
          </Link>
        )}
        {message && (
          <p role="status" className="notice">
            {message}
          </p>
        )}
        {register && registered && policy?.requireConfirmedEmail === false && (
          <Link to={authPath("login", location.hash)} className="button full">Перейти ко входу</Link>
        )}
        {register && (
          <p className="small muted">
            Пароль от 12 до 128 символов. Подойдёт длинная фраза.
          </p>
        )}
        {!reset && policy?.requireConfirmedEmail && (
          <button
            type="button"
            className="text-link"
            disabled={pending}
            onClick={resend}
          >
            Отправить подтверждение почты повторно
          </button>
        )}
      </section>
    </section>
  );
}
