/*
 * Confecção da folha, contra a API real: abrir a folha → calcular → conferir pelo teclado → editar o
 * movimento (a conferência cai) → mudança no cadastro (desatualizada) → recalcular → filtros e memória → comparação com o mês anterior.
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

  await window_.getByText('“Incide: Sim” reduz a base').waitFor();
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
  await sheet.getByRole('rowheader', { name: 'Totais da folha (9 calculadas, 1 desatualizada)' }).waitFor();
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

  // Holerites e resumo a partir do resultado gravado.
  await page.evaluate(() => {
    window.__printed = 0;
    window.print = () => window.__printed++;
  });
  const asked = [];
  page.on('dialog', (dialog) => {
    asked.push(dialog.message());
    void dialog.accept();
  });
  const view = sheet.locator('.payroll-print');
  // Gerar o PDF dispara `afterprint`: cada medida precisa vir depois de um "Imprimir".
  const pages = async (path) => {
    const pdf = await page.pdf({ path, format: 'A4', margin: { top: '12mm', bottom: '12mm', left: '12mm', right: '12mm' } });
    return pdf.toString('latin1').match(/\/Type\s*\/Page\b/g).length;
  };

  await line('Bruno Cardoso').focus();
  await page.keyboard.press('h');
  await view.getByText('1 holerite para imprimir').waitFor();
  assert(await view.getByRole('cell', { name: 'Hora extra' }).isVisible(), 'lançamento avulso');
  assert(await view.getByText('Vale-transporte').isVisible());
  // 2.645,00 de salário + 312,40 de hora extra.
  await view.getByText('FGTS (8% sobre 2.957,40').waitFor();
  assert(await view.getByText('arredondamento (2 casas) ainda não validado').isVisible(), 'aviso de não validado');
  assert.equal(await view.locator('.memory').count(), 0);
  await shot('09-holerite-da-linha');
  await view.getByLabel('Incluir a memória de cálculo').check();
  await view.getByText('Faixa do INSS').first().waitFor();
  await view.getByRole('button', { name: 'Voltar à folha' }).click();
  assert(await line('Bruno Cardoso').evaluate((row) => row === document.activeElement), 'o foco volta à linha');
  assert(await line('Larissa Monteiro').getByRole('button', { name: 'Holerite' }).isDisabled(), 'fora da folha');

  await sheet.getByRole('button', { name: 'Holerites da folha' }).click();
  await view.getByText('11 holerites para imprimir').waitFor();
  assert.equal(await view.locator('.payslip').count(), 11);
  // Imprimir pelo menu do navegador, sem reler a folha, não leva valores ao papel.
  await page.emulateMedia({ media: 'print' });
  assert(await view.locator('.payslip').first().isHidden(), 'sem reler não sai holerite');
  assert(await view.getByText('Nada foi impresso').isVisible());
  await page.emulateMedia({ media: 'screen' });
  await page.keyboard.press('Control+p');
  await page.waitForFunction(() => window.__printed === 1);
  await page.emulateMedia({ media: 'print' });
  assert.equal(await pages(), 11, 'um holerite por página');
  await page.emulateMedia({ media: 'screen' });
  assert.deepEqual(asked, [], 'fora da folha não pede confirmação');

  // O cadastro muda com a tela aberta: imprimir relê, avisa e não imprime o que ficou velho.
  await api('POST', `/employees/${ids['Diego Esteves']}/salary-changes`, {
    effectiveFrom: '12/2026', baseSalary: 1800, jobTitle: 'Auxiliar de produção', reason: 'Reajuste',
    version: (await api('GET', `/employees/${ids['Diego Esteves']}/salary-history`)).version,
  });
  await view.getByRole('button', { name: 'Imprimir' }).click();
  await view.getByText('A folha mudou desde que esta tela foi aberta.').waitFor();
  await view.getByText('10 holerites para imprimir').waitFor();
  assert.equal(await page.evaluate(() => window.__printed), 1);
  assert(await view.locator('.payslip.stale').getByText('NÃO IMPRIMIR').isVisible());
  await view.getByText('Diego Esteves: Desatualizado').waitFor();
  await shot('10-holerites-com-desatualizado');
  await view.getByRole('button', { name: 'Imprimir' }).click();
  await page.waitForFunction(() => window.__printed === 2);
  assert.equal(asked.length, 1);
  assert(asked[0].includes('Diego Esteves'), 'avisa antes de imprimir');
  await page.emulateMedia({ media: 'print' });
  assert(await view.locator('.payslip.stale').isHidden(), 'o desatualizado não vai para o papel');
  await shot('12-holerite-impressao');
  assert.equal(await pages(join(shots, '11-holerites.pdf')), 10);
  await page.emulateMedia({ media: 'screen' });
  await view.getByRole('button', { name: 'Voltar à folha' }).click();

  await sheet.getByRole('button', { name: 'Resumo da folha' }).click();
  await view.getByText('Resumo parcial: 1 linha está sem valores.').waitFor();
  await view.getByRole('rowheader', { name: 'Totais (10 empregados)' }).waitFor();
  await shot('13-resumo-da-folha');
  await view.getByRole('button', { name: 'Imprimir' }).click();
  await page.waitForFunction(() => window.__printed === 3);
  await page.emulateMedia({ media: 'print' });
  assert(await view.locator('.toolbar').isHidden(), 'no papel, só o resumo');
  assert.equal(await pages(join(shots, '14-resumo-da-folha.pdf')), 1);
  await page.emulateMedia({ media: 'screen' });
  await view.getByRole('button', { name: 'Voltar à folha' }).click();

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
  const history = page.getByRole('dialog', { name: 'Histórico na empresa — Bruno Cardoso' });
  await history.getByRole('cell', { name: '12/2026' }).waitFor();
  assert(await history.getByRole('cell', { name: /2\.645,00/ }).isVisible());

  // Férias e afastamento entram no mesmo histórico.
  await history.getByRole('button', { name: 'Registrar férias' }).click();
  await field('Primeiro dia').fill('2026-07-01');
  await field('Último dia').fill('2026-07-20');
  await field('Dias vendidos (abono)').fill('10');
  await shot('08-registrar-ferias');
  await field('Dias vendidos (abono)').press('Enter');
  await history.getByRole('cell', { name: /20 dias · 10 dias vendidos/ }).waitFor();
  await history.getByRole('button', { name: 'Registrar afastamento' }).click();
  await field('Motivo do afastamento').selectOption('03');
  await field('Primeiro dia').fill('2026-07-10');
  await field('Observação').press('Enter');
  await page.getByText('O período se sobrepõe a outras férias ou afastamento.').waitFor();
  await field('Primeiro dia').fill('2026-09-14');
  await field('Observação').press('Enter');
  await history.getByRole('cell', { name: 'Acidente ou doença não relacionada ao trabalho', exact: true }).waitFor();
  await shot('09-historico-na-empresa');
  await history.getByRole('button', { name: /Corrigir: Acidente/ }).click();
  await page.getByRole('button', { name: 'Cancelar lançamento' }).click();
  await field('Motivo do cancelamento').fill('Lançado no empregado errado');
  await page.getByRole('button', { name: 'Confirmar cancelamento' }).click();
  await history.getByRole('cell', { name: /\(Cancelado\)/ }).waitFor();
  await history.getByRole('button', { name: 'Fechar' }).click();

  // De volta à folha, a mudança aparece.
  await page.getByRole('tab', { name: /Folha — Padaria/ }).click();
  await situation('Bruno Cardoso', 'outdated');
  await progress(2, 11);

  // Comparação com o mês anterior: sem folha em novembro, a tela diz isso.
  await sheet.getByRole('button', { name: 'Calcular a folha' }).click();
  await situation('Bruno Cardoso', 'current');
  await line('Bruno Cardoso').focus();
  await page.keyboard.press('a');
  const comparison = sheet.locator('.comparison');
  await comparison.getByText('Não há folha de 11/2026 para esta empresa').waitFor();
  assert.equal(await comparison.getByRole('table').count(), 0);
  await shot('20-comparacao-sem-mes-anterior');
  await page.keyboard.press('Escape');
  assert(await line('Bruno Cardoso').evaluate((row) => row === document.activeElement), 'Esc volta à linha');

  const november = await api('POST', '/payroll/runs', { companyId: company.id, competence: '11/2026', paymentMonth: '11/2026' });
  await page.keyboard.press('a');
  await comparison.getByText('A folha de 11/2026 não foi calculada').waitFor();
  await page.keyboard.press('Escape');

  await api('PUT', `/payroll/runs/${november.id}/movements/${ids['Bruno Cardoso']}`, {
    dependents: 2, offPayroll: false,
    entries: [{ description: 'Hora extra', type: 'earning', amount: 120, inss: true, irrf: true, fgts: true }],
  });
  await api('POST', `/payroll/runs/${november.id}/calculate`, { idempotencyKey: 'novembro' });
  await sheet.getByRole('button', { name: 'Comparar com o mês anterior' }).click();
  await comparison.locator('.subtitle', { hasText: '12/2026 comparada com 11/2026' }).waitFor();
  const compared = (name) => comparison.getByRole('row', { name: new RegExp(name) });
  await compared('Larissa Monteiro').getByText('Saiu').waitFor();
  await compared('Marcos Nunes').getByText('Entrou').waitFor();
  await compared('Marcos Nunes').getByText('Não admitido').first().waitFor();
  await compared('Bruno Cardoso').getByText('Hora extra').waitFor();
  await compared('Ana Beatriz Nogueira').getByText('2.080,50').waitFor();
  await shot('21-comparacao');

  await comparison.getByRole('button', { name: 'Mudou ou sem comparação' }).click();
  await compared('Heitor Iglesias').waitFor({ state: 'detached' });
  await compared('Larissa Monteiro').waitFor();
  await shot('22-comparacao-quem-mudou');
  await field('Diferença mínima no líquido (%)').fill('5');
  await comparison.getByText('2 linhas sem percentual não aparecem neste filtro.').waitFor();
  await compared('Larissa Monteiro').waitFor({ state: 'detached' });
  await compared('Bruno Cardoso').waitFor();
  await shot('23-comparacao-percentual');
  await page.keyboard.press('Escape');
  await comparison.waitFor({ state: 'detached' });

  // Cópia dos lançamentos: prévia, seleção, e quem já tem movimento é pulado.
  const december = (await api('GET', `/payroll/runs?companyId=${company.id}`)).items.find((run) => run.competence === '12/2026');
  const january = await api('POST', '/payroll/runs', { companyId: company.id, competence: '01/2027', paymentMonth: '01/2027' });
  await api('PUT', `/payroll/runs/${january.id}/movements/${ids['Ana Beatriz Nogueira']}`, { dependents: 0, offPayroll: false, entries: [] });
  for (const [name, amount] of [['Ana Beatriz Nogueira', 90], ['Camila Duarte', 75.5]]) {
    const current = (await api('GET', `/payroll/runs/${december.id}`)).items.find((item) => item.employment.id === ids[name]);
    await api('PUT', `/payroll/runs/${december.id}/movements/${ids[name]}`, {
      version: current.movement.version, dependents: 0, offPayroll: false,
      entries: [{ description: 'Adicional fictício', type: 'earning', amount, inss: true, irrf: true, fgts: true }],
    });
  }

  await sheet.getByRole('button', { name: 'Escolher outra folha' }).click();
  await sheet.getByRole('row', { name: /01\/2027/ }).getByRole('button', { name: 'Abrir' }).click();
  await line('Bruno Cardoso').focus();
  // Uma falha na prévia some ao atualizar.
  await page.route('**/previous-entries', (route) => route.fulfill({ status: 500 }), { times: 1 });
  await page.keyboard.press('l');
  const copy = sheet.locator('.comparison');
  await copy.locator('.alert').waitFor();
  await copy.getByRole('button', { name: 'Atualizar' }).click();
  await copy.locator('.alert').waitFor({ state: 'detached' });
  await copy.locator('.subtitle', { hasText: 'Lançamentos da folha de 12/2026' }).waitFor();
  assert(await copy.getByRole('checkbox', { name: 'Copiar os lançamentos de Ana Beatriz Nogueira' }).isDisabled(), 'já tem movimento');
  assert(await copy.getByRole('button', { name: 'Copiar de 0 empregados' }).isDisabled(), 'nada vem marcado');
  await copy.getByRole('checkbox', { name: 'Copiar os lançamentos de Camila Duarte' }).check();
  await shot('24-copiar-lancamentos-previa');
  await copy.getByRole('button', { name: 'Copiar de 1 empregado' }).click();
  await copy.getByText('Lançamentos copiados para 1 empregado.').waitFor();
  await copy.getByRole('row', { name: /Camila Duarte/ }).getByText('Já tem movimento nesta folha').waitFor();
  await shot('25-copiar-lancamentos-feito');
  await page.keyboard.press('Escape');
  await copy.waitFor({ state: 'detached' });
  await line('Camila Duarte').focus();
  await page.keyboard.press('Enter');
  assert.equal(await field('Descrição do lançamento 1').inputValue(), 'Adicional fictício');
  await page.keyboard.press('Escape');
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
