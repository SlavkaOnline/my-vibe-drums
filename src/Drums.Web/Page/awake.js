// Не даёт экрану погаснуть. По обычному http браузер этого не позволяет, тогда остаётся подсказка.

export class Awake {
  #lock = null;
  #wanted = false;

  constructor() {
    // Когда страницу скрывают, браузер снимает удержание сам.
    document.addEventListener('visibilitychange', () => this.#update());
  }

  static get isPossible() {
    return 'wakeLock' in navigator;
  }

  static get advice() {
    const isApple = /iPad|iPhone/.test(navigator.userAgent) || (navigator.platform === 'MacIntel' && navigator.maxTouchPoints > 1);
    return isApple
      ? 'Чтобы экран не погас во время игры: Настройки → Экран и яркость → Автоблокировка → Никогда.'
      : 'Чтобы экран не погас во время игры, отключите его автоблокировку в настройках устройства.';
  }

  want(wanted) {
    if (wanted !== this.#wanted) {
      this.#wanted = wanted;
      this.#update();
    }
  }

  async #update() {
    if (!Awake.isPossible) {
      return;
    }
    if (!this.#wanted) {
      const lock = this.#lock;
      this.#lock = null;
      await lock?.release();
      return;
    }
    if (document.visibilityState === 'visible' && (!this.#lock || this.#lock.released)) {
      try {
        const lock = await navigator.wakeLock.request('screen');
        if (this.#wanted) {
          this.#lock = lock;
        } else {
          await lock.release();
        }
      } catch {
        // Например, батарея почти разряжена. Играть это не мешает.
      }
    }
  }
}
