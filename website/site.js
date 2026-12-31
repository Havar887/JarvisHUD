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
