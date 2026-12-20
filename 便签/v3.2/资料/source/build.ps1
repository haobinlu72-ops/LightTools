$ErrorActionPreference = 'Stop'
$root = (Resolve-Path "$PSScriptRoot/../..").Path
$ref = "$env:WINDIR/Microsoft.NET/Framework64/v4.0.30319"
$sdk = (dotnet --list-sdks | Select-Object -Last 1)
if ($sdk -notmatch '^([^ ]+) \[(.+)\]') { throw 'Install the .NET SDK first.' }
$csc = "$($Matches[2])/$($Matches[1])/Roslyn/bincore/csc.dll"
Push-Location $PSScriptRoot
try {
    npm.cmd ci --no-audit --no-fund
    if ($LASTEXITCODE) { throw 'npm ci failed' }
    .\node_modules\.bin\esbuild.cmd app.js --bundle --minify "--outfile=$root/ui/app.js"
    if ($LASTEXITCODE) { throw 'esbuild failed' }
    dotnet $csc -nologo -target:winexe -platform:x64 "-out:$root/SuiNote.exe" -optimize+ "-r:$ref/mscorlib.dll,$ref/System.dll,$ref/System.Core.dll,$ref/System.Drawing.dll,$ref/System.Windows.Forms.dll,$ref/System.Web.Extensions.dll,$root/Microsoft.Web.WebView2.Core.dll,$root/Microsoft.Web.WebView2.WinForms.dll" Main.cs Store.cs
    if ($LASTEXITCODE) { throw 'C# build failed' }
} finally {
    Pop-Location
}
