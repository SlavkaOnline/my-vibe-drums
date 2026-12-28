import { Awake } from './awake.js';
import { Link } from './link.js';
import { Cursor, ServerClock } from './position.js';
import { ScoreView } from './score.js';
import { onSwipe } from './swipe.js';

const TICKS_PER_WHOLE = 48;
const $ = (id) => document.getElementById(id);

const clock = new ServerClock();
const link = new Link(clock);
const cursor = new Cursor(clock);
const view = new ScoreView($('score'));
const awake = new Awake();

let score = null;
let state = null;
let drawn = '';
let isOffline = false;
let isHintClosed = false;
let isMenuOpen = true;
let wanted = null;
let forgetWanted = 0;

// Сообщения программы

link.addEventListener('refused', () => show('no-key'));
link.addEventListener('lost', () => {
  isOffline = true;
});
link.addEventListener('hello', () => {
  isOffline = false;
  cursor.reset();
});
link.addEventListener('lessons', ({ detail }) => {
  score = state = null;
  cursor.reset();
  awake.want(false);
  showLessons(detail);
  show('lessons');
});
link.addEventListener('score', ({ detail }) => {
  score = detail;
  state = wanted = null;
  isMenuOpen = true;
  drawn = '';
  cursor.reset();
  $('title').textContent = score.title;
});
link.addEventListener('state', ({ detail }) => {
  const wasMoving = isMoving();
  state = detail;
  if (isMoving() !== wasMoving) {
    // Во время игры место нужно нотам, а на паузе и после урока - кнопкам.
    isMenuOpen = !isMoving();
  }
  // Ответ на первое из быстрых нажатий ещё не отменяет следующие.
  if ((state.nextTempo ?? state.tempo) === wanted) {
    wanted = null;
  }
  cursor.setRange({ from: state.fromTick, to: state.toTick, repeats: state.repeats });
  show('practice');
  showState();
});
link.addEventListener('position', ({ detail }) => {
  const now = performance.now();
  clock.guess(detail.at, now);
  cursor.update(detail, now);
});

// Экраны

function show(screen) {
  for (const id of ['waiting', 'no-key', 'lessons', 'practice']) {
    $(id).hidden = id !== screen;
  }
}

function element(name, className, ...content) {
  const created = document.createElement(name);
  created.className = className;
  created.append(...content);
  return created;
}

function showLessons({ lessons, broken, problem }) {
  $('lessons-problem').hidden = !problem;
  $('lessons-problem').textContent = problem ?? '';
  $('lesson-list').replaceChildren(...lessons.map((lesson) => {
    const button = element('button', '', element('span', '', lesson.title), element('small', '', `${lesson.time}, темп ${lesson.tempo}, тактов ${lesson.bars}`));
    button.type = 'button';
    button.onclick = () => link.send('open', { id: lesson.id });
    return element('li', '', button);
  }));
  $('broken').hidden = broken.length === 0;
  $('broken-list').replaceChildren(...broken.map((file) => element('li', '', `${file.file}: ${file.reason}`)));
}

const isActive = () => ['counting', 'playing', 'paused'].includes(state?.stage);
const isMoving = () => ['counting', 'playing'].includes(state?.stage);

const isWholeLoop = () => state.loops && state.fromTick === 0 && state.toTick === score.bars.length * score.barTicks;

function showState() {
  const { outcome, stage } = state;
  $('stage').textContent = state.stageText;
  $('percent').textContent = state.percent === null ? '' : `${Math.round(state.percent)}%`;
  $('tempo-value').textContent = state.nextTempo === null ? state.tempo : `${state.tempo} → ${state.nextTempo}`;
  $('note').textContent = outcome ? '' : state.note?.text ?? '';
  $('note').className = state.note?.tone ?? '';
  $('back').disabled = isActive();

  $('main').textContent = { counting: 'Пауза', playing: 'Пауза', paused: 'Продолжить', finished: 'Ещё раз' }[stage] ?? 'Играть';
  $('stop').hidden = !isActive();
  $('whole').hidden = isActive() || !state.loops || isWholeLoop();
  $('loop').hidden = isActive() || outcome !== null;
  $('loop').setAttribute('aria-pressed', isWholeLoop());
  $('notes').hidden = !outcome;
  $('repeat').hidden = !outcome?.worstBar;
  $('repeat').textContent = `Повторить такт ${outcome?.worstBar}`;

  $('hint').hidden = isHintClosed || Awake.isPossible || stage !== 'ready';
  $('hint-text').textContent = Awake.advice;
  awake.want(isMoving());

  const isShown = isMenuOpen || outcome !== null;
  $('controls').hidden = !isShown;
  $('menu').hidden = outcome !== null;
  $('menu').textContent = isShown ? '▾' : '▴';
  $('menu').ariaLabel = isShown ? 'Скрыть меню' : 'Показать меню';
  $('menu').setAttribute('aria-expanded', isShown);

  $('outcome').hidden = !outcome;
  if (outcome) {
    showOutcome(outcome);
  }
  drawScore();
}

function showOutcome(outcome) {
  $('success').textContent = outcome.success === null ? '' : `${Math.round(outcome.success)}%`;
  $('outcome-lines').replaceChildren(...outcome.lines.map((line) => element('p', '', line)));
  $('history-problem').hidden = !outcome.historyProblem;
  $('history-problem').textContent = `Не сохранено: ${outcome.historyProblem}`;
  $('outcome-bars').replaceChildren(...outcome.bars.map((bar) => place('li', `Такт ${bar.bar}`, bar, bar.bar === outcome.worstBar)));
  $('outcome-drums').replaceChildren(...outcome.drums.map((drum) => place('li', drum.name, drum, false)));
}

function place(tag, name, { percent, mistakes }, isWorst) {
  const meter = element('meter', '');
  Object.assign(meter, { min: 0, max: 100, low: 60, high: 85, optimum: 100, value: percent });
  const line = element(tag, `place${isWorst ? ' worst' : ''}`, element('span', '', name), meter, element('span', '', `${Math.round(percent)}%`));
  line.title = mistakes ? `Ошибок: ${mistakes}` : 'Без ошибок';
  return line;
}

/** Ноты строятся заново, только если изменились такты или размер экрана. */
function drawScore() {
  const box = $('score');
  const next = [score.id, state.fromTick, state.toTick, state.repeats, box.clientWidth, box.clientHeight].join();
  if (next !== drawn) {
    drawn = next;
    view.draw(score, state.fromTick, state.toTick, state.repeats);
  }
  view.mark(state.results, state.extras);
}

new ResizeObserver(() => {
  if (score && state) {
    drawScore();
  }
}).observe($('score'));

// Ползунок

function frame() {
  const now = performance.now();
  const isLost = isOffline || cursor.isLost(now);
  $('offline').hidden = !isLost;

  const tick = score && state ? cursor.at(now) : null;
  const left = tick === null || !isMoving() ? 0 : Math.ceil(((cursor.position.startTick - tick) * score.unit) / TICKS_PER_WHOLE);
  $('count').hidden = left <= 0;
  if (left > 0 && $('count').textContent !== `${left}`) {
    $('count').textContent = left;
  }
  if (tick !== null) {
    view.moveTo(Math.max(tick, cursor.position.startTick, state.fromTick));
  }
  requestAnimationFrame(frame);
}

// Команды

function openMenu(isOpen) {
  if (state && !state.outcome && isOpen !== isMenuOpen) {
    isMenuOpen = isOpen;
    showState();
  }
}

function press(id) {
  const button = $(id);
  if (!button.hidden && !button.disabled) {
    button.click();
  }
}

/** Несколько быстрых касаний складываются, не дожидаясь ответа программы. */
function changeTempo(by) {
  if (state) {
    wanted = Math.min(state.maxTempo, Math.max(state.minTempo, (wanted ?? state.nextTempo ?? state.tempo) + by));
    link.send('tempo', { tempo: wanted });
    clearTimeout(forgetWanted);
    forgetWanted = setTimeout(() => {
      wanted = null;
    }, 1000);
  }
}

$('back').onclick = () => link.send('close');
$('stop').onclick = () => link.send('stop');
$('whole').onclick = () => link.send('whole');
$('loop').onclick = () => link.send('loop', { on: !isWholeLoop() });
$('repeat').onclick = () => link.send('repeatWorst');
$('notes').onclick = () => link.send('closeOutcome');
$('main').onclick = () => link.send({ counting: 'pause', playing: 'pause', paused: 'resume' }[state?.stage] ?? 'start');
$('menu').onclick = () => openMenu(!isMenuOpen);
onSwipe($('practice'), (direction) => openMenu(direction === 'up'));
$('hint-close').onclick = () => {
  isHintClosed = true;
  showState();
};
for (const button of document.querySelectorAll('[data-tempo]')) {
  button.onclick = () => changeTempo(Number(button.dataset.tempo));
}

addEventListener('keydown', (event) => {
  if ($('practice').hidden || event.ctrlKey || event.metaKey || event.altKey) {
    return;
  }
  const action = {
    Space: () => event.repeat || press('main'),
    ArrowLeft: () => changeTempo(-1),
    ArrowRight: () => changeTempo(1),
    Escape: () => event.repeat || press(isActive() ? 'stop' : state?.outcome ? 'notes' : 'back'),
  }[event.code];
  if (action) {
    event.preventDefault();
    action();
  }
});
// Иначе пробел сработал бы второй раз на кнопке, которой касались последней.
addEventListener('keyup', (event) => {
  if (event.code === 'Space' && !$('practice').hidden) {
    event.preventDefault();
  }
});

link.open();
requestAnimationFrame(frame);
