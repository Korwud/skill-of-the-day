const privateRoute = /^\/(?:plan|profile|admin)(?:\?[^#\r\n]*)?$/;

// Only an internal hash route can be resumed after authentication.
export function authDestination(hash) {
  const current = hash.startsWith("#") ? hash.slice(1) : hash;
  if (privateRoute.test(current)) return current;
  const destination = new URLSearchParams(current.split("?")[1]).get("returnTo");
  return destination && destination.length <= 2048 && privateRoute.test(destination) ? destination : "/plan";
}

export function authPath(page, hash) {
  const destination = authDestination(hash);
  return page + (destination === "/plan" ? "" : "?" + new URLSearchParams({ returnTo: destination }));
}

export function skillPath(direction, code, page = "profile") {
  return page + "?" + new URLSearchParams({ ...(page === "profile" ? { tab: "skills" } : {}), direction, skill: code });
}

export function skillIntent(hash, catalog) {
  const params = new URLSearchParams(hash.split("?")[1]);
  if (params.getAll("direction").length !== 1 || params.getAll("skill").length !== 1) return null;
  const direction = params.get("direction"), code = params.get("skill");
  if (!["analyst", "csharp", "qa"].includes(direction)) return null;
  const skill = catalog.skills.find(skill => skill.code === code);
  return skill ? { direction, skill } : null;
}
