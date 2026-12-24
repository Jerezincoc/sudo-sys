/*
 * Sobe a API publicada (com a tela) num banco temporário, para os testes de ponta a ponta.
 *
 * Precisa de PostgreSQL (SUDOSYS_TEST_PG, sem Database), `psql`, .NET SDK e do Playwright instalado
 * na máquina (não é dependência do projeto). SCREENSHOT_DIR escolhe onde gravar as capturas.
 */
import assert from 'node:assert/strict';
import { execFileSync, spawn } from 'node:child_process';
import { mkdirSync, mkdtempSync, rmSync } from 'node:fs';
import { createRequire } from 'node:module';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { fileURLToPath } from 'node:url';

export const { chromium } = createRequire(import.meta.url)('playwright');

/** `run` recebe o endereço, o código de primeiro acesso e a pasta das capturas. */
export async function withApp(port, run) {
  const root = fileURLToPath(new URL('../../../', import.meta.url));
  const server = process.env.SUDOSYS_TEST_PG;
  assert(server, 'Defina SUDOSYS_TEST_PG (Host, Port, Username e Password).');
  const pg = Object.fromEntries(server.split(';').filter(Boolean).map((part) => part.split('=')));
  const database = `sudosys_e2e_${Date.now()}`;
  const url = `http://localhost:${port}`;
  const work = mkdtempSync(join(tmpdir(), 'sudosys-e2e-'));
  const shots = process.env.SCREENSHOT_DIR ?? join(work, 'capturas');
  mkdirSync(shots, { recursive: true });

  const app = join(work, 'app');
  const env = {
    ...process.env,
    ConnectionStrings__SudoSys: `${server};Database=${database}`,
    SudoSys__DataDirectory: join(work, 'dados'),
    ASPNETCORE_ENVIRONMENT: 'Production',
  };

  let api;
  try {
    execFileSync('dotnet', ['publish', 'src/api/SudoSys.Api', '-c', 'Release', '-o', app], { cwd: root, stdio: 'inherit' });
    execFileSync('dotnet', ['SudoSys.Api.dll', 'migrate'], { cwd: app, env, stdio: 'inherit' });
    api = spawn('dotnet', ['SudoSys.Api.dll', '--urls', url], { cwd: app, env, stdio: ['ignore', 'pipe', 'inherit'] });
    const setupCode = await readSetupCode(api);
    await waitForHealth(url);
    await run({ url, setupCode, shots });
    console.log(`OK. Capturas em ${shots}`);
  } finally {
    api?.kill();
    try {
      execFileSync('psql', ['-h', pg.Host, '-p', pg.Port, '-U', pg.Username, '-d', 'postgres', '-c',
        `DROP DATABASE IF EXISTS ${database} WITH (FORCE)`], { env: { ...process.env, PGPASSWORD: pg.Password } });
    } catch (error) {
      console.error(`Não removi o banco ${database}: ${error.message}`);
    }

    if (process.env.SCREENSHOT_DIR) {
      rmSync(work, { recursive: true, force: true });
    }
  }
}

function readSetupCode(child) {
  return new Promise((resolve, reject) => {
    const timer = setTimeout(() => reject(new Error('A API não imprimiu o código de primeiro acesso.')), 30_000);
    child.stdout.on('data', (chunk) => {
      const match = /código ([A-Z0-9]{4}(?:-[A-Z0-9]{4}){4})/.exec(chunk.toString('utf8'));
      if (match) {
        clearTimeout(timer);
        resolve(match[1]);
      }
    });
    child.on('exit', (code) => reject(new Error(`A API saiu com ${code}.`)));
  });
}

async function waitForHealth(url) {
  for (let attempt = 0; attempt < 100; attempt++) {
    if ((await fetch(`${url}/health`).catch(() => null))?.ok) return;
    await new Promise((resolve) => setTimeout(resolve, 200));
  }

  throw new Error('A API não respondeu.');
}
