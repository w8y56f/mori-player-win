param(
    [Parameter(Mandatory)][string]$Version,
    [Parameter(Mandatory)][string]$Installer,
    [Parameter(Mandatory)][string]$FeedDirectory,
    [string]$SigningTool = 'netsparkle-generate-appcast',
    [string]$KeyDirectory
)

$ErrorActionPreference = 'Stop'
if ($Version -notmatch '^\d+\.\d+\.\d+$') { throw 'Use the explicit Windows release version.' }
$repo = 'w8y56f/mori-player-win'
$feedTag = 'windows-update-feed'
$baseUrl = "https://github.com/$repo/releases/download"
$setup = Get-Item -LiteralPath $Installer
$manifest = Get-Item -LiteralPath (Join-Path $FeedDirectory 'appcast.xml')
$signature = Get-Item -LiteralPath (Join-Path $FeedDirectory 'appcast.xml.signature')
$name = "MoriPlayer-Windows-x64-$Version-Setup.exe"
$url = "$baseUrl/$Version/$name"
$asset = ([xml](Get-Content -Raw -LiteralPath $manifest.FullName)).rss.channel.item.enclosure
$ns = 'http://www.andymatuschak.org/xml-namespaces/sparkle'
if ($setup.Name -cne $name -or $asset.url -cne $url -or
    $asset.GetAttribute('version', $ns) -ne $Version -or [long]$asset.length -ne $setup.Length) {
    throw 'The manifest does not match the versioned production installer.'
}

function Confirm-Signature([string]$Path, [string]$ExpectedSignature) {
    $arguments = @('--verify', $Path, '--signature', $ExpectedSignature)
    if ($KeyDirectory) { $arguments += @('--key-path', $KeyDirectory) }
    $result = & $SigningTool @arguments
    if ($LASTEXITCODE -ne 0 -or !($result -match '^Signature valid\.?$')) {
        throw "Signature verification failed for $Path."
    }
}

Confirm-Signature $setup.FullName ($asset.GetAttribute('edSignature', $ns))
Confirm-Signature $manifest.FullName (Get-Content -Raw -LiteralPath $signature.FullName).Trim()
$temp = Join-Path ([IO.Path]::GetTempPath()) ('mori-feed-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $temp | Out-Null
try {
    $remoteSetup = Join-Path $temp $name
    Invoke-WebRequest -UseBasicParsing -Uri $url -OutFile $remoteSetup -TimeoutSec 180
    if ((Get-FileHash -LiteralPath $remoteSetup).Hash -ne (Get-FileHash -LiteralPath $setup.FullName).Hash) {
        throw 'The public installer SHA-256 differs from the signed local installer.'
    }
    gh release upload $feedTag $manifest.FullName $signature.FullName --repo $repo --clobber
    if ($LASTEXITCODE -ne 0) { throw 'Feed upload failed. Retry this script with the same verified files.' }

    $assets = @($manifest, $signature)
    for ($attempt = 0; $attempt -lt 12; $attempt++) {
        try {
            foreach ($file in $assets) {
                $remote = Join-Path $temp $file.Name
                Invoke-WebRequest -UseBasicParsing -Uri "$baseUrl/$feedTag/$($file.Name)" -OutFile $remote `
                    -Headers @{'Cache-Control' = 'no-cache'} -TimeoutSec 20
                if ((Get-FileHash -LiteralPath $remote).Hash -ne (Get-FileHash -LiteralPath $file.FullName).Hash) {
                    throw "The public $($file.Name) has not refreshed."
                }
            }
            Confirm-Signature (Join-Path $temp 'appcast.xml') (Get-Content -Raw -LiteralPath (Join-Path $temp 'appcast.xml.signature')).Trim()
            Write-Output "Verified the public Windows update feed for $Version."
            return
        } catch {
            if ($attempt -eq 11) { throw }
            Start-Sleep -Seconds 10
        }
    }
} finally {
    foreach ($file in @($name, 'appcast.xml', 'appcast.xml.signature')) {
        $path = Join-Path $temp $file
        if (Test-Path -LiteralPath $path) { Remove-Item -LiteralPath $path }
    }
    Remove-Item -LiteralPath $temp
}
