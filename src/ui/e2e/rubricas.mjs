/*
 * Ponta a ponta das rubricas: o MASTER cadastra uma hora extra, vê a recusa de um ciclo e simula o
 * holerite.
 *
 * Requisitos em `harness.mjs`.
 */
import assert from 'node:assert/strict';
import { join } from 'node:path';
import { chromium, withApp } from './harness.mjs';

await withApp(5189, run);

async function run({ url, setupCode, shots }) {
  const browser = await chromium.launch();
  const context = await browser.newContext({ viewport: { width: 1280, height: 800 }, locale: 'pt-BR' });
  const page = await context.newPage();
  const problems = [];
  page.on('pageerror', (error) => problems.push(error.message));
  page.on('dialog', (dialog) => dialog.accept());
  await page.goto(url);
  const field = (target, label) => target.getByLabel(label, { exact: true });
  const button = (target, name) => target.getByRole('button', { name, exact: true });
  const password = 'senha-do-escritorio-1';

  await field(page, 'Código de primeiro acesso').fill(setupCode);
  await field(page, 'Seu nome').fill('Maria Souza');
  await field(page, 'Usuário').fill('maria');
  await field(page, 'Senha').fill(password);
  await field(page, 'Repita a senha').fill(password);
  await button(page, 'Criar usuário').click();
  await page.getByLabel('Guardei o código em local seguro.').check();
  await button(page, 'Continuar para a entrada').click();
  await field(page, 'Usuário').fill('maria');
  await field(page, 'Senha').fill(password);
  await button(page, 'Entrar').click();

  await button(page, 'Rubricas').click();
  await page.getByText('0 rubricas').waitFor();
  const dialog = page.getByRole('dialog');
  const create = async (code, name, formula, { type = 'Provento', input = 'Horas', factor = '1' } = {}) => {
    await button(page, 'Nova rubrica').click();
    await field(dialog, 'Código').fill(code);
    await field(dialog, 'Nome').fill(name);
    await field(dialog, 'Vale a partir de').fill('01/2026');
    await field(dialog, 'Tipo').selectOption({ label: type });
    await field(dialog, 'O que se digita').selectOption({ label: input });
    await field(dialog, 'Classificação').selectOption({ label: 'Hora extra' });
    await field(dialog, 'Fórmula').fill(formula);
    await field(dialog, 'Fator').fill(factor);
    for (const tax of ['INSS', 'IRRF', 'FGTS']) await dialog.getByLabel(tax, { exact: true }).check();
    await button(dialog, 'Salvar').click();
  };

  await create('50', 'Hora extra 50%', 'sh*fator*ref', { factor: '1,5' });
  await page.getByRole('cell', { name: 'SH*FATOR*REF' }).waitFor();
  await create('60', 'Circular', 'TP*0,1', { input: 'Nada (automática)' });
  await dialog.getByRole('alert').filter({ hasText: 'Caminho do ciclo' }).waitFor();
  await page.screenshot({ path: join(shots, '30-rubrica-ciclo.png') });
  await button(dialog, 'Cancelar').click();
  await page.screenshot({ path: join(shots, '31-rubricas.png') });

  await button(page, 'Simular').click();
  await field(dialog, 'Competência').fill('03/2026');
  await field(dialog, 'Salário').fill('2.200,00');
  await dialog.getByRole('combobox').selectOption('50');
  await button(dialog, 'Incluir').click();
  await field(dialog, 'Horas').fill('10');
  await button(dialog, 'Calcular').click();
  await dialog.getByRole('row', { name: /Hora extra 50%.*150,00/ }).waitFor();
  await dialog.getByText('Como foi calculado').click();
  await button(dialog, 'Calcular').scrollIntoViewIfNeeded();
  await page.screenshot({ path: join(shots, '32-simulacao.png') });

  assert.deepEqual(problems, []);
  await browser.close();
}
