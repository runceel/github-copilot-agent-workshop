$ErrorActionPreference = 'Stop'

$repositoryRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$coverageRoot = Join-Path $repositoryRoot 'coverage'
$resultsDirectory = Join-Path $coverageRoot 'test-results'
$reportDirectory = Join-Path $coverageRoot 'backend'

Push-Location $repositoryRoot
try {
    foreach ($path in @($resultsDirectory, $reportDirectory)) {
        if (Test-Path -LiteralPath $path) {
            Remove-Item -LiteralPath $path -Recurse -Force
        }
    }

    & dotnet tool restore
    if ($LASTEXITCODE -ne 0) {
        throw "Restoring local .NET tools failed with exit code $LASTEXITCODE."
    }

    & dotnet test .\Parts.slnx --collect "XPlat Code Coverage" --settings .\coverage.runsettings --results-directory $resultsDirectory
    if ($LASTEXITCODE -ne 0) {
        throw "Tests or coverage collection failed with exit code $LASTEXITCODE."
    }

    $coverageReports = @()
    if (Test-Path -LiteralPath $resultsDirectory) {
        $coverageReports = @(Get-ChildItem -LiteralPath $resultsDirectory -Filter 'coverage.cobertura.xml' -File -Recurse)
    }
    if ($coverageReports.Count -eq 0) {
        throw "No Cobertura coverage report was produced under $resultsDirectory."
    }

    $reportPaths = ($coverageReports.FullName -join ';')
    & dotnet tool run reportgenerator -- "-reports:$reportPaths" "-targetdir:$reportDirectory" '-reporttypes:Html;TextSummary'
    if ($LASTEXITCODE -ne 0) {
        throw "Generating the coverage report failed with exit code $LASTEXITCODE."
    }

    Write-Host "Coverage report: $(Join-Path $reportDirectory 'index.html')"
}
finally {
    Pop-Location
}
