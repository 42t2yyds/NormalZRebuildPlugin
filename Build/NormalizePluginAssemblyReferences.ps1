param(
    [Parameter(Mandatory = $true)]
    [string]$AssemblyPath,

    [Parameter(Mandatory = $true)]
    [string]$CecilPath
)

Set-StrictMode -Version 3.0
$ErrorActionPreference = 'Stop'

if (-not (Test-Path -LiteralPath $AssemblyPath))
{
    throw "Assembly not found: $AssemblyPath"
}

if (-not (Test-Path -LiteralPath $CecilPath))
{
    throw "Mono.Cecil not found: $CecilPath"
}

[System.Reflection.Assembly]::LoadFrom($CecilPath) | Out-Null

$pdnRewriteVersion = [Version]::new(5, 1, 0, 0)
$pdnBlockedVersion = [Version]::new(5, 2, 0, 0)
$dotnetRewriteVersion = [Version]::new(8, 0, 0, 0)

$dotnetAssemblyNames = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::OrdinalIgnoreCase)
foreach ($name in @('Microsoft.Win32.Primitives', 'mscorlib', 'netstandard'))
{
    [void]$dotnetAssemblyNames.Add($name)
}

$readerParameters = [Mono.Cecil.ReaderParameters]::new()
$readerParameters.InMemory = $true

$assembly = [Mono.Cecil.AssemblyDefinition]::ReadAssembly($AssemblyPath, $readerParameters)

try
{
    $dirty = $false

    foreach ($reference in $assembly.MainModule.AssemblyReferences)
    {
        if ($reference.Name.StartsWith('PaintDotNet.', [System.StringComparison]::OrdinalIgnoreCase) -and
            -not $reference.Name.Equals('PaintDotNet.Plugins.Compatibility', [System.StringComparison]::OrdinalIgnoreCase) -and
            $reference.Version -ge $pdnBlockedVersion)
        {
            if ($reference.Version -ne $pdnRewriteVersion)
            {
                $reference.Version = $pdnRewriteVersion
                $dirty = $true
            }

            continue
        }

        if (($reference.Name.StartsWith('System.', [System.StringComparison]::OrdinalIgnoreCase) -or
             $dotnetAssemblyNames.Contains($reference.Name)) -and
            $reference.Version.Major -ge 10)
        {
            if ($reference.Version -ne $dotnetRewriteVersion)
            {
                $reference.Version = $dotnetRewriteVersion
                $dirty = $true
            }
        }
    }

    if ($dirty)
    {
        $tempPath = "$AssemblyPath.tmp"
        $assembly.Write($tempPath)
        Remove-Item -LiteralPath $AssemblyPath -Force
        Move-Item -LiteralPath $tempPath -Destination $AssemblyPath
    }
}
finally
{
    $assembly.Dispose()
}
