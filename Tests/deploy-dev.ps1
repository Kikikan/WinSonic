# Builds WinSonic (x64 Debug) and updates the registered development package with it, like Deploy in
# Visual Studio: a plain `dotnet build` does not change what the installed app runs.
# Closes WinSonic if it's running. Never uninstalls the package, which would delete its settings.
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$out = Join-Path $root 'WinSonic\bin\x64\Debug\net11.0-windows10.0.19041.0'
$layout = Join-Path $out 'AppX'

dotnet build "$root\WinSonic\WinSonic.csproj" -c Debug -p:Platform=x64
if ($LASTEXITCODE) { exit $LASTEXITCODE }

# The app's files are locked while it runs.
Get-Process WinSonic -ErrorAction SilentlyContinue | Where-Object { $_.Path -like "$out*" } | Stop-Process -Force
Start-Sleep -Milliseconds 500

# Copy the build output into the layout folder the package runs from.
robocopy $out $layout /E /XD $layout /NFL /NDL /NJH /NJS /NP | Out-Null
if ($LASTEXITCODE -ge 8) { throw "Copying the build to $layout failed (robocopy exit code $LASTEXITCODE)." }

# Register only if the package isn't already installed from this folder: Windows refuses to re-register
# the same version, and an existing registration already runs the files just copied.
# (A changed Package.appxmanifest needs a Deploy from Visual Studio.)
$installed = Get-AppxPackage Kikikan.WinSonic
if (-not $installed -or $installed.InstallLocation -ne $layout) {
    Add-AppxPackage -Register (Join-Path $layout 'AppxManifest.xml') -ForceApplicationShutdown
}
Write-Host "WinSonic now runs the build from $out"
