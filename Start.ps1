$ErrorActionPreference = 'Stop'
$localDotnet = Join-Path $PSScriptRoot '.tools\dotnet\dotnet.exe'
$project = Join-Path $PSScriptRoot 'RestaurantOffice.csproj'
if (Test-Path $localDotnet) {
    & $localDotnet run --project $project
} else {
    & dotnet run --project $project
}
if ($LASTEXITCODE -ne 0) { throw 'Restaurant Office could not start. Install the .NET 10 SDK and retry.' }
