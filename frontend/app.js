/**
 * ==============================================================================
 * Drive Photo Viewer - Frontend Application
 * Pure Vanilla JavaScript (ES6+), zero external dependencies
 * ==============================================================================
 */

// ==============================================================================
// 1. CONFIGURATION
// Point this to your backend Lightsail Nginx domain (or localhost for dev)
// ==============================================================================
const rawApiBaseUrl = (window.API_BASE_URL || "http://localhost:5050").trim().replace(/\/+$/, "");
const API_BASE_URL = /^https?:\/\//i.test(rawApiBaseUrl) ? rawApiBaseUrl : `https://${rawApiBaseUrl}`;
const SUBMIT_FORM_URL = (window.SUBMIT_FORM_URL || "").trim();

const PAGE_SIZE = 60;

// ==============================================================================
// 2. STATE MANAGEMENT
// ==============================================================================
const state = {
  allPhotos: [],
  filteredPhotos: [],
  selectedTags: new Set(), // empty Set means "All"
  selectedMediaType: "all", // "all" | "image" | "gif" | "video"
  searchTerm: "",
  currentLightboxIndex: -1,
  isLoading: false,
  isLoadingMore: false,
  offset: 0,
  totalCount: 0,
  filteredCount: 0,
  hasMore: false,
  tagCounts: new Map()
};

// ==============================================================================
// 3. DOM ELEMENTS
// ==============================================================================
const elements = {
  galleryGrid: document.getElementById("galleryGrid"),
  tagFilterBar: document.getElementById("tagFilterBar"),
  mediaTypeTabs: document.getElementById("mediaTypeTabs"),
  searchInput: document.getElementById("searchInput"),
  clearSearchBtn: document.getElementById("clearSearchBtn"),
  photoCountBadge: document.getElementById("photoCountBadge"),
  refreshBtn: document.getElementById("refreshBtn"),
  loadingOverlay: document.getElementById("loadingOverlay"),
  scrollSentinel: document.getElementById("scrollSentinel"),
  filterInfoBar: document.getElementById("filterInfoBar"),
  filterStatsText: document.getElementById("filterStatsText"),
  resetFiltersBtn: document.getElementById("resetFiltersBtn"),
  emptyState: document.getElementById("emptyState"),
  emptyResetBtn: document.getElementById("emptyResetBtn"),
  errorBanner: document.getElementById("errorBanner"),
  errorTitle: document.getElementById("errorTitle"),
  errorMessage: document.getElementById("errorMessage"),
  retryBtn: document.getElementById("retryBtn"),

  // Lightbox
  lightboxModal: document.getElementById("lightboxModal"),
  lightboxBackdrop: document.getElementById("lightboxBackdrop"),
  lightboxImage: document.getElementById("lightboxImage"),
  lightboxVideo: document.getElementById("lightboxVideo"),
  lightboxIframe: document.getElementById("lightboxIframe"),
  lightboxSpinner: document.getElementById("lightboxSpinner"),
  lightboxCounter: document.getElementById("lightboxCounter"),
  lightboxTitle: document.getElementById("lightboxTitle"),
  lightboxEmbedBtn: document.getElementById("lightboxEmbedBtn"),
  lightboxEmbedLabel: document.getElementById("lightboxEmbedLabel"),
  lightboxDescription: document.getElementById("lightboxDescription"),
  lightboxDate: document.getElementById("lightboxDate"),
  lightboxDimensions: document.getElementById("lightboxDimensions"),
  lightboxTags: document.getElementById("lightboxTags"),
  lightboxOriginalLink: document.getElementById("lightboxOriginalLink"),
  lightboxCloseBtn: document.getElementById("lightboxCloseBtn"),
  lightboxPrevBtn: document.getElementById("lightboxPrevBtn"),
  lightboxNextBtn: document.getElementById("lightboxNextBtn"),

  // Analytics
  analyticsModal: document.getElementById("analyticsModal"),
  analyticsBackdrop: document.getElementById("analyticsBackdrop"),
  analyticsCloseBtn: document.getElementById("analyticsCloseBtn"),
  analyticsRefreshBtn: document.getElementById("analyticsRefreshBtn"),
  analyticsLockBtn: document.getElementById("analyticsLockBtn"),
  analyticsAuthForm: document.getElementById("analyticsAuthForm"),
  analyticsSecretInput: document.getElementById("analyticsSecretInput"),
  analyticsAuthError: document.getElementById("analyticsAuthError"),
  analyticsBody: document.getElementById("analyticsBody"),
  kpiTotalViews: document.getElementById("kpiTotalViews"),
  kpiTotalShares: document.getElementById("kpiTotalShares"),
  kpiTotalShareVisits: document.getElementById("kpiTotalShareVisits"),
  kpiTrackedFiles: document.getElementById("kpiTrackedFiles"),
  analyticsChart: document.getElementById("analyticsChart"),
  analyticsTopFiles: document.getElementById("analyticsTopFiles")
};

// ==============================================================================
// 4. INITIALIZATION & EVENT LISTENERS
// ==============================================================================
let pendingDeepLinkId = new URLSearchParams(window.location.search).get("id");

document.addEventListener("DOMContentLoaded", () => {
  const submitBtn = document.getElementById("submitBtn");
  if (submitBtn && SUBMIT_FORM_URL) {
    submitBtn.href = SUBMIT_FORM_URL;
    submitBtn.classList.remove("hidden");
  }
  initEventListeners();
  initInfiniteScroll();
  loadGallery(false, false);

  // Periodic background refresh every 5 minutes (uses backend cache)
  setInterval(() => {
    if (document.visibilityState === "visible" && !state.isLoading && !state.isLoadingMore) {
      loadGallery(false, false);
    }
  }, 5 * 60 * 1000);
});

function initEventListeners() {
  // Search input with real-time filtering
  elements.searchInput.addEventListener("input", handleSearchInput);
  elements.clearSearchBtn.addEventListener("click", clearSearch);

  // Media Type filter tabs
  elements.mediaTypeTabs.addEventListener("click", (e) => {
    const tab = e.target.closest(".type-tab");
    if (!tab) return;
    state.selectedMediaType = tab.dataset.type || "all";
    updateMediaTypeTabsActiveState();
    applyFilters();
  });

  // Refresh & Reset buttons
  elements.refreshBtn.addEventListener("click", () => loadGallery(true));
  elements.retryBtn.addEventListener("click", () => loadGallery(true));
  elements.resetFiltersBtn.addEventListener("click", resetAllFilters);
  elements.emptyResetBtn.addEventListener("click", resetAllFilters);

  // Lightbox Controls
  elements.lightboxCloseBtn.addEventListener("click", closeLightbox);
  elements.lightboxBackdrop.addEventListener("click", closeLightbox);
  elements.lightboxPrevBtn.addEventListener("click", showPrevPhoto);
  elements.lightboxNextBtn.addEventListener("click", showNextPhoto);
  if (elements.lightboxEmbedBtn) {
    elements.lightboxEmbedBtn.addEventListener("click", copyEmbedCode);
  }

  // Global Keyboard Navigation
  document.addEventListener("keydown", handleKeyDown);

  // Mobile Swipe Detection for Lightbox
  initTouchSwipe();

  // Analytics Modal
  initAnalyticsListeners();
}

// ==============================================================================
// 5. DATA FETCHING & ERROR HANDLING
// ==============================================================================
function parseSearchInput(raw) {
  const searchTags = [];
  const textTokens = [];
  const parts = (raw || "").trim().split(/\s+/).filter(Boolean);

  for (const part of parts) {
    if (part.startsWith("#") && part.length > 1) {
      searchTags.push(part.slice(1).toLowerCase());
    } else {
      textTokens.push(part);
    }
  }

  return {
    searchTags,
    textQuery: textTokens.join(" ").toLowerCase()
  };
}

function getEffectiveFilters() {
  const { searchTags, textQuery } = parseSearchInput(state.searchTerm);
  const combinedTags = new Set(state.selectedTags);
  for (const t of searchTags) {
    combinedTags.add(t);
  }
  return {
    tags: Array.from(combinedTags),
    textQuery,
    mediaType: state.selectedMediaType
  };
}

function initInfiniteScroll() {
  if (!elements.scrollSentinel || !("IntersectionObserver" in window)) return;

  const observer = new IntersectionObserver(
    (entries) => {
      const entry = entries[0];
      if (entry && entry.isIntersecting && state.hasMore && !state.isLoading && !state.isLoadingMore) {
        loadGallery(false, true);
      }
    },
    { rootMargin: "300px" }
  );

  observer.observe(elements.scrollSentinel);
}

async function loadGallery(isManualRefresh = false, append = false) {
  if (append) {
    if (state.isLoading || state.isLoadingMore || !state.hasMore) return;
    state.isLoadingMore = true;
  } else {
    if (state.isLoading) return;
    state.isLoading = true;
    state.offset = 0;

    elements.refreshBtn.disabled = true;
    if (elements.loadingOverlay) {
      elements.loadingOverlay.classList.remove("hidden");
    }
    if (isManualRefresh) {
      elements.refreshBtn.classList.add("spinning");
    }

    showError(false);
    renderSkeletons(12);
    elements.emptyState.classList.add("hidden");
    elements.photoCountBadge.textContent = "Loading...";
  }

  const { tags, textQuery, mediaType } = getEffectiveFilters();
  const params = new URLSearchParams({
    offset: String(append ? state.offset : 0),
    limit: String(PAGE_SIZE)
  });

  if (isManualRefresh) params.set("refresh", "true");
  if (mediaType && mediaType !== "all") params.set("mediaType", mediaType);
  if (tags.length > 0) params.set("tags", tags.join(","));
  if (textQuery) params.set("q", textQuery);

  const endpoint = `${API_BASE_URL.replace(/\/+$/, "")}/api/drive-gallery?${params.toString()}`;

  try {
    const response = await fetch(endpoint, {
      method: "GET",
      cache: isManualRefresh ? "no-store" : "default",
      headers: { "Accept": "application/json" }
    });

    if (!response.ok) {
      let errorMsg = `Server responded with HTTP ${response.status} (${response.statusText})`;
      try {
        const errorJson = await response.json();
        if (errorJson.message) errorMsg = errorJson.message;
      } catch (_) {}
      throw new Error(errorMsg);
    }

    const data = await response.json();
    const items = Array.isArray(data) ? data : data.items;

    if (!Array.isArray(items)) {
      throw new Error("Invalid response format: expected an array of photo objects.");
    }

    if (append) {
      state.filteredPhotos = state.filteredPhotos.concat(items);
      state.allPhotos = state.filteredPhotos;
      appendGalleryCards(items, state.filteredPhotos.length - items.length);
    } else {
      state.filteredPhotos = items;
      state.allPhotos = items;

      if (data.tagCounts && typeof data.tagCounts === "object") {
        state.tagCounts = new Map(Object.entries(data.tagCounts));
      } else {
        buildTagMap(items);
      }

      renderTagChips();
      renderGalleryGrid();
    }

    state.totalCount = typeof data.totalCount === "number" ? data.totalCount : state.filteredPhotos.length;
    state.filteredCount = typeof data.filteredCount === "number" ? data.filteredCount : state.filteredPhotos.length;
    state.hasMore = Boolean(data.hasMore);
    state.offset = (append ? state.offset : 0) + items.length;

    if (elements.scrollSentinel) {
      elements.scrollSentinel.classList.toggle("hidden", !state.hasMore);
    }

    updateFilterInfoBar();
    elements.photoCountBadge.textContent = `${state.totalCount} photo${state.totalCount === 1 ? "" : "s"}`;

    if (!append && pendingDeepLinkId) {
      const targetIdx = state.filteredPhotos.findIndex((p) => p.id === pendingDeepLinkId);
      pendingDeepLinkId = null;
      if (targetIdx !== -1) {
        openLightbox(targetIdx);
      }
    }
  } catch (error) {
    console.error("[DriveGallery] Failed to fetch gallery images:", error);
    if (!append) {
      showError(true, "Unable to load gallery", error.message || "Failed to connect to the backend API.");
      elements.galleryGrid.innerHTML = "";
      elements.photoCountBadge.textContent = "Offline";
    }
  } finally {
    if (append) {
      state.isLoadingMore = false;
    } else {
      state.isLoading = false;
      elements.refreshBtn.disabled = false;
      elements.refreshBtn.classList.remove("spinning");
      if (elements.loadingOverlay) {
        elements.loadingOverlay.classList.add("hidden");
      }
    }
  }
}

function showError(visible, title = "", message = "") {
  if (visible) {
    elements.errorTitle.textContent = title;
    elements.errorMessage.textContent = message;
    elements.errorBanner.classList.remove("hidden");
  } else {
    elements.errorBanner.classList.add("hidden");
  }
}

// ==============================================================================
// 6. TAGS & SEARCH FILTERING
// ==============================================================================
function buildTagMap(photos) {
  state.tagCounts.clear();

  for (const photo of photos) {
    if (Array.isArray(photo.tags)) {
      for (const rawTag of photo.tags) {
        const tag = rawTag.trim().toLowerCase();
        if (tag) {
          state.tagCounts.set(tag, (state.tagCounts.get(tag) || 0) + 1);
        }
      }
    }
  }
}

function renderTagChips() {
  elements.tagFilterBar.innerHTML = "";

  // "All" chip
  const allChip = createTagChip("All", state.allPhotos.length, state.selectedTags.size === 0, () => {
    state.selectedTags.clear();
    updateTagChipsActiveState();
    applyFilters();
  });
  elements.tagFilterBar.appendChild(allChip);

  // Sort tags by frequency descending, then alphabetically
  const sortedTags = Array.from(state.tagCounts.entries()).sort((a, b) => {
    if (b[1] !== a[1]) return b[1] - a[1];
    return a[0].localeCompare(b[0]);
  });

  for (const [tag, count] of sortedTags) {
    const isSelected = state.selectedTags.has(tag);
    const chip = createTagChip(`#${tag}`, count, isSelected, () => {
      if (state.selectedTags.has(tag)) {
        state.selectedTags.delete(tag);
      } else {
        state.selectedTags.add(tag);
      }
      updateTagChipsActiveState();
      applyFilters();
    });
    chip.dataset.tag = tag;
    elements.tagFilterBar.appendChild(chip);
  }
}

function createTagChip(label, count, isActive, onClick) {
  const button = document.createElement("button");
  button.className = `tag-chip ${isActive ? "active" : ""}`;
  button.type = "button";

  const labelSpan = document.createElement("span");
  labelSpan.textContent = label;
  button.appendChild(labelSpan);

  const countSpan = document.createElement("span");
  countSpan.className = "tag-count";
  countSpan.textContent = count;
  button.appendChild(countSpan);

  button.addEventListener("click", onClick);
  return button;
}

function updateTagChipsActiveState() {
  const chips = elements.tagFilterBar.querySelectorAll(".tag-chip");
  chips.forEach((chip) => {
    const tag = chip.dataset.tag;
    if (!tag && state.selectedTags.size === 0) {
      chip.classList.add("active");
    } else if (tag && state.selectedTags.has(tag)) {
      chip.classList.add("active");
    } else {
      chip.classList.remove("active");
    }
  });
}

let searchDebounceTimer = null;

function handleSearchInput(e) {
  state.searchTerm = e.target.value.trim().toLowerCase();
  elements.clearSearchBtn.classList.toggle("hidden", state.searchTerm.length === 0);

  clearTimeout(searchDebounceTimer);
  searchDebounceTimer = setTimeout(() => {
    applyFilters();
  }, 300);
}

function clearSearch() {
  clearTimeout(searchDebounceTimer);
  elements.searchInput.value = "";
  state.searchTerm = "";
  elements.clearSearchBtn.classList.add("hidden");
  applyFilters();
}

function updateMediaTypeTabsActiveState() {
  const tabs = elements.mediaTypeTabs.querySelectorAll(".type-tab");
  tabs.forEach((tab) => {
    const isActive = tab.dataset.type === state.selectedMediaType;
    tab.classList.toggle("active", isActive);
    tab.setAttribute("aria-selected", String(isActive));
  });
}

function resetAllFilters() {
  clearSearch();
  state.selectedTags.clear();
  state.selectedMediaType = "all";
  updateTagChipsActiveState();
  updateMediaTypeTabsActiveState();
  applyFilters();
}

function applyFilters() {
  loadGallery(false, false);
}

function updateFilterInfoBar() {
  const { tags, textQuery, mediaType } = getEffectiveFilters();
  const hasActiveFilter = tags.length > 0 || textQuery.length > 0 || mediaType !== "all";
  if (!hasActiveFilter) {
    elements.filterInfoBar.classList.add("hidden");
    return;
  }

  elements.filterInfoBar.classList.remove("hidden");
  let filterDesc = `Showing ${state.filteredCount} of ${state.totalCount} items`;
  if (mediaType !== "all") {
    filterDesc += ` (${mediaType}s)`;
  }
  if (tags.length > 0) {
    const tagList = tags.map(t => `#${t}`).join(", ");
    filterDesc += ` tagged ${tagList}`;
  }
  if (textQuery) {
    filterDesc += ` matching "${textQuery}"`;
  }
  elements.filterStatsText.textContent = filterDesc;
}

// ==============================================================================
// 7. GALLERY RENDERING & SKELETONS
// ==============================================================================
function renderSkeletons(count = 12) {
  elements.galleryGrid.innerHTML = "";
  for (let i = 0; i < count; i++) {
    const skeleton = document.createElement("div");
    skeleton.className = "skeleton-card";
    elements.galleryGrid.appendChild(skeleton);
  }
}

function renderGalleryGrid() {
  elements.galleryGrid.innerHTML = "";

  if (state.filteredPhotos.length === 0) {
    elements.emptyState.classList.remove("hidden");
    return;
  }

  elements.emptyState.classList.add("hidden");
  appendGalleryCards(state.filteredPhotos, 0);
}

function appendGalleryCards(photos, startIndex = 0) {
  photos.forEach((photo, idx) => {
    const index = startIndex + idx;
    const card = document.createElement("div");
    card.className = "photo-card";
    card.tabIndex = 0;
    card.setAttribute("role", "button");
    card.setAttribute("aria-label", `View photo: ${photo.name}`);

    // Thumbnail Image with lazy loading and no-referrer for Google Drive CDN
    const img = document.createElement("img");
    img.loading = "lazy";
    img.referrerPolicy = "no-referrer";
    img.alt = photo.name || "Gallery photo";

    img.addEventListener("load", () => {
      img.classList.add("loaded");
    });

    // Fallback if thumbnail fails to load
    img.addEventListener("error", () => {
      img.alt = "Failed to load image";
    });

    img.src = photo.thumbnailUrl;

    // Overlay with details
    const overlay = document.createElement("div");
    overlay.className = "card-overlay";

    const title = document.createElement("div");
    title.className = "card-title";
    title.textContent = photo.name || "Untitled";
    overlay.appendChild(title);

    const meta = document.createElement("div");
    meta.className = "card-meta";
    const dateFormatted = photo.createdTime ? formatDate(photo.createdTime) : "";
    meta.textContent = dateFormatted;
    if (photo.width && photo.height) {
      meta.textContent += ` • ${photo.width}×${photo.height}`;
    }
    overlay.appendChild(meta);

    if (Array.isArray(photo.tags) && photo.tags.length > 0) {
      const tagsContainer = document.createElement("div");
      tagsContainer.className = "card-tags";
      photo.tags.slice(0, 3).forEach((t) => {
        const tagSpan = document.createElement("span");
        tagSpan.className = "card-tag";
        tagSpan.textContent = `#${t}`;
        tagsContainer.appendChild(tagSpan);
      });
      if (photo.tags.length > 3) {
        const moreSpan = document.createElement("span");
        moreSpan.className = "card-tag";
        moreSpan.textContent = `+${photo.tags.length - 3}`;
        tagsContainer.appendChild(moreSpan);
      }
      overlay.appendChild(tagsContainer);
    }

    card.appendChild(img);

    // Media type badge for GIFs & Videos
    const itemType = (photo.mediaType || "image").toLowerCase();
    if (itemType === "gif") {
      const badge = document.createElement("span");
      badge.className = "media-badge badge-gif";
      badge.textContent = "GIF";
      card.appendChild(badge);
    } else if (itemType === "video") {
      const badge = document.createElement("span");
      badge.className = "media-badge badge-video";
      const durText = photo.durationMillis ? ` ${formatDuration(photo.durationMillis)}` : " VIDEO";
      badge.innerHTML = `<svg viewBox="0 0 24 24"><polygon points="5 3 19 12 5 21 5 3"></polygon></svg><span>${durText}</span>`;
      card.appendChild(badge);
    }

    card.appendChild(overlay);

    // Open lightbox on click or Enter/Space keypress
    card.addEventListener("click", () => openLightbox(index));
    card.addEventListener("keydown", (e) => {
      if (e.key === "Enter" || e.key === " ") {
        e.preventDefault();
        openLightbox(index);
      }
    });

    elements.galleryGrid.appendChild(card);
  });
}

// ==============================================================================
// 8. LIGHTBOX MODAL
// ==============================================================================
function openLightbox(index) {
  if (index < 0 || index >= state.filteredPhotos.length) return;
  state.currentLightboxIndex = index;

  elements.lightboxModal.classList.remove("hidden");
  document.body.style.overflow = "hidden"; // Prevent background scroll

  updateLightboxContent();
  preloadAdjacentImages(index);
}

function resetLightboxMedia() {
  elements.lightboxImage.src = "";
  elements.lightboxImage.classList.remove("loaded");
  elements.lightboxImage.classList.add("hidden");

  elements.lightboxVideo.pause();
  elements.lightboxVideo.removeAttribute("src");
  elements.lightboxVideo.load();
  elements.lightboxVideo.classList.add("hidden");

  elements.lightboxIframe.src = "";
  elements.lightboxIframe.classList.add("hidden");
}

function closeLightbox() {
  elements.lightboxModal.classList.add("hidden");
  document.body.style.overflow = "";
  state.currentLightboxIndex = -1;
  resetLightboxMedia();
}

function updateLightboxContent() {
  const photo = state.filteredPhotos[state.currentLightboxIndex];
  if (!photo) return;

  trackAnalyticsEvent(photo.id, "view");

  // Counter
  elements.lightboxCounter.textContent = `${state.currentLightboxIndex + 1} / ${state.filteredPhotos.length}`;

  // Reset active media elements
  resetLightboxMedia();

  const itemType = (photo.mediaType || "image").toLowerCase();
  const resolvedFullUrl = (photo.fullUrl && photo.fullUrl.startsWith("/"))
    ? `${API_BASE_URL.replace(/\/+$/, "")}${photo.fullUrl}`
    : photo.fullUrl;

  if (itemType === "video") {
    const isDrivePreview = resolvedFullUrl && resolvedFullUrl.includes("drive.google.com/file/") && resolvedFullUrl.includes("/preview");
    if (isDrivePreview) {
      elements.lightboxSpinner.classList.remove("hidden");
      elements.lightboxIframe.classList.remove("hidden");
      elements.lightboxIframe.onload = () => {
        elements.lightboxSpinner.classList.add("hidden");
      };
      elements.lightboxIframe.src = resolvedFullUrl;
    } else {
      elements.lightboxSpinner.classList.remove("hidden");
      elements.lightboxVideo.classList.remove("hidden");
      elements.lightboxVideo.oncanplay = () => {
        elements.lightboxSpinner.classList.add("hidden");
      };
      elements.lightboxVideo.onerror = () => {
        elements.lightboxSpinner.classList.add("hidden");
      };
      elements.lightboxVideo.src = resolvedFullUrl;
    }
  } else {
    // Image or GIF
    elements.lightboxSpinner.classList.remove("hidden");
    elements.lightboxImage.classList.remove("hidden");

    const fullImg = new Image();
    fullImg.referrerPolicy = "no-referrer";
    fullImg.onload = () => {
      // Ensure lightbox is still viewing this item before swapping
      if (state.currentLightboxIndex !== -1 && 
          state.filteredPhotos[state.currentLightboxIndex]?.id === photo.id) {
        elements.lightboxImage.src = resolvedFullUrl;
        elements.lightboxImage.classList.add("loaded");
        elements.lightboxSpinner.classList.add("hidden");
      }
    };
    fullImg.onerror = () => {
      elements.lightboxSpinner.classList.add("hidden");
    };
    fullImg.src = resolvedFullUrl;
  }

  // Caption metadata
  elements.lightboxTitle.textContent = photo.name || "Untitled";
  elements.lightboxDescription.textContent = photo.description || "";
  elements.lightboxDescription.classList.toggle("hidden", !photo.description);

  elements.lightboxDate.textContent = photo.createdTime ? formatDate(photo.createdTime) : "";
  const dimsParts = [];
  if (photo.width && photo.height) {
    dimsParts.push(`${photo.width} × ${photo.height} px`);
  }
  if (itemType === "video" && photo.durationMillis) {
    dimsParts.push(formatDuration(photo.durationMillis));
  } else if (itemType === "gif") {
    dimsParts.push("GIF");
  }
  elements.lightboxDimensions.textContent = dimsParts.join(" • ");

  // Original Link
  elements.lightboxOriginalLink.href = resolvedFullUrl;

  // Clickable Tags inside lightbox
  elements.lightboxTags.innerHTML = "";
  if (Array.isArray(photo.tags) && photo.tags.length > 0) {
    photo.tags.forEach((tag) => {
      const tagChip = document.createElement("button");
      tagChip.className = "caption-tag-chip";
      tagChip.type = "button";
      tagChip.textContent = `#${tag}`;
      tagChip.addEventListener("click", () => {
        closeLightbox();
        state.selectedTags.add(tag.toLowerCase());
        updateTagChipsActiveState();
        applyFilters();
      });
      elements.lightboxTags.appendChild(tagChip);
    });
  }
}

function showPrevPhoto() {
  if (state.filteredPhotos.length === 0) return;
  state.currentLightboxIndex = 
    (state.currentLightboxIndex - 1 + state.filteredPhotos.length) % state.filteredPhotos.length;
  updateLightboxContent();
  preloadAdjacentImages(state.currentLightboxIndex);
}

function showNextPhoto() {
  if (state.filteredPhotos.length === 0) return;
  state.currentLightboxIndex = 
    (state.currentLightboxIndex + 1) % state.filteredPhotos.length;
  updateLightboxContent();
  preloadAdjacentImages(state.currentLightboxIndex);
}

let embedFeedbackTimer = null;

async function copyEmbedCode() {
  const photo = state.filteredPhotos[state.currentLightboxIndex];
  if (!photo) return;

  const shareUrl = `${API_BASE_URL.replace(/\/+$/, "")}/api/drive-gallery/share/${encodeURIComponent(photo.id)}`;

  try {
    await navigator.clipboard.writeText(shareUrl);
    trackAnalyticsEvent(photo.id, "share");
    if (elements.lightboxEmbedLabel) {
      elements.lightboxEmbedLabel.textContent = "Copied!";
    }
    if (elements.lightboxEmbedBtn) {
      elements.lightboxEmbedBtn.classList.add("copied");
    }
    clearTimeout(embedFeedbackTimer);
    embedFeedbackTimer = setTimeout(() => {
      if (elements.lightboxEmbedLabel) elements.lightboxEmbedLabel.textContent = "Embed";
      if (elements.lightboxEmbedBtn) elements.lightboxEmbedBtn.classList.remove("copied");
    }, 1800);
  } catch (err) {
    console.error("[DriveGallery] Failed to copy embed code:", err);
  }
}

function preloadAdjacentImages(currentIndex) {
  const len = state.filteredPhotos.length;
  if (len <= 1) return;

  const nextIdx = (currentIndex + 1) % len;
  const prevIdx = (currentIndex - 1 + len) % len;

  const nextPhoto = state.filteredPhotos[nextIdx];
  const prevPhoto = state.filteredPhotos[prevIdx];

  if (nextPhoto && nextPhoto.mediaType !== "video") {
    const img = new Image();
    img.referrerPolicy = "no-referrer";
    img.src = nextPhoto.fullUrl;
  }
  if (prevPhoto && prevPhoto.mediaType !== "video") {
    const img = new Image();
    img.referrerPolicy = "no-referrer";
    img.src = prevPhoto.fullUrl;
  }
}

function handleKeyDown(e) {
  if (state.currentLightboxIndex === -1) return;

  switch (e.key) {
    case "Escape":
      closeLightbox();
      break;
    case "ArrowLeft":
      showPrevPhoto();
      break;
    case "ArrowRight":
      showNextPhoto();
      break;
  }
}

// Mobile Touch Swipe Handling
function initTouchSwipe() {
  let touchStartX = 0;
  let touchEndX = 0;

  elements.lightboxModal.addEventListener("touchstart", (e) => {
    touchStartX = e.changedTouches[0].screenX;
  }, { passive: true });

  elements.lightboxModal.addEventListener("touchend", (e) => {
    touchEndX = e.changedTouches[0].screenX;
    handleSwipeGesture();
  }, { passive: true });

  function handleSwipeGesture() {
    const threshold = 50; // min distance in px
    const diff = touchEndX - touchStartX;
    if (Math.abs(diff) < threshold) return;

    if (diff > 0) {
      showPrevPhoto(); // Swiped right -> go to previous
    } else {
      showNextPhoto(); // Swiped left -> go to next
    }
  }
}

// ==============================================================================
// 9. UTILITIES
// ==============================================================================
function formatDate(isoDateString) {
  try {
    const date = new Date(isoDateString);
    return date.toLocaleDateString(undefined, {
      year: "numeric",
      month: "short",
      day: "numeric"
    });
  } catch (_) {
    return isoDateString;
  }
}

function formatDuration(millis) {
  const totalSeconds = Math.max(0, Math.round(millis / 1000));
  const hours = Math.floor(totalSeconds / 3600);
  const minutes = Math.floor((totalSeconds % 3600) / 60);
  const seconds = totalSeconds % 60;

  const pad = (n) => String(n).padStart(2, "0");
  if (hours > 0) {
    return `${hours}:${pad(minutes)}:${pad(seconds)}`;
  }
  return `${minutes}:${pad(seconds)}`;
}

// ==============================================================================
// 10. ANALYTICS TRACKING & DASHBOARD
// ==============================================================================
const ANALYTICS_SECRET_KEY = "driveGalleryAdminSecret";

function trackAnalyticsEvent(fileId, eventType) {
  if (!fileId || !eventType) return;
  try {
    fetch(`${API_BASE_URL}/api/drive-gallery/analytics/event`, {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ fileId, eventType }),
      keepalive: true
    }).catch(() => {});
  } catch (_) {
    // Ignore analytics errors so gallery UX is never interrupted
  }
}

function shouldOpenAnalyticsFromUrl() {
  const params = new URLSearchParams(window.location.search);
  return params.has("analytics") || window.location.hash === "#analytics";
}

function initAnalyticsListeners() {
  if (!elements.analyticsModal) return;

  elements.analyticsCloseBtn?.addEventListener("click", closeAnalyticsModal);
  elements.analyticsBackdrop?.addEventListener("click", closeAnalyticsModal);

  elements.analyticsRefreshBtn?.addEventListener("click", () => {
    const secret = sessionStorage.getItem(ANALYTICS_SECRET_KEY);
    if (secret) loadAnalyticsDashboard(secret);
  });

  elements.analyticsLockBtn?.addEventListener("click", () => {
    sessionStorage.removeItem(ANALYTICS_SECRET_KEY);
    showAnalyticsAuthGate();
  });

  elements.analyticsAuthForm?.addEventListener("submit", async (e) => {
    e.preventDefault();
    const secret = elements.analyticsSecretInput?.value.trim() || "";
    if (!secret) return;
    await loadAnalyticsDashboard(secret);
  });

  window.addEventListener("hashchange", () => {
    if (shouldOpenAnalyticsFromUrl()) {
      openAnalyticsModal();
    }
  });

  if (shouldOpenAnalyticsFromUrl()) {
    openAnalyticsModal();
  }
}

function openAnalyticsModal() {
  elements.analyticsModal.classList.remove("hidden");
  document.body.style.overflow = "hidden";

  const savedSecret = sessionStorage.getItem(ANALYTICS_SECRET_KEY);
  if (savedSecret) {
    loadAnalyticsDashboard(savedSecret);
  } else {
    showAnalyticsAuthGate();
  }
}

function closeAnalyticsModal() {
  elements.analyticsModal.classList.add("hidden");
  if (state.currentLightboxIndex === -1) {
    document.body.style.overflow = "";
  }
  if (shouldOpenAnalyticsFromUrl()) {
    const url = new URL(window.location.href);
    url.searchParams.delete("analytics");
    if (url.hash === "#analytics") url.hash = "";
    history.replaceState(null, "", url.toString());
  }
}

function showAnalyticsAuthGate(errorMessage = "") {
  elements.analyticsAuthForm.classList.remove("hidden");
  elements.analyticsBody.classList.add("hidden");
  elements.analyticsRefreshBtn?.classList.add("hidden");
  elements.analyticsLockBtn?.classList.add("hidden");

  if (errorMessage) {
    elements.analyticsAuthError.textContent = errorMessage;
    elements.analyticsAuthError.classList.remove("hidden");
  } else {
    elements.analyticsAuthError.classList.add("hidden");
  }

  if (elements.analyticsSecretInput) {
    elements.analyticsSecretInput.value = "";
    elements.analyticsSecretInput.focus();
  }
}

async function loadAnalyticsDashboard(secret) {
  elements.analyticsAuthError.classList.add("hidden");

  try {
    const response = await fetch(`${API_BASE_URL}/api/drive-gallery/analytics?top=25&days=14`, {
      headers: { "X-Admin-Secret": secret }
    });

    if (response.status === 401) {
      sessionStorage.removeItem(ANALYTICS_SECRET_KEY);
      showAnalyticsAuthGate("Invalid admin secret. Please try again.");
      return;
    }

    if (!response.ok) {
      throw new Error(`HTTP ${response.status}`);
    }

    const data = await response.json();
    sessionStorage.setItem(ANALYTICS_SECRET_KEY, secret);

    elements.analyticsAuthForm.classList.add("hidden");
    elements.analyticsBody.classList.remove("hidden");
    elements.analyticsRefreshBtn?.classList.remove("hidden");
    elements.analyticsLockBtn?.classList.remove("hidden");

    renderAnalyticsDashboard(data);
  } catch (err) {
    console.error("[DriveGallery] Failed to load analytics:", err);
    showAnalyticsAuthGate("Unable to connect to the analytics API.");
  }
}

function renderAnalyticsDashboard(data) {
  elements.kpiTotalViews.textContent = (data.totalViews ?? 0).toLocaleString();
  elements.kpiTotalShares.textContent = (data.totalShares ?? 0).toLocaleString();
  elements.kpiTotalShareVisits.textContent = (data.totalShareVisits ?? 0).toLocaleString();
  elements.kpiTrackedFiles.textContent = (data.trackedFilesCount ?? 0).toLocaleString();

  renderAnalyticsChart(data.daily || []);
  renderAnalyticsTopFiles(data.topFiles || []);
}

function renderAnalyticsChart(daily) {
  elements.analyticsChart.innerHTML = "";
  if (daily.length === 0) return;

  const maxVal = Math.max(
    1,
    ...daily.map((d) => Math.max(d.views || 0, d.shares || 0, d.shareVisits || 0))
  );

  daily.forEach((day) => {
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
    label.textContent = day.date.slice(5); // MM-DD

    col.appendChild(bars);
    col.appendChild(label);
    elements.analyticsChart.appendChild(col);
  });
}

function renderAnalyticsTopFiles(topFiles) {
  elements.analyticsTopFiles.innerHTML = "";
  if (topFiles.length === 0) {
    const empty = document.createElement("div");
    empty.className = "analytics-empty";
    empty.textContent = "No file accesses or shares recorded yet.";
    elements.analyticsTopFiles.appendChild(empty);
    return;
  }

  topFiles.forEach((item) => {
    const row = document.createElement("div");
    row.className = "analytics-top-row";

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
      <span class="metric-pill" title="File views">${item.views ?? 0} views</span>
      <span class="metric-pill" title="Share link copies">${item.shares ?? 0} shares</span>
      <span class="metric-pill" title="Share link visits">${item.shareVisits ?? 0} visits</span>
    `;

    row.appendChild(info);
    row.appendChild(metrics);

    row.addEventListener("click", () => {
      const idx = state.filteredPhotos.findIndex((p) => p.id === item.fileId);
      if (idx !== -1) {
        closeAnalyticsModal();
        openLightbox(idx);
      }
    });

    elements.analyticsTopFiles.appendChild(row);
  });
}
