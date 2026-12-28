// Смахивание вверх и вниз. Начинать можно с любого места: у нижнего края iOS забирает этот жест себе.

const MIN_DISTANCE = 50;
const CLICK_AFTER_MS = 100;

/** @param {HTMLElement} area @param {(direction: 'up' | 'down') => void} act */
export function onSwipe(area, act) {
  let start = null;
  let swipedAt = -Infinity;

  area.addEventListener('pointerdown', (event) => {
    // Второй палец - это уже масштаб.
    start = event.isPrimary && event.pointerType !== 'mouse' ? { x: event.clientX, y: event.clientY } : null;
  });
  area.addEventListener('pointercancel', () => {
    start = null;
  });
  area.addEventListener('pointerup', (event) => {
    if (!start) {
      return;
    }
    const across = Math.abs(event.clientX - start.x);
    const down = event.clientY - start.y;
    start = null;
    if (Math.abs(down) >= MIN_DISTANCE && Math.abs(down) > across * 1.5) {
      swipedAt = event.timeStamp;
      act(down < 0 ? 'up' : 'down');
    }
  });

  // Палец мог начать движение на кнопке, нажимать её при этом не нужно.
  area.addEventListener('click', (event) => {
    if (event.timeStamp - swipedAt < CLICK_AFTER_MS) {
      event.preventDefault();
      event.stopPropagation();
    }
  }, { capture: true });
}
