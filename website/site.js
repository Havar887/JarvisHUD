const copyButton = document.querySelector("#copy-command");
const command = document.querySelector("#install-command");
const status = document.querySelector("#copy-status");

copyButton.addEventListener("click", async () => {
  try {
    await navigator.clipboard.writeText(command.textContent.trim());
    status.textContent = "Команды скопированы.";
  } catch {
    const range = document.createRange();
    range.selectNodeContents(command);
    const selection = window.getSelection();
    selection.removeAllRanges();
    selection.addRange(range);
    status.textContent = "Команды выделены. Нажми Ctrl+C, чтобы скопировать.";
  }
});

const reducedMotion = window.matchMedia("(prefers-reduced-motion: reduce)");

if (!reducedMotion.matches && "IntersectionObserver" in window) {
  const sections = document.querySelectorAll(".section-title, .feature-grid, .linux, .upcoming article");
  const revealOnScroll = new IntersectionObserver((entries, observer) => {
    for (const entry of entries) {
      if (entry.isIntersecting) {
        entry.target.classList.remove("reveal-pending");
        observer.unobserve(entry.target);
      }
    }
  });

  for (const section of sections) {
    if (section.getBoundingClientRect().top >= window.innerHeight) {
      section.classList.add("reveal-pending");
      revealOnScroll.observe(section);
    }
  }
}
