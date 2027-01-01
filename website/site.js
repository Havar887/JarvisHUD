const samples = [
  ['Посчитай 17% от 850', '144,5'],
  ['Поставь таймер на пять минут', 'Таймер на 5 минут запущен.'],
  ['Открой Steam', 'Открываю Steam.']
];
const wave = document.querySelector('.wave');
const bars = Array.from({length: 52}, () => wave.appendChild(document.createElement('span')));
const choices = document.querySelector('.choices');
const buttons = [...choices.querySelectorAll('button')];
function selectSample(index) {
  const [question, answer] = samples[index];
  document.querySelector('#ask').textContent = question;
  document.querySelector('#answer').textContent = answer;
  buttons.forEach((button, i) => button.setAttribute('aria-pressed', String(i === index)));
  bars.forEach((bar, i) => {
    const amplitude = Math.sin(i / 51 * Math.PI) * Math.abs(Math.sin(i * 1.43 + index) * Math.cos(i * 0.17 + index));
    bar.style.height = (5 + 78 * amplitude) + 'px';
  });
}
buttons.forEach((button, i) => button.addEventListener('click', () => selectSample(i)));
selectSample(0);
choices.hidden = false;

const copy = document.querySelector('#copy');
copy.hidden = false;
copy.addEventListener('click', async () => {
  const code = document.querySelector('#cmd');
  const status = copy.nextElementSibling;
  try {
    await navigator.clipboard.writeText(code.textContent);
    status.textContent = 'Команды скопированы.';
  } catch {
    const range = document.createRange();
    range.selectNodeContents(code);
    const selection = window.getSelection();
    selection.removeAllRanges();
    selection.addRange(range);
    status.textContent = 'Команды выделены. Скопируй их вручную.';
  }
});

const reduceMotion = matchMedia('(prefers-reduced-motion: reduce)');
const feedback = new WeakMap();
function reveal(element) {
  feedback.get(element)?.cancel();
  if (reduceMotion.matches || !element.animate) return;
  feedback.set(element, element.animate([
    { opacity: 0.35, transform: 'translateY(6px)' },
    { opacity: 1, transform: 'translateY(0)' }
  ], { duration: 240, easing: 'ease-out' }));
}
buttons.forEach(button => button.addEventListener('click', () => {
  reveal(document.querySelector('#ask').parentElement);
}));
new MutationObserver(() => reveal(copy.nextElementSibling))
  .observe(copy.nextElementSibling, { childList: true });

// Keep native keyboard controls. A second press reverses from the current height.
document.querySelectorAll('details').forEach(panel => {
  if (!panel.animate) return;
  const summary = panel.querySelector('summary');
  let animation = null;
  let target = panel.open;
  function finish() {
    animation?.cancel();
    animation = null;
    panel.open = target;
    panel.classList.remove('folding', 'closing');
  }
  summary.addEventListener('click', event => {
    if (reduceMotion.matches) return;
    event.preventDefault();
    const from = panel.getBoundingClientRect().height;
    target = animation ? !target : !panel.open;
    animation?.cancel();
    panel.classList.add('folding');
    panel.classList.toggle('closing', !target);
    panel.open = target;
    const to = panel.getBoundingClientRect().height;
    panel.open = true;
    animation = panel.animate([{ height: from + 'px' }, { height: to + 'px' }],
      { duration: 265, easing: 'cubic-bezier(.2,.75,.25,1)' });
    animation.onfinish = finish;
  });
  reduceMotion.addEventListener('change', () => { if (animation) finish(); });
});

const menu = document.querySelector('.menu');
const navigation = document.querySelector('#navigation');
const compact = matchMedia('(max-width:850px)');
function setMenu(open) {
  menu.setAttribute('aria-expanded', String(open));
  navigation.classList.toggle('expanded', open);
  navigation.inert = compact.matches && !open;
}
function layoutMenu() {
  menu.hidden = !compact.matches;
  setMenu(false);
}
layoutMenu();
compact.addEventListener('change', layoutMenu);
menu.addEventListener('click', () => setMenu(menu.getAttribute('aria-expanded') !== 'true'));
document.addEventListener('click', event => {
  if (event.target !== menu && !menu.contains(event.target)) setMenu(false);
});
document.addEventListener('keydown', event => {
  if (event.key === 'Escape' && menu.getAttribute('aria-expanded') === 'true') {
    setMenu(false);
    menu.focus();
  }
});
document.addEventListener('focusin', event => {
  if (event.target !== menu && !navigation.contains(event.target)) setMenu(false);
});
