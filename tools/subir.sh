#!/usr/bin/env bash
# Compila a tela e a API, atualiza o banco e sobe tudo em http://localhost:5140.
# Deixe este terminal aberto: o código de primeiro acesso aparece aqui.
set -euo pipefail

: "${ConnectionStrings__SudoSys:?Defina ConnectionStrings__SudoSys (veja o README).}"
for command in dotnet pnpm; do
  command -v "$command" >/dev/null || { echo "Instale '$command' antes de continuar." >&2; exit 1; }
done

root="$(cd "$(dirname "$0")/.." && pwd)"
app="$root/.artifacts/app"
rm -rf "$app"
(cd "$root" && dotnet publish src/api/SudoSys.Api -c Release -o "$app")

cd "$app"
dotnet SudoSys.Api.dll migrate
exec dotnet SudoSys.Api.dll
