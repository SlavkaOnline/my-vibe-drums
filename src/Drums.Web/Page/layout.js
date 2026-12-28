// Как разложить такты по строкам. Размеры в единицах рисунка, zoom переводит их в точки экрана.

export const ROW_HEIGHT = 152;
export const LEFT = 34;
export const LEGEND = 46;
export const RIGHT = 6;

const MAX_ZOOM = 1.9;
const MAX_GROWN_ZOOM = 3;
const MIN_ZOOM = 0.6;
const MAX_STRETCH = 1.5;

/** Ширина такта: место пропорционально времени, а соседние ноты не касаются друг друга. */
export function barWidth(bar, barTicks) {
  const step = bar.step >= 6 ? 30 : bar.step >= 4 ? 26 : bar.step === 3 ? 20 : 18;
  return (barTicks / bar.step) * step;
}

/**
 * Выбирает самый крупный масштаб, при котором видны текущий и следующий такты.
 * @param {number[]} widths ширины показываемых тактов
 * @param {boolean} repeats после последнего такта снова идёт первый
 * @returns {{ zoom: number, left: number, isStrip: boolean, rows: { bars: { index: number, x: number, width: number }[] }[] }}
 */
export function arrange(widths, width, height, repeats) {
  const left = LEFT + (width >= 700 ? LEGEND : 0);
  const widest = Math.max(...widths);
  for (let zoom = MAX_ZOOM; zoom >= MIN_ZOOM; zoom -= 0.05) {
    const room = width / zoom - left - RIGHT;
    const fit = Math.floor(height / (ROW_HEIGHT * zoom));
    if (widest > room || fit < 1) {
      continue;
    }
    const rows = split(widths, room);
    if (fit >= Math.min(rows.length, 2)) {
      const grown = grow(zoom, rows, widths, width, height, left);
      return { zoom: grown, left, isStrip: false, rows: rows.map((row) => place(widths, row, left, width / grown - left - RIGHT)) };
    }
    if (pairs(repeats ? [...widths, widths[0]] : widths).every((pair) => pair <= room)) {
      return { zoom, left, isStrip: true, rows: [strip(widths, left)] };
    }
  }

  // Совсем тесно: один такт в строке, уменьшенный до ширины экрана.
  const zoom = Math.min(width / (left + widest + RIGHT), Math.max(height / ROW_HEIGHT, 0.3));
  return { zoom, left, isStrip: false, rows: widths.map((_, index) => place(widths, [index], left, width / zoom - left - RIGHT)) };
}

/** Если место осталось, ноты растут, пока видно столько же тактов. */
function grow(zoom, rows, widths, width, height, left) {
  const seen = Math.min(rows.length, Math.floor(height / (ROW_HEIGHT * zoom)));
  let grown = zoom;
  for (let next = zoom + 0.05; next <= MAX_GROWN_ZOOM; next += 0.05) {
    const isSame = split(widths, width / next - left - RIGHT).join('|') === rows.join('|');
    if (!isSame || height / (ROW_HEIGHT * next) < seen) {
      break;
    }
    grown = next;
  }
  return grown;
}

function split(widths, room) {
  const rows = [];
  let used = Infinity;
  widths.forEach((width, index) => {
    if (used + width > room) {
      rows.push([]);
      used = 0;
    }
    rows.at(-1).push(index);
    used += width;
  });
  return rows;
}

function place(widths, row, left, room) {
  const natural = row.reduce((sum, index) => sum + widths[index], 0);
  const stretch = Math.min(MAX_STRETCH, room / natural);
  let x = left;
  return {
    bars: row.map((index) => {
      const bar = { index, x, width: widths[index] * stretch };
      x += bar.width;
      return bar;
    }),
  };
}

const strip = (widths, left) => {
  let x = left;
  return { bars: widths.map((width, index) => ({ index, x: (x += width) - width, width })) };
};

const pairs = (widths) => (widths.length < 2 ? widths : widths.slice(1).map((width, index) => width + widths[index]));
