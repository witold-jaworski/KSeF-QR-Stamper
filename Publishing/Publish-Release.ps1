<#
.SYNOPSIS
	Buduje wersję Release programu Stamper, pakuje ją do pliku ZIP i publikuje jako wydanie (Release) na GitHub.

.DESCRIPTION
	Kroki:
	1. Kontrola: gałąź master, brak niezatwierdzonych zmian (poza Stamper/Testy), master zgodny z origin/master,
	   brak znacznika (tag) dla tej wersji, dostępny i zalogowany GitHub CLI (gh).
	2. Numer wersji z Stamper/Properties/AssemblyInfo.cs, opis zmian z "Stamper/Spis zmian.txt".
	3. Kompilacja Release do tymczasowego folderu Publishing/Releases/build (nie do bin/Release, aby nie zabrać starych plików).
	4. Plik Publishing/Releases/KSeF-Stamper-<wersja>.zip (wynik kompilacji i doc/Opis.md).
	5. Znacznik v<wersja> (wysłany do origin) i wydanie na GitHub z plikiem ZIP.
	Folder build jest usuwany na końcu (pozostaje po -DryRun lub gdy nie powiodło się utworzenie wydania: zawiera wtedy jego opis,
	notes.md). W folderze Releases zostają tylko pliki ZIP; jest on pomijany przez Git (.gitignore).
	Skrypt leży w podfolderze Publishing repozytorium i może być uruchamiany z dowolnego folderu.

.PARAMETER DryRun
	Tylko kroki 1-4 (bez kontroli gh, znacznika i publikacji). Pozwala sprawdzić wynik przed publikacją.
	Niespełnione warunki z kroku 1 są wtedy tylko ostrzeżeniami. Plik ZIP powstaje w folderze Releases/build
	(nie zastępuje archiwalnego pliku w Releases), który pozostaje do następnego uruchomienia skryptu.

.PARAMETER Yes
	Nie pytaj o potwierdzenie przed utworzeniem znacznika i wydania.

.EXAMPLE
	.\Publish-Release.ps1 -DryRun
	.\Publish-Release.ps1
#>
[CmdletBinding()]
param(
	[switch]$DryRun,
	[switch]$Yes
)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot
$outDir = Join-Path $PSScriptRoot 'Releases'
$workDir = Join-Path $outDir 'build'
Set-Location -LiteralPath $repoRoot

#Usuwa tymczasowy folder kompilacji (Releases/build)
function Remove-WorkDir {
	if (Test-Path -LiteralPath $workDir) { Remove-Item -LiteralPath $workDir -Recurse -Force }
}

#Przerywa skrypt z komunikatem błędu
#Argumenty:
#	message: opis błędu
function Stop-Release([string]$message) {
	Write-Host "BŁĄD: $message" -ForegroundColor Red
	exit 1
}

#Zgłasza niespełniony warunek publikacji: w trybie -DryRun jako ostrzeżenie, w przeciwnym razie jako błąd (Stop-Release)
#Argumenty:
#	message: opis niespełnionego warunku
function Stop-OrWarn([string]$message) {
	if ($DryRun) { Write-Host "UWAGA: $message" -ForegroundColor Yellow }
	else { Stop-Release $message }
}

#Wypisuje nagłówek kolejnego kroku
#Argumenty:
#	text: nazwa kroku
function Write-Step([string]$text) {
	Write-Host ""
	Write-Host "== $text" -ForegroundColor Cyan
}

#Uruchamia git i zwraca jego wynik; przerywa skrypt, gdy git zgłosi błąd
#Argumenty:
#	gitArgs: argumenty polecenia git
function Invoke-Git([string[]]$gitArgs) {
	$out = & git @gitArgs
	if ($LASTEXITCODE -ne 0) { Stop-Release "polecenie 'git $($gitArgs -join ' ')' zakończyło się błędem." }
	return $out
}

#Zwraca ścieżkę do MSBuild.exe (przez vswhere, a gdy go brak: domyślna ścieżka VS 2022 Community)
function Get-MSBuild {
	$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
	if (Test-Path -LiteralPath $vswhere) {
		$path = & $vswhere -latest -requires Microsoft.Component.MSBuild -find 'MSBuild\**\Bin\MSBuild.exe' | Select-Object -First 1
		if ($path) { return $path }
	}
	$path = 'C:\Program Files\Microsoft Visual Studio\2022\Community\MSBuild\Current\Bin\MSBuild.exe'
	if (Test-Path -LiteralPath $path) { return $path }
	Stop-Release 'nie znaleziono MSBuild.exe (Visual Studio 2022).'
}

#Zwraca numer wersji z AssemblyVersion (bez czwartej liczby, gdy jest równa 0)
function Get-Version {
	$text = Get-Content -LiteralPath 'Stamper\Properties\AssemblyInfo.cs' -Raw -Encoding UTF8
	$m = [regex]::Match($text, '(?m)^\[assembly:\s*AssemblyVersion\("(\d+\.\d+\.\d+)(?:\.(\d+))?"\)\]')
	if (-not $m.Success) { Stop-Release 'nie znaleziono AssemblyVersion w Stamper\Properties\AssemblyInfo.cs.' }
	$version = $m.Groups[1].Value
	if ($m.Groups[2].Success -and $m.Groups[2].Value -ne '0') { $version += '.' + $m.Groups[2].Value }
	return $version
}

#Zwraca opis wersji z pliku "Spis zmian.txt" (windows-1250): linie po "Wersja: <wersja>" do następnego wpisu
#Argumenty:
#	version: numer wersji
function Get-ReleaseNotes([string]$version) {
	$lines = [IO.File]::ReadAllLines((Join-Path $repoRoot 'Stamper\Spis zmian.txt'), [Text.Encoding]::GetEncoding(1250))
	$start = [Array]::IndexOf($lines, "Wersja: $version")
	if ($start -lt 0) { Stop-Release "w pliku 'Spis zmian.txt' nie ma wpisu 'Wersja: $version'." }
	$notes = New-Object System.Collections.Generic.List[string]
	for ($i = $start + 1; $i -lt $lines.Length; $i++) {
		#Następny wpis zaczyna się od daty (rrrr-mm-dd) po pustej linii
		if ($lines[$i] -match '^\d{4}-\d{2}-\d{2}\s*$' -and $i -gt 0 -and $lines[$i - 1].Trim() -eq '') { break }
		$notes.Add($lines[$i])
	}
	$text = ($notes -join "`n").Trim()
	if ($text -eq '') { Stop-Release "wpis 'Wersja: $version' w pliku 'Spis zmian.txt' jest pusty." }
	return $text
}

#--- 1. Kontrola stanu repozytorium ---
Write-Step 'Kontrola repozytorium'
$branch = (Invoke-Git @('rev-parse', '--abbrev-ref', 'HEAD')).Trim()
if ($branch -ne 'master') { Stop-OrWarn "bieżąca gałąź to '$branch', a powinna być 'master'." }

#Zmiany w Stamper/Testy (np. cmd.txt) nie wpływają na kompilację, więc są dopuszczalne
$dirty = @(Invoke-Git @('status', '--porcelain', '--untracked-files=no')) |
	Where-Object { $_ -and $_.Substring(3) -notlike 'Stamper/Testy/*' -and $_.Substring(3) -notlike '"Stamper/Testy/*' }
if ($dirty) { Stop-OrWarn ("niezatwierdzone zmiany:`n" + ($dirty -join "`n")) }

Invoke-Git @('fetch', '--quiet', 'origin') | Out-Null
$head = (Invoke-Git @('rev-parse', 'HEAD')).Trim()
$remote = (Invoke-Git @('rev-parse', 'origin/master')).Trim()
if ($head -ne $remote) { Stop-OrWarn 'master różni się od origin/master (wyślij lub pobierz zmiany).' }

$version = Get-Version
$tag = "v$version"
$notes = Get-ReleaseNotes $version
Write-Host "Wersja: $version (znacznik $tag, commit $($head.Substring(0, 7)))"

if (@(Invoke-Git @('tag', '--list', $tag)).Count -gt 0) { Stop-OrWarn "znacznik $tag już istnieje lokalnie." }
if (@(Invoke-Git @('ls-remote', '--tags', 'origin', "refs/tags/$tag")).Count -gt 0) { Stop-OrWarn "znacznik $tag już istnieje na GitHub." }

if (-not $DryRun) {
	if (-not (Get-Command gh -ErrorAction SilentlyContinue)) { Stop-Release 'brak GitHub CLI (gh). Instalacja: winget install GitHub.cli' }
	& gh auth status *> $null
	if ($LASTEXITCODE -ne 0) { Stop-Release 'GitHub CLI nie jest zalogowany. Uruchom: gh auth login' }
}

#--- 2. Kompilacja ---
Write-Step 'Kompilacja Release'
$buildDir = Join-Path $workDir 'Stamper'
Remove-WorkDir
New-Item -ItemType Directory -Path $buildDir | Out-Null

$msbuild = Get-MSBuild
& $msbuild KSeF-Stamper.sln /t:Restore /p:RestorePackagesConfig=true /v:minimal /nologo
if ($LASTEXITCODE -ne 0) { Stop-Release 'przywracanie pakietów NuGet nie powiodło się.' }
& $msbuild KSeF-Stamper.sln /t:Rebuild /p:Configuration=Release "/p:OutDir=$buildDir\" /v:minimal /nologo
if ($LASTEXITCODE -ne 0) { Stop-Release 'kompilacja nie powiodła się.' }

$exe = Join-Path $buildDir 'Stamper.exe'
if (-not (Test-Path -LiteralPath $exe)) { Stop-Release "brak pliku $exe po kompilacji." }
$fileVersion = (Get-Item -LiteralPath $exe).VersionInfo.FileVersion
if (-not $fileVersion.StartsWith($version)) { Stop-Release "Stamper.exe ma wersję $fileVersion, a oczekiwano $version." }
Copy-Item -LiteralPath 'Stamper\doc\Opis.md' -Destination $buildDir

#--- 3. Plik ZIP ---
Write-Step 'Pakowanie'
#W trybie -DryRun plik ZIP powstaje w folderze build, aby nie zastąpić archiwalnego pliku w Releases
if ($DryRun) { $zip = Join-Path $workDir "KSeF-Stamper-$version.zip" }
else { $zip = Join-Path $outDir "KSeF-Stamper-$version.zip" }
if (Test-Path -LiteralPath $zip) { Remove-Item -LiteralPath $zip -Force }
Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::CreateFromDirectory($buildDir, $zip, [IO.Compression.CompressionLevel]::Optimal, $false)
Get-ChildItem -LiteralPath $buildDir | Select-Object Name, Length | Format-Table -AutoSize | Out-String | Write-Host
Write-Host ("Utworzony plik: {0} ({1:N0} KB)" -f $zip, ((Get-Item -LiteralPath $zip).Length / 1KB))

Write-Host ""
Write-Host "Opis wydania:" -ForegroundColor Cyan
Write-Host $notes

if ($DryRun) {
	Write-Host ""
	Write-Host "Tryb -DryRun: bez znacznika i publikacji na GitHub. Wynik pozostaje w folderze $workDir." -ForegroundColor Yellow
	exit 0
}

#--- 4. Znacznik i wydanie na GitHub ---
if (-not $Yes) {
	$answer = Read-Host "Utworzyć znacznik $tag i opublikować wydanie na GitHub? (t/n)"
	if ($answer -notmatch '^[tTyY]') { Remove-WorkDir; Write-Host 'Przerwane. Nic nie zostało opublikowane.'; exit 0 }
}

Write-Step "Znacznik $tag"
Invoke-Git @('tag', '-a', $tag, '-m', "Wersja $version") | Out-Null
Invoke-Git @('push', 'origin', $tag) | Out-Null

Write-Step 'Wydanie na GitHub'
$notesFile = Join-Path $workDir 'notes.md'
[IO.File]::WriteAllText($notesFile, $notes, (New-Object Text.UTF8Encoding $false))
& gh release create $tag $zip --verify-tag --title "KSeF Stamper $version" --notes-file $notesFile
if ($LASTEXITCODE -ne 0) {
	Stop-Release "utworzenie wydania nie powiodło się. Znacznik $tag jest już na GitHub; po usunięciu przyczyny uruchom: gh release create $tag `"$zip`" --verify-tag --title `"KSeF Stamper $version`" --notes-file `"$notesFile`""
}
Remove-WorkDir
Write-Host ""
Write-Host "Gotowe: wydanie $tag opublikowane." -ForegroundColor Green
