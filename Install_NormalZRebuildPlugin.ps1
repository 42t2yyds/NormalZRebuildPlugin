param(
    [switch]$NoPause,
    [switch]$SkipElevation,
    [switch]$DryRun
)

Set-StrictMode -Version 3.0
$ErrorActionPreference = 'Stop'

try
{
    [Console]::OutputEncoding = [System.Text.Encoding]::UTF8
}
catch
{
}

function Test-Administrator
{
    $identity = [Security.Principal.WindowsIdentity]::GetCurrent()
    $principal = [Security.Principal.WindowsPrincipal]::new($identity)
    return $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}

function Wait-BeforeExit
{
    if (-not $NoPause)
    {
        Write-Host
        Write-Host '按 Enter 键关闭此窗口...' -NoNewline
        [void][Console]::ReadLine()
    }
}

function Complete-Installer
{
    param([int]$ExitCode)

    Wait-BeforeExit
    exit $ExitCode
}

function Resolve-PluginOutputDirectory
{
    $candidates = @(
        $PSScriptRoot,
        (Join-Path $PSScriptRoot 'bin\Release\net9.0-windows'),
        (Join-Path $PSScriptRoot 'bin\Debug\net9.0-windows')
    )

    foreach ($candidate in $candidates)
    {
        if (Test-Path -LiteralPath (Join-Path $candidate 'NormalZRebuildPlugin.dll'))
        {
            return $candidate
        }
    }

    return $null
}

function Resolve-StandardPaintDotNetEffectsDirectory
{
    $registryPaths = @(
        'Registry::HKEY_LOCAL_MACHINE\SOFTWARE\Paint.NET',
        'Registry::HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Paint.NET'
    )

    foreach ($registryPath in $registryPaths)
    {
        $item = Get-ItemProperty -LiteralPath $registryPath -ErrorAction SilentlyContinue
        if ($null -ne $item -and -not [string]::IsNullOrWhiteSpace($item.TARGETDIR))
        {
            return Join-Path $item.TARGETDIR 'Effects'
        }
    }

    return $null
}

function Resolve-StorePaintDotNetEffectsDirectory
{
    $documentsPath = [Environment]::GetFolderPath([Environment+SpecialFolder]::MyDocuments)
    if ([string]::IsNullOrWhiteSpace($documentsPath))
    {
        return $null
    }

    return Join-Path $documentsPath 'paint.net App Files\Effects'
}

if (-not $SkipElevation -and -not (Test-Administrator))
{
    $arguments = @(
        '-NoLogo',
        '-NoProfile',
        '-ExecutionPolicy',
        'Bypass',
        '-File',
        ('"{0}"' -f $PSCommandPath)
    )

    if ($NoPause)
    {
        $arguments += '-NoPause'
    }

    if ($DryRun)
    {
        $arguments += '-DryRun'
    }

    Start-Process -FilePath "$env:SystemRoot\System32\WindowsPowerShell\v1.0\powershell.exe" -ArgumentList $arguments -WorkingDirectory $PSScriptRoot -Verb RunAs
    exit 0
}

try
{
    Write-Host
    Write-Host '法线 Z 重建插件安装器'
    Write-Host '适用 Paint.NET 版本：5.1.12'
    Write-Host '----------------------------------------'

    $pluginOutputDirectory = Resolve-PluginOutputDirectory
    if ([string]::IsNullOrWhiteSpace($pluginOutputDirectory))
    {
        Write-Host
        Write-Host '未找到 NormalZRebuildPlugin 的构建输出。'
        Write-Host '请先构建插件：'
        Write-Host ('dotnet build "{0}" -c Release' -f (Join-Path $PSScriptRoot 'NormalZRebuildPlugin.csproj'))
        Complete-Installer 1
    }

    $effectsDirectory = Resolve-StandardPaintDotNetEffectsDirectory
    if ([string]::IsNullOrWhiteSpace($effectsDirectory))
    {
        $effectsDirectory = Resolve-StorePaintDotNetEffectsDirectory
    }

    if ([string]::IsNullOrWhiteSpace($effectsDirectory))
    {
        Write-Host
        Write-Host '未找到 Paint.NET 的安装目录。'
        Write-Host '请先安装 Paint.NET，或者手动把插件文件复制到 Effects 目录。'
        Complete-Installer 1
    }

    Write-Host
    Write-Host '插件输出目录：'
    Write-Host $pluginOutputDirectory
    Write-Host
    Write-Host '目标 Effects 目录：'
    Write-Host $effectsDirectory

    if ($DryRun)
    {
        Write-Host
        Write-Host '测试模式：未复制任何文件。'
        Complete-Installer 0
    }

    New-Item -ItemType Directory -Path $effectsDirectory -Force | Out-Null

    $filesToCopy = @(
        'NormalZRebuildPlugin.dll',
        'NormalZRebuildPlugin.deps.json'
    )

    foreach ($fileName in $filesToCopy)
    {
        $sourcePath = Join-Path $pluginOutputDirectory $fileName
        if (-not (Test-Path -LiteralPath $sourcePath))
        {
            throw "缺少文件：$sourcePath"
        }

        Copy-Item -LiteralPath $sourcePath -Destination $effectsDirectory -Force
    }

    Write-Host
    Write-Host '安装完成。'
    Write-Host ('安装位置：{0}' -f $effectsDirectory)
    Write-Host '请重启 Paint.NET 后再使用插件。'
    Complete-Installer 0
}
catch
{
    Write-Host
    Write-Host '安装失败。'
    Write-Host $_.Exception.Message
    Write-Host '请先关闭 Paint.NET 后重试。如果仍然失败，请手动复制 DLL。'
    Complete-Installer 1
}
