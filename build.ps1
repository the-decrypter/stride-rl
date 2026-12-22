param([string]$OutputFile = (Join-Path $PSScriptRoot 'Stride.exe'))

$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$compiler = Join-Path $framework 'csc.exe'
$references = @('PresentationCore.dll', 'PresentationFramework.dll', 'WindowsBase.dll') | ForEach-Object {
    '/reference:' + (Join-Path $framework "WPF\$_")
}
$sources = @('Physics.cs', 'Evaluation.cs', 'Desktop.cs') | ForEach-Object { Join-Path $PSScriptRoot $_ }
& $compiler /nologo /target:winexe /optimize+ /reference:System.Xaml.dll /reference:System.Web.Extensions.dll @references "/out:$OutputFile" @sources
if ($LASTEXITCODE -ne 0) { throw "Build failed with exit code $LASTEXITCODE." }
