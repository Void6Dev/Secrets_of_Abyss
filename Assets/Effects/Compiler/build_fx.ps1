# Сборка шейдера: .fx -> .fxc (fxc, fx_2_0), его tML грузит сам (FxcReader).
# Результат кладётся рядом с исходником. Пример: .\Assets\Effects\Compiler\build_fx.ps1 .\Assets\Effects\TideUnderwater.fx
param([Parameter(Mandatory)][string]$Fx)
$ErrorActionPreference = 'Stop'
$dir = Split-Path (Resolve-Path $Fx).Path -Parent; $name = [IO.Path]::GetFileNameWithoutExtension($Fx)
$Fx = (Resolve-Path $Fx).Path
$fxc = Join-Path $PSScriptRoot 'fxc.exe'
# Свои флаги fxc шейдер просит строкой «// fxc: /Op» в первых 30 строках (см. build_fx.py)
$flags = @(Get-Content $Fx -TotalCount 30 | Where-Object { $_.Trim().StartsWith('// fxc:') } | Select-Object -First 1 |
    ForEach-Object { $_.Trim().Substring(7).Split(' ', [StringSplitOptions]::RemoveEmptyEntries) })
& $fxc /nologo /T fx_2_0 @flags /Fo "$dir\$name.fxc" $Fx
if ($LASTEXITCODE -ne 0) { throw "fxc failed" }
"built $name.fxc"
