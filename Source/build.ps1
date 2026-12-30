param([string]$To = (Join-Path $PSScriptRoot ".."),[switch]$Test)
if (!(Test-Path (Join-Path $To "NAudio.Core.dll")) -and (Test-Path (Join-Path $To "app\NAudio.Core.dll"))) { $To = Join-Path $To "app" }
$ErrorActionPreference = "Stop"
$framework = Join-Path $env:windir "Microsoft.NET\Framework64\v4.0.30319"
$libs = @("netstandard.dll","System.Web.Extensions.dll","System.Security.dll","System.Net.Http.dll","System.Xaml.dll","WPF\WindowsBase.dll","WPF\PresentationCore.dll","WPF\PresentationFramework.dll","WPF\System.Speech.dll","System.Drawing.dll","System.Xml.dll","System.IO.Compression.dll","System.IO.Compression.FileSystem.dll")
$flags = @("/nologo","/utf8output","/platform:x64","/optimize+","/codepage:65001","/langversion:5")
foreach ($lib in $libs) { $flags += "/r:"+(Join-Path $framework $lib) }
foreach ($lib in "NAudio.Core.dll","NAudio.Wasapi.dll") { $flags += "/r:"+(Join-Path $To $lib) }
$files = @(Get-ChildItem -Path $PSScriptRoot -Filter *.cs | Where-Object { $_.Name -notin "Tests.cs","VoiceWorker.cs","VoskWorker.cs" } | ForEach-Object FullName)
& (Join-Path $framework "csc.exe") /nologo /utf8output /platform:x64 /optimize+ /codepage:65001 /target:exe ("/out:"+(Join-Path $To "Light\VoskWorker.exe")) (Join-Path $PSScriptRoot "VoskWorker.cs")
if ($LASTEXITCODE -ne 0) { throw "Light worker compilation failed" }
# The Voice folder exists only in the full edition for powerful computers.
if (Test-Path (Join-Path $To "Voice\Vulkan")) {
& (Join-Path $framework "csc.exe") /nologo /utf8output /platform:x64 /optimize+ /codepage:65001 /target:exe ("/out:"+(Join-Path $To "Voice\VoiceWorker.exe")) (Join-Path $PSScriptRoot "VoiceWorker.cs")
if ($LASTEXITCODE -ne 0) { throw "Worker compilation failed" }
& (Join-Path $framework "csc.exe") /nologo /utf8output /platform:x64 /optimize+ /codepage:65001 /target:exe /define:VULKAN ("/out:"+(Join-Path $To "Voice\Vulkan\VoiceWorker.exe")) (Join-Path $PSScriptRoot "VoiceWorker.cs")
if ($LASTEXITCODE -ne 0) { throw "Vulkan worker compilation failed" }
}
foreach ($x in Get-ChildItem $PSScriptRoot -Filter *.xaml) { $flags += "/resource:"+$x.FullName+","+$x.Name }
foreach ($name in "uk.txt","ru.txt","en.txt") { $flags += "/resource:"+(Join-Path $PSScriptRoot $name)+","+$name }
if ($Test) {
    $flags += @("/target:exe","/main:Prompter.Tests",("/out:"+(Join-Path $To "Check.exe")))
    $files += Join-Path $PSScriptRoot "Tests.cs"
} else {
    $flags += @("/target:winexe","/main:Prompter.Program",("/out:"+(Join-Path $To "Sufler.exe")),("/win32icon:"+(Join-Path $PSScriptRoot "app.ico")),("/win32manifest:"+(Join-Path $PSScriptRoot "app.manifest")))
}
& (Join-Path $framework "csc.exe") @flags @files
if ($LASTEXITCODE -ne 0) { throw "Compilation failed" }

