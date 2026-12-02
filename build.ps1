$ErrorActionPreference = 'Stop'

$proj = Split-Path -Parent $MyInvocation.MyCommand.Path
$fw = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319'
$csc = Join-Path $fw 'csc.exe'
$wpf = Join-Path $fw 'WPF'

if (-not (Test-Path $csc)) {
    throw "Missing C# compiler at $csc"
}

$distDir = Join-Path $proj 'dist'
$buildDir = Join-Path $proj 'build'
New-Item -ItemType Directory -Path $distDir -Force | Out-Null
New-Item -ItemType Directory -Path $buildDir -Force | Out-Null

$outExe = Join-Path $distDir 'Internet Usage Viewer.exe'
$desktopExe = Join-Path ([Environment]::GetFolderPath('Desktop')) 'Internet Usage Viewer.exe'
$shareDir = Join-Path ([Environment]::GetFolderPath('Desktop')) 'Internet Usage Viewer Share'
$shareZip = Join-Path $shareDir 'Internet Usage Viewer.zip'

$sources = @(
    'AssemblyInfo.cs',
    'OsGuard.cs',
    'Models.cs',
    'HistoryVault.cs',
    'WinRtUsageClient.cs',
    'Theme.cs',
    'Charts.cs',
    'SourceFilterControl.cs',
    'MainWindow.cs',
    'Program.cs'
) | ForEach-Object { Join-Path $proj $_ }

$cscArgs = @(
    '/nologo',
    '/target:winexe',
    '/platform:anycpu',
    '/optimize+',
    "/out:$outExe",
    "/win32icon:$(Join-Path $proj 'app.ico')",
    "/win32manifest:$(Join-Path $proj 'app.manifest')",
    "/reference:$fw\System.dll",
    "/reference:$fw\System.Core.dll",
    "/reference:$fw\System.Xaml.dll",
    "/reference:$fw\System.Web.Extensions.dll",
    "/reference:$fw\System.ServiceProcess.dll",
    "/reference:$fw\System.Runtime.WindowsRuntime.dll",
    "/reference:$wpf\WindowsBase.dll",
    "/reference:$wpf\PresentationCore.dll",
    "/reference:$wpf\PresentationFramework.dll"
) + $sources

Write-Host "Compiling WPF single-file EXE with csc.exe..."
& $csc @cscArgs
if ($LASTEXITCODE -ne 0) {
    throw "csc.exe failed with exit code $LASTEXITCODE"
}

$desktopCopied = $false
try {
    Copy-Item $outExe $desktopExe -Force -ErrorAction Stop
    $desktopCopied = $true
} catch {
    Write-Warning "Could not overwrite '$desktopExe' because it is currently running. Close the open window to replace it, or copy from '$outExe'."
}

New-Item -ItemType Directory -Path $shareDir -Force | Out-Null
if (Test-Path $shareZip) { Remove-Item $shareZip -Force }
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip = [System.IO.Compression.ZipFile]::Open($shareZip, [System.IO.Compression.ZipArchiveMode]::Create)
try {
    [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $outExe, 'Internet Usage Viewer.exe', [System.IO.Compression.CompressionLevel]::Optimal) | Out-Null
} finally {
    $zip.Dispose()
}

$repoReleaseDir = Join-Path $proj 'release'
New-Item -ItemType Directory -Path $repoReleaseDir -Force | Out-Null
$repoReleaseZip = Join-Path $repoReleaseDir 'Internet Usage Viewer.zip'
Copy-Item $shareZip $repoReleaseZip -Force

$exeInfo = Get-Item $outExe
$zipInfo = Get-Item $shareZip
$exeHash = (Get-FileHash $outExe -Algorithm SHA256).Hash.ToLowerInvariant()
$zipHash = (Get-FileHash $shareZip -Algorithm SHA256).Hash.ToLowerInvariant()

Write-Host ("Built EXE:   {0} ({1:N2} KB / {2:N0} B)" -f $outExe, ($exeInfo.Length / 1KB), $exeInfo.Length)
Write-Host ("Desktop Copied: {0}" -f $desktopCopied)
Write-Host ("EXE SHA-256: {0}" -f $exeHash)
Write-Host ("Share ZIP:   {0} ({1:N2} KB / {2:N0} B)" -f $shareZip, ($zipInfo.Length / 1KB), $zipInfo.Length)
Write-Host ("ZIP SHA-256: {0}" -f $zipHash)
