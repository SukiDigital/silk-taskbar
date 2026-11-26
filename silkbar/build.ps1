# Builds SilkBar.exe and SilkCorner.exe with the C# compiler that ships with Windows (.NET Framework 4.x).
# The only download is Microsoft's WebView2 SDK from nuget.org (3 DLLs, signed by Microsoft).
$ErrorActionPreference = 'Stop'
$app = Split-Path -Parent $MyInvocation.MyCommand.Path
$fw = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$wm = "$env:WINDIR\System32\WinMetadata"
$facade = Get-ChildItem "$env:WINDIR\Microsoft.NET\assembly\GAC_MSIL\System.Runtime" -Recurse -Filter System.Runtime.dll | Select-Object -First 1 -ExpandProperty FullName

$v = '1.0.4370.26'
if (-not (Test-Path "$app\Microsoft.Web.WebView2.Core.dll")) {
    Write-Host "  WebView2 SDK $v (nuget.org)..."
    $tmp = Join-Path $env:TEMP "silkbar-webview2-$v"
    New-Item -ItemType Directory -Force $tmp | Out-Null
    Invoke-WebRequest -UseBasicParsing "https://api.nuget.org/v3-flatcontainer/microsoft.web.webview2/$v/microsoft.web.webview2.$v.nupkg" -OutFile "$tmp\webview2.zip"
    Expand-Archive "$tmp\webview2.zip" "$tmp\x" -Force
    Copy-Item "$tmp\x\lib\net462\Microsoft.Web.WebView2.Core.dll", "$tmp\x\lib\net462\Microsoft.Web.WebView2.WinForms.dll", "$tmp\x\runtimes\win-x64\native\WebView2Loader.dll" $app -Force
    foreach ($d in 'Microsoft.Web.WebView2.Core.dll', 'Microsoft.Web.WebView2.WinForms.dll', 'WebView2Loader.dll') {
        $sig = Get-AuthenticodeSignature "$app\$d"
        if ($sig.Status -ne 'Valid' -or $sig.SignerCertificate.Subject -notmatch 'Microsoft') { throw "$d nije potpisan od Microsofta" }
    }
}

$refs = @(
    "$app\Microsoft.Web.WebView2.Core.dll", "$app\Microsoft.Web.WebView2.WinForms.dll",
    'System.dll', 'System.Core.dll', 'System.Drawing.dll', 'System.Windows.Forms.dll', 'System.Xml.dll', 'System.Web.Extensions.dll',
    "$fw\WPF\UIAutomationClient.dll", "$fw\WPF\UIAutomationTypes.dll", "$fw\WPF\WindowsBase.dll",
    "$wm\Windows.Foundation.winmd", "$wm\Windows.Media.winmd", "$wm\Windows.Storage.winmd", $facade
) | ForEach-Object { "/r:$_" }
& "$fw\csc.exe" /nologo /nowarn:0169,0414 /target:winexe /optimize+ /platform:x64 /out:"$app\SilkBar.exe" @refs "$app\src\SilkBar.cs"
if ($LASTEXITCODE -ne 0) { throw 'SilkBar build failed' }
& "$fw\csc.exe" /nologo /target:winexe /optimize+ /platform:x64 /out:"$app\SilkCorner.exe" /r:System.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll "$app\src\SilkCorner.cs"
if ($LASTEXITCODE -ne 0) { throw 'SilkCorner build failed' }
Write-Host '  SilkBar.exe + SilkCorner.exe built'
