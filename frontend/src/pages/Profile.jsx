import React, { useEffect, useRef, useState } from "react";
import { directions, basicSkills } from "../data";
import { Link, TypeTag, LevelSelect, RequirementLegend } from "../components/UI";
import Term from "../components/Term";
import LearningProgress from "../components/LearningProgress";
import { useCatalog } from "../components/CatalogProvider";
import RegionPicker from "../RegionPicker";
import AccountSettings from "../AccountSettings";
import { skillPath } from "../navigation";

const tabs = [
  ["account", "Учётная запись"],
  ["regions", "Региональные настройки"],
  ["skills", "Навыки"],
  ["classification", "Классификация требований"],
  ["delete", "Удаление учётки"],
];

export default function Profile({ profile, intent, update, onDelete }) {
  const { catalog } = useCatalog();
  const [draft, setDraft] = useState(() => ({ ...structuredClone(profile), direction: intent?.direction || profile.direction })),
    [showAll, setShowAll] = useState(false),
    [message, setMessage] = useState(""), [tab, setTab] = useState(() => {
      const requested = new URLSearchParams(location.hash.split("?")[1]).get("tab");
      return tabs.some(([id]) => id === requested) ? requested : "account";
    }),
    [verticalTabs, setVerticalTabs] = useState(() => matchMedia("(min-width: 768px)").matches);
  const tablist = useRef(null);
  const skills = directions[draft.direction].skills;
  const otherSkills = catalog.skills.filter(skill => !skill.directions.includes(draft.direction)).map(skill => skill.name);
  useEffect(() => {
    setDraft({ ...structuredClone(profile), direction: intent?.direction || profile.direction });
    setShowAll(false);
  }, [profile.version, intent?.direction, intent?.skill.code]);
  useEffect(() => {
    const media = matchMedia("(min-width: 768px)");
    const changeOrientation = () => setVerticalTabs(media.matches);
    media.addEventListener("change", changeOrientation);
    return () => media.removeEventListener("change", changeOrientation);
  }, []);
  function change(values) { setDraft(current => ({ ...current, ...values })); setMessage(""); }
  function toggle(skill) {
    change({ skills: draft.skills.includes(skill)
      ? draft.skills.filter(s => s !== skill) : [...draft.skills, skill] });
  }
  async function save(event) {
    event.preventDefault();
    setMessage("");
    if (await update({ ...draft, email: profile.email })) {
      if (intent) location.hash = "/" + skillPath(draft.direction, intent.skill.code, "plan");
      else setMessage("Параметры сохранены на сервере. План обновлён с учётом ваших изменений.");
    }
  }
  function selectTab(id) {
    setTab(id);
    // Сохраняем раздел при перезагрузке профиля после конфликта версий.
    const url = new URL(location.href);
    const params = new URLSearchParams(url.hash.split("?")[1]);
    params.set("tab", id);
    url.hash = "/profile?" + params;
    history.replaceState(history.state, "", url);
  }
  function tabKeys(event) {
    if (!["ArrowLeft", "ArrowRight", "ArrowUp", "ArrowDown", "Home", "End"].includes(event.key)) return;
    event.preventDefault();
    const index = tabs.findIndex(([id]) => id === tab);
    const next = event.key === "Home" ? 0 : event.key === "End" ? tabs.length - 1
      : (index + (["ArrowRight", "ArrowDown"].includes(event.key) ? 1 : -1) + tabs.length) % tabs.length;
    selectTab(tabs[next][0]);
    tablist.current.querySelector(`#settings-tab-${tabs[next][0]}`).focus();
  }
  return (
    <section className="container page profile-page">
      <div className="page-heading">
        <h1>Ваш профиль</h1>
        <Link to="plan" className="button secondary">Вернуться к roadmap</Link>
      </div>
      <div className="settings-layout">
        <div ref={tablist} role="tablist" aria-label="Разделы настроек"
          aria-orientation={verticalTabs ? "vertical" : "horizontal"}
          className="settings-tabs" onKeyDown={tabKeys}>
          {tabs.map(([id, title]) => <button key={id} type="button" role="tab"
            id={`settings-tab-${id}`} aria-selected={tab === id}
            aria-controls={`settings-panel-${id}`} tabIndex={tab === id ? 0 : -1}
            onClick={() => selectTab(id)}>{title}</button>)}
        </div>
        <div className="settings-content">
          {tabs.map(([id]) => <div key={id} role="tabpanel" id={`settings-panel-${id}`}
            aria-labelledby={`settings-tab-${id}`} hidden={tab !== id} tabIndex={0}>
            {tab === id && (id === "account" || id === "delete") &&
              <AccountSettings key={id} section={id} email={profile.email} onDelete={onDelete} />}
            {tab === id && id === "classification" && <>
              <RequirementLegend />
              <div className="panel classification-explanation">
                <h2>Как читать требования</h2>
                <p><Term name="required" /> — навык из отдельного списка вакансии HH. Для включения вакансии в <Term name="coverage">охват</Term> нужно изучить все навыки этого списка.</p>
                <p className="small muted">Обязательность навыков по тексту вакансии не определяется. Соответствие списку не гарантирует соответствия всем требованиям работодателя.</p>
              </div>
            </>}
            {tab === id && ["regions", "skills"].includes(id) && <form className="panel profile-form" onSubmit={save}>
              <h2>{id === "regions" ? "Региональные настройки" : "Ваши навыки и направление"}</h2>
              {intent && id === "skills" && <section className="notice" aria-label="Выбранный навык из статистики">
                <h3>{intent.skill.name} · {directions[intent.direction].name}</h3>
                <p>Показан выбранный навык. Отметьте его, только если уже изучили. Сохраните настройки, чтобы открыть персональный план. Навык не отмечается изученным автоматически; порядок рекомендаций рассчитает сервис.</p>
                <p className="small">Уровень, регионы и ранее изученные навыки сохранены. Направление изменится только после сохранения настроек.</p>
                {!showAll && <button className="button secondary compact" type="button" onClick={() => setShowAll(true)}>Показать все навыки</button>}
              </section>}
              {id === "regions" ? <RegionPicker selected={draft.regions} onChange={regions => change({ regions })} /> : <>
                <div className="profile-scope">
                  <label>Направление
                    <select aria-label="Направление" value={draft.direction}
                      onChange={event => change({ direction: event.target.value })}>
                      {Object.entries(directions).map(([key, value]) => <option value={key} key={key}>{value.name}</option>)}
                    </select>
                  </label>
                  <LevelSelect value={draft.level || "all"} onChange={level => change({ level })} />
                </div>
                <LearningProgress learned={skills.filter(skill => draft.skills.includes(skill)).length}
                  total={skills.length} label="Изучение навыков направления" />
                <SkillGroup key={`${draft.direction}-basic`} term="basic" title="Базовые навыки"
                  initialQuery={!showAll ? intent?.skill.name : ""} focusName={intent?.skill.name}
                  skills={basicSkills[draft.direction]} selected={draft.skills} toggle={toggle} />
                <SkillGroup key={`${draft.direction}-specialized`} term="specialized" title="Специализированные навыки"
                  initialQuery={!showAll ? intent?.skill.name : ""} focusName={intent?.skill.name}
                  skills={skills.filter(skill => !basicSkills[draft.direction].includes(skill))}
                  selected={draft.skills} toggle={toggle} />
                {otherSkills.length > 0 && <SkillGroup key={`${draft.direction}-other`} title="Другие навыки справочника"
                  initialQuery={!showAll ? intent?.skill.name : ""} focusName={intent?.skill.name}
                  description="Эти навыки пока не привязаны к выбранному направлению в справочнике. Их тоже можно отметить изученными: если они встречаются в ваших вакансиях, план их учтёт."
                  skills={otherSkills} selected={draft.skills} toggle={toggle} />}
                <div className="notice">Доступны все навыки справочника. Прогресс выше относится к навыкам направления. При смене направления изученные навыки сохраняются. Изученные базовые навыки скрываются только из рекомендаций плана.</div>
              </>}
              <div className="actions"><button className="button">Сохранить изменения</button></div>
              {message && <p role="status" className="notice">{message}</p>}
            </form>}
          </div>)}
        </div>
      </div>
    </section>
  );
}
function SkillGroup({ title, term, description, skills, selected, toggle, initialQuery = "", focusName }) {
  const [query, setQuery] = useState(initialQuery);
  useEffect(() => { setQuery(initialQuery); }, [initialQuery]);
  const filtered = skills.filter(skill => skill.toLowerCase().includes(query.toLowerCase()));
  return <fieldset className="skill-group panel" aria-label={title}>
    <legend>{term ? <Term name={term}>{title}</Term> : title}</legend>
    {description && <p className="small muted">{description}</p>}
    <input type="search" aria-label={`Поиск: ${title.toLowerCase()}`} placeholder="Найти навык…"
      value={query} onChange={event => setQuery(event.target.value)} />
    {filtered.map(skill => <div className={`profile-skill-row${skill === focusName ? " selected-skill-row" : ""}`} key={skill}>
      <label className="checkbox-row"><input type="checkbox" checked={selected.includes(skill)}
        onChange={() => toggle(skill)} />{skill}</label><TypeTag />
    </div>)}
    {!filtered.length && <p className="small muted">Навык не найден.</p>}
  </fieldset>;
}
