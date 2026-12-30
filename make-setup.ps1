# Builds Pier and packs it into installers, in ..\release:
#   Pier-Setup.exe             small; the PC needs Microsoft's .NET 10 Desktop Runtime
#   Pier-Setup-Standalone.exe  larger; the runtime is included, nothing else is needed
# SHA256SUMS.txt lists their checksums. ..\Pier-Setup.exe is a copy of the small one.
#   powershell -ExecutionPolicy Bypass -File make-setup.ps1 [-Thumbprint ID] [-TimestampServer ADDRESS]
# -Thumbprint signs Pier and the installer with a code-signing certificate from your own certificate store.
# -TimestampServer is your certificate provider's address; signing then contacts it. Without it, signatures end when the certificate does.
param([string]$Thumbprint = '', [string]$TimestampServer = '')
$ErrorActionPreference = 'Stop'; $src = $PSScriptRoot; $rel = Join-Path (Split-Path $src) 'release'; $app = Join-Path (Split-Path $src) 'Pier-app'
$tmp = Join-Path ([IO.Path]::GetTempPath()) ('pier-setup-' + [guid]::NewGuid().ToString('N')); New-Item -ItemType Directory $tmp | Out-Null
function Set-Signature($file) {
    if (-not $Thumbprint) { return }
    $cert = Get-ChildItem Cert:\CurrentUser\My, Cert:\LocalMachine\My -CodeSigningCert | Where-Object Thumbprint -eq $Thumbprint | Select-Object -First 1
    if (-not $cert) { throw "No code-signing certificate with thumbprint $Thumbprint" }
    $a = @{ FilePath = $file; Certificate = $cert; HashAlgorithm = 'SHA256' }; if ($TimestampServer) { $a.TimestampServer = $TimestampServer }
    $r = Set-AuthenticodeSignature @a; if ($r.Status -ne 'Valid') { throw "Signing $file failed: $($r.StatusMessage)" }
}
try {
    $dotnet = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet\dotnet.exe'; if (-not (Test-Path $dotnet)) { $dotnet = 'dotnet' }
    Add-Type -AssemblyName System.IO.Compression.FileSystem; New-Item -ItemType Directory -Force $rel | Out-Null
    foreach ($kind in @{ Name = 'Pier-Setup'; Full = $false }, @{ Name = 'Pier-Setup-Standalone'; Full = $true }) {
        $files = Join-Path $tmp $kind.Name; $out = Join-Path $rel ($kind.Name + '.exe'); $self = if ($kind.Full) { '--self-contained' } else { '--no-self-contained' }
        & $dotnet publish (Join-Path $src 'Pier') -c Release -r win-x64 $self "-p:SelfContained=$($kind.Full)" -o $files -v q -nologo; if ($LASTEXITCODE) { throw 'The build failed.' }
        Remove-Item (Join-Path $files '*.pdb'); foreach ($f in 'Pier.exe', 'Pier.dll', 'Pier.Guard.exe') { Set-Signature (Join-Path $files $f) }
        if ($kind.Full) { # the runtime's own licence travels with it
            $v = (Get-Content (Join-Path $files 'Pier.runtimeconfig.json') -Raw | ConvertFrom-Json).runtimeOptions.includedFrameworks | Where-Object name -eq 'Microsoft.NETCore.App'
            $pack = Join-Path $env:USERPROFILE ".nuget\packages\microsoft.netcore.app.runtime.win-x64\$($v.version)"; Copy-Item (Join-Path $pack 'LICENSE.TXT') (Join-Path $files 'dotnet-LICENSE.txt'); Copy-Item (Join-Path $pack 'THIRD-PARTY-NOTICES.TXT') (Join-Path $files 'dotnet-THIRD-PARTY-NOTICES.txt')
        } else { if (Test-Path $app) { Remove-Item $app -Recurse -Force }; Copy-Item $files $app -Recurse }
        $zip = Join-Path $tmp ($kind.Name + '.zip'); [IO.Compression.ZipFile]::CreateFromDirectory($files, $zip, 'Optimal', $false); $define = if ($kind.Full) { '/define:STANDALONE' } else { '/define:SMALL' }
        & "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe /platform:anycpu /optimize+ $define "/out:$out" "/win32icon:$src\Pier\pier.ico" "/win32manifest:$src\Setup\setup.manifest" "/resource:$zip,app.zip" "/resource:$src\Setup\pier.png,pier.png" `
            /r:System.dll /r:System.Core.dll /r:Microsoft.CSharp.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll "$src\Setup\Setup.cs"
        if ($LASTEXITCODE) { throw 'Building the installer failed.' }
        Set-Signature $out; '{0}  {1:0.0} MB' -f $out, ((Get-Item $out).Length / 1MB)
    }
    Copy-Item (Join-Path $rel 'Pier-Setup.exe') (Split-Path $src)
    $sums = Get-ChildItem $rel -Filter *.exe | ForEach-Object { (Get-FileHash $_.FullName).Hash.ToLower() + '  ' + $_.Name }; [IO.File]::WriteAllText((Join-Path $rel 'SHA256SUMS.txt'), ($sums -join "`n") + "`n"); $sums
} finally { Remove-Item $tmp -Recurse -Force }
