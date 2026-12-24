/*
 * Confecção da folha, contra a API real: abrir a folha → calcular → conferir pelo teclado → editar o
 * movimento (a conferência cai) → mudança no cadastro (desatualizada) → recalcular → filtros e memória.
 * Todos os nomes, CPFs e valores são fictícios. Requisitos em `harness.mjs`.
 */
import assert from 'node:assert/strict';
import { join } from 'node:path';
import { chromium, withApp } from './harness.mjs';

const password = 'senha-do-escritorio-1';
const people = [
  ['Ana Beatriz Nogueira', 'Atendente', 1980.5],
  ['Bruno Cardoso', 'Padeiro', 2645.0],
  ['Camila Duarte', 'Confeiteira', 3120.75],
  ['Diego Esteves', 'Auxiliar de produção', 1750.0],
  ['Elaine Freitas', 'Gerente', 7890.4],
  ['Fábio Guimarães', 'Motorista', 2410.0],
  ['Gabriela Horta', 'Caixa', 1895.3],
  ['Heitor Iglesias', 'Forneiro', 2980.0],
  ['Isadora Junqueira', 'Balconista', 1850.0],
  ['João Kléber Lacerda', 'Supervisor', 5340.0],
  ['Larissa Monteiro', 'Auxiliar de limpeza', 1700.0],
  ['Marcos Nunes', 'Entregador', 2100.0],
];

/** CPF fictício com os dígitos verificadores certos. */
function cpf(seed) {
  const digits = String(100000000 + seed * 7654321).slice(0, 9).split('').map(Number);
  for (const length of [9, 10]) {
    const sum = digits.reduce((total, digit, index) => total + digit * (length + 1 - index), 0);
    digits.push(((sum * 10) % 11) % 10);
  }

  return digits.join('');
}

await withApp(5178, async ({ url, setupCode, shots }) => {
  const browser = await chromium.launch();
  try {
    await run(browser, url, setupCode, shots);
  } finally {
    await browser.close();
  }
});

async function run(browser, url, setupCode, shots) {
  const context = await browser.newContext({ deviceScaleFactor: 2, viewport: { width: 1366, height: 900 }, locale: 'pt-BR' });
  const page = await context.newPage();
  const problems = [];
  page.on('pageerror', (error) => problems.push(error.message));
  page.on('console', (message) => {
    if (message.type() === 'error' && !message.text().startsWith('Failed to load resource')) {
      problems.push(message.text());
    }
  });
  const shot = async (name) => {
    await page.mouse.move(0, 0);
    await page.screenshot({ path: join(shots, `${name}.png`) });
  };
  const field = (label) => page.getByLabel(label, { exact: true });

  await page.goto(url);
  await field('Código de primeiro acesso').fill(setupCode);
  await field('Seu nome').fill('Maria Souza');
  await field('Usuário').fill('maria');
  await field('Senha').fill(password);
  await field('Repita a senha').fill(password);
  await page.getByRole('button', { name: 'Criar usuário' }).click();
  await page.getByLabel('Guardei o código em local seguro.').check();
  await page.getByRole('button', { name: 'Continuar para a entrada' }).click();

  // O volume de dados entra pela API; a tela é o que está sob teste.
  const api = await apiClient(url);
  const company = await api('POST', '/companies', { legalName: 'Padaria Exemplo Ltda', cnpj: '11.222.333/0001-81' });
  const ids = {};
  for (const [index, [name, jobTitle, baseSalary]] of people.entries()) {
    ids[name] = (await api('POST', '/employees', {
      companyId: company.id, name, jobTitle, baseSalary, cpf: cpf(index + 1),
      // Marcos entrou no meio do mês: sem o salário do mês a linha fica impedida.
      admissionDate: name === 'Marcos Nunes' ? '2026-12-14' : '2025-02-01',
    })).id;
  }

  await field('Senha').fill(password);
  await field('Senha').press('Enter');
  const companyRow = page.getByRole('row', { name: /Padaria Exemplo/ });
  await companyRow.focus();
  await page.keyboard.press('f');
  await page.getByText('Nenhuma folha aberta para esta empresa.').waitFor();
  await field('Competência').fill('12/2026');
  await field('Mês de pagamento').fill('12/2026');
  await field('Mês de pagamento').press('Enter');
  await page.getByRole('tab', { name: 'Folha — Padaria Exemplo Ltda — 12/2026' }).waitFor();

  const sheet = page.getByRole('tabpanel', { name: /Folha — Padaria/ });
  const line = (name) => sheet.locator(`tr[data-line="${ids[name]}"]`);
  const progress = (checked, lines = 12) => sheet.getByText(`${checked} de ${lines} conferidos`).waitFor();
  const situation = (name, value) => sheet.locator(`tr[data-line="${ids[name]}"][data-situation="${value}"]`).waitFor();
  await progress(0);
  assert(await sheet.getByText('tabelas ainda não conferidas').isVisible(), 'o aviso aparece');
  await situation('Marcos Nunes', 'blocked');
  await shot('01-folha-nao-calculada');

  await sheet.getByRole('button', { name: 'Calcular a folha' }).click();
  await sheet.getByText('Cálculo concluído: 11 calculadas, 0 sem mudança, 1 impedidas, 0 fora da folha.').waitFor();
  await situation('Ana Beatriz Nogueira', 'current');

  // Espaço confere e desce.
  await line('Ana Beatriz Nogueira').focus();
  for (const [index, name] of ['Ana Beatriz Nogueira', 'Bruno Cardoso', 'Camila Duarte'].entries()) {
    await page.keyboard.press(' ');
    await progress(index + 1);
    await situation(name, 'checked');
  }

  assert(await line('Diego Esteves').evaluate((row) => row === document.activeElement), 'o foco desceu');
  const colors = await line('Bruno Cardoso').evaluate((row) => [getComputedStyle(row).backgroundColor, getComputedStyle(row).color]);
  assert.deepEqual(colors, ['rgb(221, 241, 223)', 'rgb(20, 83, 45)']);
  assert(await line('Bruno Cardoso').getByRole('img', { name: 'Conferida' }).isVisible());
  assert.equal(await sheet.getByRole('columnheader', { name: /Conferid/ }).count(), 0, 'sem coluna de conferência');

  // Nome do ícone no foco.
  await page.keyboard.press('Tab');
  await page.locator('.tip', { hasText: 'Calculada, a conferir' }).waitFor();
  await page.keyboard.press('Escape');

  // Editar um conferido: sem escolher as incidências, não grava.
  await line('Bruno Cardoso').focus();
  await page.keyboard.press('Enter');
  const window_ = page.getByRole('dialog', { name: /Movimento — Bruno Cardoso — 12\/2026/ });
  await window_.waitFor();
  await field('Dependentes').fill('2');
  await window_.getByRole('button', { name: 'Novo lançamento' }).click();
  await field('Descrição do lançamento 1').fill('Hora extra');
  await field('Tipo do lançamento 1').selectOption('earning');
  await field('Valor (R$) do lançamento 1').fill('312,40');
  await window_.getByRole('button', { name: 'Salvar e calcular' }).click();
  await window_.getByText('responda se incide no INSS, no IRRF e no FGTS').waitFor();
  for (const tax of ['INSS', 'IRRF', 'FGTS']) {
    await field(`Incide no ${tax} do lançamento 1`).selectOption('yes');
  }

  await window_.getByRole('button', { name: 'Novo lançamento' }).click();
  await field('Descrição do lançamento 2').fill('Vale-transporte');
  await field('Tipo do lançamento 2').selectOption('deduction');
  await field('Valor (R$) do lançamento 2').fill('158,70');
  for (const tax of ['INSS', 'IRRF', 'FGTS']) {
    await field(`Incide no ${tax} do lançamento 2`).selectOption('no');
  }

  await shot('02-movimento');
  await window_.getByRole('button', { name: 'Salvar e calcular' }).click();
  await window_.waitFor({ state: 'detached' });
  await sheet.getByText('Cálculo concluído: 1 calculadas, 0 sem mudança, 0 impedidas, 0 fora da folha.').waitFor();
  await situation('Bruno Cardoso', 'current');
  await progress(2);
  assert(await line('Bruno Cardoso').evaluate((row) => row === document.activeElement), 'o foco volta à linha');
  assert(await line('Bruno Cardoso').getByText('2.957,40').isVisible(), 'proventos recalculados');
  await page.keyboard.press(' ');
  await progress(3);

  // Fora da folha, com motivo.
  await line('Larissa Monteiro').focus();
  await page.keyboard.press('Enter');
  // Dependentes que ninguém informou abrem vazios.
  await field('Dependentes').fill('0');
  await page.getByRole('checkbox', { name: 'Fora da folha nesta competência' }).check();
  await field('Motivo').fill('Desligada em novembro');
  await page.getByRole('button', { name: 'Salvar e calcular' }).click();
  await situation('Larissa Monteiro', 'offPayroll');
  await progress(3, 11);

  // Mudança no cadastro derruba a conferência: desatualizada, até recalcular só a linha.
  await api('POST', `/employees/${ids['Ana Beatriz Nogueira']}/salary-changes`, {
    effectiveFrom: '12/2026', baseSalary: 2080.5, jobTitle: 'Atendente', reason: 'Dissídio',
    version: (await api('GET', `/employees/${ids['Ana Beatriz Nogueira']}/salary-history`)).version,
  });
  await sheet.getByRole('button', { name: 'Atualizar' }).click();
  await situation('Ana Beatriz Nogueira', 'outdated');
  await progress(2, 11);
  await line('Ana Beatriz Nogueira').focus();
  await page.keyboard.press(' ');
  await sheet.getByText('só dá para conferir uma linha calculada e atualizada').waitFor();
  assert(await line('Ana Beatriz Nogueira').evaluate((row) => row === document.activeElement), 'não desce sem conferir');
  await shot('03-folha-conferencia-desatualizada-impedida');

  await sheet.getByRole('button', { name: 'Desatualizadas (1)' }).click();
  assert.equal(await sheet.locator('tbody tr[data-line]').count(), 1);
  await sheet.getByRole('button', { name: 'Impedidas (1)' }).click();
  await line('Marcos Nunes').waitFor();
  assert.equal(await sheet.locator('tbody tr[data-line]').count(), 1);
  await sheet.getByRole('button', { name: 'Com alerta' }).click();
  await line('Marcos Nunes').waitFor();
  await shot('04-filtro-com-alerta');
  await sheet.getByRole('button', { name: 'Todas as linhas' }).click();

  await line('Ana Beatriz Nogueira').focus();
  await page.keyboard.press('c');
  await situation('Ana Beatriz Nogueira', 'current');
  await page.keyboard.press(' ');
  await progress(3, 11);

  // Desfazer pelo botão da linha.
  await line('Camila Duarte').getByRole('button', { name: 'Desfazer a conferência' }).click();
  await progress(2, 11);

  // Admitido no meio do mês: informa o salário do mês e calcula.
  await line('Marcos Nunes').focus();
  await page.keyboard.press('Enter');
  await field('Dependentes').fill('0');
  await field('Salário do mês (R$)').fill('1.190,00');
  await field('Justificativa do salário do mês').fill('17 dias de dezembro');
  await page.getByRole('button', { name: 'Salvar e calcular' }).click();
  await situation('Marcos Nunes', 'current');

  // Num filtro, a linha conferida sai da lista e o foco segue para a próxima.
  await sheet.getByRole('button', { name: 'A conferir (9)' }).click();
  await line('Camila Duarte').focus();
  await page.keyboard.press(' ');
  await line('Camila Duarte').waitFor({ state: 'detached' });
  await progress(3, 11);
  assert(await line('Diego Esteves').evaluate((row) => row === document.activeElement), 'o foco segue no filtro');
  await sheet.getByRole('button', { name: 'Todas as linhas' }).click();
  await line('Camila Duarte').waitFor();

  // Memória: painel lateral que acompanha a linha em foco.
  await line('Bruno Cardoso').focus();
  await page.keyboard.press('m');
  const memory = sheet.getByRole('complementary', { name: 'Memória de cálculo' });
  await memory.getByText('Hora extra').waitFor();
  await shot('05-memoria-de-calculo');
  await page.keyboard.press('ArrowDown');
  await memory.getByRole('heading', { name: 'Camila Duarte' }).waitFor();
  await page.keyboard.press('Escape');
  await memory.waitFor({ state: 'detached' });
  assert(await line('Camila Duarte').evaluate((row) => row === document.activeElement), 'o painel não rouba o foco');

  await sheet.getByRole('button', { name: 'Calcular a folha' }).click();
  await sheet.getByText('Cálculo concluído: 0 calculadas, 11 sem mudança, 0 impedidas, 1 fora da folha.').waitFor();
  await progress(3, 11);
  await shot('06-folha-calculada');

  // Cadastro: vigência ao mudar o salário e histórico.
  await page.getByRole('tab', { name: 'Empresas' }).click();
  await companyRow.focus();
  await page.keyboard.press('Enter');
  const person = page.getByRole('row', { name: /Bruno Cardoso/ });
  await person.focus();
  await page.keyboard.press('F2');
  assert.equal(await field('Vale a partir de').count(), 0);
  await field('Salário base (R$)').fill('2.800,00');
  await shot('07-salario-vale-a-partir-de');
  await field('Vale a partir de').fill('12/2026');
  await field('Salário base (R$)').press('Enter');
  await page.getByRole('cell', { name: '2.800,00' }).waitFor();
  await person.focus();
  await page.keyboard.press('s');
  const history = page.getByRole('dialog', { name: 'Histórico salarial — Bruno Cardoso' });
  await history.getByRole('cell', { name: '12/2026' }).waitFor();
  assert(await history.getByRole('cell', { name: '2.645,00' }).isVisible());
  await shot('08-historico-salarial');
  await page.keyboard.press('Escape');

  // De volta à folha, a mudança aparece.
  await page.getByRole('tab', { name: /Folha — Padaria/ }).click();
  await situation('Bruno Cardoso', 'outdated');
  await progress(2, 11);
  assert.deepEqual(problems, []);
}

/** Chamadas diretas à API, como o usuário recém-criado. */
async function apiClient(url) {
  let token;
  const call = async (method, path, body) => {
    const response = await fetch(`${url}${path}`, {
      method,
      headers: {
        'X-SudoSys-Csrf': '1',
        ...(body && { 'Content-Type': 'application/json' }),
        ...(token && { Authorization: `Bearer ${token}` }),
      },
      body: body && JSON.stringify(body),
    });
    const text = await response.text();
    assert(response.ok, `${method} ${path}: ${response.status} ${text}`);
    return text ? JSON.parse(text) : undefined;
  };
  token = (await call('POST', '/auth/login', { userName: 'maria', password })).accessToken;
  return call;
}
