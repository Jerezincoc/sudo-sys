/*
 * Ponta a ponta contra a API publicada (com a tela) e um banco temporário:
 * primeiro acesso → entrar → empresa → empregado → holerite → sair.
 *
 * Precisa de PostgreSQL (SUDOSYS_TEST_PG, sem Database), `psql`, .NET SDK e do Playwright instalado
 * na máquina (não é dependência do projeto). SCREENSHOT_DIR escolhe onde gravar as capturas e
 * PAYSLIP_SCREENSHOT_DIR, as do holerite.
 */
import assert from 'node:assert/strict';
import { execFileSync, spawn } from 'node:child_process';
import { mkdirSync, mkdtempSync, rmSync } from 'node:fs';
import { createRequire } from 'node:module';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { fileURLToPath } from 'node:url';

const { chromium } = createRequire(import.meta.url)('playwright');

const root = fileURLToPath(new URL('../../../', import.meta.url));
const server = process.env.SUDOSYS_TEST_PG;
assert(server, 'Defina SUDOSYS_TEST_PG (Host, Port, Username e Password).');
const pg = Object.fromEntries(server.split(';').filter(Boolean).map((part) => part.split('=')));
const database = `sudosys_e2e_${Date.now()}`;
const url = 'http://localhost:5177';
const work = mkdtempSync(join(tmpdir(), 'sudosys-e2e-'));
const shots = process.env.SCREENSHOT_DIR ?? join(work, 'capturas');
const payslipShots = process.env.PAYSLIP_SCREENSHOT_DIR ?? shots;
mkdirSync(shots, { recursive: true });
mkdirSync(payslipShots, { recursive: true });

const app = join(work, 'app');
const env = {
  ...process.env,
  ConnectionStrings__SudoSys: `${server};Database=${database}`,
  SudoSys__DataDirectory: join(work, 'dados'),
  ASPNETCORE_ENVIRONMENT: 'Production',
};

let api;
let browser;
try {
  execFileSync('dotnet', ['publish', 'src/api/SudoSys.Api', '-c', 'Release', '-o', app], { cwd: root, stdio: 'inherit' });
  execFileSync('dotnet', ['SudoSys.Api.dll', 'migrate'], { cwd: app, env, stdio: 'inherit' });
  api = spawn('dotnet', ['SudoSys.Api.dll', '--urls', url], { cwd: app, env, stdio: ['ignore', 'pipe', 'inherit'] });
  const setupCode = await readSetupCode(api);
  await waitForHealth();
  await run(setupCode);
  console.log(`OK. Capturas em ${shots}`);
} finally {
  await browser?.close();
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

async function run(setupCode) {
  browser = await chromium.launch();
  const context = await browser.newContext({ deviceScaleFactor: 2, viewport: { width: 1280, height: 720 }, locale: 'pt-BR' });
  const page = await context.newPage();
  const problems = [];
  const refreshes = [];
  context.on('response', (response) => {
    if (response.url().endsWith('/auth/refresh')) refreshes.push(response.status());
  });
  page.on('pageerror', (error) => problems.push(error.message));
  page.on('console', (message) => {
    // Recusas esperadas da API (401 antes de entrar, 409) aparecem como erro de rede; o resto é falha.
    if (message.type() === 'error' && !message.text().startsWith('Failed to load resource')) {
      problems.push(message.text());
    }
  });
  const shot = (name) => page.screenshot({ path: join(shots, `${name}.png`) });
  const field = (label) => page.getByLabel(label, { exact: true });
  const password = 'senha-do-escritorio-1';

  await page.goto(url);
  await field('Código de primeiro acesso').fill('AAAA-AAAA-AAAA-AAAA-AAAA');
  await field('Seu nome').fill('Maria Souza');
  await field('Usuário').fill('maria');
  await field('Senha').fill(password);
  await field('Repita a senha').fill(password);
  await page.getByRole('button', { name: 'Criar usuário' }).click();
  await page.getByText('Código de primeiro acesso incorreto').waitFor();
  await shot('01-primeiro-acesso');
  await field('Código de primeiro acesso').fill(setupCode);
  await page.getByRole('button', { name: 'Criar usuário' }).click();

  const carryOn = page.getByRole('button', { name: 'Continuar para a entrada' });
  await carryOn.waitFor();
  assert(await carryOn.isDisabled(), 'continuar só depois de confirmar o código');
  await shot('02-codigo-de-recuperacao');
  await page.getByLabel('Guardei o código em local seguro.').check();
  await carryOn.click();

  await field('Senha').fill('senha-errada-000');
  await page.getByRole('button', { name: 'Entrar', exact: true }).click();
  await page.getByText('Usuário ou senha inválidos.').waitFor();
  await shot('03-entrar');
  await field('Senha').fill(password);
  await field('Senha').press('Enter');

  // Daqui em diante, pelo teclado.
  await page.getByText('Nenhuma empresa cadastrada.').waitFor();
  await page.keyboard.press('n');
  await field('Razão social').fill('Padaria Três Irmãos Ltda');
  await field('CNPJ').fill('11.222.333/0001-81');
  await shot('04-nova-empresa');
  await field('CNPJ').press('Enter');
  await page.getByRole('cell', { name: '11.222.333/0001-81' }).waitFor();
  await page.keyboard.press('n');
  await field('Razão social').fill('Oficina Boa Vista Comércio e Serviços Ltda');
  await field('CNPJ').fill('12.ABC.345/01DE-35');
  await field('CNPJ').press('Enter');
  await page.getByRole('cell', { name: '12.ABC.345/01DE-35' }).waitFor();
  await shot('05-empresas');

  const companyRow = page.getByRole('row', { name: /Padaria/ });
  await companyRow.focus();
  await page.keyboard.press('Enter');
  await page.getByText('Nenhum empregado cadastrado nesta empresa.').waitFor();
  await employee('João da Silva', '529.982.247-25', '2026-01-01', 'Padeiro', '2.345,67');
  await page.getByRole('cell', { name: '2.345,67' }).waitFor();
  await employee('Ana Lima', '111.444.777-35', '2025-03-31', 'Atendente', '1.980,5');
  await page.getByRole('cell', { name: '1.980,50' }).waitFor();
  assert(await page.getByRole('cell', { name: '01/01/2026' }).isVisible(), 'a data não pode mudar de dia');
  await shot('06-empregados');

  await page.getByRole('row', { name: /João/ }).focus();
  await page.keyboard.press('F2');
  assert.equal(await field('Salário base (R$)').inputValue(), '2.345,67');
  await field('Salário base (R$)').fill('2345.67');
  await field('Salário base (R$)').press('Enter');
  await page.getByText('Informe um valor maior que zero').waitFor();
  await shot('07-editar-empregado');
  await field('Salário base (R$)').fill('2.500,01');
  await field('Salário base (R$)').press('Enter');
  await page.getByRole('cell', { name: '2.500,01' }).waitFor();

  await payslip();
  await page.getByRole('tab', { name: /Empregados/ }).click();

  // Duas abas recarregando juntas: sem o lock, o refresh seria reusado e a sessão cairia.
  const second = await context.newPage();
  await second.goto(url);
  await second.getByRole('button', { name: 'Sair' }).waitFor();
  for (let round = 0; round < 3; round++) {
    await Promise.all([page.reload(), second.reload()]);
    await Promise.all([page, second].map((tab) => tab.getByRole('button', { name: 'Sair' }).waitFor()));
  }
  assert(refreshes.slice(1).every((status) => status === 200), `refresh recusado: ${refreshes}`);
  await second.close();

  await page.getByRole('button', { name: 'Trocar senha' }).click();
  await shot('08-trocar-senha');
  await page.getByRole('button', { name: 'Voltar' }).click();

  await page.getByRole('button', { name: 'Sair' }).click();
  await page.getByRole('heading', { name: 'Entrar' }).waitFor();
  await page.reload();
  await page.getByRole('heading', { name: 'Entrar' }).waitFor();
  assert.deepEqual(problems, []);

  async function payslip() {
    const shot = (name, options) =>
      page.screenshot({ path: join(payslipShots, `${name}.png`), fullPage: true, ...options });
    await page.getByRole('row', { name: /João/ }).focus();
    await page.keyboard.press('h');
    const tab = page.getByRole('tabpanel', { name: /Holerite — João/ });
    await tab.waitFor();
    const warning = tab.getByText('Simulação. Tabelas ainda não conferidas no texto oficial');
    assert(await warning.isVisible(), 'o aviso aparece antes de calcular');

    // A área de trabalho rola por dentro: a janela cresce para a captura pegar o demonstrativo todo.
    await page.setViewportSize({ width: 1280, height: 1500 });
    await field('Competência').fill('12/2025');
    await field('Mês de pagamento').fill('12/2025');
    await field('Mês de pagamento').press('Enter');
    await tab.getByText('A competência é anterior ao mês de admissão.').waitFor();
    await shot('01-holerite-recusado');

    await field('Competência').fill('01/2026');
    await field('Mês de pagamento').fill('01/2026');
    await field('Dependentes').fill('1');
    await field('Dependentes').press('Enter');
    await tab.getByRole('heading', { name: 'Demonstrativo de pagamento (simulação)' }).waitFor();
    // Salário 2.500,01: INSS 200,69 e IRRF zero; FGTS 200,00.
    for (const value of ['200,69', 'R$ 2.299,32', 'R$ 200,00', 'Memória de cálculo', 'Portaria Interministerial']) {
      assert(await tab.getByText(value).first().isVisible(), `faltou ${value}`);
    }
    await shot('02-holerite');

    // Avisos: tabela de ano anterior e pagamento antes da competência. Calcula mesmo assim.
    await field('Competência').fill('02/2027');
    await field('Mês de pagamento').fill('01/2027');
    await field('Mês de pagamento').press('Enter');
    await tab.getByText('Tabela de INSS de ano anterior').waitFor();
    assert(await tab.getByText('Tabela de IRRF de ano anterior').isVisible());
    assert(await tab.getByText('pode ser adiantamento').isVisible());
    await shot('03-holerite-avisos');

    await page.emulateMedia({ media: 'print' });
    assert(await warning.isVisible(), 'o aviso sai impresso');
    assert(await tab.getByText('pode ser adiantamento').isVisible(), 'os avisos saem impressos');
    assert(!(await page.getByRole('button', { name: 'Imprimir' }).isVisible()), 'botões não saem impressos');
    assert(!(await field('Competência').isVisible()), 'o formulário não sai impresso');
    await page.setViewportSize({ width: 794, height: 1123 });
    await shot('04-holerite-impressao');
    await page.pdf({ path: join(payslipShots, '05-holerite.pdf'), format: 'A4', margin: { top: '12mm', bottom: '12mm', left: '10mm', right: '10mm' } });
    await page.emulateMedia({ media: 'screen' });
    await page.setViewportSize({ width: 1280, height: 720 });

    // Salvar empregado ou empresa descarta o resultado e atualiza a aba.
    const result = tab.getByRole('heading', { name: 'Demonstrativo de pagamento (simulação)' });
    const employeesTab = page.getByRole('tab', { name: /Empregados/ });
    const payslipTab = page.getByRole('tab', { name: /Holerite/ });
    await employeesTab.click();
    await page.getByRole('row', { name: /João/ }).focus();
    await page.keyboard.press('F2');
    await field('Salário base (R$)').fill('3.000,00');
    await field('Salário base (R$)').press('Enter');
    await page.getByRole('cell', { name: '3.000,00' }).waitFor();
    await payslipTab.click();
    await result.waitFor({ state: 'detached' });

    await field('Mês de pagamento').press('Enter');
    await tab.getByText('3.000,00').first().waitFor();
    await page.getByRole('tab', { name: 'Empresas' }).click();
    await page.getByRole('row', { name: /Padaria/ }).focus();
    await page.keyboard.press('F2');
    await field('Razão social').fill('Padaria Quatro Irmãos Ltda');
    await field('Razão social').press('Enter');
    await page.getByRole('cell', { name: 'Padaria Quatro Irmãos Ltda' }).waitFor();
    await payslipTab.click();
    await result.waitFor({ state: 'detached' });
  }

  async function employee(name, cpf, date, job, salary) {
    await page.keyboard.press('n');
    await field('Nome').fill(name);
    await field('CPF').fill(cpf);
    await field('Admissão').fill(date);
    await field('Cargo').fill(job);
    await field('Salário base (R$)').fill(salary);
    await field('Salário base (R$)').press('Enter');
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

async function waitForHealth() {
  for (let attempt = 0; attempt < 100; attempt++) {
    if ((await fetch(`${url}/health`).catch(() => null))?.ok) return;
    await new Promise((resolve) => setTimeout(resolve, 200));
  }

  throw new Error('A API não respondeu.');
}
