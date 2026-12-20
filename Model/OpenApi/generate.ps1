# Generates ../Api/OpenSubsonicModels.cs from openapi.json, the pinned copy of the OpenSubsonic contract.
#   generate.ps1           regenerate from the pinned copy
#   generate.ps1 -Update   download the latest published contract first
#
# The contract is marked as work in progress: where it differs from https://opensubsonic.github.io/docs/responses/
# or from what servers send, those are right. Known differences (contract of December 2026):
#   JukeboxStatus, JukeboxPlaylist: the docs say "gain", the contract "volume"
#   Dates: servers may send "" for "no value" (see LenientValueConverter)
param([switch]$Update)
$ErrorActionPreference = 'Stop'
$spec = Join-Path $PSScriptRoot 'openapi.json'
$output = Join-Path (Split-Path $PSScriptRoot -Parent) 'Api\OpenSubsonicModels.cs'
$prepared = Join-Path ([IO.Path]::GetTempPath()) 'winsonic-opensubsonic.json'

if ($Update) {
    Invoke-WebRequest 'https://opensubsonic.github.io/docs/openapi/openapi.json' -OutFile $spec -UseBasicParsing
}
$api = [IO.File]::ReadAllText($spec) | ConvertFrom-Json

# Only the response models are needed. The endpoints would add a class per request body.
$api.paths = [pscustomobject]@{}
$api.components.PSObject.Properties.Remove('responses')

# Drop the per-endpoint { "subsonic-response": success or failure } wrappers: SubsonicApiHelper unwraps responses itself.
$schemas = $api.components.schemas
foreach ($name in @($schemas.PSObject.Properties.Name)) {
    $properties = $schemas.$name.PSObject.Properties['properties']
    if ($properties -and $properties.Value.PSObject.Properties['subsonic-response']) {
        $schemas.PSObject.Properties.Remove($name)
    }
}

function Edit-Schema($node) {
    if ($node -is [array]) {
        foreach ($item in $node) { Edit-Schema $item }
    }
    elseif ($node -is [pscustomobject]) {
        # Plain strings and numbers instead of enums: servers send values the contract doesn't list,
        # and one of those would make the whole response unreadable.
        if ($node.PSObject.Properties['enum'] -and $node.enum -is [array]) { $node.PSObject.Properties.Remove('enum') }
        foreach ($property in @($node.PSObject.Properties)) {
            # The contract doesn't say which integers are 64-bit: file sizes and Unix times in milliseconds.
            if ($property.Name -in 'size', 'lastModified', 'time' -and $property.Value.type -eq 'integer') {
                $property.Value | Add-Member format int64 -Force
            }
            Edit-Schema $property.Value
        }
    }
}
Edit-Schema $schemas

[IO.File]::WriteAllText($prepared, ($api | ConvertTo-Json -Depth 100))
Push-Location $PSScriptRoot
try {
    dotnet tool restore
    if ($LASTEXITCODE) { throw 'Restoring NSwag failed.' }
    dotnet nswag openapi2csclient "/input:$prepared" "/output:$output" /namespace:WinSonic.Model.Api `
        /JsonLibrary:SystemTextJson /GenerateClientClasses:false /GenerateDtoTypes:true /GenerateExceptionClasses:false `
        /GenerateNullableReferenceTypes:true /GenerateOptionalPropertiesAsNullable:true
    if ($LASTEXITCODE) { throw 'Generating the models failed.' }
}
finally {
    Pop-Location
    Remove-Item $prepared -ErrorAction SilentlyContinue
}
