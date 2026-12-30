[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Runtime,
    [string]$ReleaseTag,
    [switch]$IncludeDebug
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

# A shallow checkout can yield a plausible preview number with the wrong commit height.
if ((git rev-parse --is-shallow-repository) -cne 'false') {
    throw 'MinVer needs the complete Git history to verify published versions.'
}

$output = dotnet msbuild src/FileScope.Core/FileScope.Core.csproj -nologo -v:quiet -t:MinVer `
    '-getProperty:InformationalVersion,FileVersion,MinVerTagPrefix'
if ($LASTEXITCODE -ne 0) { throw 'Could not read the MinVer build properties.' }
$expected = ($output -join "`n" | ConvertFrom-Json).Properties
if ($ReleaseTag) {
    if ("$($expected.MinVerTagPrefix)$($expected.InformationalVersion)" -cne $ReleaseTag) {
        throw "MinVer produced '$($expected.InformationalVersion)' for tag '$ReleaseTag'."
    }
}
# A full checkout without reachable version tags still produces MinVer's fallback.
elseif ($expected.FileVersion -eq '0.0.0.0') {
    throw "MinVer fell back to '$($expected.InformationalVersion)'. Check the fetched tags and the release merge history."
}

foreach ($product in 'FileScope', 'DuplicateFinder') {
    $packages = @($Runtime, "${Runtime}_self-contained")
    if ($product -eq 'DuplicateFinder' -and $IncludeDebug) {
        $packages += "${Runtime}_self-contained_debug"
    }
    foreach ($package in $packages) {
        $directory = "artifacts/publish/$product/$package"
        $tooling = Get-ChildItem -LiteralPath $directory -File -Recurse -Filter '*.dll' |
            Where-Object { $_.Name -like 'FileScope.Analyzers*.dll' -or $_.Name -like 'Microsoft.CodeAnalysis*.dll' }
        if ($tooling) { throw "Build tooling in $directory -- $($tooling.Name -join ', ')" }
        if (Test-Path -LiteralPath "$directory/FileScope.Shared.dll") { throw "Obsolete shared library in $directory" }
        foreach ($file in "$product.App.exe", "$product.App.dll", 'FileScope.Contracts.dll', 'FileScope.Presentation.dll', 'FileScope.UI.dll') {
            $path = (Resolve-Path -LiteralPath "$directory/$file").Path
            $info = [System.Diagnostics.FileVersionInfo]::GetVersionInfo($path)
            if ($info.ProductVersion -cne $expected.InformationalVersion -or $info.FileVersion -cne $expected.FileVersion) {
                throw "$path has product version '$($info.ProductVersion)' and file version '$($info.FileVersion)'. Expected '$($expected.InformationalVersion)' and '$($expected.FileVersion)'."
            }
        }
    }
}
Write-Host "Verified $Runtime packages for FileScope and DuplicateFinder. Product version $($expected.InformationalVersion), file version $($expected.FileVersion)."
