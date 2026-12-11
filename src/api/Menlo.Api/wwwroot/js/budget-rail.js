// The budget page's side rail: folds the open section's panel away when the pointer leaves the rail and the panel,
// on Escape, and on a tap elsewhere. It folds it by following the panel's own Close link, so the address, the icons
// and the panel stay what the server says they are. Delegated on document, so swaps of the budget frame keep working.
(function () {
  if (window.__budgetRail) return;
  window.__budgetRail = true;

  var zoneSelector = '.budget-rail, .budget-rail__panel';

  function zone(el) {
    return el && el.closest ? el.closest(zoneSelector) : null;
  }

  function closeLink() {
    return document.querySelector('.budget-rail__panel [data-rail-close]');
  }

  function close(focusIcon) {
    var link = closeLink();
    if (!link) return;
    if (focusIcon) {
      var icon = document.querySelector('.budget-rail__icon[aria-expanded="true"]');
      if (icon) icon.focus();
    }
    link.click();
  }

  // Someone typing in a field of the panel or of a form in the grid keeps the panel as it is: folding it swaps the
  // frame, and that would throw away what they have typed
  function typing() {
    var active = document.activeElement;
    return !!active && !!active.closest && !!active.closest('.budget-frame') && active.matches('input, textarea, select');
  }

  document.addEventListener('pointerout', function (event) {
    if (event.pointerType === 'touch') return;
    if (!zone(event.target) || zone(event.relatedTarget)) return;
    if (typing()) return;
    close(false);
  });

  document.addEventListener('pointerdown', function (event) {
    if (!closeLink() || zone(event.target)) return;
    // A link, button or field does its own thing: the panel follows the address it loads
    if (event.target.closest('a, button, input, select, textarea, label, summary, dialog, [role="dialog"]')) return;
    close(false);
  });

  document.addEventListener('keydown', function (event) {
    if (event.key !== 'Escape' || event.defaultPrevented) return;
    if (document.querySelector('dialog[open]') || typing()) return;
    close(true);
  });
})();

// The Category column's width toggle on small screens: the grid and the month table start with a narrow strip of names
// and the toggle in the column's header widens it until tapped again. Remembered for the tab and reapplied after the
// frame swaps, so opening a category or changing month keeps the column as it was.
(function () {
  if (window.__budgetNames) return;
  window.__budgetNames = true;

  function isWide() {
    try { return sessionStorage.getItem('budget-names') === 'wide'; } catch (e) { return false; }
  }

  function apply() {
    var wide = isWide();
    document.querySelectorAll('table[data-names]').forEach(function (table) {
      table.dataset.names = wide ? 'wide' : 'narrow';
    });
    document.querySelectorAll('[data-budget-names]').forEach(function (button) {
      button.setAttribute('aria-pressed', wide ? 'true' : 'false');
      button.setAttribute('aria-label', wide ? 'Show short category names' : 'Show full category names');
    });
  }

  document.addEventListener('click', function (event) {
    if (!event.target.closest || !event.target.closest('[data-budget-names]')) return;
    try { sessionStorage.setItem('budget-names', isWide() ? 'narrow' : 'wide'); } catch (e) { /* storage blocked: nothing to remember */ }
    apply();
  });

  document.addEventListener('htmx:afterSettle', apply);
  if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', apply); else apply();
})();

// On a phone the month strip scrolls sideways: bring the selected tile (the open month, or the year) into view, centred,
// on load and after the frame swaps.
(function () {
  if (window.__budgetStrip) return;
  window.__budgetStrip = true;

  function reveal() {
    var strip = document.querySelector('.month-strip');
    var tile = strip && strip.querySelector('[data-selected="true"]');
    if (!tile || strip.scrollWidth <= strip.clientWidth) return;
    strip.scrollLeft = Math.max(0, tile.offsetLeft - (strip.clientWidth - tile.offsetWidth) / 2);
  }

  document.addEventListener('htmx:afterSettle', reveal);
  if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', reveal); else reveal();
})();
