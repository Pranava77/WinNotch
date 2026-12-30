// WinNotch site behaviour, shared in design with the Xotch site. Everything that moves is CSS; this file only flips states.

const root = document.documentElement;
// Absolute, because site.css uses it: a relative one would start from the stylesheet, not the page.
const base = new URL(root.dataset.base || "./", location.href).href;
const reduceMotion = matchMedia("(prefers-reduced-motion: reduce)").matches;
const nav = document.querySelector(".notch");

// The toggle flips away from whatever is showing now, and remembers it.
document.querySelector(".theme-toggle")?.addEventListener("click", () => {
  const dark = root.dataset.theme ? root.dataset.theme === "dark" : matchMedia("(prefers-color-scheme: dark)").matches;
  root.dataset.theme = dark ? "light" : "dark";
  try { localStorage.setItem("winnotch-theme", root.dataset.theme); } catch {}
});

// Smooth scrolling is only for following a link within the page. Focus, find-in-page and
// everything else land at once.
document.addEventListener("click", (event) => {
  const link = event.target.closest("a[href*='#']");
  if (!link || reduceMotion || link.pathname !== location.pathname) return;
  root.style.scrollBehavior = "smooth";
  setTimeout(() => { root.style.scrollBehavior = ""; }, 1200);
});

// ── The driver: the section in view sets the ears and the current link, the way the app's
//    ears show what's live. ──────────────────────────────────────────────────────────────
if (nav) {
  const earItems = nav.querySelectorAll(".ear-slot > span");
  const navLinks = nav.querySelectorAll("a[href*='#']:not(.name)");
  // When a section has more than one live thing for an ear, they take turns every 4 s, as the
  // app's ears do. Not under reduced motion, and not while the tab is hidden.
  let turnTimer = 0;
  const takeTurns = (id) => {
    clearInterval(turnTimer);
    const turns = [...nav.querySelectorAll(`[data-for="${id}"][data-turn]`)];
    if (turns.length < 2 || reduceMotion) return;
    let index = 0;
    turnTimer = setInterval(() => {
      if (document.hidden) return;
      turns[index].classList.remove("on");
      index = (index + 1) % turns.length;
      turns[index].classList.add("on");
    }, 4000);
  };
  const showSection = (id) => {
    root.dataset.section = id;
    nav.classList.toggle("ears-on", Boolean(id));
    let firstTurn = true;
    for (const item of earItems) {
      const mine = item.dataset.for === id && (!("turn" in item.dataset) || firstTurn);
      if (item.dataset.for === id && "turn" in item.dataset) firstTurn = false;
      item.classList.toggle("on", mine);
    }
    takeTurns(id);
    for (const link of navLinks) {
      if (link.hash === `#${id}` && link.pathname === location.pathname) link.setAttribute("aria-current", "location");
      else if (link.getAttribute("aria-current") === "location") link.removeAttribute("aria-current");
    }
  };
  const sections = document.querySelectorAll("[data-ear]");
  const watcher = new IntersectionObserver((entries) => {
    for (const entry of entries) if (entry.isIntersecting) showSection(entry.target.dataset.ear);
  }, { rootMargin: "-35% 0px -60% 0px" });
  sections.forEach((section) => watcher.observe(section));
  if (sections[0] && scrollY < 40) showSection(sections[0].dataset.ear);

  // On a phone, the sections drop out of the notch.
  const menuToggle = nav.querySelector(".menu-toggle");
  const setMenu = (open) => {
    nav.classList.toggle("open", open);
    menuToggle?.setAttribute("aria-expanded", String(open));
    if (open) nav.querySelector(".notch-menu a")?.focus({ preventScroll: true });
  };
  menuToggle?.addEventListener("click", () => setMenu(!nav.classList.contains("open")));
  nav.querySelector(".notch-menu")?.addEventListener("click", (event) => { if (event.target.closest("a")) setMenu(false); });
  document.addEventListener("keydown", (event) => {
    if (event.key === "Escape" && nav.classList.contains("open")) { setMenu(false); menuToggle.focus(); }
  });
  document.addEventListener("click", (event) => { if (!nav.contains(event.target)) setMenu(false); });
}

// ── Mascots: page-mascot's sheets, moved the way the app moves them. ──
const Cell = { upLeft: 0, up: 1, upRight: 2, left: 3, center: 4, right: 5, downLeft: 6, down: 7, downRight: 8 };
const Reaction = { blink: 0, heart: 1, sparkle: 2, dizzy: 7, delighted: 8 };
const PAYOFFS = [Reaction.heart, Reaction.sparkle, Reaction.delighted];
const SECTORS = [Cell.right, Cell.downRight, Cell.down, Cell.downLeft, Cell.left, Cell.upLeft, Cell.up, Cell.upRight];
const DEAD_ZONE = 70;
const HYSTERESIS = 0.12;

// The cell to show for a pointer dx, dy away (y down), given the one showing now.
function direction(dx, dy, previous) {
  if (Math.hypot(dx, dy) < DEAD_ZONE) return Cell.center;
  const angle = Math.atan2(dy, dx);
  const width = Math.PI / 4;
  const index = SECTORS.indexOf(previous);
  if (index >= 0) {
    let offset = angle - index * width;
    while (offset > Math.PI) offset -= 2 * Math.PI;
    while (offset < -Math.PI) offset += 2 * Math.PI;
    if (Math.abs(offset) <= width / 2 + HYSTERESIS) return previous;
  }
  let slot = Math.round(angle / width) % 8;
  if (slot < 0) slot += 8;
  return SECTORS[slot];
}

// The poses a turn passes through, one step of the 3 × 3 grid at a time, as a head would.
function path(from, to) {
  let col = from % 3, row = Math.floor(from / 3);
  const steps = [];
  while (col !== to % 3 || row !== Math.floor(to / 3)) {
    col += Math.sign((to % 3) - col);
    row += Math.sign(Math.floor(to / 3) - row);
    steps.push(row * 3 + col);
  }
  return steps;
}

const mascots = [...document.querySelectorAll(".mascot[data-character]")].map((el, i) => {
  const id = el.dataset.character;
  el.style.setProperty("--sheet", `url("${base}images/mascots/${id}-directions.avif")`);
  el.style.setProperty("--phase", `${-(i * 0.37) % 3.2}s`);
  if (!el.querySelector(".sprite")) el.insertAdjacentHTML("afterbegin", '<span class="sprite"></span>');
  return { el, id, cell: Cell.center, steps: [], timer: 0, visible: false, reaction: null, boops: [] };
});

function show(m, cell, reaction = false) {
  m.el.classList.toggle("reacting", reaction);
  m.el.style.setProperty("--col", cell % 3);
  m.el.style.setProperty("--row", Math.floor(cell / 3));
}

function lookAt(m, target) {
  if (m.reaction !== null) return;
  if (target === (m.steps.at(-1) ?? m.cell)) return;
  m.steps = reduceMotion ? [target] : path(m.cell, target);
  if (m.timer) return;
  const step = () => {
    const next = m.steps.shift();
    if (next === undefined) { m.timer = 0; return; }
    m.cell = next;
    show(m, next);
    m.timer = setTimeout(step, 60);
  };
  step();
}

function react(m, reaction, ms) {
  if (!m.el.style.getPropertyValue("--reactions")) {
    m.el.style.setProperty("--reactions", `url("${base}images/mascots/${m.id}-reactions.avif")`);
  }
  clearTimeout(m.reactTimer);
  m.reaction = reaction;
  show(m, reaction, true);
  m.reactTimer = setTimeout(() => { m.reaction = null; show(m, m.cell); }, ms);
}

// A boop blinks, then shows a heart, a sparkle or delight in turn; the fourth within 1.6 s
// makes it dizzy instead.
function boop(m) {
  const now = performance.now();
  m.boops = [...m.boops.filter((t) => now - t < 1600), now];
  let payoff = PAYOFFS[(m.boops.length - 1) % PAYOFFS.length];
  if (m.boops.length >= 4) { m.boops = []; payoff = Reaction.dizzy; }
  if (!reduceMotion) {
    m.el.classList.remove("squash");
    void m.el.offsetWidth;
    m.el.classList.add("squash");
  }
  react(m, Reaction.blink, 140);
  setTimeout(() => react(m, payoff, 1100), 140);
}

if (mascots.length) {
  const seen = new IntersectionObserver((entries) => {
    for (const entry of entries) {
      const m = mascots.find((x) => x.el === entry.target);
      if (m) m.visible = entry.isIntersecting;
    }
  });
  mascots.forEach((m) => { show(m, m.cell); seen.observe(m.el); });

  let pointer = null, queued = false;
  const update = () => {
    queued = false;
    if (!pointer) return;
    for (const m of mascots) {
      if (!m.visible) continue;
      const r = m.el.getBoundingClientRect();
      lookAt(m, direction(pointer.x - (r.left + r.width / 2), pointer.y - (r.top + r.height / 2), m.steps.at(-1) ?? m.cell));
    }
  };
  const track = (event) => {
    pointer = { x: event.clientX, y: event.clientY };
    if (!queued) { queued = true; requestAnimationFrame(update); }
  };
  addEventListener("pointermove", track, { passive: true });
  addEventListener("pointerdown", track, { passive: true });

  document.querySelectorAll("[data-boop]").forEach((button) => {
    const m = mascots.find((x) => button.contains(x.el));
    if (m) button.addEventListener("click", () => boop(m));
  });

  // Now and then, a mascot on screen blinks.
  if (!reduceMotion) {
    const blink = () => {
      const awake = mascots.filter((m) => m.visible && m.reaction === null && !document.hidden);
      const m = awake[Math.floor(Math.random() * awake.length)];
      if (m) react(m, Reaction.blink, 150);
      setTimeout(blink, 1400 + Math.random() * 2400);
    };
    setTimeout(blink, 2200);
  }
}

// ── Sound poster: the three beats drop in when the section arrives. ──
document.querySelectorAll(".poster").forEach((poster) => {
  const once = new IntersectionObserver(([entry]) => {
    if (entry.isIntersecting) { poster.classList.add("in-view"); once.disconnect(); }
  }, { rootMargin: "0px 0px -10% 0px" });
  once.observe(poster);
});

// ── Inside the notch: the row you point at, or the one in the middle of the screen, fills the preview. ──
const modules = document.querySelector(".modules");
if (modules) {
  const rows = [...modules.querySelectorAll("li")];
  const pictures = [...document.querySelectorAll(".preview-frame img")];
  const caption = document.querySelector(".preview .caption");
  let hovering = false;
  const activate = (row) => {
    for (const r of rows) r.classList.toggle("active", r === row);
    modules.style.setProperty("--marker-y", `${row.offsetTop}px`);
    // The ear names the module you're on, as the app's tab does.
    const ear = document.querySelector("[data-module-label]");
    if (ear) ear.textContent = row.dataset.label;
    for (const p of pictures) p.classList.toggle("on", p.dataset.module === row.dataset.module);
    if (caption) caption.textContent = row.querySelector("img")?.alt ?? "";
  };
  rows.forEach((row) => row.addEventListener("pointerenter", () => { hovering = true; activate(row); }));
  modules.addEventListener("pointerleave", () => { hovering = false; });
  const middle = new IntersectionObserver((entries) => {
    if (hovering) return;
    for (const entry of entries) if (entry.isIntersecting) activate(entry.target);
  }, { rootMargin: "-45% 0px -50% 0px" });
  rows.forEach((row) => middle.observe(row));
  activate(rows[0]);
}

// ── While it's closed, one notch takes turns: every 4 s, only on screen, never under a pointer
//    or focus, and not at all under reduced motion. A choice stops the turns. ──
const closed = document.querySelector(".ears-demo");
if (closed) {
  const pill = closed.querySelector(".pill");
  const items = [...pill.querySelectorAll(".live-item")];
  const beside = pill.querySelector(".beside");
  const buttons = [...closed.querySelectorAll(".ears-legend button:not(.ears-pause)")];
  const pause = closed.querySelector(".ears-pause");
  let index = 0, timer = 0, onScreen = false, held = false, stopped = reduceMotion;
  const select = (i) => {
    index = i;
    items.forEach((item, n) => item.classList.toggle("on", n === i));
    buttons.forEach((b, n) => b.setAttribute("aria-pressed", String(n === i)));
    pill.style.setProperty("--w", `${items[i].dataset.w}px`);
    pill.style.setProperty("--h", `${items[i].dataset.h ?? 40}px`);
    beside.classList.toggle("on", "beside" in items[i].dataset);
  };
  const schedule = () => {
    clearTimeout(timer);
    if (onScreen && !held && !stopped) timer = setTimeout(() => { select((index + 1) % items.length); schedule(); }, 4000);
  };
  const setStopped = (value) => {
    stopped = value;
    pause.querySelector("b").textContent = stopped ? "Take turns" : "Stop taking turns";
    pause.querySelector("span").textContent = stopped ? "Show each one for a few seconds." : "Hold on the one showing.";
    schedule();
  };
  buttons.forEach((b, n) => b.addEventListener("click", () => { select(n); setStopped(true); }));
  pause.addEventListener("click", () => setStopped(!stopped));
  closed.addEventListener("pointerenter", () => { held = true; schedule(); });
  closed.addEventListener("pointerleave", () => { held = false; schedule(); });
  closed.addEventListener("focusin", () => { held = true; schedule(); });
  closed.addEventListener("focusout", () => { held = false; schedule(); });
  new IntersectionObserver(([entry]) => { onScreen = entry.isIntersecting; schedule(); }).observe(closed);
  select(0);
  setStopped(stopped);
}

// ── The open notch in the hero: a working copy of the app's pages, with sample content. ──
const open = document.querySelector(".demo");
if (open) {
  const $ = (selector) => open.querySelector(selector);
  const clockText = (s) => `${Math.floor(s / 60)}:${String(s % 60).padStart(2, "0")}`;

  // Tabs: click, or the arrow keys.
  const tabs = [...open.querySelectorAll("[role=tab]")];
  const choose = (tab) => {
    for (const t of tabs) {
      t.setAttribute("aria-selected", String(t === tab));
      t.tabIndex = t === tab ? 0 : -1;
      document.getElementById(t.getAttribute("aria-controls")).hidden = t !== tab;
    }
    drawTimer();
  };
  tabs.forEach((tab, i) => {
    tab.addEventListener("click", () => choose(tab));
    tab.addEventListener("keydown", (event) => {
      const to = { ArrowRight: i + 1, ArrowLeft: i - 1, Home: 0, End: tabs.length - 1 }[event.key];
      if (to === undefined) return;
      event.preventDefault();
      const next = tabs[(to + tabs.length) % tabs.length];
      choose(next);
      next.focus();
    });
  });

  // Sliders, switches and speakers.
  open.querySelectorAll("input[type=range]").forEach((input) => {
    const fill = () => input.style.setProperty("--v", `${input.value}%`);
    input.addEventListener("input", fill);
    fill();
  });
  const toggle = (button, on, off) => button.addEventListener("click", () => {
    const pressed = button.getAttribute("aria-pressed") !== "true";
    button.setAttribute("aria-pressed", String(pressed));
    button.querySelector("span").textContent = pressed ? on : off;
  });
  toggle($("[data-mic]"), "Mic off", "Mic on");
  toggle($("[data-awake]"), "Awake", "Stay awake");
  const outputs = [...open.querySelectorAll(".outputs button")];
  outputs.forEach((b) => b.addEventListener("click", () => outputs.forEach((o) => o.setAttribute("aria-pressed", String(o === b)))));

  // Music.
  const LENGTH = 214;
  let at = 56, playing = true;
  const drawSong = () => { $("[data-at]").textContent = clockText(at); $("[data-seek]").style.width = `${at / LENGTH * 100}%`; };
  $("[data-restart]").addEventListener("click", () => { at = 0; drawSong(); });
  $("[data-play]").addEventListener("click", (event) => {
    playing = !playing;
    event.currentTarget.setAttribute("aria-label", playing ? "Pause" : "Play");
    event.currentTarget.querySelector("path").setAttribute("d", playing ? "M7 5h4v14H7zM14 5h4v14h-4z" : "M7 5v14l12-7z");
    nav.classList.toggle("paused", !playing);
  });

  // The ruler timer: drag it, or use the arrow keys. While it runs, the ear shows it too.
  const STEP = 14;
  const ruler = $("[data-ruler]");
  const ear = document.querySelector("[data-ear-timer]");
  const resting = ear.textContent;
  let minutes = 5, left = 0, grab = null;
  function drawTimer() {
    const running = left > 0, value = running ? left / 60 : minutes;
    $("[data-time]").textContent = clockText(running ? left : Math.round(minutes) * 60);
    $("[data-ends]").textContent = running
      ? `Ends at ${new Date(Date.now() + left * 1000).toLocaleTimeString([], { hour: "numeric", minute: "2-digit" })}`
      : "Drag the ruler to set";
    $("[data-start]").hidden = running;
    $("[data-cancel]").hidden = !running;
    ruler.setAttribute("aria-valuenow", Math.round(value));
    ear.textContent = running ? clockText(left) : resting;
    ear.style.color = running ? "#FF9F0A" : "";
    const width = ruler.clientWidth, scale = devicePixelRatio || 1;
    if (!width) return;
    ruler.width = width * scale;
    ruler.height = 76 * scale;
    const g = ruler.getContext("2d"), middle = width / 2;
    g.scale(scale, scale);
    g.lineCap = "round";
    g.textAlign = "center";
    g.lineWidth = 2;
    g.font = `13px ${getComputedStyle(open).fontFamily}`;
    for (let m = 0; m <= 60; m++) {
      const x = middle + (m - value) * STEP, major = m % 5 === 0, on = running && m <= value;
      if (x < 2 || x > width - 2) continue;
      g.globalAlpha = Math.min(1, Math.min(x, width - x) / (width * .14));
      g.strokeStyle = on ? "#FF9F0A" : major ? "#fff" : "#5A5A63";
      g.beginPath(); g.moveTo(x, major ? 16 : 24); g.lineTo(x, 46); g.stroke();
      if (major) { g.fillStyle = on ? "#FF9F0A" : "#A1A1A6"; g.fillText(m, x, 68); }
    }
    g.globalAlpha = 1;
    g.strokeStyle = g.fillStyle = "#FF9F0A";
    g.lineWidth = 3;
    g.beginPath(); g.moveTo(middle, 6); g.lineTo(middle, 48); g.stroke();
    g.beginPath(); g.moveTo(middle - 7, 0); g.lineTo(middle + 7, 0); g.lineTo(middle, 10); g.fill();
  }
  const setMinutes = (m) => { minutes = Math.min(60, Math.max(1, m)); drawTimer(); };
  ruler.addEventListener("pointerdown", (event) => {
    if (left > 0) return;
    ruler.setPointerCapture(event.pointerId);
    grab = { x: event.clientX, minutes };
  });
  ruler.addEventListener("pointermove", (event) => { if (grab) setMinutes(grab.minutes + (grab.x - event.clientX) / STEP); });
  ruler.addEventListener("lostpointercapture", () => { grab = null; setMinutes(Math.round(minutes)); });
  ruler.addEventListener("keydown", (event) => {
    const by = { ArrowLeft: -1, ArrowDown: -1, ArrowRight: 1, ArrowUp: 1, PageDown: -5, PageUp: 5 }[event.key];
    if (!by || left > 0) return;
    event.preventDefault();
    setMinutes(minutes + by);
  });
  $("[data-start]").addEventListener("click", () => { left = Math.round(minutes) * 60; drawTimer(); $("[data-cancel]").focus(); });
  $("[data-cancel]").addEventListener("click", () => { left = 0; drawTimer(); $("[data-start]").focus(); });
  addEventListener("resize", drawTimer);

  const drawClock = () => { $("[data-clock]").textContent = new Date().toLocaleTimeString([], { hour: "numeric", minute: "2-digit" }); };
  setInterval(() => {
    drawClock();
    if (playing) { at = (at + 1) % LENGTH; drawSong(); }
    if (left > 0) { left--; drawTimer(); }
  }, 1000);
  drawClock();
  drawSong();
  drawTimer();
}

// ── Download. ──
if (!/Windows/.test(navigator.userAgent)) document.querySelectorAll(".not-windows").forEach((p) => { p.hidden = false; });
// Keep the version right after each release. If GitHub can't be reached, the one in the page stays.
fetch("https://api.github.com/repos/Pranava77/WinNotch/releases/latest")
  .then((r) => (r.ok ? r.json() : null))
  .then((r) => { if (/^v\d/.test(r?.tag_name)) document.querySelectorAll("[data-version]").forEach((v) => { v.textContent = r.tag_name.slice(1); }); })
  .catch(() => {});

// ── Visits and download clicks, counted by GoatCounter. No cookies, nothing kept in the browser, and no
//    script from anyone else: each count is one request, using https://www.goatcounter.com/help/pixel. ──
const counter = ""; // The site code, as in CODE.goatcounter.com. Empty turns counting off.
if (counter && location.hostname === "pranava77.github.io" && !navigator.webdriver) {
  const count = (values) => {
    const query = new URLSearchParams({ ...values, rnd: Math.random().toString(36).slice(2) });
    // keepalive lets the request finish when the click leaves the page.
    fetch(`https://${counter}.goatcounter.com/count?${query}`, { mode: "no-cors", credentials: "omit", keepalive: true }).catch(() => {});
  };
  const visit = () => count({
    p: location.pathname.replace(/index\.html$/, ""),
    t: document.title,
    r: document.referrer,
    q: location.search,
    s: `${screen.width},${screen.height},${devicePixelRatio}`,
  });
  // A page the browser loads ahead of time counts only once someone opens it.
  if (document.prerendering) document.addEventListener("prerenderingchange", visit, { once: true });
  else visit();
  document.addEventListener("click", (event) => {
    if (event.target.closest("a[href*='/releases/latest/download/']")) count({ p: "download-winnotch", t: "Download WinNotch", e: "true" });
  });
}
