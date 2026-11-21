# Lädt den Mustang-Validator (Apache-2.0) für die Integrationstests herunter.
# Benötigt Java 17+ im PATH.
$version = "2.26.0"
$target = Join-Path $PSScriptRoot "Mustang-CLI-$version.jar"
if (Test-Path $target) { Write-Host "Bereits vorhanden: $target"; exit 0 }
$url = "https://repo1.maven.org/maven2/org/mustangproject/Mustang-CLI/$version/Mustang-CLI-$version.jar"
Invoke-WebRequest -Uri $url -OutFile $target
Write-Host "Heruntergeladen: $target"
