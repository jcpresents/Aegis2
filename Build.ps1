param(
    [string]$ManagedDir = (Join-Path $PSScriptRoot '../..'),
    [string]$HarmonyDll = (Join-Path $PSScriptRoot '../../../../workshop/content/294100/2009463077/1.7/Assemblies/0Harmony.dll')
)
$ErrorActionPreference = 'Stop'
if (!(Get-Command dotnet -ErrorAction SilentlyContinue)) { throw 'Install the .NET 10 SDK before building Growth Mass.' }
$ManagedDir = (Resolve-Path $ManagedDir).Path
$HarmonyDll = (Resolve-Path $HarmonyDll).Path
foreach ($file in @('Assembly-CSharp.dll', 'UnityStubs.dll', 'Waylith.dll')) {
    if (!(Test-Path (Join-Path $ManagedDir $file) -PathType Leaf)) { throw "Missing RimWorld 1.7 build reference: $file in $ManagedDir" }
}
dotnet build "$PSScriptRoot/Source/GrowthMass.csproj" -c Release "-p:ManagedDir=$ManagedDir" "-p:HarmonyDll=$HarmonyDll"
if ($LASTEXITCODE -ne 0) { throw 'Growth Mass build failed. Do not enable this release until the build succeeds.' }
if (!(Test-Path "$PSScriptRoot/Assemblies/GrowthMass.dll" -PathType Leaf)) { throw 'No mod DLL was produced.' }
Write-Host 'Build complete. GrowthMass.dll is in Assemblies.'
