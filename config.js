/**
 * Safe Zone Runner — настройки лендинга.
 *
 * Когда карточка игры в RuStore будет опубликована, замените rustoreUrl
 * на прямую ссылку вида:
 *   https://www.rustore.ru/catalog/app/com.zgames.safezonerunner
 * Пока здесь поиск по названию — кнопки уже работают и ведут в RuStore.
 */
window.SAFE_ZONE_CONFIG = {
  rustoreUrl: "https://www.rustore.ru/catalog/search?q=Safe%20Zone%20Runner",

  // Постоянный адрес лендинга на GitHub Pages. Используется в «Поделиться».
  shareUrl: "https://dtrifonov35336.github.io/SafeZoneRunner2.5D/",

  // Фоновая музыка (включается только вручную кнопкой в шапке).
  ambientUrl: "assets/ambient.ogg",

  // Ссылка на разработчика в подвале.
  developerUrl: "https://github.com/dtrifonov35336"
};
