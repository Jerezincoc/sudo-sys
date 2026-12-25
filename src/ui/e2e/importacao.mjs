/*
 * Importação de empregados por CSV e XML do eSocial: modelo → prévia com erro → corrigir → importar.
 * Requisitos em `harness.mjs`. Dados fictícios.
 */
import { fileURLToPath } from 'node:url';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { join } from 'node:path';
import { chromium, withApp } from './harness.mjs';

await withApp(5179, run);

async function run({ url, setupCode, shots }) {
  const browser = await chromium.launch();
  const page = await browser.newPage({ viewport: { width: 1280, height: 720 }, locale: 'pt-BR' });
  const problems = [];
  page.on('pageerror', (error) => problems.push(error.message));
  const field = (label) => page.getByLabel(label, { exact: true });
  const button = (name) => page.getByRole('button', { name, exact: true });
  const password = 'senha-do-escritorio-1';

  await page.goto(url);
  await field('Código de primeiro acesso').fill(setupCode);
  await field('Seu nome').fill('Maria Souza');
  await field('Usuário').fill('maria');
  await field('Senha').fill(password);
  await field('Repita a senha').fill(password);
  await button('Criar usuário').click();
  await page.getByLabel('Guardei o código em local seguro.').check();
  await button('Continuar para a entrada').click();
  await field('Usuário').fill('maria');
  await field('Senha').fill(password);
  await field('Senha').press('Enter');

  await page.getByText('Nenhuma empresa cadastrada.').waitFor();
  await page.keyboard.press('n');
  await field('Razão social').fill('Padaria Três Irmãos Ltda');
  await field('CNPJ').fill('11.222.333/0001-81');
  await field('CNPJ').press('Enter');
  const company = page.getByRole('row', { name: /Padaria/ });
  await company.waitFor();
  await company.focus();
  await page.keyboard.press('Enter');
  await page.getByText('Nenhum empregado cadastrado nesta empresa.').waitFor();

  await button('Importar empregados').click();
  const [download] = await Promise.all([page.waitForEvent('download'), page.getByRole('link', { name: 'Baixar o modelo' }).click()]);
  const template = readFileSync(await download.path(), 'utf8');
  assert.match(template, /^\uFEFFnome;cpf;admissao;salario;cargo\r\n$/);

  // Windows-1252, como o Excel costuma salvar.
  const csv = (salary) => ({
    name: 'empregados.csv',
    mimeType: 'text/csv',
    buffer: Buffer.from(
      `${template.slice(1)}João Fictício;123.456.789-09;05/03/2026;2.345,67;Auxiliar\r\nAna Fictícia;1234567890;01/04/2026;${salary};Analista\r\n`,
      'latin1',
    ),
  });
  await field('Arquivo CSV ou XML').setInputFiles(csv('3000.50'));
  // Enquanto confere, o campo fica travado: trocar de arquivo mostraria a prévia de um com o nome de outro.
  let release;
  const held = new Promise((resolve) => (release = resolve));
  await page.route('**/employee-imports/preview', async (route) => {
    await held;
    await route.continue();
  });
  await button('Conferir arquivo').click();
  await button('Conferindo…').waitFor();
  assert(await field('Arquivo CSV ou XML').isDisabled(), 'não troca de arquivo durante a conferência');
  release();
  await page.getByText('2 linhas, 1 com erro.').waitFor();
  await page.unroute('**/employee-imports/preview');
  await page.getByText('Será gravado: 012.345.678-90').waitFor();
  await page.getByText('Salário: Valor inválido. Exemplo: 2.345,67').waitFor();
  assert(await button('Importar').isDisabled(), 'com erro não importa');
  await page.screenshot({ path: join(shots, 'importacao-previa.png') });

  await field('Arquivo CSV ou XML').setInputFiles(csv('3.000,50'));
  await button('Conferir arquivo').click();
  await page.getByText('2 linhas, nenhuma com erro.').waitFor();
  await button('Importar').click();
  await page.getByText('2 empregados importados.').waitFor();
  await page.locator('dialog').getByRole('button', { name: 'Fechar' }).last().click();
  await page.getByRole('cell', { name: 'João Fictício' }).waitFor();
  await page.getByRole('cell', { name: '012.345.678-90' }).waitFor();
  await page.screenshot({ path: join(shots, 'importacao-lista.png') });

  // Duas admissões do eSocial de uma vez.
  await button('Importar empregados').click();
  await field('Arquivo CSV ou XML').setInputFiles(
    [1, 3].map((number) =>
      fileURLToPath(new URL(`../../../samples/esocial/S-2200-admissao-matricula-${number}.xml`, import.meta.url)),
    ),
  );
  await button('Conferir arquivo').click();
  await page.getByText('2 linhas, nenhuma com erro.').waitFor();
  await page.screenshot({ path: join(shots, 'importacao-xml.png') });

  assert.deepEqual(problems, []);
  await browser.close();
}
