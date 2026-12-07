const rawApiBaseUrl = (window.API_BASE_URL || "http://localhost:5050").trim().replace(/\/+$/, "");
const API_BASE_URL = /^https?:\/\//i.test(rawApiBaseUrl) ? rawApiBaseUrl : `https://${rawApiBaseUrl}`;
const ANALYTICS_SECRET_KEY = "driveGalleryAdminSecret";

const el = {
  authCard: document.getElementById("authCard"),
  authForm: document.getElementById("authForm"),
  secretInput: document.getElementById("secretInput"),
  authError: document.getElementById("authError"),
  dashboard: document.getElementById("dashboard"),
  botsToggleLabel: document.getElementById("botsToggleLabel"),
  includeBotsToggle: document.getElementById("includeBotsToggle"),
  botsCountBadge: document.getElementById("botsCountBadge"),
  rangeSelect: document.getElementById("rangeSelect"),
  refreshBtn: document.getElementById("refreshBtn"),
  lockBtn: document.getElementById("lockBtn"),
  kpiTotalViews: document.getElementById("kpiTotalViews"),
  kpiTotalShares: document.getElementById("kpiTotalShares"),
  kpiTotalShareVisits: document.getElementById("kpiTotalShareVisits"),
  kpiTrackedFiles: document.getElementById("kpiTrackedFiles"),
  kpiUniqueIps: document.getElementById("kpiUniqueIps"),
  chartTitle: document.getElementById("chartTitle"),
  analyticsChart: document.getElementById("analyticsChart"),
  topFilesList: document.getElementById("topFilesList"),
  topIpsList: document.getElementById("topIpsList"),
  recentCountBadge: document.getElementById("recentCountBadge"),
  recentEventsBody: document.getElementById("recentEventsBody")
};

document.addEventListener("DOMContentLoaded", () => {
  el.authForm.addEventListener("submit", async (e) => {
    e.preventDefault();
    const secret = el.secretInput.value.trim();
    if (!secret) return;
    await loadDashboard(secret);
  });

  el.refreshBtn.addEventListener("click", () => {
    const secret = sessionStorage.getItem(ANALYTICS_SECRET_KEY);
    if (secret) loadDashboard(secret);
  });

  el.rangeSelect.addEventListener("change", () => {
    const secret = sessionStorage.getItem(ANALYTICS_SECRET_KEY);
    if (secret) loadDashboard(secret);
  });

  if (el.includeBotsToggle) {
    el.includeBotsToggle.addEventListener("change", () => {
      const secret = sessionStorage.getItem(ANALYTICS_SECRET_KEY);
      if (secret) loadDashboard(secret);
    });
  }

  el.lockBtn.addEventListener("click", () => {
    sessionStorage.removeItem(ANALYTICS_SECRET_KEY);
    showAuthGate();
  });

  const savedSecret = sessionStorage.getItem(ANALYTICS_SECRET_KEY);
  if (savedSecret) {
    loadDashboard(savedSecret);
  } else {
    showAuthGate();
  }
});

function showAuthGate(errorMessage = "") {
  el.authCard.classList.remove("hidden");
  el.dashboard.classList.add("hidden");
  if (el.botsToggleLabel) el.botsToggleLabel.classList.add("hidden");
  el.rangeSelect.classList.add("hidden");
  el.refreshBtn.classList.add("hidden");
  el.lockBtn.classList.add("hidden");

  if (errorMessage) {
    el.authError.textContent = errorMessage;
    el.authError.classList.remove("hidden");
  } else {
    el.authError.classList.add("hidden");
  }

  el.secretInput.value = "";
  el.secretInput.focus();
}

async function loadDashboard(secret) {
  el.authError.classList.add("hidden");
  el.refreshBtn.classList.add("spinning");

  const days = parseInt(el.rangeSelect.value, 10) || 30;
  const includeBots = Boolean(el.includeBotsToggle && el.includeBotsToggle.checked);

  try {
    const response = await fetch(`${API_BASE_URL}/api/drive-gallery/analytics?top=50&days=${days}&includeBots=${includeBots}`, {
      headers: { "X-Admin-Secret": secret }
    });

    if (response.status === 401) {
      sessionStorage.removeItem(ANALYTICS_SECRET_KEY);
      showAuthGate("Invalid admin secret. Please try again.");
      return;
    }

    if (!response.ok) {
      throw new Error(`HTTP ${response.status}`);
    }

    const data = await response.json();
    sessionStorage.setItem(ANALYTICS_SECRET_KEY, secret);

    el.authCard.classList.add("hidden");
    el.dashboard.classList.remove("hidden");
    if (el.botsToggleLabel) el.botsToggleLabel.classList.remove("hidden");
    el.rangeSelect.classList.remove("hidden");
    el.refreshBtn.classList.remove("hidden");
    el.lockBtn.classList.remove("hidden");

    renderDashboard(data, days);
  } catch (err) {
    console.error("[DriveGallery] Failed to load analytics:", err);
    showAuthGate("Unable to connect to the analytics API.");
  } finally {
    el.refreshBtn.classList.remove("spinning");
  }
}

function renderDashboard(data, days) {
  el.kpiTotalViews.textContent = (data.totalViews ?? 0).toLocaleString();
  el.kpiTotalShares.textContent = (data.totalShares ?? 0).toLocaleString();
  el.kpiTotalShareVisits.textContent = (data.totalShareVisits ?? 0).toLocaleString();
  el.kpiTrackedFiles.textContent = (data.trackedFilesCount ?? 0).toLocaleString();
  el.kpiUniqueIps.textContent = (data.uniqueIpsCount ?? 0).toLocaleString();
  if (el.botsCountBadge) {
    el.botsCountBadge.textContent = (data.botEventsCount ?? 0).toLocaleString();
  }
  el.chartTitle.textContent = `Daily Activity (Last ${days} Days)`;

  renderChart(data.daily || []);
  renderTopFiles(data.topFiles || []);
  renderTopIps(data.topIps || []);
  renderRecentEvents(data.recentEvents || []);
}

function renderChart(daily) {
  el.analyticsChart.innerHTML = "";
  if (daily.length === 0) return;

  const maxVal = Math.max(
    1,
    ...daily.map((d) => Math.max(d.views || 0, d.shares || 0, d.shareVisits || 0))
  );

  const labelStep = daily.length > 60 ? Math.ceil(daily.length / 10) : daily.length > 20 ? 3 : 1;

  daily.forEach((day, idx) => {
    const col = document.createElement("div");
    col.className = "chart-day";
    col.title = `${day.date}: ${day.views} views, ${day.shares} shares, ${day.shareVisits} share visits`;

    const bars = document.createElement("div");
    bars.className = "chart-bars";

    const addBar = (val, cls) => {
      const bar = document.createElement("div");
      bar.className = `chart-bar ${cls}`;
      const pct = val > 0 ? Math.max(6, Math.round((val / maxVal) * 100)) : 2;
      bar.style.height = `${pct}%`;
      bars.appendChild(bar);
    };

    addBar(day.views || 0, "bar-views");
    addBar(day.shares || 0, "bar-shares");
    addBar(day.shareVisits || 0, "bar-visits");

    const label = document.createElement("span");
    label.className = "chart-label";
    label.textContent = (idx % labelStep === 0 || idx === daily.length - 1) ? day.date.slice(5) : "";

    col.appendChild(bars);
    col.appendChild(label);
    el.analyticsChart.appendChild(col);
  });
}

function renderTopFiles(topFiles) {
  el.topFilesList.innerHTML = "";
  if (topFiles.length === 0) {
    el.topFilesList.innerHTML = `<div class="analytics-empty">No file accesses or shares recorded yet.</div>`;
    return;
  }

  topFiles.forEach((item) => {
    const row = document.createElement("a");
    row.className = "analytics-top-row";
    row.href = `index.html?id=${encodeURIComponent(item.fileId)}`;
    row.style.textDecoration = "none";

    if (item.thumbnailUrl) {
      const img = document.createElement("img");
      img.className = "analytics-thumb";
      img.src = item.thumbnailUrl;
      img.alt = item.name || "Thumbnail";
      img.referrerPolicy = "no-referrer";
      row.appendChild(img);
    }

    const info = document.createElement("div");
    info.className = "analytics-file-info";

    const name = document.createElement("div");
    name.className = "analytics-file-name";
    name.textContent = item.name || item.fileId;

    const type = document.createElement("div");
    type.className = "analytics-file-type";
    type.textContent = item.mediaType || "image";

    info.appendChild(name);
    info.appendChild(type);

    const metrics = document.createElement("div");
    metrics.className = "analytics-metrics";
    metrics.innerHTML = `
      <span class="metric-pill">${item.views ?? 0} views</span>
      <span class="metric-pill">${item.shares ?? 0} shares</span>
      <span class="metric-pill">${item.shareVisits ?? 0} visits</span>
    `;

    row.appendChild(info);
    row.appendChild(metrics);
    el.topFilesList.appendChild(row);
  });
}

function renderTopIps(topIps) {
  el.topIpsList.innerHTML = "";
  if (topIps.length === 0) {
    el.topIpsList.innerHTML = `<div class="analytics-empty">No visitor IPs recorded yet.</div>`;
    return;
  }

  topIps.forEach((entry) => {
    const row = document.createElement("div");
    row.className = "ip-row";

    const info = document.createElement("div");
    info.className = "ip-info";

    const ipEl = document.createElement("div");
    ipEl.className = "ip-address";
    ipEl.textContent = entry.ip || "unknown";
    if (entry.isBot) {
      const botPill = document.createElement("span");
      botPill.className = "bot-badge";
      botPill.textContent = entry.botCategory || "Crawler";
      ipEl.appendChild(botPill);
    }

    const seenEl = document.createElement("div");
    seenEl.className = "ip-seen";
    seenEl.textContent = entry.lastSeenAt ? `Last seen ${formatTimestamp(entry.lastSeenAt)}` : "";

    info.appendChild(ipEl);
    info.appendChild(seenEl);

    const metrics = document.createElement("div");
    metrics.className = "analytics-metrics";
    metrics.innerHTML = `
      <span class="metric-pill">${entry.views ?? 0} views</span>
      <span class="metric-pill">${entry.shares ?? 0} shares</span>
      <span class="metric-pill">${entry.shareVisits ?? 0} visits</span>
    `;

    row.appendChild(info);
    row.appendChild(metrics);
    el.topIpsList.appendChild(row);
  });
}

function renderRecentEvents(events) {
  el.recentEventsBody.innerHTML = "";
  el.recentCountBadge.textContent = `${events.length} events`;

  if (events.length === 0) {
    el.recentEventsBody.innerHTML = `<tr><td colspan="4" class="analytics-empty">No recent activity yet.</td></tr>`;
    return;
  }

  events.forEach((ev) => {
    const tr = document.createElement("tr");

    const tdTime = document.createElement("td");
    tdTime.textContent = formatTimestamp(ev.timestamp);

    const tdIp = document.createElement("td");
    tdIp.className = "activity-ip";
    tdIp.textContent = ev.ip || "unknown";
    if (ev.isBot) {
      const botPill = document.createElement("span");
      botPill.className = "bot-badge";
      botPill.textContent = ev.botCategory || "Crawler";
      tdIp.appendChild(botPill);
    }

    const tdEvent = document.createElement("td");
    const badge = document.createElement("span");
    const normalized = (ev.eventType || "").toLowerCase();
    badge.className = `event-badge event-${normalized}`;
    badge.textContent = normalized.replace("_", " ");
    tdEvent.appendChild(badge);

    const tdFile = document.createElement("td");
    const link = document.createElement("a");
    link.className = "activity-file-link";
    link.href = `index.html?id=${encodeURIComponent(ev.fileId)}`;
    link.textContent = ev.fileName || ev.fileId;
    tdFile.appendChild(link);

    tr.appendChild(tdTime);
    tr.appendChild(tdIp);
    tr.appendChild(tdEvent);
    tr.appendChild(tdFile);
    el.recentEventsBody.appendChild(tr);
  });
}

function formatTimestamp(isoString) {
  try {
    const date = new Date(isoString);
    return date.toLocaleString(undefined, {
      month: "short",
      day: "numeric",
      hour: "2-digit",
      minute: "2-digit",
      second: "2-digit"
    });
  } catch (_) {
    return isoString || "";
  }
}
