// Соединение с программой. Каждое сообщение описывает всё целиком, поэтому после обрыва достаточно подключиться снова.

const WRONG_KEY = 4401;
const PING_MS = 2000;
const SILENCE_MS = 6000;
const RETRY_MS = [300, 600, 1000, 2000];

export class Link extends EventTarget {
  #socket = null;
  #failures = 0;
  #ping = 0;
  #heardAt = 0;

  constructor(clock) {
    super();
    this.clock = clock;
  }

  open() {
    const key = new URLSearchParams(location.search).get('key') ?? '';
    const socket = new WebSocket(`${location.protocol === 'https:' ? 'wss' : 'ws'}://${location.host}/live?key=${encodeURIComponent(key)}`);
    this.#socket = socket;
    socket.onopen = () => {
      this.#heardAt = performance.now();
      this.clock.reset();
      this.#ask();
      this.#ping = setInterval(() => this.#ask(), PING_MS);
    };
    socket.onmessage = ({ data }) => this.#hear(JSON.parse(data));
    socket.onclose = ({ code }) => this.#lose(socket, code);
  }

  /** @param {string} kind @param {object} [data] */
  send(kind, data = {}) {
    if (this.#socket?.readyState === WebSocket.OPEN) {
      this.#socket.send(JSON.stringify({ kind, ...data }));
    }
  }

  #ask() {
    if (performance.now() - this.#heardAt > SILENCE_MS) {
      // Wi-Fi пропал молча: браузер узнал бы об этом только через минуты.
      const socket = this.#socket;
      socket.close();
      this.#lose(socket, 0);
      return;
    }
    this.send('ping', { at: performance.now() });
  }

  #hear(message) {
    const now = performance.now();
    this.#heardAt = now;
    if (message.kind === 'pong') {
      this.clock.answer(message.echo, now, message.at);
      return;
    }
    if (message.kind === 'hello') {
      this.#failures = 0;
      if (message.version !== document.documentElement.dataset.version) {
        location.reload();
        return;
      }
    }
    this.dispatchEvent(new CustomEvent(message.kind, { detail: message }));
  }

  #lose(socket, code) {
    if (socket !== this.#socket) {
      return;
    }
    this.#socket = null;
    clearInterval(this.#ping);
    if (code === WRONG_KEY) {
      this.dispatchEvent(new Event('refused'));
      return;
    }
    this.dispatchEvent(new Event('lost'));
    setTimeout(() => this.open(), RETRY_MS[Math.min(this.#failures++, RETRY_MS.length - 1)]);
  }
}
