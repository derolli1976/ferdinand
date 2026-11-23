# Lädt den Mustang-Validator (Apache-2.0) für die Integrationstests herunter und prüft die SHA-256-Prüfsumme.
# Benötigt Java 17+ im PATH.
$ErrorActionPreference = "Stop"
$version = "2.26.0"
# SHA-256 von Mustang-CLI-2.26.0.jar (Maven Central; SHA-1 8755fc333032f802ad7dcf3930201edfe64014e2 laut .sha1 der Quelle)
$expectedSha256 = "42d7868cb68264874a7b8cab4c3587b03b23ccc7cd72373da917f66758bb9736"
$target = Join-Path $PSScriptRoot "Mustang-CLI-$version.jar"

function Test-Jar([string] $path) {
    (Get-FileHash -Path $path -Algorithm SHA256).Hash.ToLowerInvariant() -eq $expectedSha256
}

if (Test-Path $target) {
    if (Test-Jar $target) { Write-Host "Bereits vorhanden und geprüft: $target"; exit 0 }
    Remove-Item $target -Force
    Write-Error "Vorhandene Datei hatte eine falsche Prüfsumme und wurde gelöscht: $target. Bitte erneut ausführen." -ErrorAction Continue
    exit 1
}

$url = "https://repo1.maven.org/maven2/org/mustangproject/Mustang-CLI/$version/Mustang-CLI-$version.jar"
$temp = "$target.download"
try {
    Invoke-WebRequest -Uri $url -OutFile $temp
    if (-not (Test-Jar $temp)) {
        Write-Error "Prüfsumme stimmt nicht (erwartet SHA-256 $expectedSha256) – Download verworfen." -ErrorAction Continue
        exit 1
    }
    Move-Item $temp $target
    Write-Host "Heruntergeladen und geprüft: $target"
}
finally {
    if (Test-Path $temp) { Remove-Item $temp -Force }
}
