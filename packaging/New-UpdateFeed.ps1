param(
    [Parameter(Mandatory)][string]$Installer,
    [Parameter(Mandatory)][string]$DownloadUrl,
    [Parameter(Mandatory)][string]$EnglishNotes,
    [Parameter(Mandatory)][string]$ChineseNotes,
    [Parameter(Mandatory)][string]$Output,
    [string]$MinimumWindows = '10.0.19041',
    [string]$SigningTool = 'netsparkle-generate-appcast',
    [string]$KeyDirectory,
    [switch]$Test
)

$ErrorActionPreference = 'Stop'
$setup = Get-Item -LiteralPath $Installer
if ($setup.Name -notmatch '^(MoriPlayer|MoriPlayerUpdateTest)-Windows-x64-(\d+\.\d+\.\d+)-Setup\.exe$') {
    throw 'Use an installer from Build-Installer.ps1.'
}
$profile = $Matches[1]
$version = $Matches[2]
if ($Test.IsPresent -ne ($profile -eq 'MoriPlayerUpdateTest') -or
    $setup.VersionInfo.ProductVersion.Trim() -ne $version) {
    throw 'The installer edition or embedded version does not match.'
}
$download = [uri]$DownloadUrl
if (!$download.IsAbsoluteUri -or ($download.Scheme -ne 'https' -and
    !($Test -and $download.Scheme -eq 'http' -and $download.IsLoopback))) {
    throw 'Installer downloads require HTTPS, with loopback HTTP permitted for tests.'
}
if ([version]$MinimumWindows -lt [version]'10.0.19041') { throw 'Minimum Windows cannot be older than the installer supports.' }

function New-Signature([string]$Path) {
    $arguments = @('--generate-signature', $Path)
    if ($KeyDirectory) { $arguments += @('--key-path', $KeyDirectory) }
    $result = & $SigningTool @arguments
    if ($LASTEXITCODE -ne 0) { throw "Signing failed for $Path." }
    foreach ($line in $result) {
        if ($line -match '^Signature:\s*([A-Za-z0-9+/=]+)\s*$' -and
            ([Convert]::FromBase64String($Matches[1])).Length -eq 64) { return $Matches[1] }
    }
    throw "Missing Ed25519 signature for $Path."
}

$ns = 'http://www.andymatuschak.org/xml-namespaces/sparkle'
$installerSignature = New-Signature $setup.FullName
$Output = [IO.Path]::GetFullPath($Output)
New-Item -ItemType Directory -Force -Path $Output | Out-Null
$manifestPath = Join-Path $Output 'appcast.xml'
$writer = [Xml.XmlWriter]::Create($manifestPath, [Xml.XmlWriterSettings]@{ Indent = $true })
try {
    $writer.WriteStartElement('rss')
    $writer.WriteAttributeString('version', '2.0')
    $writer.WriteAttributeString('xmlns', 'sparkle', $null, $ns)
    $writer.WriteStartElement('channel')
    $writer.WriteElementString('title', 'Mori Player Windows')
    $writer.WriteStartElement('item')
    $writer.WriteElementString('title', "Mori Player $version")
    $writer.WriteElementString('sparkle', 'minimumSystemVersion', $ns, $MinimumWindows)
    foreach ($lang in @('en', 'zh-CN')) {
        $writer.WriteStartElement('description')
        $writer.WriteAttributeString('xml', 'lang', $null, $lang)
        $file = if ($lang -eq 'en') { $EnglishNotes } else { $ChineseNotes }
        $writer.WriteString((Get-Content -LiteralPath $file -Raw -Encoding UTF8))
        $writer.WriteEndElement()
    }
    $writer.WriteStartElement('enclosure')
    $writer.WriteAttributeString('url', $download.AbsoluteUri)
    $writer.WriteAttributeString('length', $setup.Length.ToString([Globalization.CultureInfo]::InvariantCulture))
    $writer.WriteAttributeString('type', 'application/octet-stream')
    $writer.WriteAttributeString('sparkle', 'os', $ns, 'windows-x64')
    $writer.WriteAttributeString('sparkle', 'version', $ns, $version)
    $writer.WriteAttributeString('sparkle', 'shortVersionString', $ns, $version)
    $writer.WriteAttributeString('sparkle', 'edSignature', $ns, $installerSignature)
    $writer.WriteEndElement()
    $writer.WriteEndDocument()
} finally {
    $writer.Dispose()
}
[IO.File]::WriteAllText("$manifestPath.signature", (New-Signature $manifestPath))
Get-Item -LiteralPath $manifestPath, "$manifestPath.signature"
