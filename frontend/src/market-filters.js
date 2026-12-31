import { directions, levels, requirementTypes } from "./data.js";

export const defaultMarketFilters = {
  direction: "analyst",
  level: "all",
  region: "all",
  type: "all",
  query: "",
};
const keys = ["direction", "level", "region", "type", "q"];

export function hasMarketFilters(hash) {
  const params = new URLSearchParams(hash.split("?")[1]);
  return keys.some((key) => params.has(key));
}

export function parseMarketFilters(hash) {
  const params = new URLSearchParams(hash.split("?")[1]);
  const direction = params.get("direction"),
    level = params.get("level"),
    type = params.get("type");
  const region = params.get("region") || "all";
  return {
    direction: Object.hasOwn(directions, direction) ? direction : "analyst",
    level: Object.hasOwn(levels, level) ? level : "all",
    type:
      type === "all" || Object.hasOwn(requirementTypes, type) ? type : "all",
    // Keep HH identifiers and legacy region names supported by the API.
    region:
      region.length <= 255 &&
      !/[\x00-\x1f\x7f]/.test(region) &&
      (!region.startsWith("hh:") || /^hh:[1-9]\d*$/.test(region))
        ? region
        : "all",
    query: (params.get("q") || "").slice(0, 120),
  };
}

export function marketFilterHash(filters) {
  return (
    "#/market?" +
    new URLSearchParams({
      direction: filters.direction,
      level: filters.level,
      region: filters.region,
      type: filters.type,
      ...(filters.query ? { q: filters.query } : {}),
    })
  );
}
