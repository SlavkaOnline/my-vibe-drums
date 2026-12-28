// Рисует ноты. Что где стоит, решил сервер, здесь только перевод в SVG.

import { arrange, barWidth, RIGHT, ROW_HEIGHT } from './layout.js';

const STAFF = 58;
const HALF = 5;
const HANDS_BEAM = STAFF - 32;
const FEET_BEAM = STAFF + 68;
const COUNT = STAFF + 86;
const SECOND_BEAM = 6;
const BAR_LINE = 10;
const LEDGER_PLACE = -2;
const UNKNOWN_PLACE = 10;
const TOP_LINE = 0;
const BOTTOM_LINE = 8;

const RESULTS = {
  p: { name: 'perfect', sign: '✓' },
  e: { name: 'early', sign: '‹' },
  l: { name: 'late', sign: '›' },
  w: { name: 'wrong', sign: '✗' },
};

const placeY = (place) => STAFF + place * HALF;

function make(name, attributes = {}, parent = null, text = null) {
  const element = document.createElementNS('http://www.w3.org/2000/svg', name);
  for (const [key, value] of Object.entries(attributes)) {
    element.setAttribute(key, value);
  }
  if (text !== null) {
    element.textContent = text;
  }
  parent?.append(element);
  return element;
}

export class ScoreView {
  #box;
  #svg = null;
  #cursor = null;
  #extras = null;
  #heads = new Map();
  #results = '';
  #plan = null;
  #first = 0;
  #offset = '';
  #tick = 0;
  #isNextPass = false;
  #tail = 0;

  /** @param {HTMLElement} box */
  constructor(box) {
    this.#box = box;
  }

  /** Строит ноты заново: новый урок, другие такты или другой размер экрана. */
  draw(score, fromTick, toTick, repeats) {
    this.score = score;
    this.#first = fromTick / score.barTicks;
    const bars = score.bars.slice(this.#first, toTick / score.barTicks);
    const { clientWidth: width, clientHeight: height } = this.#box;
    if (!width || !height) {
      return;
    }

    const plan = arrange(bars.map((bar) => barWidth(bar, score.barTicks)), width, height, repeats);
    this.#plan = plan;
    this.#heads.clear();
    this.#results = '';
    this.#offset = '';
    const last = plan.rows[0].bars.at(-1);
    const end = last.x + last.width;
    const isLong = plan.isStrip || plan.rows.length > this.#fit();

    // При повторе за последним тактом снова видно начало, чтобы первый такт не появлялся внезапно.
    this.#tail = repeats && isLong && !plan.isStrip ? 1 : 0;
    const again = repeats && plan.isStrip ? nextPass(plan.rows[0].bars, end, end + width / plan.zoom) : [];
    const across = plan.isStrip ? (again.at(-1) ?? last).x + (again.at(-1) ?? last).width + RIGHT : width / plan.zoom;
    const tall = (plan.rows.length + this.#tail) * ROW_HEIGHT;
    this.#svg = make('svg', { viewBox: `0 0 ${across} ${tall}`, width: across * plan.zoom, height: tall * plan.zoom, role: 'img', 'aria-label': `Ноты урока ${score.title}` });
    plan.rows.forEach((row, index) => this.#row(row, bars, make('g', { transform: `translate(0 ${index * ROW_HEIGHT})`, class: 'row' }, this.#svg)));
    if (this.#tail || again.length) {
      const place = this.#tail ? `translate(0 ${plan.rows.length * ROW_HEIGHT})` : '';
      this.#isNextPass = true;
      this.#row(this.#tail ? plan.rows[0] : { bars: again }, bars, make('g', { transform: place, class: 'next-pass' }, this.#svg));
      this.#isNextPass = false;
    }
    this.#extras = make('g', {}, this.#svg);
    this.#cursor = make('rect', { class: 'cursor', x: -2, width: 4, y: 8, height: ROW_HEIGHT - 12, rx: 2 }, this.#svg);
    // Место ставится до показа, иначе после поворота экрана строки проехали бы от начала урока.
    this.moveTo(Math.min(toTick, Math.max(fromTick, this.#tick)));
    this.#box.replaceChildren(this.#svg);
  }

  /** @param {string} results @param {{ tick: number, place: number | null }[]} extras */
  mark(results, extras) {
    for (const [note, { group, sign, side }] of this.#heads) {
      const letter = results[note] ?? '-';
      if (letter === (this.#results[note] ?? '-')) {
        continue;
      }
      const result = RESULTS[letter];
      group.setAttribute('class', `head ${result?.name ?? ''}`);
      sign.textContent = result?.sign ?? '';
      sign.setAttribute('x', side);
    }
    this.#results = results;

    this.#extras?.replaceChildren(...extras.flatMap((extra) => {
      const spot = this.#spot(Math.max(0, extra.tick));
      return spot ? [make('text', { class: 'extra', x: spot.x, y: spot.y + placeY(extra.place ?? UNKNOWN_PLACE) + 4 }, null, '+')] : [];
    }));
  }

  /** Двигает ползунок и показывает строку, в которой он стоит. */
  moveTo(tick) {
    // Новый проход: начало уже стояло на этом месте, ехать к нему через весь урок не нужно.
    const isBack = tick < this.#tick;
    this.#tick = tick;
    const spot = this.#spot(tick);
    if (!spot) {
      return;
    }
    this.#cursor.setAttribute('transform', `translate(${spot.x} ${spot.y})`);

    const { zoom, rows, isStrip, left } = this.#plan;
    let offset;
    if (isStrip) {
      const end = Math.max(0, this.#svg.width.baseVal.value - this.#box.clientWidth);
      offset = `translateX(${-Math.min(end, (spot.bar.x - left) * zoom)}px)`;
    } else {
      offset = `translateY(${-Math.min(spot.row, Math.max(0, rows.length + this.#tail - this.#fit())) * ROW_HEIGHT * zoom}px)`;
    }
    if (offset !== this.#offset) {
      this.#offset = offset;
      this.#svg.style.transition = isBack ? 'none' : '';
      this.#svg.style.transform = offset;
    }
  }

  #fit() {
    return Math.max(1, Math.floor(this.#box.clientHeight / (ROW_HEIGHT * this.#plan.zoom)));
  }

  #spot(tick) {
    if (!this.#plan) {
      return null;
    }
    const { barTicks } = this.score;
    const count = this.#plan.rows.reduce((sum, row) => sum + row.bars.length, 0);
    const inside = tick / barTicks - this.#first;
    if (inside < 0 || inside > count) {
      return null;
    }
    // Самый конец урока остаётся в последнем такте.
    const index = Math.min(count - 1, Math.floor(inside));
    const row = this.#plan.rows.findIndex((candidate) => candidate.bars.at(-1).index >= index);
    const bar = this.#plan.rows[row].bars.find((candidate) => candidate.index === index);
    return { x: bar.x + (inside - index) * bar.width - (inside - index === 1 ? BAR_LINE : 0), y: row * ROW_HEIGHT, row, bar };
  }

  #row(row, bars, parent) {
    const { left } = this.#plan;
    const end = row.bars.at(-1).x + row.bars.at(-1).width - BAR_LINE;
    // Продолжение в той же строке размера и подписей не повторяет.
    const isGoingOn = this.#plan.isStrip && this.#isNextPass;
    const from = isGoingOn ? row.bars[0].x - BAR_LINE : left - 30;
    for (let place = TOP_LINE; place <= BOTTOM_LINE; place += 2) {
      make('line', { class: 'staff', x1: from, x2: end, y1: placeY(place), y2: placeY(place) }, parent);
    }
    if (left > 60 && !isGoingOn) {
      for (const drum of this.score.drums) {
        make('text', { class: 'legend', x: from - 4, y: placeY(drum.place) + 3 }, parent, drum.name);
      }
    }
    if (!isGoingOn) {
      make('text', { class: 'time', x: from + 9, y: placeY(4) - 2 }, parent, this.score.beats);
      make('text', { class: 'time', x: from + 9, y: placeY(8) - 2 }, parent, this.score.unit);
    }

    for (const { index, x, width } of row.bars) {
      this.#bar(bars[index], this.#first + index, x, width, make('g', this.#isNextPass ? { 'data-next': this.#first + index + 1 } : { class: 'bar', 'data-bar': this.#first + index + 1 }, parent));
    }
  }

  #bar(bar, index, x, width, parent) {
    const at = (tick) => x + (tick / this.score.barTicks) * width;
    const isEnd = index === this.score.bars.length - 1;
    make('line', { class: 'bar-line', x1: x + width - BAR_LINE, x2: x + width - BAR_LINE, y1: placeY(TOP_LINE), y2: placeY(BOTTOM_LINE), 'stroke-width': isEnd ? 3 : 1 }, parent);
    make('text', { class: 'small', x: x - 4, y: 8 }, parent, index + 1);
    for (const count of bar.counts) {
      make('text', { class: 'small', x: at(count.tick), y: COUNT }, parent, count.text);
    }
    this.#voice(bar.feet, at, false, parent);
    this.#voice(bar.hands, at, true, parent);
  }

  #voice(voice, at, isUp, parent) {
    const middle = isUp ? 4 : 7;
    for (const rest of voice.rests) {
      drawRest(rest.value, rest.value === 'bar' ? at(this.score.barTicks / 2) : at(rest.tick), placeY(middle), parent);
    }
    for (const triplet of voice.triplets) {
      make('text', { class: 'small', x: at((triplet.from + triplet.to) / 2 - 2), y: isUp ? HANDS_BEAM - 5 : FEET_BEAM + 10 }, parent, '3');
    }

    const beam = isUp ? HANDS_BEAM : FEET_BEAM;
    const towards = isUp ? SECOND_BEAM : -SECOND_BEAM;
    const stemX = (chord) => at(chord.tick) + (isUp ? 5 : -5);
    voice.chords.forEach((chord, index) => {
      const joined = (other) => (other && chord.beam !== null && other.beam === chord.beam ? other : null);
      const previous = joined(voice.chords[index - 1]);
      const next = joined(voice.chords[index + 1]);
      const from = placeY(isUp ? chord.heads.at(-1).place : chord.heads[0].place);
      make('line', { class: 'stem', x1: stemX(chord), x2: stemX(chord), y1: from, y2: beam }, parent);

      if (next) {
        drawBeam(stemX(chord), stemX(next), beam, isUp, parent);
      }
      if (chord.flags > 1 && next?.flags > 1) {
        drawBeam(stemX(chord), stemX(next), beam + towards, isUp, parent);
      } else if (chord.flags > 1 && (previous || next) && !(previous?.flags > 1)) {
        drawBeam(stemX(chord), stemX(chord) + (previous ? -7 : 7), beam + towards, isUp, parent);
      }
      if (!previous && !next) {
        for (let flag = 0; flag < chord.flags; flag++) {
          const y = beam + flag * towards;
          make('path', { class: 'stem flag', d: `M${stemX(chord)} ${y}q1 ${isUp ? 6 : -6} 6 ${isUp ? 9 : -9}` }, parent);
        }
      }
      if (chord.dotted) {
        make('circle', { class: 'solid', cx: at(chord.tick) + 10, cy: placeY(chord.heads[0].place) - 2, r: 1.7 }, parent);
      }
      for (const head of chord.heads) {
        this.#head(head, at(chord.tick), isUp, parent);
      }
    });
  }

  #head(head, x, isUp, parent) {
    const y = placeY(head.place);
    if (head.place === LEDGER_PLACE) {
      make('line', { class: 'staff', x1: x - 9, x2: x + 9, y1: y, y2: y }, parent);
    }
    const group = make('g', { class: 'head', transform: `translate(${x} ${y})`, 'data-note': head.note, 'data-place': head.place }, parent);
    if (head.shape === 'oval') {
      make('ellipse', { class: 'shape', rx: 5.4, ry: 3.9, transform: 'rotate(-20)' }, group);
    } else {
      make('path', { class: 'cross', d: 'M-4-4L4 4M-4 4L4-4' }, group);
    }
    if (head.shape === 'edge') {
      make('path', { class: 'cross', 'stroke-width': 1, d: 'M0-6.500L6.500 0L0 6.500L-6.500 0Z' }, group);
    }
    if (head.stroke === 'ghost') {
      make('path', { class: 'paren', d: 'M-7-5q-3 5 0 10M7-5q3 5 0 10' }, group);
    }
    if (head.stroke === 'accent') {
      make('path', { class: 'rest accent', d: `M${x - 4} ${HANDS_BEAM - 12}l8 3l-8 3` }, parent);
    }
    if (head.open) {
      make('circle', { class: 'rest open', cx: x, cy: HANDS_BEAM - 8 - (head.stroke === 'accent' ? 9 : 0), r: 3.2 }, parent);
    }

    if (this.#isNextPass) {
      return;
    }

    // Знак стоит с той стороны, где нет штиля.
    const side = isUp ? -10 : 10;
    const sign = make('text', { class: 'sign', x: side, y: head.stroke === 'ghost' ? -4 : 3 }, group, '');
    this.#heads.set(head.note, { group, sign, side });
  }
}

/** Такты следующего прохода, пока они не займут место до указанной границы. */
function nextPass(bars, from, until) {
  const again = [];
  for (let x = from; x < until; ) {
    const { index, width } = bars[again.length % bars.length];
    again.push({ index, x, width });
    x += width;
  }
  return again;
}

function drawBeam(from, to, y, isUp, parent) {
  make('rect', { class: 'beam', x: Math.min(from, to) - 0.6, width: Math.abs(to - from) + 1.2, y: isUp ? y : y - 3.5, height: 3.5 }, parent);
}

function drawRest(value, x, y, parent) {
  const draw = (d) => make('path', { class: 'rest', 'data-rest': value, d }, parent);
  switch (value) {
    case 'bar':
      make('rect', { class: 'solid', 'data-rest': value, x: x - 7, y: y - 10, width: 14, height: 5 }, parent);
      break;
    case 'quarter':
      draw(`M${x - 2} ${y - 11}l5 6q-5 4 1 9q-7-2-4 5`);
      break;
    case 'eighth':
      draw(`M${x - 3} ${y - 5}q3 3 7-1l-4 12`);
      break;
    default:
      draw(`M${x - 3} ${y - 6}q3 3 7-1l-5 15M${x - 5} ${y}q3 3 7-1`);
  }
}
