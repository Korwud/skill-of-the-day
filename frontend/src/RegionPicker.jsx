import React, { useEffect, useRef, useState } from "react";
import { useRegions } from "./components/RegionCatalogProvider";

const remote = "Удалённая работа";
export default function RegionPicker({ selected, onChange, single = false }) {
  const { entries, label, nameCounts, loading, error, reload } = useRegions();
  const [query, setQuery] = useState(""), [limitError, setLimitError] = useState("");
  const ref = useRef(null);
  const search = query.trim().toLocaleLowerCase("ru");
  const rank = item => search && item.name.toLocaleLowerCase("ru") === search ? 0
    : search && item.name.toLocaleLowerCase("ru").startsWith(search) ? 1 : 2 + item.path.length;
  const matches = entries.filter(item => item.search.includes(search)).sort((a, b) => rank(a) - rank(b));
  function toggle(value, legacy) {
    const already = selected.includes(value) || Boolean(legacy && selected.includes(legacy));
    const rest = selected.filter(item => item !== value && item !== legacy);
    if (!already && !single && rest.length >= 50) { setLimitError("Можно выбрать не больше 50 регионов."); return; }
    setLimitError("");
    onChange(already ? rest : single ? [value] : [...rest, value]);
  }
  useEffect(() => {
    function outside(event) { if (ref.current && !ref.current.contains(event.target)) ref.current.open = false; }
    function escape(event) {
      if (event.key === "Escape" && ref.current?.open) { ref.current.open = false; ref.current.querySelector("summary").focus(); }
    }
    document.addEventListener("pointerdown", outside); document.addEventListener("keydown", escape);
    return () => { document.removeEventListener("pointerdown", outside); document.removeEventListener("keydown", escape); };
  }, []);
  return <fieldset className="geography-field">
    <legend>{single ? "Регион" : "Где искать работу"}</legend>
    {!single && selected.length > 0 && <div className="chips">{selected.map(value => <button type="button" key={value}
      onClick={() => toggle(value)} aria-label={`Убрать ${label(value)}`}>{label(value)} ×</button>)}</div>}
    <details className="region-picker" ref={ref} onToggle={event => { if (!event.currentTarget.open) setQuery(""); }}>
      <summary>{single ? selected.length ? label(selected[0]) : "Все регионы" : "Выбрать регионы и формат работы"} <span aria-hidden="true">▾</span></summary>
      <div className="region-popover">
        <input value={query} onChange={event => setQuery(event.target.value)} placeholder="Страна, область или город…" aria-label="Поиск региона" />
        {single && <button type="button" className="button secondary compact" onClick={() => { onChange([]); ref.current.open = false; }}>Все регионы</button>}
        <label className="remote-option"><input type="checkbox" checked={selected.includes(remote)} onChange={() => toggle(remote)} />{remote}</label>
        {loading && <p role="status">Загрузка регионов…</p>}
        {error && <div role="alert"><p>{error}</p><button type="button" className="button compact" onClick={reload}>Повторить загрузку регионов</button></div>}
        <div className="region-scroll">{matches.slice(0, 100).map(item => {
          const unique = nameCounts.get(item.name) === 1;
          return <label key={item.value}><input type="checkbox" aria-label={unique ? item.name : item.label}
            checked={selected.includes(item.value) || unique && selected.includes(item.name)}
            onChange={() => toggle(item.value, unique ? item.name : undefined)} />
            <span><strong>{item.name}</strong>{item.path.length > 1 && <small className="muted region-path">{item.path.slice(0, -1).join(" · ")}</small>}</span>
          </label>;
        })}</div>
        {!loading && !error && !matches.length && <p className="small muted">Регион не найден.</p>}
        {matches.length > 100 && <p className="small muted">Найдено: {matches.length}. Показаны первые 100 — уточните поиск.</p>}
        {single && <p className="small muted">Страна или область включает вложенные города. Без выбора — все регионы в собранных данных.</p>}
      </div>
    </details>
    {limitError && <p role="alert">{limitError}</p>}
    {!single && <p className="small muted">Без выбора — все регионы в собранных данных. Страна или область включает вложенные города.
      Подойдут вакансии из любого выбранного региона или с удалённым форматом работы из любых регионов.</p>}
  </fieldset>;
}
