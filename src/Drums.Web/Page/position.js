// Где сейчас ползунок. Сервер присылает место 20 раз в секунду, между сообщениями его считает страница.

const TICKS_PER_QUARTER = 12;
const LOST_AFTER_MS = 1000;
const JUMP_MS = 120;
const SMOOTH_MS = 150;

/** @param {number} tempo */
export const ticksPerMs = (tempo) => (tempo * TICKS_PER_QUARTER) / 60000;

/** Разница между часами сервера и страницы. Точнее всего её показывает самый быстрый ответ. */
export class ServerClock {
  #samples = [];
  #offset = null;

  /** @param {number} sent @param {number} received @param {number} server */
  answer(sent, received, server) {
    const delay = received - sent;
    this.#samples = [...this.#samples.slice(-9), { delay, offset: server + delay / 2 - received }];
    this.#offset = this.#samples.reduce((best, next) => (next.delay < best.delay ? next : best)).offset;
  }

  /** До первого ответа годится и время из самого сообщения. */
  guess(server, received) {
    this.#offset ??= server - received;
  }

  at(now) {
    return now + (this.#offset ?? 0);
  }

  reset() {
    this.#samples = [];
    this.#offset = null;
  }
}

/**
 * @typedef {{ tick: number, startTick: number, tempo: number, moves: boolean, at: number }} Position
 * @typedef {{ from: number, to: number, repeats: boolean }} Range
 */
export class Cursor {
  /** @type {Position | null} */ #position = null;
  /** @type {Range} */ #range = { from: 0, to: Infinity, repeats: false };
  #receivedAt = 0;
  #shown = null;
  #shownAt = 0;

  constructor(clock) {
    this.clock = clock;
  }

  get position() {
    return this.#position;
  }

  /** @param {Range} range */
  setRange(range) {
    this.#range = range;
  }

  /** @param {Position} position */
  update(position, now) {
    // Пауза, пуск и новое начало - это прыжок, сглаживать его нельзя.
    const before = this.#position;
    if (!before || before.moves !== position.moves || before.startTick !== position.startTick) {
      this.#shown = null;
    }
    this.#position = position;
    this.#receivedAt = now;
  }

  reset() {
    this.#position = null;
    this.#shown = null;
  }

  isLost(now) {
    return this.#position?.moves === true && now - this.#receivedAt > LOST_AFTER_MS;
  }

  /** Место в уроке или null, если показывать нечего. Отсчёт идёт раньше startTick. */
  at(now) {
    const position = this.#position;
    if (!position) {
      return null;
    }
    if (!position.moves) {
      return position.tick;
    }
    if (this.isLost(now) && this.#shown !== null) {
      this.#shownAt = now;
      return this.#shown;
    }

    const rate = ticksPerMs(position.tempo);
    const target = this.#wrap(position.tick + (this.clock.at(now) - position.at) * rate);
    if (this.#shown === null) {
      this.#shown = target;
    } else {
      const passed = now - this.#shownAt;
      const expected = this.#shown + passed * rate;
      const gap = this.#nearest(target - expected);
      this.#shown = Math.abs(gap) > JUMP_MS * rate
        ? target
        : this.#wrap(this.#shown + Math.max(0, passed * rate + gap * Math.min(1, passed / SMOOTH_MS)));
    }
    this.#shownAt = now;
    return this.#shown;
  }

  #wrap(tick) {
    const { from, to, repeats } = this.#range;
    return tick < to ? tick : repeats ? from + ((tick - from) % (to - from)) : to;
  }

  /** Начало повтора стоит сразу за концом, поэтому расстояние считается по кругу. */
  #nearest(gap) {
    const { from, to, repeats } = this.#range;
    const length = to - from;
    return repeats ? gap - length * Math.round(gap / length) : gap;
  }
}
