param([string]$TyrannyDir)

$ErrorActionPreference = 'Stop'
if ($PSVersionTable.PSEdition -ne 'Desktop') {
    throw 'Run this test with Windows PowerShell (powershell.exe) to use the .NET Framework runtime.'
}

if (-not $TyrannyDir) {
    $settings = Join-Path $PSScriptRoot '..\Directory.Build.local.props'
    if (Test-Path -LiteralPath $settings) {
        $properties = [xml](Get-Content -LiteralPath $settings -Raw -Encoding UTF8)
        $TyrannyDir = $properties.Project.PropertyGroup.TyrannyDir
    }
}
if (-not $TyrannyDir) {
    $TyrannyDir = Join-Path ${env:ProgramFiles(x86)} 'Steam\steamapps\common\Tyranny'
}

$managed = Join-Path $TyrannyDir 'Data\Managed'
$core = Join-Path $TyrannyDir 'BepInEx\core'
$plugin = Join-Path $PSScriptRoot '..\bin\Release\net35\FixedDialogueChecks.dll'
$references = @(
    foreach ($name in 'Mono.Cecil', 'MonoMod.Utils', 'MonoMod.RuntimeDetour', '0Harmony', 'BepInEx') {
        Join-Path $core "$name.dll"
    }
    foreach ($name in 'OEICommon', 'OEIFormats', 'UnityEngine', 'Assembly-CSharp-firstpass', 'Assembly-CSharp') {
        Join-Path $managed "$name.dll"
    }
)
foreach ($file in $references) {
    [void][Reflection.Assembly]::LoadFrom($file)
}

# Read the game's default skill table without copying or modifying any game files.
$stream = [IO.File]::OpenRead((Join-Path $TyrannyDir 'Data\resources.assets'))
try {
    $buffer = New-Object byte[] 1048576
    $tail = ''
    $header = 'DefaultSkill;Level;,Easy,Average,Hard,VeryHard'
    while (($count = $stream.Read($buffer, 0, $buffer.Length)) -gt 0) {
        $chunk = $tail + [Text.Encoding]::ASCII.GetString($buffer, 0, $count)
        $start = $chunk.IndexOf($header, [StringComparison]::Ordinal)
        if ($start -ge 0 -and $chunk.Length - $start -ge 4096) { break }
        $tail = $chunk.Substring([Math]::Max(0, $chunk.Length - 4096))
    }
    if ($start -lt 0) { throw 'DefaultSkill table was not found.' }
    $rows = $chunk.Substring($start, 4096) -split '\r?\n'
} finally {
    $stream.Dispose()
}

Add-Type -Path (Join-Path $PSScriptRoot 'DialogueTests.cs') -ReferencedAssemblies $references
$assembly = [Reflection.Assembly]::LoadFrom($plugin)
[DialogueTests]::Run($assembly, $rows[1..99])
