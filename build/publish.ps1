# Builds the release downloads into dist\:
#   QuackTV-<version>-win-x64.zip                 small; needs the .NET 10 Desktop Runtime
#   QuackTV-<version>-win-x64-standalone.zip      larger; needs nothing installed
#   QuackTV-<version>-setup.exe                   only if Inno Setup 6 is installed
#   SHA256SUMS.txt
# Run tools\fetch-libmpv.ps1 first.
param([switch]$SkipTests)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$dist = Join-Path $root 'dist'
$project = Join-Path $root 'src\QuackTV.App\QuackTV.App.csproj'
if (-not (Test-Path "$root\native\libmpv-2.dll")) { throw 'native\libmpv-2.dll is missing. Run tools\fetch-libmpv.ps1.' }
$version = ([xml](Get-Content $project)).Project.PropertyGroup.Version | Select-Object -First 1

if (-not $SkipTests) {
    dotnet test (Join-Path $root 'QuackTV.slnx') -c Release --nologo
    if ($LASTEXITCODE) { throw 'Tests failed; nothing was published.' }
}

# Only our own output is cleared.
if (Test-Path $dist) { Remove-Item -LiteralPath $dist -Recurse -Force }
New-Item -ItemType Directory $dist | Out-Null

function New-Build([string]$Name, [bool]$Standalone) {
    $folder = Join-Path $dist $Name
    dotnet publish $project -c Release -r win-x64 --self-contained $Standalone -o $folder --nologo `
        -p:PublishReadyToRun=true -p:DebugType=none -p:DebugSymbols=false | Out-Host   # or it becomes part of the return value
    if ($LASTEXITCODE) { throw "Publishing $Name failed." }
    Copy-Item "$root\README.md", "$root\LICENSE", "$root\THIRD-PARTY-NOTICES.md" $folder
    Copy-Item "$root\docs", "$root\licenses" $folder -Recurse
    return $folder
}

function New-Zip([string]$Folder) {
    # portable.txt keeps settings and the library beside the program; the installer leaves it out.
    Set-Content (Join-Path $Folder 'portable.txt') 'QuackTV keeps its data in the data folder next to this file. Delete this file to use your Windows profile instead.'
    Compress-Archive -Path "$Folder\*" -DestinationPath "$Folder.zip" -CompressionLevel Optimal
    Remove-Item (Join-Path $Folder 'portable.txt')
}

$small = New-Build "QuackTV-$version-win-x64" $false
$full = New-Build "QuackTV-$version-win-x64-standalone" $true

$iscc = @("${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe", "$env:ProgramFiles\Inno Setup 6\ISCC.exe",
          "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe") | Where-Object { Test-Path $_ } | Select-Object -First 1
if ($iscc) {
    & $iscc /Qp "/DAppVersion=$version" "/DSource=$small" "/DOutput=$dist" "$root\installer\quacktv.iss"
    if ($LASTEXITCODE) { throw 'The installer did not build.' }
}
else { Write-Warning 'Inno Setup 6 not found: no installer built.' }

New-Zip $small
New-Zip $full

Get-ChildItem $dist -File | Where-Object Extension -In '.zip', '.exe' | ForEach-Object {
    '{0}  {1}' -f (Get-FileHash $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant(), $_.Name
} | Set-Content "$dist\SHA256SUMS.txt"
Get-ChildItem $dist -File | ForEach-Object { '{0,8:N1} MB  {1}' -f ($_.Length / 1MB), $_.Name }
