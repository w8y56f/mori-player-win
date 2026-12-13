param(
    [Parameter(Mandatory)][string]$Output,
    [string]$Iscc = "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe",
    [string]$Version,
    [string]$Feed,
    [string]$PublicKey,
    [switch]$Test
)

$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot
$project = Join-Path $repo 'MoriPlayer.csproj'
$projectProperties = ([xml](Get-Content -Raw -LiteralPath $project)).Project.PropertyGroup
$projectVersion = $projectProperties.Version |
    Where-Object { $_ } | Select-Object -First 1
if (!$Version) { $Version = $projectVersion }
if ($Version -notmatch '^\d+\.\d+\.\d+$') { throw 'Use a three-part numeric version.' }
if (!$Test -and $Version -ne $projectVersion) { throw 'The production version must match MoriPlayer.csproj.' }
if (!$Test -and !$Feed -and !$PublicKey) {
    $Feed = $projectProperties.MoriUpdateFeed | Where-Object { $_ } | Select-Object -First 1 -ExpandProperty '#text'
    $PublicKey = $projectProperties.MoriUpdatePublicKey | Where-Object { $_ } | Select-Object -First 1 -ExpandProperty '#text'
}
if ([bool]$Feed -ne [bool]$PublicKey) { throw 'Supply the feed and public key together.' }
if ($Feed) {
    $uri = [uri]$Feed
    if (!$uri.IsAbsoluteUri -or $uri.Query -or $uri.Fragment -or ([Convert]::FromBase64String($PublicKey)).Length -ne 32) {
        throw 'Supply an absolute feed URL and a base64 Ed25519 public key.'
    }
    if ($Test) {
        if ($Feed -like '*github.com/w8y56f/mori-player-win/releases/download/windows-update-feed/*') {
            throw 'Use an isolated test feed.'
        }
        if ($uri.Scheme -ne 'https' -and !($uri.Scheme -eq 'http' -and $uri.IsLoopback)) {
            throw 'Test feeds require HTTPS or loopback HTTP.'
        }
    } elseif ($Feed -cne 'https://github.com/w8y56f/mori-player-win/releases/download/windows-update-feed/appcast.xml') {
        throw 'Use the fixed Windows production appcast URL.'
    }
}

$profile = if ($Test) { 'MoriPlayerUpdateTest' } else { 'MoriPlayer' }
$product = if ($Test) { 'Mori Player Update Test' } else { 'Mori Player' }
$channel = if ($Test) { 'test' } else { 'production' }
$Output = [IO.Path]::GetFullPath($Output)
$artifactPath = Join-Path $Output ([guid]::NewGuid().ToString('N'))
$publishPath = Join-Path $artifactPath 'publish'
dotnet publish $project -c Release -o $publishPath --artifacts-path (Join-Path $artifactPath 'build') `
    "-p:Version=$Version" "-p:MoriUpdateChannel=$channel" "-p:MoriUpdateFeed=$Feed" "-p:MoriUpdatePublicKey=$PublicKey"
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed.' }
if (!(Test-Path -LiteralPath (Join-Path $publishPath 'libvlc\win-x64\plugins'))) {
    throw 'The publish output is missing the VLC plug-ins.'
}
& $Iscc "/DProfile=$profile" "/DProductName=$product" "/DReleaseVersion=$Version" `
    "/DArtifactPath=$artifactPath" "/DPublishPath=$publishPath" (Join-Path $PSScriptRoot 'MoriPlayer.iss')
if ($LASTEXITCODE -ne 0) { throw 'Inno Setup compilation failed.' }
Get-Item -LiteralPath (Join-Path $artifactPath "$profile-Windows-x64-$Version-Setup.exe")
