import React, { useEffect, useRef, useState } from "react";
import { request } from "../auth";
import { directions, formatNumber, safeExternalUrl } from "../data";
import { useCatalog } from "./CatalogProvider";
import { Modal } from "./UI";
import Term from "./Term";

const call = (path, body, options = {}) => request(`/admin/reviews${path}`, body,
  { ...options, service: "vacancies", authenticated: true });
const date = value => new Date(value).toLocaleString("ru-RU", { timeZone: "UTC" });

export default function VacancyReview() {
  const { catalog } = useCatalog();
  const names = new Map(catalog.skills.map(skill => [skill.code, skill.name]));
  const [query, setQuery] = useState(""), [direction, setDirection] = useState("all"),
    [status, setStatus] = useState("all"), [page, setPage] = useState(1), [revision, refresh] = useState(0);
  const [state, setState] = useState({ data: null, error: null, loading: true });
  const [action, setAction] = useState(null), [message, setMessage] = useState("");
  useEffect(() => {
    const controller = new AbortController(); let current = true;
    setState({ data: null, error: null, loading: true });
    const timer = setTimeout(async () => {
      try {
        const params = new URLSearchParams({ query, direction, status, page, pageSize: 25 });
        const data = await call(`?${params}`, undefined, { method: "GET", signal: controller.signal });
        if (!Array.isArray(data?.items) || !Number.isInteger(data.total) || data.total < 0 || !Number.isInteger(data.vacancies))
          throw new Error("Хранилище вакансий вернуло некорректные данные.");
        if (!current) return;
        const last = Math.max(1, Math.ceil(data.total / 25));
        if (page > last) setPage(last);
        else setState({ data, error: null, loading: false });
      } catch (error) {
        if (current && error.name !== "AbortError") setState({ data: null, error, loading: false });
      }
    }, 180);
    return () => { current = false; clearTimeout(timer); controller.abort(); };
  }, [query, direction, status, page, revision]);
  const { data, error, loading } = state;
  async function save(body) {
    await call(`/${encodeURIComponent(action.id)}`, body, { method: "PUT" });
    setAction(null); setMessage("Пометки сохранены на сервере. Новый расчёт плана и статистики учтёт изменения.");
    refresh(value => value + 1);
  }
  function closeAndReload() { setAction(null); refresh(value => value + 1); }
  return <section className="panel vacancy-review" aria-labelledby="vacancy-review-title" aria-busy={loading}>
    <h2 id="vacancy-review-title">Ручная проверка вакансий</h2>
    <p>Последние завершённые сборы по направлениям. Одна вакансия HH показана один раз; пометки действуют во всех её сборах и направлениях.</p>
    <div className="accumulator-controls">
      <label>Поиск<input type="search" aria-label="Поиск вакансии" placeholder="Название или ID вакансии…" maxLength={120}
        value={query} onChange={event => { setQuery(event.target.value); setPage(1); }} /></label>
      <label>Направление<select aria-label="Направление вакансий" value={direction} onChange={event => { setDirection(event.target.value); setPage(1); }}>
        <option value="all">Все направления</option>{Object.entries(directions).map(([id, value]) => <option key={id} value={id}>{value.name}</option>)}
      </select></label>
      <label>Пометки<select aria-label="Пометки вакансий" value={status} onChange={event => { setStatus(event.target.value); setPage(1); }}>
        <option value="all">Все вакансии</option><option value="review">Требуют проверки</option>
        <option value="excluded">Исключены</option><option value="unrecognized">Нераспознанная структура</option>
      </select></label>
      <button className="button secondary" disabled={loading} onClick={() => refresh(value => value + 1)}>Обновить вакансии</button>
    </div>
    {message && <p role="status" className="notice">{message}</p>}
    {loading && <p role="status">Загружаем вакансии…</p>}
    {error && <div role="alert" className="notice"><p>{error.message}</p><button className="button secondary" onClick={() => refresh(value => value + 1)}>Повторить загрузку вакансий</button></div>}
    {data && <>
      <div className="vacancy-metrics notice">
        <p>Вакансий: <strong>{data.vacancies}</strong> · требуют проверки: {data.needsReview} · исключены: {data.excluded}.</p>
        <p>Нераспознанная структура: <strong>{data.unrecognized} из {data.vacancies} ({formatNumber(data.vacancies ? 100 * data.unrecognized / data.vacancies : 0)}%)</strong>.</p>
        <p className="small muted">Показатели по выбранному направлению и поиску, до фильтра пометок. Нераспознанные вакансии автоматически не входят в расчёты; ручная пометка не меняет результат распознавания.</p>
      </div>
      {data.snapshotCount === 0 && <p className="notice">Завершённых сборов по выбранным направлениям пока нет.</p>}
      <p className="small">По фильтру найдено: {data.total}.</p>
      <div className="vacancy-review-list">{data.items.map(job => <article key={job.id} className="vacancy-review-row">
        <div>
          <h3>{job.title}</h3>
          <p className="small muted">ID: {job.id} · {job.directions.map(id => directions[id]?.name || id).join(" · ")}<br /><Term name="updated" />: {date(job.snapshotDate)} UTC</p>
          {safeExternalUrl(job.url) && <a className="text-link" href={safeExternalUrl(job.url)} target="_blank" rel="noopener noreferrer">Открыть вакансию ↗</a>}
          <p className="small">Ключевые навыки: {job.required.map(skill => names.get(skill) || skill).join(", ") || "Не распознаны"}.</p>
          <p className="small">{job.needsReview ? "Требует ручной проверки" : "Без пометки проверки"} · {job.excluded ? "Исключена из расчётов" : "Без ручного исключения"}{!job.structureRecognized && " · Нераспознанная структура"}</p>
          {job.updatedAt && <p className="small muted">Пометки обновлены: {date(job.updatedAt)} UTC</p>}
        </div>
        <button className="button secondary compact" onClick={() => { setMessage(""); setAction(job); }}>Изменить пометки</button>
      </article>)}</div>
      {!data.items.length && data.snapshotCount > 0 && <p className="empty-message">Вакансий по этому запросу нет.</p>}
      <nav className="accumulator-pagination" aria-label="Страницы вакансий">
        <button className="button secondary compact" disabled={page === 1} onClick={() => setPage(value => value - 1)}>Назад</button>
        <span>Страница {page} из {Math.max(1, Math.ceil(data.total / 25))}</span>
        <button className="button secondary compact" disabled={page * 25 >= data.total} onClick={() => setPage(value => value + 1)}>Далее</button>
      </nav>
    </>}
    {action && <FlagDialog job={action} save={save} close={() => setAction(null)} reload={closeAndReload} />}
  </section>;
}

function FlagDialog({ job, save, close, reload }) {
  const [needsReview, setNeedsReview] = useState(job.needsReview), [excluded, setExcluded] = useState(job.excluded),
    [busy, setBusy] = useState(false), [error, setError] = useState(null);
  const pending = useRef(false);
  async function submit(event) {
    event.preventDefault(); if (pending.current) return;
    pending.current = true; setBusy(true); setError(null);
    try { await save({ needsReview, excluded, revision: job.revision }); }
    catch (failure) { setError(failure); }
    finally { pending.current = false; setBusy(false); }
  }
  return <Modal title="Пометки вакансии" close={() => { if (!pending.current) close(); }}>
    <form onSubmit={submit}>
      <h3>{job.title}</h3><p className="small muted">ID: {job.id}</p>
      <fieldset disabled={busy} className="vacancy-flag-fields">
        <legend className="sr-only">Ручные пометки</legend>
        <label className="checkbox-row"><input type="checkbox" checked={needsReview} onChange={event => setNeedsReview(event.target.checked)} />Требует ручной проверки</label>
        <p className="small muted">Отметка для разбора администратором. Сама по себе не исключает вакансию.</p>
        <label className="checkbox-row"><input type="checkbox" checked={excluded} onChange={event => setExcluded(event.target.checked)} />Исключить из расчёта</label>
        <p className="small muted">Убирает вакансию из личного плана, охвата и публичной статистики. После снятия пометки она снова учитывается, если её структура распознана.</p>
        <button className="button" type="submit">{busy ? "Сохраняем пометки…" : "Сохранить пометки"}</button>
      </fieldset>
      {error && <div className="notice" role="alert"><p>Сохранение не подтверждено: {error.message}</p>
        <button type="button" className="button secondary" onClick={reload}>Закрыть и обновить список</button></div>}
    </form>
  </Modal>;
}
