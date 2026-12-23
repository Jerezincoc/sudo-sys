# Compila a tela e a API, atualiza o banco e sobe tudo em http://localhost:5140.
# Deixe esta janela aberta: o código de primeiro acesso aparece aqui.
$ErrorActionPreference = 'Stop'

if (-not $env:ConnectionStrings__SudoSys) {
    throw 'Defina $env:ConnectionStrings__SudoSys (veja o README).'
}
foreach ($command in 'dotnet', 'pnpm') {
    if (-not (Get-Command $command -ErrorAction SilentlyContinue)) {
        throw "Instale '$command' antes de continuar."
    }
}

function Invoke-Checked {
    dotnet @args
    if ($LASTEXITCODE -ne 0) { throw "Falhou: dotnet $args" }
}

$root = Split-Path -Parent $PSScriptRoot
$app = Join-Path $root '.artifacts/app'
if (Test-Path $app) { Remove-Item -Recurse -Force $app }

Push-Location $root
try { Invoke-Checked publish src/api/SudoSys.Api -c Release -o $app }
finally { Pop-Location }

Push-Location $app
try {
    Invoke-Checked SudoSys.Api.dll migrate
    Invoke-Checked SudoSys.Api.dll
}
finally { Pop-Location }
