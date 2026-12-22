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

# Windows refuses to register the same version again, and an existing registration already runs the files just
# copied. So register only if the package isn't installed from this folder, or its manifest changed: then with the
# next version number, in the build output only. An update like this keeps the app's settings.
$manifest = Join-Path $layout 'AppxManifest.xml'
$registered = Join-Path $out 'RegisteredManifest.xml' # A copy of the last one registered here.
$installed = Get-AppxPackage Kikikan.WinSonic
$isHere = $installed -and $installed.InstallLocation -eq $layout
$isSame = (Test-Path $registered) -and (Get-FileHash $manifest).Hash -eq (Get-FileHash $registered).Hash
if (-not $isHere -or -not $isSame) {
    Copy-Item $manifest "$registered.new"
    if ($isHere) {
        $version = [version]$installed.Version
        $xml = New-Object System.Xml.XmlDocument
        $xml.PreserveWhitespace = $true
        $xml.Load($manifest)
        $xml.Package.Identity.Version = "$($version.Major).$($version.Minor).$($version.Build).$($version.Revision + 1)"
        $xml.Save($manifest)
    }
    Add-AppxPackage -Register $manifest -ForceApplicationShutdown -ForceUpdateFromAnyVersion
    Move-Item "$registered.new" $registered -Force
}
Write-Host "WinSonic now runs the build from $out"
