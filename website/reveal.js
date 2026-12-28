// Fades content in as it scrolls into view. Without JavaScript, or with reduced motion, everything is simply visible.
(() => {
  if (!('IntersectionObserver' in window) || matchMedia('(prefers-reduced-motion: reduce)').matches) return;

  const items = [...document.querySelectorAll('section h2, .pair > *, .hud, section table, .limits li, section ol > li, .faq > div')];
  const observer = new IntersectionObserver(entries => {
    const last = Math.max(...entries.filter(entry => entry.isIntersecting).map(entry => items.indexOf(entry.target)));
    // A fast scroll can jump over items, so everything above the visible one is shown too.
    for (const item of items.slice(0, last + 1)) {
      item.classList.add('shown');
      observer.unobserve(item);
    }
  }, { rootMargin: '0px 0px -8% 0px' });

  for (const item of items) {
    if (item.getBoundingClientRect().top < innerHeight) continue;
    item.classList.add('reveal');
    observer.observe(item);
  }

  // Keyboard focus must never land on something invisible.
  document.addEventListener('focusin', event => event.target.closest('.reveal')?.classList.add('shown'));
})();
