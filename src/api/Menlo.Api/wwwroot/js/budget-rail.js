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
