import test from "node:test";
import assert from "node:assert/strict";
import {
  defaultMarketFilters,
  parseMarketFilters,
  marketFilterHash,
  hasMarketFilters,
} from "../../src/market-filters.js";

test("Shared market links round-trip all filters including spaces, Cyrillic and special characters", () => {
  const filters = {
    direction: "qa",
    level: "middle",
    region: "hh:113",
    type: "desired",
    query: "C++ & проверка",
  };
  assert.deepEqual(parseMarketFilters(marketFilterHash(filters)), filters);
  assert.equal(hasMarketFilters(marketFilterHash(filters)), true);
  assert.equal(hasMarketFilters("#/market"), false);
});

test("Unknown market enums use defaults and excessively long or control-character values are bounded", () => {
  assert.deepEqual(
    parseMarketFilters(
      "#/market?direction=unknown&level=unknown&type=constructor",
    ),
    defaultMarketFilters,
  );
  const invalid = parseMarketFilters(
    "#/market?region=%00Москва&q=" + "a".repeat(500),
  );
  assert.equal(invalid.region, "all");
  assert.equal(invalid.query.length, 120);
});
