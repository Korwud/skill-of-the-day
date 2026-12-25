import React, { useEffect, useState } from "react";
import { request } from "../auth";

export const marketDate = value => new Intl.DateTimeFormat("ru-RU", { timeZone: "UTC" }).format(new Date(value));

export function useMarketData({ direction, level = "all", region = "all", type = "all", query = "" }) {
  const params = new URLSearchParams({ direction, level, region, type });
  if (query.trim()) params.set("q", query.trim());
  const key = params.toString();
  const [state, setState] = useState({ key: null, data: null, error: null });
  const [revision, setRevision] = useState(0);
  useEffect(() => {
    const controller = new AbortController();
    let active = true;
    setState({ key, data: null, error: null });
    const timer = setTimeout(() => {
      request(`/statistics?${key}`, undefined, { service: "market", method: "GET", signal: controller.signal })
        .then(data => {
          if (!active) return;
          if (data?.source !== "vacancy-service" || data.direction !== direction || !Array.isArray(data.ranking) ||
              !Array.isArray(data.trends) || !Array.isArray(data.regions) || !Number.isInteger(data.total) || data.total < 0 ||
              !Number.isFinite(Date.parse(data.snapshotDate)))
            throw new Error("Сервис статистики вернул некорректные данные.");
          setState({ key, data, error: null });
        })
        .catch(error => { if (active && error.name !== "AbortError") setState({ key, data: null, error }); });
    }, 150);
    return () => { active = false; clearTimeout(timer); controller.abort(); };
  }, [key, revision, direction]);
  const current = state.key === key ? state : { data: null, error: null };
  return { ...current, loading: !current.data && !current.error, reload: () => setRevision(value => value + 1) };
}

export function MarketDataState({ loading, error, reload }) {
  if (loading) return <p role="status">Загружаем статистику…</p>;
  if (!error) return null;
  return <div className="notice">
    <p role="alert">{error.message}</p>
    <button className="button secondary" onClick={reload}>Повторить загрузку</button>
  </div>;
}
