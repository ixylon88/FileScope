# Shared console output and native-command handling for local and CI builds.
# Keep this compatible with Windows PowerShell 5.1 and PowerShell 7.
[CmdletBinding()]
param([switch]$NoColor)

. (Join-Path $PSScriptRoot 'colored_console.ps1')
$script:FileScopeUseColor = -not ($NoColor -or $env:NO_COLOR)

function Write-BuildMessage {
    param(
        [Parameter(Mandatory = $true)][string]$Message,
        [ValidateSet('Header', 'Phase', 'Info', 'Success', 'Warning', 'Failure')]
        [string]$Kind = 'Info'
    )

    $text = "[$($Kind.ToUpperInvariant())] $Message"
    if (-not $script:FileScopeUseColor) { Write-Host $text; return }
    $color = switch ($Kind) {
        'Header'  { $BANNER_MAGENTA_WHITE }
        'Phase'   { $BANNER_BLUE_WHITE }
        'Success' { $BANNER_GREEN_WHITE }
        'Warning' { $FG_LIGHTYELLOW }
        'Failure' { $BANNER_RED_WHITE }
        default   { $FG_GRAY }
    }
    # Reset before Write-Host adds its newline, also for each line of an exception.
    foreach ($line in ($text -split '\r\n|\n|\r')) {
        Write-Host "$color$line$CLRF"
    }
}

function Invoke-DotNet {
    param([string]$Name, [string[]]$Arguments)

    # Arguments stay separate; the displayed command is never evaluated as code.
    Write-BuildMessage ("dotnet " + ($Arguments -join ' '))
    # Handle exit codes identically in PowerShell 5.1 and 7, including CI profiles.
    $PSNativeCommandUseErrorActionPreference = $false
    & dotnet @Arguments
    if ($LASTEXITCODE -ne 0) { throw "$Name failed (exit $LASTEXITCODE)." }
}

function Initialize-BuildEnvironment {
    param([string]$RepositoryRoot)

    $sdk = (Get-Content -LiteralPath (Join-Path $RepositoryRoot 'global.json') -Raw | ConvertFrom-Json).sdk.version
    Write-BuildMessage "global.json requires .NET SDK $sdk"
    $dotnetCommand = Get-Command dotnet -ErrorAction SilentlyContinue
    if (-not $dotnetCommand) {
        throw "Install .NET SDK $sdk from global.json, then open a new terminal."
    }
    if ($dotnetCommand.CommandType -eq 'Application') {
        Write-BuildMessage "Using $($dotnetCommand.Path)"
    }

    # A failed --version writes the SDK list to stdout, which the assignment below captures.
    $installed = @(Invoke-DotNet -Name 'SDK discovery' -Arguments @('--list-sdks'))
    foreach ($entry in $installed) { Write-BuildMessage "  $entry" }
    if ($installed.Count -eq 0) {
        Write-BuildMessage 'This dotnet host found no .NET SDKs. Check PATH and host architecture.' -Kind Warning
    }

    # Unlike --info, --version fails if the SDK selected by global.json is absent.
    $version = Invoke-DotNet -Name "SDK selection (required: $sdk)" -Arguments @('--version')
    Write-BuildMessage "Selected .NET SDK: $version"
    Invoke-DotNet -Name 'SDK information' -Arguments @('--info')
}

function Assert-RuntimeExecution {
    param([string]$Runtime)

    if (-not $Runtime) { return }
    if (-not [System.Runtime.InteropServices.RuntimeInformation]::IsOSPlatform(
        [System.Runtime.InteropServices.OSPlatform]::Windows)) {
        throw "Executing $Runtime requires Windows. Cross-publishing is available with Build.ps1 -Publish -Runtime $Runtime."
    }
    $architecture = [System.Runtime.InteropServices.RuntimeInformation]::OSArchitecture.ToString()
    if (($Runtime -eq 'win-arm64' -and $architecture -ne 'Arm64') -or
        ($Runtime -eq 'win-x64' -and $architecture -notin @('X64', 'Arm64'))) {
        throw "Cannot execute $Runtime on Windows $architecture. Use a matching Windows machine or CI runner; cross-publishing does not execute tests."
    }
}

function Get-BuildPlatform {
    param([string]$Runtime)

    switch ($Runtime) {
        'win-arm64' { return 'Arm64' }
        'win-x64' { return 'x64' }
        'win-x86' { return 'x86' }
        default { return 'AnyCPU' }
    }
}

function Invoke-DotNetRestore {
    param([string]$Path, [string]$Configuration, [string[]]$Options, [string]$SelfContained = 'false')

    Write-BuildMessage ("RESTORE | " + [System.IO.Path]::GetFileName($Path)) -Kind Phase
    # Regenerate project.assets.json even when NuGet considers it up to date.
    $arguments = @('restore', $Path, '--force', "-p:Configuration=$Configuration",
        "-p:SelfContained=$SelfContained") + $Options
    Invoke-DotNet -Name 'Restore' -Arguments $arguments
}

function Invoke-BuildTarget {
    param([string]$Path, [string]$Configuration, [string]$Runtime, [string]$Verbosity, [switch]$Restore)

    $platform = Get-BuildPlatform $Runtime
    if ($platform -eq 'AnyCPU' -and $Path -like '*.sln') { $platform = 'Any CPU' }

    # MSBuild selects the architecture with Platform. A solution-wide RID would cause NETSDK1134.
    $options = @('--verbosity', $Verbosity, '--tl:off', '-m:1', "-p:Platform=$platform")
    if ($Restore) {
        Invoke-DotNetRestore -Path $Path -Configuration $Configuration -Options $options
        $options += '--no-restore'
    }
    Write-BuildMessage ("BUILD | " + [System.IO.Path]::GetFileName($Path)) -Kind Phase
    $arguments = @('build', $Path, '--configuration', $Configuration, '--self-contained', 'false') + $options
    Invoke-DotNet -Name 'Build' -Arguments $arguments
}
