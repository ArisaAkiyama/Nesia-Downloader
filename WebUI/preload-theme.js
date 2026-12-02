(function () {
  try {
    var mode = localStorage.getItem('nesia.theme') || 'light';
    var prefersDark = window.matchMedia && window.matchMedia('(prefers-color-scheme: dark)').matches;
    var isDark = mode === 'dark' || (mode === 'system' && prefersDark);
    if (isDark) {
      document.documentElement.dataset.theme = 'dark';
    } else {
      delete document.documentElement.dataset.theme;
    }
    var collapsed = localStorage.getItem('nesia.sidebarCollapsed') === '1';
    if (collapsed) {
      document.documentElement.dataset.sidebarCollapsed = '1';
    }
  } catch (_) {}
})();
