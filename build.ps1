param([string]$OutputFile = (Join-Path $PSScriptRoot 'Stride.exe'))

$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$source = Join-Path $PSScriptRoot 'Stride.cs'
& $compiler /nologo /target:winexe /optimize+ /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Web.Extensions.dll "/out:$OutputFile" $source
if ($LASTEXITCODE -ne 0) { throw "Build failed with exit code $LASTEXITCODE." }
