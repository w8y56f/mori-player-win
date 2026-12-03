param([string]$OutputPath)

$revision = 'unknown'
if (Get-Command git -ErrorAction SilentlyContinue) {
    $head = git -C $PSScriptRoot rev-parse --short HEAD 2>$null
    if ($LASTEXITCODE -eq 0) {
        $revision = $head
        $changes = git -C $PSScriptRoot status --porcelain --untracked-files=normal 2>$null
        if ($LASTEXITCODE -eq 0 -and $changes) { $revision += ' - dirty' }
    }
}
if (!(Test-Path -LiteralPath $OutputPath) -or (Get-Content -Raw -LiteralPath $OutputPath).Trim() -ne $revision) {
    Set-Content -LiteralPath $OutputPath -Value $revision -Encoding ASCII
}
