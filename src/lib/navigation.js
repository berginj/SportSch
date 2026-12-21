import { navigateLocation, replaceLocation } from "./locationState";

const CALENDAR_FILTER_KEYS = [
  "division",
  "dateFrom",
  "dateTo",
  "showSlots",
  "showEvents",
  "status",
  "slotType",
  "teamId",
];

const OFFERS_FILTER_KEYS = ["division", "slotType"];

function navigateWithHash(setTab, tab, setParams = {}, clearParams = []) {
  if (typeof window === "undefined") return;

  const nextHash = tab ? `#${tab}` : "";
  const previousHash = window.location.hash;
  replaceLocation({ setParams, clearParams, hash: previousHash });
  if (previousHash !== nextHash) navigateLocation(nextHash);
  if (typeof setTab === "function") {
    setTab(tab);
    return;
  }
  if (previousHash !== nextHash) {
    window.dispatchEvent(new Event("hashchange"));
  }
}

export function getLoginUrl(provider = "aad") {
  const login = `/.auth/login/${provider === "google" ? "google" : "aad"}`;
  if (typeof window === "undefined") return login;
  const returnTo = `${window.location.pathname}${window.location.search}${window.location.hash}`;
  return returnTo && returnTo !== "/" ? `${login}?post_login_redirect_uri=${encodeURIComponent(returnTo)}` : login;
}

export function navigateToManageTab(setTab, manageTab = "") {
  navigateWithHash(setTab, "manage", { manageTab }, ["adminSection"]);
}

export function navigateToAdminSection(setTab, adminSection = "") {
  navigateWithHash(setTab, "admin", { adminSection }, ["manageTab"]);
}

export function navigateToDraft(setTab, { season = "", division = "" } = {}) {
  navigateWithHash(setTab, "draft", { draftSeason: season, draftDivision: division }, ["manageTab", "adminSection"]);
}

export function navigateToOffersTab(setTab, { division = "", slotType = "" } = {}) {
  navigateWithHash(
    setTab,
    "offers",
    { division, slotType },
    ["manageTab", "adminSection", ...CALENDAR_FILTER_KEYS.filter((key) => !OFFERS_FILTER_KEYS.includes(key))]
  );
}

export function navigateToCalendarTab(
  setTab,
  {
    division = "",
    dateFrom = "",
    dateTo = "",
    showSlots = true,
    showEvents = true,
    statuses = [],
    slotType = "",
    teamId = "",
  } = {}
) {
  navigateWithHash(
    setTab,
    "calendar",
    {
      division,
      dateFrom,
      dateTo,
      showSlots: showSlots ? "1" : "0",
      showEvents: showEvents ? "1" : "0",
      status: Array.isArray(statuses) && statuses.length ? statuses.join(",") : "",
      slotType,
      teamId,
    },
    ["manageTab", "adminSection", ...CALENDAR_FILTER_KEYS]
  );
}
