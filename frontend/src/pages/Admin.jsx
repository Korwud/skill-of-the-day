import React, { useEffect, useState } from "react";
import { request } from "../auth";
import { directions } from "../data";
import { Modal } from "../components/UI";
import CatalogImport from "../components/CatalogImport";
import { useCatalog } from "../components/CatalogProvider";
import VacancyReview from "../components/VacancyReview";
import CollectionStatus from "../components/CollectionStatus";

const call = (path, body, options = {}) => request(`/admin/unrecognized${path}`, body,
  { ...options, service: "skills", authenticated: true });
const statuses = { pending: "Ожидает разбора", linked: "Связано с навыком", created: "Навык создан", rejected: "Отклонено", known: "Уже в справочнике" };
const date = value => new Date(value).toLocaleDateString("ru-RU", { timeZone: "UTC" });

export default function Admin() {
  const { catalog, reload } = useCatalog();
  const [query, setQuery] = useState(""), [status, setStatus] = useState("pending"),
    [direction, setDirection] = useState("all"), [page, setPage] = useState(1), [revision, refresh] = useState(0);
  const [state, setState] = useState({ data: null, error: null, loading: true });
  const [action, setAction] = useState(null), [message, setMessage] = useState("");
  useEffect(() => {
    const controller = new AbortController();
    let current = true;
    setState({ data: null, error: null, loading: true });
    const timer = setTimeout(async () => {
      try {
        const params = new URLSearchParams({ query, status, direction, page, pageSize: 25 });
        const data = await call(`?${params}`, undefined, { method: "GET", signal: controller.signal });
        if (!Array.isArray(data?.items) || !Number.isInteger(data.total) || data.total < 0 || !Number.isInteger(data.catalogVersion))
          throw new Error("Накопитель вернул некорректные данные.");
        if (!current) return;
        if (page > Math.max(1, Math.ceil(data.total / 25))) setPage(Math.max(1, Math.ceil(data.total / 25)));
        else setState({ data, error: null, loading: false });
      } catch (error) {
        if (current && error.name !== "AbortError") setState({ data: null, error, loading: false });
      }
    }, 180);
    return () => { current = false; clearTimeout(timer); controller.abort(); };
  }, [query, status, direction, page, revision, catalog.version]);
  const { data, error, loading } = state;
  function choose(record, type) { setMessage(""); setAction({ ...record, type, catalogVersion: data.catalogVersion }); }
  async function save(body) {
    const result = await call(`/${action.id}/${action.type}`, body);
    const text = action.type === "reject" ? "Запись отклонена." : action.type === "create" ? "Новый навык создан." : "Синоним связан с навыком.";
    setAction(null); setMessage(text + (action.type === "reject" ? " Она останется в истории решений." : " Изменение будет учтено в новых сборах вакансий."));
    refresh(value => value + 1);
    if (result.catalogVersion !== catalog.version) {
      try { await reload(); }
      catch { setMessage(text + " Не удалось обновить справочник на странице. Перезагрузите страницу."); }
    }
  }
  return <section className="container page admin-page">
    <h1>Контроль качества данных</h1>
    <p className="scope-line">Накопленные названия навыков из вакансий HH</p>
    <CollectionStatus />
    <CatalogImport />
    {data && <div className="two-columns admin-metrics">
      <section className="metric metric-dark"><h2>Записей в очереди</h2><p>{data.pending}</p></section>
      <section className="metric metric-primary"><h2>Разобрано записей</h2><p>{data.processed}</p></section>
    </div>}
    {message && <p role="status" className="notice">{message}</p>}
    <section className="panel accumulator" aria-labelledby="accumulator-title" aria-busy={loading}>
      <h2 id="accumulator-title">Накопитель необработанного</h2>
      <p className="small">Число встреч — уникальные вакансии с этим названием за всё время. Повторы одной вакансии в разных сборах и направлениях не увеличивают счётчик.</p>
      <div className="accumulator-controls">
        <label>Поиск<input type="search" placeholder="Найти термин…" aria-label="Поиск необработанной записи" maxLength={120}
          value={query} onChange={event => { setQuery(event.target.value); setPage(1); }} /></label>
        <label>Статус<select aria-label="Статус записи" value={status} onChange={event => { setStatus(event.target.value); setPage(1); }}>
          <option value="all">Все записи</option>{Object.entries(statuses).map(([id, name]) => <option key={id} value={id}>{name}</option>)}
        </select></label>
        <label>Направление<select aria-label="Направление накопителя" value={direction} onChange={event => { setDirection(event.target.value); setPage(1); }}>
          <option value="all">Все направления</option>{Object.entries(directions).map(([id, value]) => <option key={id} value={id}>{value.name}</option>)}
        </select></label>
        <button className="button secondary" disabled={loading} onClick={() => refresh(value => value + 1)}>Обновить накопитель</button>
      </div>
      {loading && <p role="status">Загружаем записи…</p>}
      {error && <div className="notice" role="alert"><p>{error.message}</p><button className="button secondary" onClick={() => refresh(value => value + 1)}>Повторить загрузку накопителя</button></div>}
      {data && <>
        <div className="accumulator-summary small"><span>Найдено записей: {data.total}. Встреч терминов: {data.occurrences}.</span><span>Сортировка: число встреч ↓</span></div>
        <p className="small muted">Уже распознаются справочником: {data.known}. Такие названия не входят в очередь.</p>
        <div className="raw-header" aria-hidden="true"><span>Необработанная запись</span><span>Число встреч ↓</span><span>Решение</span></div>
        {data.items.map(record => <article className="raw-row" key={record.id}>
          <div><strong>{record.term}</strong><span className="raw-term-meta small muted">{record.directions.map(id => directions[id]?.name || id).join(" · ")}<br />Последняя встреча: {date(record.lastSeenAt)}</span></div>
          <span className="raw-count">{record.count}</span>
          {record.status === "pending" ? <div className="raw-actions">
            <button className="button compact" onClick={() => choose(record, "create")}>Создать навык</button>
            <button className="button secondary compact" onClick={() => choose(record, "link")}>Связать с навыком</button>
            <button className="button secondary compact" onClick={() => choose(record, "reject")}>Отклонить</button>
          </div> : <div className="raw-decision"><strong>{statuses[record.status]}</strong>
            {record.skillName && <p>{record.skillName} · {record.skillCode}</p>}
            {record.reviewedAt && <p className="small">Решение от {date(record.reviewedAt)}</p>}
            {record.reason && <p className="small">Причина: {record.reason}</p>}
          </div>}
        </article>)}
        {!data.items.length && <p className="empty-message">Необработанных записей по этому запросу нет.</p>}
        <nav className="accumulator-pagination" aria-label="Страницы накопителя">
          <button className="button secondary compact" disabled={page === 1} onClick={() => setPage(value => value - 1)}>Назад</button>
          <span>Страница {page} из {Math.max(1, Math.ceil(data.total / 25))}</span>
          <button className="button secondary compact" disabled={page * 25 >= data.total} onClick={() => setPage(value => value + 1)}>Далее</button>
        </nav>
      </>}
      <p className="small muted">Связывание добавляет синоним к существующему навыку. Отклонение убирает запись из очереди, но не удаляет её из вакансий и не делает их доступными для расчёта.</p>
    </section>
    <VacancyReview />
    {action && <ReviewDialog record={action} catalog={catalog} save={save} close={() => setAction(null)} />}
  </section>;
}

function ReviewDialog({ record, catalog, save, close }) {
  const sorted = [...catalog.skills].sort((a, b) => a.name.localeCompare(b.name, "ru"));
  const rawCode = record.term.toLowerCase().replace(/[^a-z0-9]+/g, "-").replace(/^-|-$/g, "");
  const suggestion = /^[a-z]/.test(rawCode) && !catalog.skills.some(s => s.code === rawCode) ? rawCode.slice(0, 64) : `skill-${record.id}`;
  const [name, setName] = useState(record.term), [code, setCode] = useState(suggestion),
    [skillCode, setSkillCode] = useState(sorted[0]?.code || ""), [selected, setSelected] = useState(record.directions),
    [reason, setReason] = useState(""), [busy, setBusy] = useState(false), [error, setError] = useState(null);
  const title = record.type === "create" ? "Создать навык" : record.type === "link" ? "Связать с навыком" : "Отклонить запись";
  async function submit(event) {
    event.preventDefault(); setError(null);
    if (record.type === "create" && !selected.length) return setError(new Error("Выберите хотя бы одно направление."));
    setBusy(true);
    try {
      const body = record.type === "reject" ? { revision: record.revision, reason: reason.trim() || null } :
        { revision: record.revision, catalogVersion: record.catalogVersion,
          ...(record.type === "link" ? { skillCode } : { skill: { code, name: name.trim(), synonyms: [], directions: selected, basicFor: [] } }) };
      await save(body);
    } catch (failure) { setError(failure); }
    finally { setBusy(false); }
  }
  return <Modal title={title} close={() => { if (!busy) close(); }}>
    <p>Запись: <strong>{record.term}</strong></p>
    <form onSubmit={submit}>
      <fieldset disabled={busy} className="review-fields">
        {record.type === "link" && <label>Канонический навык<select aria-label="Канонический навык" value={skillCode} onChange={event => setSkillCode(event.target.value)} required>
          {sorted.map(skill => <option key={skill.code} value={skill.code}>{skill.name} · {skill.code}</option>)}
        </select></label>}
        {record.type === "create" && <>
          <label>Канонический навык<input aria-label="Канонический навык" required maxLength={255} value={name} onChange={event => setName(event.target.value)} /></label>
          <label>Постоянный код навыка<input aria-label="Постоянный код навыка" required maxLength={64} pattern={"[a-z][a-z0-9\\-]{0,63}"} value={code} onChange={event => setCode(event.target.value)} /></label>
          <p className="small muted">Код: строчные латинские буквы, цифры и дефис; начинается с буквы. Новый навык будет специализированным.</p>
          <fieldset><legend>Направления нового навыка</legend>{Object.entries(directions).map(([id, value]) => <label className="checkbox-row" key={id}><input type="checkbox" checked={selected.includes(id)} onChange={event => setSelected(event.target.checked ? [...selected, id] : selected.filter(item => item !== id))} />{value.name}</label>)}</fieldset>
        </>}
        {record.type === "reject" ? <><p>Запись исчезнет из очереди и сохранится в истории решений. Справочник не изменится.</p>
          <label>Причина (необязательно)<input aria-label="Причина отклонения" maxLength={500} value={reason} onChange={event => setReason(event.target.value)} /></label></> :
          <p className="small">Исходное написание «{record.term}» будет распознаваться как выбранный навык в новых сборах.</p>}
        <div className="actions"><button className="button">{record.type === "reject" ? "Отклонить" : "Сохранить"}</button><button type="button" className="button secondary" onClick={close}>Отмена</button></div>
      </fieldset>
      {busy && <p role="status">Сохраняем решение…</p>}
      {error && <div className="notice" role="alert"><p>{error.message}</p>{error.details?.length > 0 && <ul>{error.details.map((text, index) => <li key={index}>{text}</li>)}</ul>}<p className="small">Решение не подтверждено. При конфликте закройте окно и обновите накопитель.</p></div>}
    </form>
  </Modal>;
}
