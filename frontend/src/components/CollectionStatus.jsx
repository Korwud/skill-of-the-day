import React, { useEffect, useRef, useState } from "react";
import { request } from "../auth";
import { directions } from "../data";
import { useCatalog } from "./CatalogProvider";

const labels = { queued: "В очереди", collecting: "Загрузка из HH", processing: "Обработка и сохранение", succeeded: "Сбор завершён", failed: "Ошибка сбора", interrupted: "Сбор прерван" };
const date = value => value ? new Date(value).toLocaleString("ru-RU") : "Пока нет";
const call = (path, options = {}) => request('/admin/' + path, undefined, { ...options, service: 'collection', authenticated: true });
export default function CollectionStatus() {
  const { reload: reloadCatalog } = useCatalog();
  const observedSuccess = useRef(undefined);
  const [data, setData] = useState(null), [error, setError] = useState(''), [actionError, setActionError] = useState(''), [busy, setBusy] = useState(false), [notice, setNotice] = useState('');
  const mounted = useRef(true), refreshing = useRef(false);
  const sequence = useRef(0);
  useEffect(() => {
    if (!data) return;
    const previous = observedSuccess.current;
    observedSuccess.current = data.lastSuccessfulAt;
    if (previous !== undefined && data.lastSuccessfulAt && previous !== data.lastSuccessfulAt)
      reloadCatalog().catch(() => {
        if (mounted.current) setNotice('Сбор завершён. Не удалось обновить справочник на странице — перезагрузите её.');
      });
  }, [data?.lastSuccessfulAt]);
  async function load(signal) {
    if (refreshing.current) return;
    refreshing.current = true;
    const revision = ++sequence.current;
    try {
      const value = await call('status', { method: 'GET', signal });
      if (!Array.isArray(value?.history) || !Array.isArray(value.snapshots) || typeof value.scheduled !== 'boolean') throw new Error('Не удалось прочитать состояние сбора.');
      if (mounted.current && revision === sequence.current) { setData(value); setError(''); }
    } catch (failure) { if (mounted.current && revision === sequence.current && failure.name !== 'AbortError') setError(failure.message); }
    finally { refreshing.current = false; }
  }
  useEffect(() => {
    mounted.current = true;
    const controller = new AbortController(); load(controller.signal);
    const timer = setInterval(() => { if (!document.hidden) load(controller.signal); }, 10000);
    return () => { mounted.current = false; controller.abort(); clearInterval(timer); };
  }, []);
  async function start() {
    setBusy(true); setNotice(''); setActionError('');
    sequence.current++;
    try {
      const run = await call('runs');
      if (!run || typeof run.id !== 'string' || !Object.hasOwn(labels, run.status)) throw new Error('Сервер не подтвердил постановку сбора в очередь. Обновите статус.');
      if (mounted.current) {
        setData(current => ({ ...current, active: run, nextRunAt: null, history: [run, ...current.history.filter(item => item.id !== run.id)] }));
        setNotice('Сбор поставлен в очередь. Результат появится после обработки и сохранения вакансий.');
      }
    }
    catch (failure) { if (mounted.current) setActionError(failure.message); }
    finally { await load(); if (mounted.current) setBusy(false); }
  }
  return <section className="panel collection-status" aria-labelledby="collection-title">
    <div className="page-heading"><h2 id="collection-title">Обновление вакансий</h2>
      <button className="button secondary compact" onClick={() => load()}>Обновить статус сбора</button></div>
    {!data && !error && <p role="status">Загружаем состояние сбора…</p>}
    {error && <p role="alert" className="notice">{error}{data && ' Показан последний полученный статус.'}</p>}
    {actionError && <p role="alert" className="notice">{actionError}</p>}
    {notice && <p role="status" className="notice">{notice}</p>}
    {data && <>
      <p>{data.scheduled ? `Автоматический сбор включён: каждые ${data.intervalDays} дней. Повтор после ошибки — через ${data.retryMinutes} мин.` : 'Автоматический сбор выключен. Доступен ручной запуск.'}</p>
      <dl className="collection-facts"><div><dt>Последний успешный сбор</dt><dd>{date(data.lastSuccessfulAt)}</dd></div>
        <div><dt>Следующий запуск</dt><dd>{data.active ? 'После завершения текущего сбора' : data.scheduled ? data.nextRunAt ? date(data.nextRunAt) : 'Ожидает проверки состояния' : 'По запросу администратора'}</dd></div></dl>
      <p className="notice"><strong>{data.active ? labels[data.active.status] : 'Активного сбора нет'}</strong>
        {data.active && <span className="small collection-run-id">ID сбора: {data.active.id}</span>}</p>
      {!data.active && ['failed', 'interrupted'].includes(data.history[0]?.status) &&
        <p className="notice"><strong>{labels[data.history[0].status]}.</strong> {data.history[0].error}</p>}
      {!data.sourceAvailable && <p role="alert">Не удалось проверить сохранение вакансий. Статус успешного завершения не подтверждён.</p>}
      <div className="collection-progress">{data.snapshots.map(item => <p key={item.direction}><strong>{directions[item.direction]?.name || item.direction}</strong>: {item.complete ? 'сохранено' : 'обрабатывается'} · {item.received} / {item.expected ?? 'ожидается число вакансий'}</p>)}</div>
      {data.active?.status === 'processing' && data.sourceAvailable && !data.snapshots.length && <p>Ожидаем поступления вакансий в хранилище.</p>}
      <button className="button compact" disabled={busy || Boolean(data.active) || Boolean(error)} onClick={start}>{busy ? 'Ставим в очередь…' : 'Запустить сбор вакансий'}</button>
      <p className="small muted">Статус обновляется каждые 10 секунд. Публикация в очередь ещё не означает готовность данных. До полного сохранения направления сайт использует его предыдущий завершённый срез.</p>
      <details className="collection-history"><summary>История запусков</summary>
        {data.history.length ? data.history.map(run => <article key={run.id}><strong>{labels[run.status]}</strong> · {run.trigger === 'manual' ? 'Вручную' : 'По расписанию'} · {date(run.createdAt)}
          <p className="small collection-run-id">{run.id}</p>
          {run.published !== null && <p className="small">Отправлено: {run.published}. Ошибок загрузки: {run.failed ?? '—'}.</p>}
          {run.error && <p className="notice">{run.error}</p>}</article>) : <p>Запусков через планировщик пока не было. Дата успешного сбора взята из сохранённых срезов.</p>}
      </details>
    </>}
  </section>;
}
