[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
Push-Location $repoRoot

$problems = [System.Collections.Generic.List[string]]::new()
try {
    Write-Host "Repository: $repoRoot"

    git rev-parse --is-inside-work-tree | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'Not inside a Git work tree.' }

    git lfs version | Out-Null
    if ($LASTEXITCODE -ne 0) {
        $problems.Add('Git LFS is not installed.')
    }

    $generated = @(git -c core.quotepath=false ls-files -- Library Temp Obj Logs Recordings Build Builds UserSettings)
    if ($generated.Count -gt 0) {
        $problems.Add('Generated files are tracked: ' + ($generated -join ', '))
    }

    $missingMeta = [System.Collections.Generic.List[string]]::new()
    $untracked = @(git -c core.quotepath=false ls-files --others --exclude-standard)
    foreach ($path in $untracked) {
        if ($path -notlike 'Assets/*' -or $path.EndsWith('.meta')) { continue }
        if (-not (Test-Path -LiteralPath ($path + '.meta'))) { $missingMeta.Add($path) }
    }
    if ($missingMeta.Count -gt 0) {
        $problems.Add("Untracked Unity assets without .meta files: $($missingMeta.Count)")
        $missingMeta | Select-Object -First 20 | ForEach-Object { Write-Host "  missing meta: $_" }
    }

    $candidateFiles = @(
        git -c core.quotepath=false ls-files
        git -c core.quotepath=false ls-files --others --exclude-standard
    ) | Sort-Object -Unique
    foreach ($path in $candidateFiles) {
        $item = Get-Item -LiteralPath $path -ErrorAction SilentlyContinue
        if ($null -eq $item -or $item.PSIsContainer -or $item.Length -lt 95MB) { continue }
        $attribute = git check-attr filter -- $path
        if ($attribute -notmatch ': filter: lfs$') {
            $problems.Add("File at least 95 MB is not covered by Git LFS: $path")
        }
    }

    $suspicious = @(
        git -c core.quotepath=false ls-files
        git -c core.quotepath=false ls-files --others --exclude-standard
    ) | Where-Object {
        $_ -match '(^|/)(\.env($|\.)|id_rsa$|id_ed25519$)' -or
        $_ -match '\.(pfx|p12|pem|key|keystore)$'
    }
    if ($suspicious.Count -gt 0) {
        $problems.Add('Possible credential/private-key files found. Review before staging.')
        $suspicious | ForEach-Object { Write-Host "  sensitive filename: $_" }
    }

    $status = @(git status --short)
    Write-Host "Working tree entries: $($status.Count)"
    $newLfsBytes = 0L
    foreach ($path in $untracked) {
        $item = Get-Item -LiteralPath $path -ErrorAction SilentlyContinue
        if ($null -eq $item -or $item.PSIsContainer) { continue }
        $attribute = git check-attr filter -- $path
        if ($attribute -match ': filter: lfs$') { $newLfsBytes += $item.Length }
    }
    Write-Host ("Untracked Git LFS payload: {0:N1} MB" -f ($newLfsBytes / 1MB))
    Write-Host "Git LFS candidates are configured in .gitattributes."

    if ($problems.Count -gt 0) {
        Write-Host ''
        Write-Host 'PRE-COMMIT CHECK FAILED' -ForegroundColor Red
        $problems | ForEach-Object { Write-Host "- $_" -ForegroundColor Red }
        exit 1
    }

    Write-Host ''
    Write-Host 'PRE-COMMIT CHECK PASSED' -ForegroundColor Green
}
finally {
    Pop-Location
}
