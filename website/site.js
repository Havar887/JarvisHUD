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
  const sections = document.querySelectorAll(".section-title, .feature-grid article, .platforms article");
  const revealThreshold = 0.15;
  const revealOnScroll = new IntersectionObserver((entries, observer) => {
    for (const entry of entries) {
      if (entry.intersectionRatio >= revealThreshold) {
        entry.target.classList.add("revealed");
        observer.unobserve(entry.target);
      }
    }
  }, { threshold: revealThreshold });

  for (const section of sections) {
    revealOnScroll.observe(section);
  }

  const chat = document.querySelector(".chat-card");
  const chatPlayback = new IntersectionObserver(([entry]) => {
    if (!entry.isIntersecting) {
      chat.classList.remove("chat-playing");
    } else if (entry.intersectionRatio >= 0.5) {
      chat.classList.add("chat-playing");
    }
  }, { threshold: [0, 0.5] });
  chatPlayback.observe(chat);
}
