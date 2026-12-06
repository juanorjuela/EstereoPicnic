import { Experience } from './Experience';

const app = document.querySelector<HTMLDivElement>('#app');
const loader = document.querySelector<HTMLDivElement>('#loader');
const startBtn = document.querySelector<HTMLButtonElement>('#start-btn');
const loadStatus = document.querySelector<HTMLDivElement>('#load-status');

if (!app || !loader || !startBtn || !loadStatus) {
  throw new Error('Missing required DOM nodes');
}

const experience = new Experience(app);

startBtn.disabled = true;

experience
  .load((msg) => {
    loadStatus.textContent = msg;
  })
  .then(() => {
    loadStatus.textContent = 'Lista. Tocá para empezar.';
    startBtn.disabled = false;
  })
  .catch((err) => {
    console.error(err);
    loadStatus.textContent = `Error al cargar: ${err instanceof Error ? err.message : String(err)}`;
  });

startBtn.addEventListener(
  'click',
  async () => {
    try {
      await experience.start();
      loader.classList.add('hidden');
    } catch (err) {
      console.error(err);
      loadStatus.textContent = 'No se pudo iniciar. Probá de nuevo.';
    }
  },
  { once: true },
);

// Expose for Playwright assertions
(window as unknown as { __UMD__?: Experience }).__UMD__ = experience;
