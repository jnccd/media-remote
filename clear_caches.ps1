<#
.SYNOPSIS
    Report and delete the build caches this checkout keeps inside itself.

.DESCRIPTION
    start_desktop_app.ps1 points every build cache at .cache/ in the repo (NuGet packages and HTTP
    cache, the .NET CLI's home, the npm/pnpm caches, and the build's temp directory), so builds
    write nothing outside the workspace and need no elevated permissions. This script is the other
    half of that bargain: it shows what those caches cost in disk and removes them.

    Nothing in .cache/ is a source artifact - a build recreates whatever it needs, downloading
    NuGet packages again on the next run. That is why the prompt lists the sizes first.

.PARAMETER Force
    Delete without asking for confirmation.

.PARAMETER IncludeBuildOutputs
    Also delete the compiled output: bin/ and obj/ of both projects, Frontend/node_modules,
    Frontend/dist and the published dist/ folder. This is the "start from scratch" switch; the next
    build is then a full one (and needs network access for the package restore).

.EXAMPLE
    ./clear_caches.ps1
    Show the sizes, then ask whether to delete the caches.

.EXAMPLE
    ./clear_caches.ps1 -Force -IncludeBuildOutputs
    Wipe caches and build output without prompting - the closest thing to a fresh clone short of
    deleting the repository.

.NOTES
    PowerShell 5.1 compatible. Everything it touches lives inside the repository.
#>
[CmdletBinding()]
param(
    [switch]$Force,
    [switch]$IncludeBuildOutputs
)

$ErrorActionPreference = 'Stop'

$root = if ($PSScriptRoot) { $PSScriptRoot } else { Split-Path -Parent $MyInvocation.MyCommand.Path }

$targets = @(
    @{ Name = 'build caches (.cache)'; Path = Join-Path $root '.cache' }
)

if ($IncludeBuildOutputs) {
    $targets += @(
        @{ Name = 'server output'; Path = Join-Path $root 'Server/bin' }
        @{ Name = 'server intermediate'; Path = Join-Path $root 'Server/obj' }
        @{ Name = 'wrapper output'; Path = Join-Path $root 'DesktopApp/bin' }
        @{ Name = 'wrapper intermediate'; Path = Join-Path $root 'DesktopApp/obj' }
        @{ Name = 'frontend dependencies + build'; Path = Join-Path $root 'Frontend/node_modules' }
        @{ Name = 'frontend build'; Path = Join-Path $root 'Frontend/dist' }
        @{ Name = 'published output'; Path = Join-Path $root 'dist' }
    )
}

# Sizes are summed by hand rather than with Get-ChildItem so a directory with tens of thousands of
# files (node_modules) does not turn into tens of thousands of objects first.
function Get-PathSize {
    param([Parameter(Mandatory)][string]$Path)

    if (-not (Test-Path -LiteralPath $Path)) {
        return $null
    }

    $bytes = [long]0
    $stack = [System.Collections.Generic.Stack[string]]::new()
    $stack.Push($Path)

    while ($stack.Count -gt 0) {
        $directory = $stack.Pop()

        try {
            foreach ($file in [System.IO.Directory]::EnumerateFiles($directory)) {
                $bytes += [System.IO.FileInfo]::new($file).Length
            }
        }
        catch {
            # A locked file only costs us its own size in the report.
        }

        try {
            foreach ($child in [System.IO.Directory]::EnumerateDirectories($directory)) {
                $stack.Push($child)
            }
        }
        catch {
        }
    }

    return $bytes
}

function Format-Size([long]$Bytes) {
    if ($Bytes -ge 1GB) { return '{0:N2} GB' -f ($Bytes / 1GB) }
    if ($Bytes -ge 1MB) { return '{0:N1} MB' -f ($Bytes / 1MB) }
    if ($Bytes -ge 1KB) { return '{0:N0} KB' -f ($Bytes / 1KB) }
    return "$Bytes B"
}

Write-Host ''
Write-Host 'Build caches in this checkout:' -ForegroundColor Cyan

$present = @()
$total = [long]0

foreach ($target in $targets) {
    $size = Get-PathSize -Path $target.Path
    $label = $target.Name.PadRight(32)

    if ($null -eq $size) {
        Write-Host ("  {0} {1,10}  (not present)" -f $label, '-')
        continue
    }

    $total += $size
    $present += $target
    $relative = $target.Path.Substring($root.Length).TrimStart('\', '/')
    Write-Host ("  {0} {1,10}  {2}" -f $label, (Format-Size $size), $relative)
}

Write-Host ''
if ($present.Count -eq 0) {
    Write-Host 'Nothing to clear.'
    return
}

Write-Host ("Total: {0}" -f (Format-Size $total))

if (-not $Force) {
    if ([Console]::IsInputRedirected) {
        throw 'Refusing to delete without confirmation while input is redirected. Pass -Force to do it anyway.'
    }

    $answer = Read-Host 'Delete these? [y/N]'
    if ($answer -notmatch '^(y|yes)$') {
        Write-Host 'Nothing deleted.'
        return
    }
}

foreach ($target in $present) {
    try {
        Remove-Item -LiteralPath $target.Path -Recurse -Force -ErrorAction Stop
        Write-Host ("  removed {0}" -f $target.Name) -ForegroundColor DarkGray
    }
    catch {
        Write-Warning ("could not remove {0}: {1}" -f $target.Path, $_.Exception.Message)
    }
}

$remaining = [long]0
foreach ($target in $present) {
    $size = Get-PathSize -Path $target.Path
    if ($null -ne $size -and $size -gt 0) {
        $remaining += $size
    }
}

Write-Host ''
Write-Host ("Freed {0}." -f (Format-Size ($total - $remaining))) -ForegroundColor Green
if ($remaining -gt 0) {
    Write-Warning ("{0} could not be removed (held open by a running process?). Quit the app and run this again." -f (Format-Size $remaining))
}
