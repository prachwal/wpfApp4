param()

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot
$docsRoot = Join-Path $repoRoot 'docs'
$indexPath = Join-Path $docsRoot 'README.md'

if (-not (Test-Path -LiteralPath $indexPath)) {
    throw 'Missing docs/README.md documentation index.'
}

$requiredLinks = @(
    'architecture.md',
    'project-index.md',
    'documentation-standard.md',
    'documentation-audit.md',
    'mcp-coverage.md'
)
$index = Get-Content -LiteralPath $indexPath -Raw
foreach ($link in $requiredLinks) {
    if ($index -notmatch [regex]::Escape("]($link)")) {
        throw "Documentation index does not link to '$link'."
    }
}

$documents = Get-ChildItem -LiteralPath $docsRoot -Recurse -File -Filter '*.md'
$invalidNames = Get-ChildItem -LiteralPath $docsRoot -Recurse -File | Where-Object {
    $_.Name -cnotmatch '^(README\.md|[a-z0-9]+(?:-[a-z0-9]+)*(?:\.v\d+)?(?:\.schema)?\.(md|json))$'
}
if ($invalidNames) {
    $names = $invalidNames | ForEach-Object { [IO.Path]::GetRelativePath($docsRoot, $_.FullName) }
    throw "Documentation filenames must use lowercase kebab-case (README.md is the standard exception):`n$($names -join "`n")"
}

$missingLinks = [System.Collections.Generic.List[string]]::new()
$linkPattern = '\[[^\]]+\]\(([^)]+)\)'

foreach ($document in $documents) {
    $content = Get-Content -LiteralPath $document.FullName -Raw
    foreach ($match in [regex]::Matches($content, $linkPattern)) {
        $target = $match.Groups[1].Value.Trim().Split('#')[0]
        if ([string]::IsNullOrWhiteSpace($target) -or $target -match '^(https?:|mailto:|file:)') {
            continue
        }

        $target = [Uri]::UnescapeDataString($target)
        $resolvedPath = Join-Path $document.DirectoryName $target
        if (-not (Test-Path -LiteralPath $resolvedPath)) {
            $relativeDocument = [IO.Path]::GetRelativePath($repoRoot, $document.FullName)
            $missingLinks.Add("${relativeDocument}: $target")
        }
    }
}

if ($missingLinks.Count -gt 0) {
    throw "Broken relative Markdown links:`n$($missingLinks -join "`n")"
}

$projectIndexPath = Join-Path $docsRoot 'project-index.md'
$projectIndex = Get-Content -LiteralPath $projectIndexPath -Raw
$trackedProjectPaths = @(& git -C $repoRoot ls-files --cached -- 'src' | Where-Object { $_.EndsWith('.csproj', [StringComparison]::OrdinalIgnoreCase) })
if ($LASTEXITCODE -ne 0) {
    throw 'Could not list versioned source projects with git ls-files.'
}
$unindexedProjects = @($trackedProjectPaths | Where-Object {
    $relativeProjectPath = "../$($_.Replace('\', '/'))"
    $projectIndex -notmatch [regex]::Escape("]($relativeProjectPath)")
})
if ($unindexedProjects.Count -gt 0) {
    $paths = $unindexedProjects | ForEach-Object { $_.Replace('\', '/') }
    throw "Production projects are missing from docs/project-index.md:`n$($paths -join "`n")"
}

$obsoletePaths = @('docs/superpowers/', 'docs/emulation/printers-plan/')
$searchRoots = @('docs', 'README.md', 'AGENTS.md') | ForEach-Object { Join-Path $repoRoot $_ }
$textFiles = foreach ($root in $searchRoots) {
    if (Test-Path -LiteralPath $root -PathType Leaf) {
        Get-Item -LiteralPath $root
    }
    elseif (Test-Path -LiteralPath $root -PathType Container) {
        Get-ChildItem -LiteralPath $root -Recurse -File -Include '*.md', '*.json'
    }
}

foreach ($path in $obsoletePaths) {
    $references = $textFiles | Select-String -SimpleMatch $path
    if ($references) {
        throw "Obsolete documentation path '$path' found in $($references[0].Path)."
    }
}

Write-Host "Documentation validation passed ($($documents.Count) Markdown files)."
