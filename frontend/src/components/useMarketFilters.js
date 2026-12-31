import { useEffect, useState } from "react";
import {
  hasMarketFilters,
  parseMarketFilters,
  marketFilterHash,
} from "../market-filters";

const storageKey = "skill-day-market-filters";
function readFilters() {
  if (hasMarketFilters(location.hash)) return parseMarketFilters(location.hash);
  try {
    return parseMarketFilters(sessionStorage.getItem(storageKey) || "");
  } catch {
    return parseMarketFilters("");
  }
}
function persist(filters) {
  const hash = marketFilterHash(filters);
  const url = new URL(location.href);
  url.hash = hash;
  history.replaceState(history.state, "", url);
  try {
    sessionStorage.setItem(storageKey, hash);
  } catch {
    /* Sharing still works without storage. */
  }
}

export default function useMarketFilters() {
  const [filters, setFilters] = useState(readFilters);
  useEffect(() => {
    persist(readFilters());
    function sync() {
      if (location.hash.split("?")[0] !== "#/market") return;
      const next = readFilters();
      setFilters(next);
      persist(next);
    }
    window.addEventListener("hashchange", sync);
    return () => window.removeEventListener("hashchange", sync);
  }, []);
  function change(values) {
    const next = { ...filters, ...values };
    persist(next);
    setFilters(next);
  }
  return [filters, change];
}
