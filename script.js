/* =========================================================
   Safe Zone Runner — landing interactions 2.0
   No dependencies, no trackers.
   ========================================================= */
(() => {
  "use strict";

  const config = {
    rustoreUrl: "https://www.rustore.ru/catalog/search?q=Safe%20Zone%20Runner",
    shareUrl: "",
    ambientUrl: "assets/ambient.ogg",
    developerUrl: "https://github.com/dtrifonov35336",
    ...(window.SAFE_ZONE_CONFIG || {})
  };

  const $ = (selector, scope = document) => scope.querySelector(selector);
  const $$ = (selector, scope = document) => Array.from(scope.querySelectorAll(selector));
  const pad2 = (value) => String(value).padStart(2, "0");
  const reduceMotion = window.matchMedia("(prefers-reduced-motion: reduce)").matches;

  const state = {
    menuOpen: false,
    lightboxOpen: false
  };

  /* ---------------------------------------------------------
     Toast & clipboard helpers
     --------------------------------------------------------- */
  let toastTimer = 0;
  function showToast(message) {
    const toast = $("#toast");
    if (!toast) return;
    toast.textContent = message;
    toast.classList.add("is-visible");
    window.clearTimeout(toastTimer);
    toastTimer = window.setTimeout(() => toast.classList.remove("is-visible"), 2800);
  }

  async function copyText(text) {
    if (navigator.clipboard && window.isSecureContext) {
      await navigator.clipboard.writeText(text);
      return;
    }
    const area = document.createElement("textarea");
    area.value = text;
    area.setAttribute("readonly", "");
    area.style.cssText = "position:fixed;left:-9999px;top:0;opacity:0";
    document.body.appendChild(area);
    area.select();
    const ok = document.execCommand("copy");
    area.remove();
    if (!ok) throw new Error("copy rejected");
  }

  async function shareGame() {
    const url = config.shareUrl || window.location.href.split("#")[0];
    const data = {
      title: "Safe Zone Runner",
      text: "Safe Zone Runner — постапокалиптический 2.5D-раннер для Android. Твой забег начинается!",
      url
    };
    const coarsePointer = window.matchMedia("(pointer: coarse)").matches;
    if (coarsePointer && typeof navigator.share === "function") {
      try {
        if (typeof navigator.canShare !== "function" || navigator.canShare(data)) {
          await navigator.share(data);
          return;
        }
      } catch (error) {
        if (error && error.name === "AbortError") return;
      }
    }
    try {
      await copyText(url);
      showToast("Ссылка на игру скопирована");
    } catch (error) {
      showToast("Не удалось скопировать ссылку");
    }
  }

  /* ---------------------------------------------------------
     Config-dependent links, share buttons, year
     --------------------------------------------------------- */
  function initLinks() {
    $$("[data-rustore]").forEach((link) => {
      if (config.rustoreUrl) link.href = config.rustoreUrl;
      if (/^https?:\/\//i.test(link.href)) {
        link.target = "_blank";
        link.rel = "noopener noreferrer";
      }
    });
    $$("[data-developer]").forEach((link) => {
      if (config.developerUrl) link.href = config.developerUrl;
    });
    const year = $("#year");
    if (year) year.textContent = String(new Date().getFullYear());
  }

  /* ---------------------------------------------------------
     Ambient sound (off by default; never autoplays)
     --------------------------------------------------------- */
  function initSound() {
    const button = $("#soundToggle");
    if (!button) return;
    let audio = null;

    const render = (playing) => {
      button.classList.toggle("is-on", playing);
      button.setAttribute("aria-pressed", String(playing));
      const label = playing ? "Выключить фоновый звук" : "Включить фоновый звук";
      button.setAttribute("aria-label", label);
      button.title = label;
    };

    button.addEventListener("click", async () => {
      if (!audio) {
        audio = new Audio(config.ambientUrl);
        audio.loop = true;
        audio.preload = "auto";
        audio.volume = 0.32;
        audio.addEventListener("error", () => {
          render(false);
          showToast("Не удалось загрузить фоновый звук");
        });
      }
      if (audio.paused) {
        try {
          await audio.play();
          render(true);
        } catch (error) {
          render(false);
          showToast("Не удалось включить звук");
        }
      } else {
        audio.pause();
        render(false);
      }
    });
  }

  /* ---------------------------------------------------------
     Header state, scroll progress, mobile CTA bar, scroll spy
     --------------------------------------------------------- */
  let requestScrollUpdate = () => {};

  function initScrollUi() {
    const header = $("#siteHeader");
    const progress = $("#scrollProgress");
    const mobileBar = $("#mobileBar");
    const navLinks = $$(".nav-link, .mobile-nav a");
    const spyIds = ["about", "modes", "screens", "how", "heroes", "upgrade", "faq"];
    let ticking = false;

    const update = () => {
      ticking = false;
      const y = window.scrollY || document.documentElement.scrollTop || 0;
      const max = document.documentElement.scrollHeight - window.innerHeight;
      if (progress) {
        const ratio = max > 0 ? Math.min(1, Math.max(0, y / max)) : 0;
        progress.style.transform = `scaleX(${ratio})`;
      }
      if (header) header.classList.toggle("is-scrolled", y > 24);

      if (mobileBar) {
        const showBar =
          window.innerWidth <= 860 &&
          y > Math.max(window.innerHeight * 0.62, 360) &&
          !state.menuOpen &&
          !state.lightboxOpen;
        mobileBar.classList.toggle("is-visible", showBar);
      }

      let activeId = "";
      const threshold = window.innerWidth <= 980 ? 110 : 140;
      for (const id of spyIds) {
        const el = document.getElementById(id);
        if (el && el.getBoundingClientRect().top <= threshold) activeId = id;
      }
      for (const link of navLinks) {
        const href = link.getAttribute("href") || "";
        if (!href.startsWith("#")) continue;
        const isActive = href.slice(1) === activeId;
        link.classList.toggle("is-active", isActive);
        if (isActive) link.setAttribute("aria-current", "location");
        else link.removeAttribute("aria-current");
      }
    };

    requestScrollUpdate = () => {
      if (ticking) return;
      ticking = true;
      window.requestAnimationFrame(update);
    };

    window.addEventListener("scroll", requestScrollUpdate, { passive: true });
    window.addEventListener("resize", requestScrollUpdate, { passive: true });
    window.addEventListener("load", requestScrollUpdate, { once: true });
    update();
  }

  /* ---------------------------------------------------------
     Mobile menu
     --------------------------------------------------------- */
  let closeMenu = () => {};

  function initMenu() {
    const toggle = $("#menuToggle");
    const menu = $("#mobileMenu");
    const brand = $(".site-header .brand");
    if (!toggle || !menu) return;

    const render = (open) => {
      state.menuOpen = open;
      if (open) menu.hidden = false;
      else menu.hidden = true;
      toggle.setAttribute("aria-expanded", String(open));
      toggle.setAttribute("aria-label", open ? "Закрыть меню" : "Открыть меню");
      document.documentElement.classList.toggle("menu-open", open);
      requestScrollUpdate();
    };

    const open = () => {
      if (state.menuOpen) return;
      render(true);
      const first = menu.querySelector("a");
      if (first) first.focus({ preventScroll: true });
    };
    closeMenu = () => {
      if (!state.menuOpen) return;
      render(false);
      toggle.focus({ preventScroll: true });
    };

    toggle.addEventListener("click", () => {
      if (state.menuOpen) closeMenu();
      else open();
    });
    menu.addEventListener("click", (event) => {
      if (event.target.closest("a")) closeMenu();
    });
    if (brand) {
      brand.addEventListener("click", () => {
        if (state.menuOpen) {
          state.menuOpen = false;
          menu.hidden = true;
          toggle.setAttribute("aria-expanded", "false");
          toggle.setAttribute("aria-label", "Открыть меню");
          document.documentElement.classList.remove("menu-open");
          requestScrollUpdate();
        }
      });
    }
    document.addEventListener("keydown", (event) => {
      if (event.key === "Escape" && state.menuOpen) {
        event.preventDefault();
        closeMenu();
      }
    });
    const desktop = window.matchMedia("(min-width: 1101px)");
    const onChange = (event) => {
      if (event.matches && state.menuOpen) {
        state.menuOpen = false;
        menu.hidden = true;
        toggle.setAttribute("aria-expanded", "false");
        toggle.setAttribute("aria-label", "Открыть меню");
        document.documentElement.classList.remove("menu-open");
        requestScrollUpdate();
      }
    };
    if (typeof desktop.addEventListener === "function") desktop.addEventListener("change", onChange);
    else if (typeof desktop.addListener === "function") desktop.addListener(onChange);
  }

  /* ---------------------------------------------------------
     Reveal on scroll
     --------------------------------------------------------- */
  function initReveal() {
    const items = $$(".reveal");
    if (!items.length) return;
    if (reduceMotion || !("IntersectionObserver" in window)) {
      items.forEach((item) => item.classList.add("is-visible"));
      return;
    }
    const observer = new IntersectionObserver(
      (entries, obs) => {
        entries.forEach((entry) => {
          if (!entry.isIntersecting) return;
          entry.target.classList.add("is-visible");
          obs.unobserve(entry.target);
        });
      },
      { threshold: 0.08, rootMargin: "0px 0px -6% 0px" }
    );
    items.forEach((item) => observer.observe(item));
  }

  /* ---------------------------------------------------------
     Hero phone slider (auto + dots + swipe)
     --------------------------------------------------------- */
  function initHeroSlider() {
    const stage = $("#heroStage");
    if (!stage) return;
    const slides = $$(".phone-slide", stage);
    if (slides.length < 2) return;
    const dotsWrap = $("#phoneDots");
    const indexEl = $("#phoneIndex");
    const totalEl = $("#phoneTotal");
    const labelEl = $("#phoneLabel");
    const labels = slides.map((slide) => slide.dataset.label || "Экран игры");
    let index = 0;
    let timer = 0;
    let paused = false;
    const dotButtons = [];

    if (totalEl) totalEl.textContent = pad2(slides.length);

    slides.forEach((slide, i) => {
      const dot = document.createElement("button");
      dot.type = "button";
      dot.setAttribute("aria-label", `Показать экран ${i + 1}: ${labels[i]}`);
      dot.setAttribute("aria-pressed", "false");
      dot.addEventListener("click", () => {
        setSlide(i, true);
      });
      dotsWrap?.appendChild(dot);
      dotButtons.push(dot);
    });

    function render() {
      slides.forEach((slide, i) => {
        slide.classList.toggle("is-active", i === index);
        slide.setAttribute("aria-hidden", String(i !== index));
      });
      dotButtons.forEach((dot, i) => dot.setAttribute("aria-pressed", String(i === index)));
      if (indexEl) indexEl.textContent = pad2(index + 1);
      if (labelEl) labelEl.textContent = labels[index];
    }

    function stop() {
      if (timer) {
        window.clearInterval(timer);
        timer = 0;
      }
    }

    function start() {
      stop();
      if (reduceMotion) return;
      timer = window.setInterval(() => {
        if (paused || document.hidden || state.menuOpen || state.lightboxOpen) return;
        index = (index + 1) % slides.length;
        render();
      }, 5200);
    }

    function setSlide(nextIndex, manual = false) {
      index = (nextIndex + slides.length) % slides.length;
      render();
      if (manual) start();
    }

    stage.addEventListener("mouseenter", () => {
      paused = true;
    });
    stage.addEventListener("mouseleave", () => {
      paused = false;
    });
    stage.addEventListener("focusin", () => {
      paused = true;
    });
    stage.addEventListener("focusout", (event) => {
      if (!stage.contains(event.relatedTarget)) paused = false;
    });

    let touchX = 0;
    let touchY = 0;
    stage.addEventListener(
      "touchstart",
      (event) => {
        const touch = event.changedTouches[0];
        touchX = touch.clientX;
        touchY = touch.clientY;
      },
      { passive: true }
    );
    stage.addEventListener(
      "touchend",
      (event) => {
        const touch = event.changedTouches[0];
        const dx = touch.clientX - touchX;
        const dy = touch.clientY - touchY;
        if (Math.abs(dx) > 45 && Math.abs(dx) > Math.abs(dy)) {
          setSlide(index + (dx < 0 ? 1 : -1), true);
        }
      },
      { passive: true }
    );

    render();
    start();
  }

  /* ---------------------------------------------------------
     Screens gallery + accessible lightbox
     --------------------------------------------------------- */
  function initGallery() {
    const rail = $("#galleryRail");
    const track = $("#galleryTrack");
    const cards = $$(".shot", rail || document);
    const dialog = $("#lightbox");
    if (!rail || !track || !cards.length || !dialog) return;

    const currentEl = $("#galleryCurrent");
    const progressEl = $("#galleryProgress");
    const prevBtn = $("#galleryPrev");
    const nextBtn = $("#galleryNext");
    const closeBtn = $("#lightboxClose");
    const lbPrev = $("#lightboxPrev");
    const lbNext = $("#lightboxNext");
    const lbImg = $("#lightboxImg");
    const lbCount = $("#lightboxCount");
    const lbTitle = $("#lightboxTitle");
    const lbDesc = $("#lightboxDesc");
    const lbTags = $("#lightboxTags");

    const items = cards.map((card) => {
      const img = $("img", card);
      return {
        src: img ? img.getAttribute("src") : card.getAttribute("href"),
        alt: img ? img.alt : "",
        title: card.dataset.title || "",
        desc: card.dataset.desc || "",
        tags: (card.dataset.tags || "")
          .split(",")
          .map((tag) => tag.trim())
          .filter(Boolean)
      };
    });

    let lightboxIndex = 0;
    let scrollRaf = 0;

    const gap = () => {
      const styles = window.getComputedStyle(track);
      return parseFloat(styles.columnGap || styles.gap || "20") || 20;
    };
    const step = () => cards[0].getBoundingClientRect().width + gap();

    function updateUi() {
      const maxScroll = Math.max(0, rail.scrollWidth - rail.clientWidth);
      let index = cards.length - 1;
      if (maxScroll > 0 && rail.scrollLeft < maxScroll - 2) {
        index = Math.round(rail.scrollLeft / Math.max(1, step()));
      } else if (maxScroll === 0) {
        index = 0;
      }
      index = Math.max(0, Math.min(cards.length - 1, index));
      if (currentEl) currentEl.textContent = pad2(index + 1);
      if (progressEl) {
        progressEl.style.transform = `scaleX(${(index + 1) / cards.length})`;
      }
      const atStart = rail.scrollLeft <= 2;
      const atEnd = maxScroll <= 2 || rail.scrollLeft >= maxScroll - 2;
      if (prevBtn) prevBtn.disabled = atStart;
      if (nextBtn) nextBtn.disabled = atEnd;
    }

    function requestUpdate() {
      if (scrollRaf) return;
      scrollRaf = window.requestAnimationFrame(() => {
        scrollRaf = 0;
        updateUi();
      });
    }

    function scrollByStep(direction) {
      rail.scrollBy({
        left: direction * step(),
        behavior: reduceMotion ? "auto" : "smooth"
      });
    }

    rail.addEventListener("scroll", requestUpdate, { passive: true });
    window.addEventListener("resize", requestUpdate, { passive: true });
    prevBtn?.addEventListener("click", () => scrollByStep(-1));
    nextBtn?.addEventListener("click", () => scrollByStep(1));
    rail.addEventListener("keydown", (event) => {
      if (event.target !== rail) return;
      if (event.key === "ArrowRight") {
        event.preventDefault();
        scrollByStep(1);
      } else if (event.key === "ArrowLeft") {
        event.preventDefault();
        scrollByStep(-1);
      } else if (event.key === "Home") {
        event.preventDefault();
        rail.scrollTo({ left: 0, behavior: reduceMotion ? "auto" : "smooth" });
      } else if (event.key === "End") {
        event.preventDefault();
        rail.scrollTo({
          left: rail.scrollWidth,
          behavior: reduceMotion ? "auto" : "smooth"
        });
      }
    });

    function renderLightbox(nextIndex) {
      lightboxIndex = (nextIndex + items.length) % items.length;
      const item = items[lightboxIndex];
      lbImg.src = item.src;
      lbImg.alt = item.alt;
      if (lbCount) lbCount.textContent = pad2(lightboxIndex + 1);
      if (lbTitle) lbTitle.textContent = item.title;
      if (lbDesc) lbDesc.textContent = item.desc;
      if (lbTags) {
        lbTags.replaceChildren(
          ...item.tags.map((tag) => {
            const span = document.createElement("span");
            span.textContent = tag;
            return span;
          })
        );
      }
      // Warm up the neighbouring slides.
      [-1, 1].forEach((offset) => {
        const neighbour = items[(lightboxIndex + offset + items.length) % items.length];
        const preload = new Image();
        preload.src = neighbour.src;
      });
    }

    function openLightbox(index) {
      renderLightbox(index);
      if (typeof dialog.showModal === "function") {
        if (!dialog.open) dialog.showModal();
      } else {
        dialog.setAttribute("open", "");
      }
      state.lightboxOpen = true;
      document.documentElement.classList.add("modal-open");
      requestScrollUpdate();
    }

    function stepLightbox(direction) {
      renderLightbox(lightboxIndex + direction);
    }

    cards.forEach((card, index) => {
      card.addEventListener("click", (event) => {
        if (event.metaKey || event.ctrlKey || event.shiftKey || event.altKey || event.button !== 0) return;
        event.preventDefault();
        openLightbox(index);
      });
    });

    closeBtn?.addEventListener("click", () => dialog.close());
    lbPrev?.addEventListener("click", () => stepLightbox(-1));
    lbNext?.addEventListener("click", () => stepLightbox(1));

    dialog.addEventListener("click", (event) => {
      if (event.target === dialog) dialog.close();
    });
    dialog.addEventListener("close", () => {
      state.lightboxOpen = false;
      document.documentElement.classList.remove("modal-open");
      requestScrollUpdate();
    });

    document.addEventListener("keydown", (event) => {
      if (!dialog.open) return;
      if (event.key === "ArrowRight") {
        event.preventDefault();
        stepLightbox(1);
      } else if (event.key === "ArrowLeft") {
        event.preventDefault();
        stepLightbox(-1);
      }
    });

    let swipeX = 0;
    let swipeY = 0;
    dialog.addEventListener(
      "touchstart",
      (event) => {
        if (!event.target.closest(".lightbox-visual")) return;
        const touch = event.changedTouches[0];
        swipeX = touch.clientX;
        swipeY = touch.clientY;
      },
      { passive: true }
    );
    dialog.addEventListener(
      "touchend",
      (event) => {
        if (!event.target.closest(".lightbox-visual")) return;
        const touch = event.changedTouches[0];
        const dx = touch.clientX - swipeX;
        const dy = touch.clientY - swipeY;
        if (Math.abs(dx) > 45 && Math.abs(dx) > Math.abs(dy)) {
          stepLightbox(dx < 0 ? 1 : -1);
        }
      },
      { passive: true }
    );

    updateUi();
    window.addEventListener("load", updateUi, { once: true });
    if (document.fonts && document.fonts.ready) {
      document.fonts.ready.then(updateUi).catch(() => {});
    }
  }

  /* ---------------------------------------------------------
     Heroes: accessible tabs with roving tabindex
     --------------------------------------------------------- */
  const HEROES = [
    {
      id: "survivor",
      name: "Выживший",
      role: "Универсал",
      desc: "Обычный человек, который не сдался. Надёжный старт и лучшая маневренность среди новичков.",
      bonus: "+5% к скорости смены полос",
      bonusNote: "Складывается с навыком «Маневренность» в Ангаре.",
      status: "Доступен сразу",
      state: "available",
      accent: "#ff8a2b",
      rgb: "255, 138, 43"
    },
    {
      id: "medic",
      name: "Медик",
      role: "Поддержка",
      desc: "Опытный медик. Сердца на трассе восстанавливают ему больше здоровья — особенно с прокачанной аптечкой.",
      bonus: "+20% к лечению сердцами",
      bonusNote: "Складывается с аптечкой: +20% за каждый её уровень.",
      status: "В игре · 299 кристаллов",
      state: "available",
      accent: "#ff7068",
      rgb: "255, 112, 104"
    },
    {
      id: "military",
      name: "Военный",
      role: "Защита",
      desc: "Подготовленный боец. Держит удар там, где остальные теряют здоровье; броня усиливает эффект.",
      bonus: "−10% получаемого урона",
      bonusNote: "Складывается с бронёй: −10% урона за каждый её уровень.",
      status: "В игре · 299 кристаллов",
      state: "available",
      accent: "#cdbf7b",
      rgb: "205, 191, 123"
    },
    {
      id: "firefighter",
      name: "Пожарный",
      role: "Прыжок",
      desc: "Спасатель, привыкший брать высоту. Двойной прыжок уносит выше, а бустер усиливает бонус.",
      bonus: "+10% к высоте прыжка",
      bonusNote: "Складывается с бустером: +5% к прыжку за каждый его уровень.",
      status: "Скоро в игре",
      state: "soon",
      accent: "#ffb84d",
      rgb: "255, 184, 77"
    },
    {
      id: "mechanic",
      name: "Механик",
      role: "Ресурсы",
      desc: "Практичный механик. Из каждого забега выносит больше монет; рюкзак увеличивает преимущество.",
      bonus: "+20% к собранным монетам",
      bonusNote: "Складывается с рюкзаком: +20% монет за каждый его уровень.",
      status: "Скоро в игре",
      state: "soon",
      accent: "#7bd2b0",
      rgb: "123, 210, 176"
    },
    {
      id: "scout",
      name: "Разведчик",
      role: "Разведка",
      desc: "Разведчик с хорошей реакцией. Замечает препятствия раньше — фонарь увеличивает дистанцию ещё сильнее.",
      bonus: "+5 м к дальности обнаружения",
      bonusNote: "Складывается с фонарём: +5 м обзора за каждый его уровень.",
      status: "Скоро в игре",
      state: "soon",
      accent: "#8db8ff",
      rgb: "141, 184, 255"
    }
  ];

  function initHeroes() {
    const tabs = $$(".hero-tab");
    const showcase = $("#heroShowcase");
    if (!tabs.length || !showcase) return;

    const portrait = $("#heroPortrait");
    const ghost = $("#heroGhost");
    const indexEl = $("#heroIndex");
    const roleEl = $("#heroRole");
    const statusEl = $("#heroStatus");
    const nameEl = $("#heroName");
    const descEl = $("#heroDesc");
    const bonusEl = $("#heroBonus");
    const bonusNoteEl = $("#heroBonusNote");
    const panel = $("#heroPanel");
    const ctaNote = $(".hero-cta-note");
    let activeIndex = 0;
    let swapToken = 0;

    HEROES.forEach((hero) => {
      const preload = new Image();
      preload.src = `assets/heroes/${hero.id}.webp`;
    });

    function selectHero(nextIndex, moveFocus = false) {
      activeIndex = (nextIndex + HEROES.length) % HEROES.length;
      const hero = HEROES[activeIndex];

      tabs.forEach((tab, i) => {
        const active = i === activeIndex;
        tab.classList.toggle("is-active", active);
        tab.setAttribute("aria-selected", String(active));
        tab.tabIndex = active ? 0 : -1;
        if (active && moveFocus) tab.focus();
      });

      showcase.dataset.hero = hero.id;
      showcase.style.setProperty("--hero-accent", hero.accent);
      showcase.style.setProperty("--hero-rgb", hero.rgb);
      ghost.textContent = hero.name;
      roleEl.textContent = hero.role;
      statusEl.textContent = hero.status;
      statusEl.dataset.state = hero.state;
      nameEl.textContent = hero.name;
      descEl.textContent = hero.desc;
      bonusEl.textContent = hero.bonus;
      bonusNoteEl.textContent = hero.bonusNote;
      indexEl.innerHTML = `${pad2(activeIndex + 1)} <em>/ ${pad2(HEROES.length)}</em>`;
      panel.setAttribute("aria-labelledby", tabs[activeIndex].id);
      if (ctaNote) {
        ctaNote.textContent = hero.state === "soon" ? "Герой появится в обновлении" : "Бесплатно · Android";
      }

      const token = ++swapToken;
      portrait.classList.add("is-switching");
      const loader = new Image();
      loader.onload = () => {
        if (token !== swapToken) return;
        portrait.src = `assets/heroes/${hero.id}.webp`;
        portrait.alt = `Портрет героя: ${hero.name}`;
        window.requestAnimationFrame(() => portrait.classList.remove("is-switching"));
      };
      loader.onerror = () => {
        if (token !== swapToken) return;
        portrait.src = `assets/heroes/${hero.id}.webp`;
        portrait.alt = `Портрет героя: ${hero.name}`;
        portrait.classList.remove("is-switching");
      };
      loader.src = `assets/heroes/${hero.id}.webp`;
    }

    tabs.forEach((tab, i) => {
      tab.addEventListener("click", () => selectHero(i));
      tab.addEventListener("keydown", (event) => {
        let target = -1;
        if (event.key === "ArrowRight") target = (i + 1) % tabs.length;
        else if (event.key === "ArrowLeft") target = (i - 1 + tabs.length) % tabs.length;
        else if (event.key === "Home") target = 0;
        else if (event.key === "End") target = tabs.length - 1;
        if (target < 0) return;
        event.preventDefault();
        selectHero(target, true);
      });
    });

    selectHero(0);
  }

  /* ---------------------------------------------------------
     Upgrade: accessible tabs (gear / hangar)
     --------------------------------------------------------- */
  function initUpgradeTabs() {
    const tabs = $$(".upgrade-tab");
    const panels = {
      gear: $("#panel-gear"),
      hangar: $("#panel-hangar")
    };
    if (!tabs.length) return;

    function selectUpgrade(id, moveFocus = false) {
      tabs.forEach((tab) => {
        const active = tab.dataset.upgradeTab === id;
        tab.classList.toggle("is-active", active);
        tab.setAttribute("aria-selected", String(active));
        tab.tabIndex = active ? 0 : -1;
        if (active && moveFocus) tab.focus();
      });
      Object.entries(panels).forEach(([key, panel]) => {
        if (!panel) return;
        const active = key === id;
        panel.hidden = !active;
        panel.classList.toggle("is-active", active);
      });
    }

    tabs.forEach((tab, i) => {
      tab.addEventListener("click", () => selectUpgrade(tab.dataset.upgradeTab));
      tab.addEventListener("keydown", (event) => {
        let target = -1;
        if (event.key === "ArrowRight") target = (i + 1) % tabs.length;
        else if (event.key === "ArrowLeft") target = (i - 1 + tabs.length) % tabs.length;
        else if (event.key === "Home") target = 0;
        else if (event.key === "End") target = tabs.length - 1;
        if (target < 0) return;
        event.preventDefault();
        selectUpgrade(tabs[target].dataset.upgradeTab, true);
      });
    });

    selectUpgrade("gear");
  }

  /* ---------------------------------------------------------
     Embers in the hero (decorative, pauses off-screen)
     --------------------------------------------------------- */
  function initEmbers() {
    const canvas = $("#embers");
    if (!canvas || reduceMotion) return;
    const ctx = canvas.getContext("2d");
    if (!ctx) return;

    const host = canvas.parentElement;
    let width = 0;
    let height = 0;
    let dpr = 1;
    let particles = [];
    let raf = 0;
    let visible = true;

    function makeParticle(initial) {
      return {
        x: Math.random() * width,
        y: initial ? Math.random() * height : height + Math.random() * 30,
        r: Math.random() * 1.6 + 0.45,
        vx: (Math.random() - 0.5) * 0.16,
        vy: -(Math.random() * 0.24 + 0.07),
        life: Math.random() * 0.5 + 0.16,
        decay: Math.random() * 0.0011 + 0.0004,
        phase: Math.random() * Math.PI * 2,
        twinkle: Math.random() * 0.0022 + 0.0008
      };
    }

    function resize() {
      const rect = canvas.getBoundingClientRect();
      width = rect.width;
      height = rect.height;
      dpr = Math.min(window.devicePixelRatio || 1, 2);
      canvas.width = Math.max(1, Math.round(width * dpr));
      canvas.height = Math.max(1, Math.round(height * dpr));
      ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
      const count = Math.max(16, Math.min(48, Math.round(width / 44)));
      particles = Array.from({ length: count }, () => makeParticle(true));
    }

    function stop() {
      if (raf) {
        window.cancelAnimationFrame(raf);
        raf = 0;
      }
    }

    function frame(time) {
      raf = 0;
      if (!visible || document.hidden) return;
      ctx.clearRect(0, 0, width, height);
      for (const p of particles) {
        p.x += p.vx + Math.sin(time * 0.00045 + p.phase) * 0.09;
        p.y += p.vy;
        p.life -= p.decay;
        if (p.y < -12 || p.x < -18 || p.x > width + 18 || p.life <= 0) {
          Object.assign(p, makeParticle(false));
        }
        const twinkle = 0.62 + 0.38 * Math.sin(time * p.twinkle + p.phase);
        const alpha = Math.max(0, p.life) * twinkle;
        if (alpha <= 0.01) continue;
        ctx.beginPath();
        ctx.fillStyle = `rgba(255, ${Math.round(142 + p.life * 90)}, 54, ${alpha.toFixed(3)})`;
        ctx.arc(p.x, p.y, p.r, 0, Math.PI * 2);
        ctx.fill();
      }
      raf = window.requestAnimationFrame(frame);
    }

    function start() {
      if (!raf && visible && !document.hidden) raf = window.requestAnimationFrame(frame);
    }

    resize();
    start();

    let resizeTimer = 0;
    window.addEventListener(
      "resize",
      () => {
        window.clearTimeout(resizeTimer);
        resizeTimer = window.setTimeout(() => {
          stop();
          resize();
          start();
        }, 140);
      },
      { passive: true }
    );

    if ("IntersectionObserver" in window) {
      const observer = new IntersectionObserver(
        (entries) => {
          visible = entries[0] ? entries[0].isIntersecting : true;
          if (visible) start();
          else stop();
        },
        { threshold: 0.02 }
      );
      observer.observe(host || canvas);
    }

    document.addEventListener("visibilitychange", () => {
      if (document.hidden) stop();
      else start();
    });
  }

  /* ---------------------------------------------------------
     Boot
     --------------------------------------------------------- */
  function init() {
    initLinks();
    initSound();
    initScrollUi();
    initMenu();
    initReveal();
    initHeroSlider();
    initGallery();
    initHeroes();
    initUpgradeTabs();
    initEmbers();

    document.addEventListener("click", (event) => {
      const shareButton = event.target.closest("[data-share]");
      if (!shareButton) return;
      event.preventDefault();
      shareGame();
    });
  }

  if (document.readyState === "loading") {
    document.addEventListener("DOMContentLoaded", init, { once: true });
  } else {
    init();
  }
})();
