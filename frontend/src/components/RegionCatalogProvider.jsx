import React, { createContext, useContext, useEffect, useMemo, useState } from "react";
import { request } from "../auth";

const Context = createContext(null);
export const useRegions = () => useContext(Context);
export default function RegionCatalogProvider({ children }) {
  const [catalog, setCatalog] = useState(null), [error, setError] = useState(""), [loading, setLoading] = useState(true);
  async function reload() {
    setLoading(true); setError("");
    try {
      const value = await request("/regions", undefined, { service: "market", method: "GET" });
      if (value?.schemaVersion !== 1 || !Array.isArray(value.regions) || !value.regions.length || value.regions.length > 50000 ||
        value.regions.some(item => !/^\d+$/.test(item.id) || typeof item.name !== "string" || !Array.isArray(item.path)))
        throw new Error("Не удалось прочитать справочник регионов.");
      setCatalog(value);
    } catch (failure) { setError(failure.message); }
    finally { setLoading(false); }
  }
  useEffect(() => { reload(); }, []);
  const entries = useMemo(() => (catalog?.regions || []).map(item => ({ ...item, value: `hh:${item.id}`,
    label: item.path.join(" · ") || item.name, search: (item.path.join(" ") || item.name).toLocaleLowerCase("ru") })), [catalog]);
  const byValue = useMemo(() => new Map(entries.map(item => [item.value, item])), [entries]);
  const nameCounts = useMemo(() => entries.reduce((result, item) => result.set(item.name, (result.get(item.name) || 0) + 1), new Map()), [entries]);
  const label = value => byValue.get(value)?.label || (value.startsWith("hh:") ? `Регион ${value.slice(3)}` : value);
  return <Context.Provider value={{ entries, label, nameCounts, loading, error, reload }}>{children}</Context.Provider>;
}
