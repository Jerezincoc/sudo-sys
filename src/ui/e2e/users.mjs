/*
 * Ponta a ponta da tela de usuários: o MASTER cria um perfil e um usuário, que troca a senha
 * provisória, entra sem ver o que não pode e perde a sessão ao ser desativado.
 *
 * Requisitos em `harness.mjs`.
 */
import assert from 'node:assert/strict';
import { join } from 'node:path';
import { chromium, withApp } from './harness.mjs';

await withApp(5188, run);

async function run({ url, setupCode, shots }) {
  const browser = await chromium.launch();
  const problems = [];
  const open = async () => {
    const context = await browser.newContext({ viewport: { width: 1280, height: 720 }, locale: 'pt-BR' });
    const page = await context.newPage();
    page.on('pageerror', (error) => problems.push(error.message));
    page.on('dialog', (dialog) => dialog.accept());
    await page.goto(url);
    return page;
  };
  const page = await open();
  const field = (target, label) => target.getByLabel(label, { exact: true });
  const button = (target, name) => target.getByRole('button', { name, exact: true });
  const password = 'senha-do-escritorio-1';
  const signIn = async (target, userName, secret) => {
    await field(target, 'Usuário').fill(userName);
    await field(target, 'Senha').fill(secret);
    await button(target, 'Entrar').click();
  };

  await field(page, 'Código de primeiro acesso').fill(setupCode);
  await field(page, 'Seu nome').fill('Maria Souza');
  await field(page, 'Usuário').fill('maria');
  await field(page, 'Senha').fill(password);
  await field(page, 'Repita a senha').fill(password);
  await button(page, 'Criar usuário').click();
  await page.getByLabel('Guardei o código em local seguro.').check();
  await button(page, 'Continuar para a entrada').click();
  await signIn(page, 'maria', password);

  await button(page, 'Usuários').first().click();
  await page.getByText('1 usuário').waitFor();
  await button(page, 'Perfis').click();
  await button(page, 'Novo perfil').click();
  await field(page, 'Nome do perfil').fill('Consulta');
  await page.getByLabel('Ver empresas').check();
  await button(page, 'Salvar').click();
  await page.getByRole('cell', { name: 'Consulta' }).waitFor();

  await page.getByRole('group', { name: 'O que mostrar' }).getByRole('button', { name: 'Usuários' }).click();
  await button(page, 'Novo usuário').click();
  const dialog = page.getByRole('dialog');
  await field(dialog, 'Usuário').fill('joao');
  await field(dialog, 'Nome').fill('João Lima');
  await dialog.getByLabel(/^Senha provisória/).fill('senha-provisoria-1');
  await dialog.getByRole('combobox').selectOption({ label: 'Consulta' });
  await dialog.getByLabel('Todas as empresas').check();
  await button(dialog, 'Salvar').click();
  const row = page.getByRole('row', { name: /joao/ });
  await row.getByText('troca de senha pendente').waitFor();
  await page.screenshot({ path: join(shots, 'usuarios.png') });

  const other = await open();
  await signIn(other, 'joao', 'senha-provisoria-1');
  await field(other, 'Senha atual').fill('senha-provisoria-1');
  await field(other, 'Nova senha').fill('senha-escolhida-22');
  await field(other, 'Repita a nova senha').fill('senha-escolhida-22');
  await button(other, 'Trocar senha').click();
  await signIn(other, 'joao', 'senha-escolhida-22');
  await other.getByText('Nenhuma empresa cadastrada.').waitFor();
  assert.equal(await button(other, 'Usuários').count(), 0, 'sem permissão não há a tela de usuários');

  await row.getByRole('button', { name: 'Desativar' }).click();
  await row.getByText('Desativado').waitFor();
  await other.reload();
  await button(other, 'Entrar').waitFor();

  assert.deepEqual(problems, []);
  await browser.close();
}
